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
