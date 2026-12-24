"""Run isolated Release Console skill workloads and compare like-for-like stage medians."""

import argparse
import csv
import hashlib
import json
import math
import os
import platform
import shutil
import statistics
import subprocess
from collections import Counter, defaultdict
from datetime import datetime
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
BIN = ROOT / 'src/AbilityKit.Demo.Moba.Console/bin/Release/net10.0'
DLL = BIN / 'AbilityKit.Demo.Moba.Console.dll'
LOGS = ROOT / 'local/Logs/moba-console-profile'
KEY = ('scenario', 'repeats', 'window', 'parentStage', 'stage')
FIXED_TICKS = {'move': 194, 'stress': 158}
METRICS = ('hits', 'meanMs', 'p95Ms', 'p99Ms', 'maxMs', 'totalMs', 'allocatedBytes',
           'bytesPerCall', 'hitsPerTick', 'bytesPerTick', 'msPerTick')
SYSTEMS = ('MobaSkillPipelineStepSystem', 'MobaCharacterHfsmSystem', 'MobaTriggerExecutionTickSystem')


def fingerprint(paths, root=BIN):
    digest = hashlib.sha256()
    for path in sorted(paths):
        if path.is_file():
            digest.update(path.relative_to(root).as_posix().encode() + b'\0')
            digest.update(hashlib.sha256(path.read_bytes()).digest())
    return digest.hexdigest()


def signatures(root):
    configs = root / 'Configs'
    return (fingerprint((path for path in root.rglob('*') if configs not in path.parents), root),
            fingerprint(configs.rglob('*'), root))


def isolate(source, target):
    if not (source / DLL.name).is_file() or not (source / 'Configs').is_dir():
        raise ValueError('missing Release Console or Configs')
    expected = signatures(source)
    shutil.copytree(source, target)
    if expected != signatures(target) or expected != signatures(source):
        raise ValueError('inconsistent Release snapshot')
    return expected


def select_roster(config, team_size):
    teams = Counter()
    selected = []
    for player in config['Players']:
        team = player['TeamId']
        if teams[team] < team_size:
            selected.append(player)
            teams[team] += 1
    if (len(teams) != 2 or min(teams.values()) != team_size
            or not any(player['PlayerId'] == config['PlayerId'] for player in selected)):
        raise ValueError('cannot form balanced teams with the local player')
    return dict(config, Players=selected)


def validate(report, repeats, warmup, detail, scenario='skill'):
    attempts = FIXED_TICKS.get(scenario, repeats * 31)
    measured = attempts - 1 - warmup
    if (report['schemaVersion'] != 1 or report['attempts'] != attempts or measured <= 0
            or report['detail'] != detail or report['warmupAfterFirst'] != warmup
            or report['systemRanking']['measuredTicks'] != measured
            or any(report[field] != 0 for field in ('samplesDropped', 'spansDropped', 'metricOperationsDropped'))):
        raise ValueError('invalid profile settings, tick count or dropped samples')
    rows = {(row['window'], row['parentStage'], row['stage']): row['hits'] for row in report['summary']}
    if len(rows) != len(report['summary']):
        raise ValueError('duplicate stage key')
    for window, count in [('first', 1), ('warmup', warmup), ('measured', measured)]:
        if rows.get((window, None, 'moba.host.tick'), 0) != count:
            raise ValueError(f'incomplete {window} window')
    for system in SYSTEMS:
        if rows.get(('measured', 'moba.simulation.runtime', 'world.system.' + system)) != measured:
            raise ValueError(f'incomplete system: {system}')
    for key in [('lifecycle', 'config.describe', 'config.rowObject'),
                ('lifecycle', 'config.createRows', 'config.dtoParse'),
                ('measured', 'world.system.' + SYSTEMS[0], 'moba.skill.step'),
                ('measured', 'moba.hfsm.actor', 'moba.hfsm.tick'),
                ('measured', 'world.system.' + SYSTEMS[2], 'moba.trigger.reconcile')]:
        if not rows.get(key):
            raise ValueError(f'missing probe: {key}')
    return measured


