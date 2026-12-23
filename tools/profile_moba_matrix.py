"""Run isolated Release Console skill workloads and compare like-for-like stage medians."""

import argparse
import csv
import hashlib
import json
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


def activity(report):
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
        result[stage] = dict(histogram=dict(sorted(Counter(series).items())),
                             trace=hashlib.sha256(json.dumps(series).encode()).hexdigest())
    return result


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
    parser.add_argument('--scenarios', nargs='+', choices=['skill', *FIXED_TICKS], default=['skill'])
    parser.add_argument('--release-dir', type=Path, default=BIN, help='prebuilt Release Console directory')
    parser.add_argument('--team-size', type=int, choices=(1, 2, 3), help='limit each team in the isolated copy only')
    args = parser.parse_args()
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
