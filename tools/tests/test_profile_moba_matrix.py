import json
import sys
import unittest
from pathlib import Path
from unittest.mock import patch

with patch.object(sys, 'path', [str(Path(__file__).resolve().parents[1]), *sys.path]):
    import profile_moba_matrix as matrix


def sample(run, value, parent='system'):
    return dict.fromkeys(matrix.METRICS, value) | dict(
        scenario='skill', repeats=2, window='measured', parentStage=parent, stage='child', run=run)


class MatrixTests(unittest.TestCase):
    def test_activity_difference_preserves_zero_and_distinguishes_attempt_from_measured_tick(self):
        rows = list(matrix.activity_differences({'pass': [0, 2, 1]}, {'pass': [2, 0, 1]}, 10))
        self.assertEqual([(12, 1, 0, 2), (13, 2, 2, 0)],
                         [(row['attempt'], row['measuredTick'], row['baselineHits'], row['currentHits']) for row in rows])
        with self.assertRaisesRegex(ValueError, 'window mismatch'):
            list(matrix.activity_differences({'pass': [1]}, {'pass': []}, 0))

    def test_exclusive_costs_subtract_only_direct_children_including_recursion(self):
        def entry(stage, parent, cost, attempt=3, thread=1):
            return dict(stage=stage, parentStage=parent, attempt=attempt, threadId=thread,
                        elapsedMs=cost / 10, allocatedBytes=cost)
        report = dict(warmupAfterFirst=1, attempts=3, samples=[entry('root', None, 90, 2),
                      entry('leaf', 'child', 2), entry('child', 'child', 3), entry('child', 'root', 7),
                      entry('root', None, 10)])
        costs = matrix.exclusive_costs(report)
        self.assertEqual([3, 5, 2], [costs[key][2] for key in ('root', 'child', 'leaf')])
        self.assertAlmostEqual(1, sum(row[1] for row in costs.values()))
        report['samples'][1]['threadId'] = 2
        with self.assertRaisesRegex(ValueError, 'unmatched'):
            matrix.exclusive_costs(report)
        report['samples'][1] = entry('leaf', 'child', 9)
        with self.assertRaisesRegex(ValueError, 'inconsistent'):
            matrix.exclusive_costs(report)

    def test_audit_separates_intra_batch_drift_from_paired_repeats(self):
        def group(first, second):
            return ({('move', 0): [{'pass': [first]}, {'pass': [second]}]}, [])
        groups = [dict(contract=dict(warmup=0))] * 2
        with patch.object(matrix, 'audit_matrix', side_effect=[group(1, 1), group(2, 3), group(2, 3)]):
            changes, _ = matrix.audit_samples([Path('a'), Path('b')], groups, Path('repeat'), groups[-1])
        self.assertEqual(['adjacent', 'adjacent', 'within', 'within'], [row['comparison'] for row in changes])
        self.assertEqual([1, 2, 2, 2], [row['round'] for row in changes])

    def test_audit_rejects_incomplete_rounds_and_external_or_reused_reports(self):
        path = Path('matrix.json').resolve()
        run = dict(scenario='skill', repeats=2, file='../outside.stages.json')
        group = dict(contract=dict(rounds=2, loads=[['skill', 2]]), runs=[run])
        with self.assertRaisesRegex(ValueError, 'incomplete matrix'):
            matrix.audit_matrix(path, group, 1)
        group['runs'].append(run)
        with self.assertRaisesRegex(ValueError, 'report path'):
            matrix.audit_matrix(path, group, 1)
        run.update(file='round.stages.json', attempts=3, measuredTicks=1, activity={})
        group['contract'].update(warmup=1, detail=False, runtime='local')
        report = dict(attempts=3, runtime='local', warmupAfterFirst=1, summary=[], samples=[])
        with patch.object(Path, 'read_bytes', return_value=json.dumps(report).encode()), \
                patch.object(matrix, 'validate', return_value=1), patch.object(matrix, 'activity_series', return_value={}):
            with self.assertRaisesRegex(ValueError, 'duplicate'):
                matrix.audit_matrix(path, group, 1)
            run['activity'] = {'pass': {}}
            with self.assertRaisesRegex(ValueError, 'does not match'):
                matrix.audit_matrix(path, group, 1)

    @staticmethod
    def trend_group(build, value, trace='same'):
        rows = [dict(sample(run, value, 'moba.host.simulation'), stage='moba.simulation.runtime') for run in 'abc']
        return dict(contract={'rounds': 3}, buildHash=build, medians=matrix.medians(rows, 3),
                    runs=[dict(scenario='skill', repeats=2, activity={'step': {'trace': trace}}) for _ in 'abc'])

    def test_trend_attaches_noise_only_to_last_pair_and_tracks_signed_headroom(self):
        groups = [self.trend_group(name, value) for name, value in zip('abc', [0, 10, 8])]
        first, last = [row for row in matrix.trend_rows(groups, self.trend_group('c', 6), tick_limit=9)
                       if row['metric'] == 'bytesPerTick']
        self.assertEqual((2, 10, -1, None, None), (first['batch'], first['delta'], first['headroom'],
                                                   first['absoluteNoise'], first['percent']))
        self.assertEqual((3, -2, 1, 1, 2, False), (last['batch'], last['delta'], last['headroom'], last['rank'],
                                                    last['absoluteNoise'], last['exceedsNoise']))

    def test_trend_skips_missing_unstable_and_mismatched_activity(self):
        groups = [self.trend_group('a', 1), self.trend_group('b', 9, 'different')]
        self.assertTrue(all(row['rank'] is None for row in matrix.trend_rows(groups)))
        groups[1]['medians'][0]['stability']['bytesPerTick'] = 'noisy'
        self.assertTrue(all(row['headroom'] is None for row in matrix.trend_rows(groups, tick_limit=8)))
        groups[1]['medians'].clear()
        self.assertTrue(all(row['headroom'] is None and row['delta'] is None
                            for row in matrix.trend_rows(groups, tick_limit=8)))

    def test_trend_rejects_wrong_repeat_build_and_contract(self):
        groups = [self.trend_group('a', 1), self.trend_group('b', 9)]
        with self.assertRaisesRegex(ValueError, 'identical builds'):
            list(matrix.trend_rows(groups, groups[0]))
        groups[0]['contract']['detail'] = True
        with self.assertRaisesRegex(ValueError, 'incompatible'):
            list(matrix.trend_rows(groups))
        with self.assertRaisesRegex(ValueError, 'at least two'):
            list(matrix.trend_rows(groups[:1]))

    def test_summary_separates_latest_hotspots_noise_and_budget_risk(self):
        groups = [self.trend_group(name, value) for name, value in zip('abc', [1, 10, 8])]
        rows = list(matrix.trend_rows(groups, self.trend_group('c', 6), tick_limit=7))
        summary = matrix.trend_summary(rows)
        self.assertIn('`b` → `c`', summary)
        self.assertNotIn('`a`', summary)
        changes, risks = summary.split('## 预算风险')
        above, within = changes.split('## 超过 A/A')[1].split('## 未超过 A/A')
        self.assertNotIn('bytesPerTick', above)
        self.assertIn('bytesPerTick | 8 | -2 | 2 | -1 |', within)
        self.assertIn('bytesPerTick', risks)
        self.assertNotIn('msPerTick', risks)

    def test_summary_shows_unchanged_cost_and_does_not_invent_noise_or_missing_budget(self):
        groups = [self.trend_group('a', 8), self.trend_group('b', 8)]
        summary = matrix.trend_summary(list(matrix.trend_rows(groups, tick_limit=8)))
        self.assertIn('bytesPerTick | 8 | 0 | — | 0 |', summary)
        self.assertNotIn('bytesPerTick', summary.split('## 超过 A/A')[1])
        groups[1]['medians'].clear()
        summary = matrix.trend_summary(list(matrix.trend_rows(groups, tick_limit=8)))
        self.assertIn('bytesPerTick | — | — | — | — |', summary.split('## 预算风险')[1])

    def test_noise_preserves_zero_baseline_and_rejects_build_and_activity_drift(self):
        def group(value, trace):
            rows = matrix.medians([sample(run, value) for run in 'abc'], 3)
            return dict(contract={'rounds': 3}, buildHash='same', medians=rows,
                        runs=[dict(scenario='skill', repeats=2, activity={'step': {'trace': trace}}) for _ in 'abc'])

        reference = group(0, 'a')
        current = group(5, 'a')
        result = next(matrix.noise_rows(current, reference))
        self.assertEqual(5, result['absoluteNoise'])
        self.assertIsNone(result['noisePercent'])
        self.assertIsNone(next(matrix.noise_rows(group(5, 'b'), reference))['absoluteNoise'])
        with self.assertRaisesRegex(ValueError, 'identical builds'):
            list(matrix.noise_rows(dict(current, buildHash='different'), reference))

    def test_budgets_warn_only_for_stable_values_above_limit(self):
        def group(value):
            rows = [dict(sample(run, value, 'moba.host.simulation'), stage='moba.simulation.runtime') for run in 'abc']
            return dict(medians=matrix.medians(rows, 3))

        groups = {1: group(10), 2: group(16)}
        checks = list(matrix.budget_rows(groups, None, 10, 3))
        self.assertEqual(['within', 'over', 'within'], [row['status'] for row in checks])
        groups[1]['medians'][0]['stability']['bytesPerTick'] = 'noisy'
        self.assertEqual(['unavailable', 'over', 'unavailable'],
                         [row['status'] for row in matrix.budget_rows(groups, None, 10, 3)])

    def test_scale_uses_observed_actor_difference_and_never_bridges_noise_or_missing_rows(self):
        def group(value):
            return dict(medians=matrix.medians([sample(run, value) for run in 'abc'], 3))

        groups = {3: group(30), 1: group(10)}
        def increments():
            return [row['deltaPerActor'] for row in matrix.scale_rows(groups) if row['metric'] == 'bytesPerTick']

        self.assertEqual([None, 5], increments())
        groups[2] = dict(medians=[])
        self.assertEqual([None, None, None], increments())
        groups[2] = group(24)
        self.assertEqual([None, 7, 3], increments())
        groups[2]['medians'][0]['stability']['bytesPerTick'] = 'noisy'
        self.assertEqual([None, None, None], increments())

    def test_scale_rejects_snapshot_drift_wrong_actor_counts_and_roster_substitution(self):
        players = [dict(PlayerId=number, TeamId=number % 2) for number in range(4)]
        paths = [Path(str(size)) / 'matrix.json' for size in (1, 2)]
        data = {}
        for size, path in enumerate(paths, 1):
            contract = dict(schema=3, config='config', loads=[['move', 0]], rounds=1, warmup=10, teamSize=size)
            run = dict(scenario='move', repeats=0, measuredTicks=183,
                       activity={'moba.hfsm.actor': {'histogram': {str(2 * size): 183}}})
            data[path] = dict(contract=contract, buildHash='build', runs=[run])
            data[path.parent / 'release/Configs/luban/moba/battle_start.json'] = dict(
                PlayerId=0, Players=players[:size * 2])
        with patch.object(Path, 'read_bytes', lambda path: json.dumps(data[path]).encode()), \
                patch.object(matrix, 'signatures', return_value=('build', 'config')), \
                patch.object(matrix, 'fingerprint', return_value='unchanged') as other:
            self.assertEqual([1, 2], list(matrix.scale_inputs(paths[::-1])))
            other.side_effect = ['a', 'b']
            with self.assertRaisesRegex(ValueError, 'incompatible'):
                matrix.scale_inputs(paths)
            other.side_effect = None
            data[paths[1]]['runs'][0]['activity']['moba.hfsm.actor']['histogram'] = {'4': 182, '5': 1}
            with self.assertRaisesRegex(ValueError, 'actor counts'):
                matrix.scale_inputs(paths)
            data[paths[1]]['runs'][0]['activity']['moba.hfsm.actor']['histogram'] = {'4': 183}
            data[paths[0].parent / 'release/Configs/luban/moba/battle_start.json']['Players'][1] = players[3]
            with self.assertRaisesRegex(ValueError, 'ordered subsets'):
                matrix.scale_inputs(paths)
            data[paths[0]]['buildHash'] = 'drift'
            with self.assertRaisesRegex(ValueError, 'changed release'):
                matrix.scale_inputs(paths)

    def test_roster_is_balanced_and_does_not_modify_source(self):
        source = dict(PlayerId='a', Players=[dict(PlayerId=name, TeamId=team)
                                            for team, name in [(1, 'a'), (1, 'b'), (2, 'c'), (2, 'd')]])
        self.assertEqual(['a', 'c'], [player['PlayerId'] for player in matrix.select_roster(source, 1)['Players']])
        self.assertEqual(4, len(source['Players']))
        with self.assertRaises(ValueError):
            matrix.select_roster(source, 3)
        with self.assertRaises(ValueError):
            matrix.select_roster(dict(source, PlayerId='b'), 1)

    def test_ranking_separates_loads_and_omits_noise(self):
        change = dict(scenario='move', repeats=0, metric='bytesPerTick', window='measured',
                      delta=-2, baselineStatus='stable', currentStatus='stable', activityMatch=True)
        rows = [change, dict(change, delta=3), dict(change, currentStatus='noisy'),
                dict(change, activityMatch=False), dict(change, scenario='stress')]
        self.assertEqual([(1, 3), (2, -2), (1, -2)],
                         [(row['rank'], row['delta']) for row in matrix.ranked(rows)])

    def test_fixed_workloads_never_pool_samples(self):
        rows = [dict(sample('run', 1), scenario=name, repeats=0) for name in ['move', 'stress']]
        self.assertEqual(2, len(matrix.medians(rows, 1)))

    def test_spread_handles_zero_and_short_runs(self):
        rows = [sample('a', 0), sample('b', 0), sample('c', 0)]
        self.assertEqual('insufficient', matrix.medians(rows[:2], 2)[0]['stability']['hits'])
        self.assertEqual('stable', matrix.medians(rows, 3)[0]['stability']['hits'])
        rows[-1]['hits'] = 1
        self.assertEqual('noisy', matrix.medians(rows, 3)[0]['stability']['hits'])

    def test_activity_preserves_zero_ticks_and_order(self):
        stages = ['moba.hfsm.actor', 'moba.skill.step', 'moba.hfsm.pass', 'moba.hfsm.tick']
        report = dict(warmupAfterFirst=1, attempts=4,
                      samples=[dict(stage=stage, attempt=3) for stage in stages],
                      summary=[dict(stage=stage, hits=1, window='measured') for stage in stages])
        activity = matrix.activity(report)
        self.assertEqual({0: 1, 1: 1}, activity[stages[0]]['histogram'])
        report['samples'][0]['attempt'] = 4
        self.assertNotEqual(activity, matrix.activity(report))
        report['samples'][0]['attempt'] = 2
        with self.assertRaisesRegex(ValueError, 'incomplete activity'):
            matrix.activity(report)

    def test_median_requires_every_round_and_same_parent(self):
        rows = [sample('a', 2), sample('b', 6), sample('c', 3), sample('a', 7, 'other')]
        first, second = matrix.medians(rows, 3)
        self.assertEqual(3, first['bytesPerTick'])
        self.assertIsNone(second['bytesPerTick'])

    def test_diff_preserves_missing_and_zero(self):
        baseline = dict(contract={'detail': False}, medians=[sample('a', 0), sample('a', 5, 'other')])
        current = dict(contract={'detail': False}, medians=[sample('b', 2)])
        changes = [row for row in matrix.compare(current, baseline) if row['metric'] == 'hits']
        self.assertEqual(2, changes[0]['delta'])
        self.assertIsNone(changes[0]['percent'])
        self.assertIsNone(changes[1]['delta'])
        current['contract']['detail'] = True
        with self.assertRaisesRegex(ValueError, 'incompatible'):
            list(matrix.compare(current, baseline))

    def test_invalid_runs_are_not_aggregated(self):
        report = dict(schemaVersion=1, attempts=62, detail=False, warmupAfterFirst=10,
                      systemRanking={'measuredTicks': 51}, samplesDropped=0, spansDropped=0,
                      metricOperationsDropped=0, summary=[])
        for field in ('samplesDropped', 'spansDropped', 'metricOperationsDropped', 'attempts', 'detail'):
            with self.subTest(field=field), self.assertRaisesRegex(ValueError, 'invalid profile'):
                matrix.validate({**report, field: 1}, 2, 10, False)
        with self.assertRaisesRegex(ValueError, 'incomplete first'):
            matrix.validate(report, 2, 10, False)