def activity_series(report):
    first = report['warmupAfterFirst'] + 2
    attempts = range(first, report['attempts'] + 1)
    stages = ('moba.hfsm.actor', 'moba.skill.step', 'moba.hfsm.pass', 'moba.hfsm.tick')
    counts = {stage: Counter() for stage in stages}
    for sample in report['samples']:
        if sample['stage'] in counts and sample['attempt'] in attempts:
            counts[sample['stage']][sample['attempt']] += 1
    result = {}
    for stage, values in counts.items():
        series = [values[index] for index in attempts]
        expected = sum(row['hits'] for row in report['summary']
                       if row['stage'] == stage and row['window'] == 'measured')
        if not expected or sum(series) != expected:
            raise ValueError(f'incomplete activity: {stage}')
        result[stage] = series
    return result


def activity_signature(series):
    return dict(histogram=dict(sorted(Counter(series).items())),
                trace=hashlib.sha256(json.dumps(series).encode()).hexdigest())


def activity(report):
    return {stage: activity_signature(series) for stage, series in activity_series(report).items()}


def activity_differences(reference, current, warmup):
    if reference.keys() != current.keys():
        raise ValueError('activity stage mismatch')
    for stage, before in reference.items():
        after = current[stage]
        if len(before) != len(after):
            raise ValueError('activity window mismatch')
        for tick, (old, new) in enumerate(zip(before, after), 1):
            if old != new:
                yield dict(stage=stage, measuredTick=tick, attempt=warmup + 1 + tick,
                           baselineHits=old, currentHits=new)


def exclusive_costs(report):
    first = report['warmupAfterFirst'] + 2
    totals = defaultdict(lambda: [0, 0.0, 0])
    children = defaultdict(lambda: [0.0, 0])
    for sample in report['samples']:
        if not first <= sample['attempt'] <= report['attempts']:
            continue
        scope = sample['attempt'], sample['threadId']
        elapsed, allocated = sample['elapsedMs'], sample['allocatedBytes']
        if elapsed is None or allocated is None or not math.isfinite(elapsed) or elapsed < 0 or allocated < 0:
            raise ValueError('unavailable measured sample cost')
        total = totals[scope, sample['stage']]
        total[0] += 1
        total[1] += elapsed
        total[2] += allocated
        if sample['parentStage'] is not None:
            child = children[scope, sample['parentStage']]
            child[0] += elapsed
            child[1] += allocated
    if children.keys() - totals.keys():
        raise ValueError('unmatched measured parent on same attempt and thread')
    costs = defaultdict(lambda: [0, 0.0, 0])
    for key, (hits, elapsed, allocated) in totals.items():
        child_ms, child_bytes = children[key]
        if elapsed + 1e-8 < child_ms or allocated < child_bytes:
            raise ValueError(f'inconsistent child costs: {key}')
        cost = costs[key[1]]
        cost[0] += hits
        cost[1] += max(0, elapsed - child_ms)
        cost[2] += allocated - child_bytes
    return costs


def audit_matrix(path, group, batch):
    contract = group['contract']
    expected = Counter({tuple(load): contract['rounds'] for load in contract['loads']})
    if not expected or contract['rounds'] < 1 or Counter((run['scenario'], run['repeats']) for run in group['runs']) != expected:
        raise ValueError('incomplete matrix rounds')
    series, costs, seen = defaultdict(list), [], set()
    for run in group['runs']:
        source = (path.parent / run['file']).resolve()
        if path.parent not in source.parents or source in seen or not source.name.endswith('.stages.json'):
            raise ValueError('invalid or duplicate stage report path')
        seen.add(source)
        report = json.loads(source.read_bytes())
        load = run['scenario'], run['repeats']
        ticks = validate(report, load[1], contract['warmup'], contract['detail'], load[0])
        values = activity_series(report)
        signatures = {stage: activity_signature(counts) for stage, counts in values.items()}
        for signature in signatures.values():
            signature['histogram'] = {str(key): count for key, count in signature['histogram'].items()}
        if (ticks != run['measuredTicks'] or run['attempts'] != report['attempts']
                or report['runtime'] != contract['runtime']
                or signatures != run['activity']):
            raise ValueError(f'activity does not match matrix: {source}')
        measured = Counter((item['parentStage'], item['stage']) for item in report['samples']
                           if contract['warmup'] + 2 <= item['attempt'] <= report['attempts'])
        expected_hits = {(row['parentStage'], row['stage']): row['hits'] for row in report['summary']
                         if row['window'] == 'measured'}
        if dict(measured) != expected_hits:
            raise ValueError(f'measured sample counts do not match summary: {source}')
        series[load].append(values)
        for stage, (hits, elapsed, allocated) in exclusive_costs(report).items():
            costs.append(dict(batch=batch, scenario=load[0], repeats=load[1], round=len(series[load]),
                              stage=stage, hits=hits, selfMsPerTick=elapsed / ticks,
                              selfBytesPerTick=allocated / ticks, selfBytesPerCall=allocated / hits))
    return series, costs


def audit_samples(paths, groups, repeat=None, repeat_group=None):
    changes, costs, previous = [], [], None
    inputs = list(zip(paths, groups))
    if repeat is not None:
        inputs.append((repeat, repeat_group))
    for batch, (path, group) in enumerate(inputs, 1):
        current, rows = audit_matrix(path, group, batch)
        costs.extend(rows)
        for load, rounds in current.items():
            for number, values in enumerate(rounds, 1):
                comparisons = []
                if number > 1:
                    comparisons.append(('within', rounds[0]))
                if previous is not None:
                    comparisons.append(('repeat' if batch > len(groups) else 'adjacent', previous[load][number - 1]))
                for kind, reference in comparisons:
                    for difference in activity_differences(reference, values, group['contract']['warmup']):
                        changes.append(dict(batch=batch, comparison=kind, scenario=load[0], repeats=load[1],
                                            round=number, **difference))
        previous = current
    changes.sort(key=lambda row: (row['batch'], row['comparison'], row['scenario'], row['repeats'],
                                  row['attempt'], row['round'], row['stage']))
    return changes, costs


def collect(directory, scenario, repeats, warmup, detail):
    directory.mkdir()
    env = dict(os.environ, SYNC_MODE='Lockstep', ABILITYKIT_MOBA_PROFILE='1',
               ABILITYKIT_MOBA_PROFILE_DETAIL=str(int(detail)), ABILITYKIT_MOBA_PROFILE_DIR=str(directory),
               ABILITYKIT_MOBA_PROFILE_SCENARIO=scenario, ABILITYKIT_MOBA_PROFILE_WARMUP=str(warmup),
               ABILITYKIT_MOBA_PROFILE_SKILL_REPEATS=str(repeats or 5))
    log = directory / 'run.log'
    with log.open('wb') as output:
        subprocess.run(['dotnet', str(directory.parent / 'release' / DLL.name), '--skill'], input=b'\n', stdout=output, stderr=subprocess.STDOUT,
                       cwd=ROOT, env=env, timeout=180, check=True)
    text = log.read_text(encoding='utf-8', errors='replace')
    files = list(directory.glob('*.stages.json'))
    expected = FIXED_TICKS.get(scenario, repeats * 31)
    if (len(files) != 1 or any(marker not in text for marker in ('ALL TESTS PASSED!', 'SyncMode set to: Lockstep',
            'TickRate: 30, SyncMode: Lockstep', f'workload={scenario} ticks={expected}\n'))
            or (scenario == 'skill' and f'Testing skill slot 1, {repeats} times' not in text)
            or any(marker in text for marker in ('Fatal error', 'Connection error', 'Failed to export'))):
        raise ValueError(f'invalid scenario: {log}')
    report = json.loads(files[0].read_bytes())
    ticks = validate(report, repeats, warmup, detail, scenario)
    for row in report['summary']:
        row.update(scenario=scenario, repeats=repeats, run=directory.name)
        for field, source in [('hitsPerTick', 'hits'), ('bytesPerTick', 'allocatedBytes'), ('msPerTick', 'totalMs')]:
            row[field] = row[source] / ticks if row['window'] == 'measured' and row[source] is not None else None
    return report, dict(file=files[0].relative_to(directory.parent).as_posix(), scenario=scenario, repeats=repeats,
                        attempts=report['attempts'], measuredTicks=ticks, activity=activity(report))


def medians(rows, rounds):
    groups = defaultdict(list)
    for row in rows:
        groups[tuple(row[field] for field in KEY)].append(row)
    result = []
    for key, group in groups.items():
        complete = len(group) == rounds == len({row['run'] for row in group})
        item = dict(zip(KEY, key), runs=len(group), spreadPercent={}, stability={})
        for field in METRICS:
            values = [row[field] for row in group]
            item[field] = statistics.median(values) if complete and None not in values else None
            if item[field] is None or rounds < 3:
                item['stability'][field] = 'insufficient'
                continue
            span = max(values) - min(values)
            spread = 100 * span / item[field] if item[field] else (None if span else 0)
            item['spreadPercent'][field] = spread
            item['stability'][field] = 'noisy' if spread is None or spread > 10 else 'stable'
        result.append(item)
    return result


def compare(current, baseline):
    if current['contract'] != baseline['contract']:
        raise ValueError('incompatible baseline: compare contract fields in matrix.json')
    def index(matrix):
        return {tuple(row[field] for field in KEY): row for row in matrix['medians']}
    before, after = index(baseline), index(current)
    def traces(matrix, load):
        return {tuple((stage, data['trace']) for stage, data in sorted(run['activity'].items()))
                for run in matrix.get('runs', []) if (run['scenario'], run['repeats']) == load}
    matched = {}
    for load in {key[:2] for key in after}:
        previous = traces(baseline, load)
        matched[load] = len(previous) == 1 and previous == traces(current, load)
    for key in dict.fromkeys([*before, *after]):
        for metric in METRICS:
            old = before.get(key, {}).get(metric)
            new = after.get(key, {}).get(metric)
            delta = new - old if old is not None and new is not None else None
            status = [group.get(key, {}).get('stability', {}).get(metric, 'insufficient') for group in (before, after)]
            yield dict(zip(KEY, key), metric=metric, baseline=old, current=new, delta=delta,
                       baselineStatus=status[0], currentStatus=status[1],
                       activityMatch=matched.get(key[:2]) if key[2] == 'measured' else None,
                       percent=100 * delta / old if delta is not None and old else None)


def ranked(changes):
    groups = defaultdict(list)
    for row in changes:
        window, metric = row['window'], row['metric']
        if (row['baselineStatus'] != 'stable' or row['currentStatus'] != 'stable'
                or row['delta'] in (None, 0) or row['activityMatch'] is False):
            continue
        if ((window == 'measured' and metric in ('bytesPerTick', 'msPerTick')) or
                (window == 'lifecycle' and metric in ('allocatedBytes', 'totalMs'))):
            groups[row['scenario'], row['repeats'], window, metric].append(row)
    for rows in groups.values():
        for rank, row in enumerate(sorted(rows, key=lambda entry: -abs(entry['delta'])), 1):
            yield dict(rank=rank, **row)


def scale_inputs(paths):
    groups = {}
    common = None
    for path in paths:
        matrix = json.loads(path.read_bytes())
        contract = matrix['contract'].copy()
        release = path.parent / 'release'
        build, config = signatures(release)
        if contract['schema'] != 3 or (build, config) != (matrix['buildHash'], contract.pop('config')):
            raise ValueError('invalid matrix or changed release snapshot')
        start = release / 'Configs/luban/moba/battle_start.json'
        roster = json.loads(start.read_bytes())
        size = contract.pop('teamSize', len(roster['Players']) // 2)
        if size not in (1, 2, 3) or size in groups or roster != select_roster(roster, size):
            raise ValueError('require unique balanced roster sizes')
        remaining = fingerprint((file for file in (release / 'Configs').rglob('*') if file != start), release)
        identity = (build, remaining, contract)
        if common is not None and identity != common:
            raise ValueError('incompatible scale matrices')
        common = identity
        loads = Counter(tuple(load) for load in contract['loads'])
        expected = {load: contract['rounds'] for load in loads}
        if Counter((run['scenario'], run['repeats']) for run in matrix['runs']) != expected:
            raise ValueError('incomplete scale runs')
        traces = {}
        for run in matrix['runs']:
            load = (run['scenario'], run['repeats'])
            ticks = FIXED_TICKS.get(load[0], load[1] * 31) - contract['warmup'] - 1
            if (ticks <= 0 or run['measuredTicks'] != ticks or
                    run['activity']['moba.hfsm.actor']['histogram'] != {str(2 * size): ticks}):
                raise ValueError('observed actor counts do not match roster')
            if traces.setdefault(load, run['activity']) != run['activity']:
                raise ValueError('activity changed between rounds of the same roster')
        groups[size] = (roster, matrix)
    if len(groups) < 2:
        raise ValueError('require at least two roster sizes')
    largest = groups[max(groups)][0]
    for size, (roster, _) in groups.items():
        if roster != select_roster(largest, size):
            raise ValueError('rosters must be ordered subsets of the largest roster')
    return {size: matrix for size, (_, matrix) in sorted(groups.items())}


def scale_rows(groups):
    indexed = {size: {tuple(row[field] for field in KEY): row for row in matrix['medians']}
               for size, matrix in groups.items()}
    for key in dict.fromkeys(key for rows in indexed.values() for key in rows):
        if key[2] not in ('lifecycle', 'measured'):
            continue
        metrics = ('allocatedBytes', 'totalMs', 'hits') if key[2] == 'lifecycle' else (
            'bytesPerTick', 'msPerTick', 'hitsPerTick')
        for metric in metrics:
            previous = previous_size = None
            for size, rows in sorted(indexed.items()):
                row = rows.get(key, {})
                value = row.get(metric)
                status = row.get('stability', {}).get(metric, 'missing')
                stable = status == 'stable' and value is not None
                delta = (value - previous) / (2 * (size - previous_size)) if stable and previous is not None else None
                yield dict(zip(KEY, key), metric=metric, teamSize=size, actors=2 * size, value=value,
                           status=status, previousTeamSize=previous_size, deltaPerActor=delta)
                previous_size, previous = size, value if stable else None


def noise_rows(current, reference):
    if current['buildHash'] != reference['buildHash']:
        raise ValueError('A/A requires identical builds')
    if current['contract']['rounds'] < 3:
        raise ValueError('A/A requires at least three rounds')
    for change in compare(current, reference):
        metrics = {'lifecycle': ('allocatedBytes', 'totalMs'), 'measured': ('bytesPerTick', 'msPerTick')}
        if change['metric'] not in metrics.get(change['window'], ()):
            continue
        eligible = (change['baselineStatus'] == change['currentStatus'] == 'stable'
                    and change['activityMatch'] is not False and change['delta'] is not None)
        yield dict(**change, absoluteNoise=abs(change['delta']) if eligible else None,
                   noisePercent=abs(change['percent']) if eligible and change['percent'] is not None else None)


def trend_rows(groups, repeat=None, build_limit=None, tick_limit=None):
    if len(groups) < 2:
        raise ValueError('trend requires at least two matrices in chronological order')
    limits = {('lifecycle', None, 'moba.host.configure', 'allocatedBytes'): build_limit,
              ('measured', 'moba.host.simulation', 'moba.simulation.runtime', 'bytesPerTick'): tick_limit}
    def identity(row):
        return tuple(row[field] for field in KEY) + (row['metric'],)

    noise = {} if repeat is None else {identity(row): row['absoluteNoise']
                                       for row in noise_rows(repeat, groups[-1])}
    for batch, (previous, current) in enumerate(zip(groups, groups[1:]), 2):
        changes = [row for row in compare(current, previous)
                   if (row['window'] == 'lifecycle' and row['metric'] in ('allocatedBytes', 'totalMs'))
                   or (row['window'] == 'measured' and row['metric'] in ('bytesPerTick', 'msPerTick'))]
        ranks = {identity(row): row['rank'] for row in ranked(changes)}
        for row in changes:
            key = identity(row)
            limit = limits.get(key[2:])
            headroom = None
            if limit is not None and row['currentStatus'] == 'stable' and row['current'] is not None:
                headroom = limit - row['current']
            observed = noise.get(key) if batch == len(groups) else None
            exceeds = abs(row['delta']) > observed if observed is not None and key in ranks else None
            yield dict(batch=batch, previousBuild=previous['buildHash'], buildHash=current['buildHash'],
                       **row, rank=ranks.get(key), limit=limit, headroom=headroom,
                       absoluteNoise=observed, exceedsNoise=exceeds)


def trend_summary(rows, top=5):
    latest = max(row['batch'] for row in rows)
    current = [row for row in rows if row['batch'] == latest]
    lines = [f'# MOBA 性能摘要：第 {latest - 1} → {latest} 组', '',
             f"`{current[0]['previousBuild']}` → `{current[0]['buildHash']}`", '',
             '热点按本组稳定中位数降序，包含子调用，禁止相加。差值为本组减前组；— 表示不可比较或未采集。', '']

    def number(value):
        return '—' if value is None else f'{value:,.6g}'

    def table(title, entries):
        lines.extend([f'## {title}', ''])
        if not entries:
            lines.extend(['无符合条件的记录。', ''])
            return
        lines.extend(['| 负载/次数 | 父级 → 阶段 | 指标 | 本组 | 差值 | A/A 观察差 | 预算余量 |',
                      '|---|---|---|---:|---:|---:|---:|'])
        for row in entries:
            comparable = row['rank'] is not None or (row['delta'] == 0 and row['activityMatch'] is not False
                          and row['baselineStatus'] == row['currentStatus'] == 'stable')
            delta = row['delta'] if comparable else None
            lines.append(f"| {row['scenario']}/{row['repeats']} | `{row['parentStage'] or 'root'} → {row['stage']}` "
                         f"| {row['metric']} | {number(row['current'])} | {number(delta)} "
                         f"| {number(row['absoluteNoise'])} | {number(row['headroom'])} |")
        lines.append('')

    for window, title in [('lifecycle', '构建与生命周期热点'), ('measured', '正式运行时热点')]:
        buckets = defaultdict(list)
        for row in current:
            if (row['window'] == window and row['currentStatus'] == 'stable'
                    and row['current'] is not None and row['current'] > 0):
                buckets[row['scenario'], row['repeats'], row['metric']].append(row)
        table(f'{title}（各负载各指标前 {top}）',
              [row for group in buckets.values() for row in sorted(group, key=lambda item: -item['current'])[:top]])
    table('超过 A/A 观察差的变化', [row for row in current if row['exceedsNoise'] is True])
    table('未超过 A/A 观察差的变化', [row for row in current if row['exceedsNoise'] is False])
    table('预算风险（负余量或无法判断）', [row for row in current if row['limit'] is not None
                                          and (row['headroom'] is None or row['headroom'] < 0)])
    lines.append('仅稳定且工作量可比的非零变化参与 A/A 分类。无复跑不代表噪声为零；单对观察差不是置信区间。')
    return '\n'.join(lines) + '\n'


def budget_rows(groups, build_limit, tick_limit, actor_limit):
    for row in scale_rows(groups):
        key = row['window'], row['parentStage'], row['stage'], row['metric']
        if key == ('lifecycle', None, 'moba.host.configure', 'allocatedBytes'):
            limits = [('buildBytes', row['value'], build_limit)]
        elif key == ('measured', 'moba.host.simulation', 'moba.simulation.runtime', 'bytesPerTick'):
            limits = [('bytesPerTick', row['value'], tick_limit)]
            if row['previousTeamSize'] is not None:
                limits.append(('bytesPerTickPerActor', row['deltaPerActor'], actor_limit))
        else:
            continue
        for metric, value, limit in limits:
            if limit is None:
                continue
            status = 'unavailable' if value is None or row['status'] != 'stable' else (
                'over' if value > limit else 'within')
            yield dict(scenario=row['scenario'], repeats=row['repeats'], teamSize=row['teamSize'],
                       previousTeamSize=row['previousTeamSize'], metric=metric, value=value, limit=limit, status=status)


def write_csv(path, rows, fields=None):
    with path.open('w', newline='', encoding='utf-8-sig') as stream:
        writer = csv.DictWriter(stream, fieldnames=fields or list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--repeats', type=int, nargs='+', default=[2, 5, 8], choices=range(1, 11))
    parser.add_argument('--rounds', type=int, default=3)
    parser.add_argument('--warmup', type=int, default=10)
    parser.add_argument('--detail', action='store_true')
    parser.add_argument('--baseline', type=Path, help='previous matrix.json')
    parser.add_argument('--scale', type=Path, nargs='+', help='compare existing matrix.json files across roster sizes')
    parser.add_argument('--trend', type=Path, nargs='+', help='compare successive matrices in input order')
    parser.add_argument('--trend-repeat', type=Path, help='independent repeat of the last trend matrix')
    parser.add_argument('--audit-samples', action='store_true', help='verify raw trend reports and export activity differences and self costs')
    parser.add_argument('--aa', nargs=2, type=Path, metavar=('REFERENCE', 'REPEAT'),
                        help='measure observed noise between two independent same-build matrices')
    parser.add_argument('--build-budget', type=int, help='advisory configure bytes limit for --scale or --trend')
    parser.add_argument('--tick-budget', type=int, help='advisory runtime bytes per tick limit for --scale or --trend')
    parser.add_argument('--actor-budget', type=int, help='advisory incremental bytes per tick per actor for --scale')
    parser.add_argument('--scenarios', nargs='+', choices=['skill', *FIXED_TICKS], default=['skill'])
    parser.add_argument('--release-dir', type=Path, default=BIN, help='prebuilt Release Console directory')
    parser.add_argument('--team-size', type=int, choices=(1, 2, 3), help='limit each team in the isolated copy only')
    args = parser.parse_args()
    budgets = (args.build_budget, args.tick_budget, args.actor_budget)
    if (args.trend_repeat or args.audit_samples) and not args.trend:
        parser.error('--trend-repeat and --audit-samples require --trend')
    if args.trend:
        if args.scale or args.aa or args.baseline or args.team_size or args.actor_budget is not None:
            parser.error('--trend is a separate offline mode for a single roster size')
        paths = [path.resolve() for path in args.trend]
        repeat = args.trend_repeat.resolve() if args.trend_repeat else None
        if len(set(paths)) != len(paths) or repeat in paths or any(n is not None and n < 0 for n in budgets):
            parser.error('use distinct trend inputs and non-negative limits')
        groups = [json.loads(path.read_bytes()) for path in paths]
        repeat_group = json.loads(repeat.read_bytes()) if repeat else None
        rows = list(trend_rows(groups, repeat_group, *budgets[:2]))
        if not rows:
            parser.error('no lifecycle or measured stages in trend')
        if args.audit_samples:
            changes, costs = audit_samples(paths, groups, repeat, repeat_group)
        output = LOGS / datetime.now().strftime('trend-%Y%m%d-%H%M%S-%f')
        output.mkdir(parents=True)
        write_csv(output / 'trend.csv', rows)
        summary = trend_summary(rows)
        if args.audit_samples:
            write_csv(output / 'activity-diff.csv', changes, ['batch', 'comparison', 'scenario', 'repeats', 'round',
                                                              'stage', 'measuredTick', 'attempt', 'baselineHits', 'currentHits'])
            write_csv(output / 'exclusive.csv', costs)
            summary += '\n## 正式窗口活动核对（各组各负载首次差异）\n\n'
            first = {}
            for row in changes:
                first.setdefault((row['batch'], row['comparison'], row['scenario'], row['repeats']), row)
            for row in first.values():
                summary += (f"- 第 {row['batch']} 组 {row['comparison']} {row['scenario']}/{row['repeats']}："
                            f"第 {row['round']} 轮 attempt {row['attempt']}（正式第 {row['measuredTick']} Tick），"
                            f"`{row['stage']}` {row['baselineHits']} → {row['currentHits']} 次。\n")
            if not changes:
                summary += '受检活动计数序列一致，不代表完整战斗状态一致。\n'
        (output / 'summary.md').write_text(summary, encoding='utf-8')
        sources = dict(batches=list(map(str, paths)), repeat=str(repeat) if repeat else None)
        (output / 'sources.json').write_text(json.dumps(sources, indent=2), encoding='utf-8')
        print(output, flush=True)
        return
    if any(limit is not None and (not args.scale or limit < 0) for limit in budgets):
        parser.error('budgets require --scale and non-negative byte limits')
    if args.aa:
        if args.scale or args.baseline or args.team_size or args.aa[0].samefile(args.aa[1]):
            parser.error('--aa requires two distinct matrices without --scale, --baseline or --team-size')
        reference, current = [json.loads(path.read_bytes()) for path in args.aa]
        rows = list(noise_rows(current, reference))
        output = LOGS / datetime.now().strftime('aa-%Y%m%d-%H%M%S-%f')
        output.mkdir(parents=True)
        write_csv(output / 'noise.csv', rows)
        (output / 'sources.json').write_text(json.dumps([str(path.resolve()) for path in args.aa]), encoding='utf-8')
        print(output, flush=True)
        return
    if args.scale:
        if args.baseline or args.team_size:
            parser.error('--scale reads existing matrices; do not combine with --baseline or --team-size')
        groups = scale_inputs(args.scale)
        output = LOGS / datetime.now().strftime('scale-%Y%m%d-%H%M%S-%f')
        output.mkdir(parents=True)
        write_csv(output / 'scale.csv', list(scale_rows(groups)))
        if any(limit is not None for limit in budgets):
            checks = list(budget_rows(groups, *budgets))
            if not checks:
                parser.error('missing budget stages')
            write_csv(output / 'budgets.csv', checks)
            print('advisory budgets:', dict(Counter(row['status'] for row in checks)), flush=True)
        (output / 'sources.json').write_text(json.dumps([str(path.resolve()) for path in args.scale], indent=2),
                                            encoding='utf-8')
        print(output, flush=True)
        return
    loads = [(scenario, count) for scenario in args.scenarios
             for count in (args.repeats if scenario == 'skill' else [0])]
    shortest = min(FIXED_TICKS.get(scenario, count * 31) for scenario, count in loads)
    if args.rounds < 1 or not 0 <= args.warmup < shortest - 1 or len(set(loads)) != len(loads):
        parser.error('require positive rounds, unique loads and at least one measured tick per load')
    baseline = json.loads(args.baseline.read_bytes()) if args.baseline else None
    output = LOGS / datetime.now().strftime('matrix-%Y%m%d-%H%M%S-%f')
    output.mkdir(parents=True)
    print(output, flush=True)
    snapshot = output / 'release'
    source = args.release_dir.resolve()
    if source in snapshot.parents:
        parser.error('release directory cannot contain matrix output')
    build, config = isolate(source, snapshot)
    if args.team_size:
        start = snapshot / 'Configs/luban/moba/battle_start.json'
        roster = select_roster(json.loads(start.read_bytes()), args.team_size)
        start.write_text(json.dumps(roster, ensure_ascii=False, indent=2), encoding='utf-8')
        build, config = signatures(snapshot)
    contract = dict(schema=3, workload='skill-move2-stress300-seed1337-v1', mode='Lockstep', tickRate=30, build='Release',
                    loads=[list(load) for load in loads], warmup=args.warmup, rounds=args.rounds, detail=args.detail,
                    machine=platform.node(), platform=platform.platform(), cpu=platform.processor(),
                    config=config)
    rows, runs = [], []
    if args.team_size:
        contract['teamSize'] = args.team_size
    for number in range(1, args.rounds + 1):
        for scenario, repeats in loads:
            report, run = collect(output / f'{scenario}-{repeats}-{number}', scenario, repeats, args.warmup, args.detail)
            if args.team_size and min(run['activity']['moba.hfsm.actor']['histogram']) < 2 * args.team_size:
                raise ValueError('observed fewer HFSM actors than the requested roster')
            if contract.setdefault('runtime', report['runtime']) != report['runtime']:
                raise ValueError('runtime changed during collection')
            rows.extend(report['summary'])
            runs.append(run)
    if (build, config) != signatures(snapshot):
        raise ValueError('build or configuration changed during collection')
    matrix = dict(contract=contract, buildHash=build, runs=runs, medians=medians(rows, args.rounds))
    write_csv(output / 'summary.csv', rows)
    write_csv(output / 'medians.csv', [{field: value for field, value in row.items()
                                       if field not in ('spreadPercent', 'stability')} for row in matrix['medians']])
    write_csv(output / 'stability.csv', [dict({field: row[field] for field in KEY}, metric=metric,
              spreadPercent=row['spreadPercent'].get(metric), status=row['stability'][metric])
              for row in matrix['medians'] for metric in METRICS])
    (output / 'matrix.json').write_text(json.dumps(matrix, indent=2, allow_nan=False), encoding='utf-8')
    if args.baseline:
        changes = list(compare(matrix, baseline))
        write_csv(output / 'diff.csv', changes)
        write_csv(output / 'ranked.csv', list(ranked(changes)), ['rank', *changes[0]])


if __name__ == '__main__':
    main()
