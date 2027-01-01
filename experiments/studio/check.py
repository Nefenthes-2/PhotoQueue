"""Проверка физических серий PhotoQueue Studio 1.2.0. Python 3.10+.

По умолчанию использует только data.zip и tables. Интерфейс и сервис не запускает.
Новые сырые журналы можно независимо свести параметром --new.
"""
import argparse
import csv
import hashlib
import io
import json
import math
import sys
import zipfile
from collections import defaultdict
from functools import lru_cache
from pathlib import Path
from statistics import mean

HOME = Path(__file__).resolve().parent
EXE = 'ba08145265a29aca5846ae356b0359d6f7e684623acd2e41c9759e1b5c057415'
ARCHIVE = '102d6b0468f5a49801bc926278cc3126ed31f36f9f79667ae1d45a187f5d2d83'
MATRIX = '96fb3a602a364566b573af92552ff0326b5fb6b3617eb70c616c5a40387c659e'
SEEDS = range(361001, 361012)
MODES = ('together', 'paced')
RANGE = 'Range'
SHORT = (RANGE, 'FIFO', 'Boost-5000@6000', 'Boost-2400@6000')
METHODS = SHORT + ('SPJF', 'SPJF+T', 'SPJF@6000', 'Interval+T', 'Step', 'Cutoff50+T', 'Range+Cutoff50')
POOL = ('1-B', '2-B', '1-S', '2-S')


def sha(data):
    return hashlib.sha256(data).hexdigest()


def close(a, b, where=''):
    assert math.isclose(float(a), float(b), rel_tol=1e-10, abs_tol=0.000001), (where, a, b)


def read_csv(b):
    return list(csv.DictReader(io.StringIO(b.decode('utf-8-sig'), newline='')))


def verify_rows(rows, target, label):
    assert len(rows) == len(target), (label, len(rows), len(target))
    for i, (row, ref) in enumerate(zip(rows, target), 1):
        assert row.keys() == ref.keys(), (label, row.keys(), ref.keys())
        for field, a in row.items():
            b = ref[field]
            if isinstance(a, (int, float)):
                close(a, b, (label, i, field))
            else:
                assert a == b, (label, i, field, a, b)


def write_csv(path, rows):
    with path.open('x', encoding='utf-8', newline='') as h:
        w = csv.DictWriter(h, fieldnames=rows[0].keys(), lineterminator='\n')
        w.writeheader()
        w.writerows(rows)


def sample_num(values, fraction):
    # Линейная интерполяция квантиля для предварительно отсортированного списка.
    pos = (len(values)-1)*fraction
    k = int(pos)
    return values[k] + (pos-k)*(values[k+1]-values[k])


@lru_cache(maxsize=256)
def interval(delta):
    samples = sorted(sum(delta[i] for i in row)/11 for row in draws)
    return sample_num(samples, 0.025), sample_num(samples, 0.975)


def paired(a, b):
    # Каждая координата — одно среднее двух проходов на данном наборе.
    assert len(a) == len(b) == 11
    d = tuple(y-x for x, y in zip(a, b))
    low, high = interval(d)
    return dict(mean=mean(a), ref=mean(b), gain=mean(d), pct=100*mean(d)/mean(b),
                low=low, high=high, wins=sum(x > 0 for x in d), ties=d.count(0),
                losses=sum(x < 0 for x in d), n=len(d))


def rank(method, file, release):
    p, lo, hi = [float(file[k+'_ms']) for k in ('prediction', 'lower', 'upper')]
    if method == 'FIFO':
        return release
    if method in ('SPJF', 'SPJF+T', 'SPJF@6000', 'Interval+T', 'Cutoff50+T'):
        return p
    tau = 5000 if method == 'Boost-5000@6000' else 2400
    base = release + tau*math.log(-math.expm1(-p/tau))
    if method == 'Step':
        return base - 8000*(p <= 250)
    if method.startswith('Range'):
        return base - 8000*max(0., min(1., math.log(250/lo)/math.log(hi/lo)))
    return base


def expected(method, pending, jobs, now, remainder):
    """Вернуть позицию от нуля, основание, размер защитной группы и номер кандидата."""
    first = pending[0]
    start = jobs[first]['arrival']
    age = now-start
    if method == 'FIFO':
        return 0, 'fifo', 0, first
    cutoff = 'Cutoff' in method
    limit = (math.inf if method == 'SPJF' else
             3000 if cutoff or method in ('SPJF+T', 'Interval+T') else 6000)
    if age >= limit or remainder:
        if not cutoff:
            return 0, 'aging', 1, first
        n = remainder or sum(jobs[i]['arrival']-start <= 50 for i in pending)
        if age >= 6000:
            return 0, 'aging', n, first
        candidate = min(pending[:n], key=lambda i: jobs[i]['prediction'])
        return pending.index(candidate), 'cohort', n, candidate
    candidate = min(pending, key=lambda i: jobs[i]['rank'])
    pos = pending.index(candidate)
    if method == 'Interval+T' and pos:
        if any(jobs[k]['lower'] <= jobs[candidate]['upper'] for k in pending[:pos]):
            return 0, 'overlap', 0, candidate
        return pos, 'separated', 0, candidate
    reason = 'shortest' if method.startswith(('SPJF', 'Cutoff', 'Interval')) else 'rank'
    return pos, reason, 0, candidate


def timing(rows, source, method, mode):
    """Заново провести выбор в фактически записанные моменты освобождения."""
    n = len(rows)
    assert len(source) == n
    jobs = {}
    for i, f in enumerate(source, 1):
        a = (i-1)//5*(600 if mode == 'paced' else 0)
        jobs[i] = dict(arrival=a, rank=rank(method, f, a),
                       large=int(f['width'])*int(f['height']) >= 4000000,
                       **{k: float(f[k+'_ms']) for k in ('prediction', 'lower', 'upper')})
    left = list(jobs)
    free = [0, 0, 0]
    overlap = previous = remaining = 0
    for step, x in enumerate(rows, 1):
        worker, t, e, i = (x[f] for f in ('worker', 'start', 'end', 'id'))
        assert x['order'] == step and worker in (1, 2)
        assert e > t >= max(previous, free[worker], x['arrival'])
        available = [k for k in left if jobs[k]['arrival'] <= t]
        assert len(available) == x['queue']
        wanted = expected(method, available, jobs, t, remaining)
        actual = x['position'], x['reason'], x['groupSize'], x['candidate']
        assert actual == wanted and available[x['position']] == i, (method, step, wanted, actual)
        for k, value in jobs[i].items():
            close(x[k], value, (method, step, k))
        remaining = max(0, x['groupSize']-1) if 'Cutoff' in method else 0
        left.remove(i)
        overlap += max(0, min(e, free[3-worker])-t)
        previous, free[worker] = t, e
    assert not left
    waits = [x['start']-x['arrival'] for x in rows]
    big = [w for w, x in zip(waits, rows) if x['large']]
    assert len(big) == n//5
    ids = tuple(x['id'] for x in rows)
    return dict(mean_ms=mean(x['end']-x['arrival'] for x in rows),
                mean_wait_ms=mean(waits), service_ms=mean(x['end']-x['start'] for x in rows),
                large_mean_wait_ms=mean(big), p99_large_wait_ms=max(big),
                p95_wait_ms=sorted(waits)[math.ceil(.95*n)-1],
                duration_ms=max(free), busy_both=100*overlap/max(free),
                large=len(big), late=sum(w > 6000 for w in waits), ids=ids, events=rows)


def as_event(r):
    x = dict(order=int(r['step']), arrival=int(r['ready_ms']), start=int(r['start_ms']),
             end=int(r['end_ms']), groupSize=int(r['group_size']), reason=r['reason'],
             large=r['large'].lower() == 'true', rank=float(r['rank']))
    for k in ('id', 'worker', 'queue', 'position', 'candidate'):
        x[k] = int(r[k])
    for k in ('prediction', 'lower', 'upper'):
        x[k] = float(r[k+'_ms'])
    for k, a, b in [('service_ms', 'end', 'start'), ('wait_ms', 'start', 'arrival'),
                    ('latency_ms', 'end', 'arrival')]:
        assert int(r[k]) == x[a]-x[b]
    return x


def report(r, methods, n, mode):
    plan = r['plan']
    assert r['state'] == 'done' and r['completed'] == n*len(methods)
    assert plan['measure'] and plan['threads'] == 1 and plan['versions'] == 3
    assert plan['timingMode'] == 'fixed' and plan['originalIds']
    assert plan['scenario']['count'] == n and plan['scenario']['workers'] == 2
    assert plan['releaseGroup'] == 5 and plan['releaseEveryMs'] == (600 if mode == 'paced' else 0)
    assert plan['policies'] == methods == [x['method'] for x in r['results']]


def check_metrics(z, item):
    for k, field in [('mean', 'mean_ms'), ('wait', 'mean_wait_ms'), ('duration', 'duration_ms'),
                     ('p95', 'p95_wait_ms'), ('largeP99', 'p99_large_wait_ms'),
                     ('largeWait', 'large_mean_wait_ms')]:
        close(item[k], z[field], field)


def read_main(data, runs):
    names = ('main/series', 'main/reverse')
    a, b = [data.load(k+'/plan.json') for k in names]
    assert a['environment'] == b['environment'] and a['environment']['exe'].lower() == EXE
    assert a['settings'] == b['settings'] and a['settings']['workers'] == 2
    old = Source(data.bundle, None)
    if data.folder:
        # Аппаратная среда может отличаться. Профиль и наборы должны совпасть.
        baseline = old.load('main/series/plan.json')
        assert baseline['settings'] == a['settings'], 'Другой профиль или режим измерения'
    assert a['settings']['threads'] == 1 and a['settings']['collect']
    assert not a['settings']['learn'] and not a['settings'].get('adaptive')
    assert [r['seed'] for r in a['plan']] == list(SEEDS)
    assert len(b['plan']) == len(a['plan'])
    for x, y in zip(a['plan'], reversed(b['plan'])):
        assert x['seed'] == y['seed']
        assert len(x['runs']) == len(y['runs']) == 2
        for r, s in zip(x['runs'], reversed(y['runs'])):
            assert dict(r, policies=r['policies'][::-1]) == s
    batches, fixed, digests = {}, {}, {}
    stable = 0
    for k, (path, plan) in enumerate(zip(names, (a, b)), 1):
        for block in plan['plan']:
            seed = block['seed']
            folder = f'{path}/raw/{seed}/'
            meta, inputs = data.load(folder+'inputs.json'), data.csv(folder+'photos.csv')
            assert len(inputs) == 50 and seed == meta['seed']
            assert meta['digest'] == sha('\n'.join(f['source_sha256'] for f in inputs).encode())
            assert meta['bytes'] == sum(int(f['bytes']) for f in inputs)
            if k == 1:
                if data.folder:
                    target = old.csv(folder+'photos.csv')
                    fields = ('id', 'bytes', 'width', 'height', 'format', 'source_sha256', 'output_sha256')
                    for row, known in zip(inputs, target):
                        assert all(row[field] == known[field] for field in fields), (seed, row['id'])
                        for field in ('prediction_ms', 'lower_ms', 'upper_ms'):
                            close(row[field], known[field], (seed, row['id'], field))
                fixed[seed], digests[seed] = inputs, meta['digest']
            assert inputs == fixed[seed] and digests[seed] == meta['digest']
            for i, f in enumerate(inputs, 1):
                assert int(f['seq']) == int(f['id']) == i and f['state'] == 'done'
                assert f['calibrated'].lower() == 'false' and f['bytes'] == f['accepted_bytes']
                assert len(f['output_sha256'].split('|')) == 3
                p = float(f['prediction_ms'])
                close(f['lower_ms'], p/2.2)
                close(f['upper_ms'], p*2.2)
            for spec in block['runs']:
                mode, methods = spec['mode'], spec['policies']
                assert mode in MODES and sorted(methods) == sorted(METHODS)
                root = folder+mode+'/'
                doc = data.load(root+'report.json')
                report(doc, methods, 50, mode)
                assert doc['digest'] == digests[seed] and doc['verifiedVersions'] == 1650
                assert batches.setdefault(seed, doc['plan']['batchId']) == doc['plan']['batchId']
                summary = data.csv(root+'comparison.csv')
                assert [z['method'] for z in summary] == methods
                costs = []
                for slot, method in enumerate(methods, 1):
                    rows = [as_event(r) for r in data.csv(root+method+'.csv')]
                    z = timing(rows, inputs, method, mode)
                    x = summary[slot-1]
                    assert x['source'] == 'measured'
                    for key in ('mean_ms', 'mean_wait_ms', 'large_mean_wait_ms', 'p99_large_wait_ms',
                                'duration_ms', 'large', 'late'):
                        close(x[key], z[key], key)
                    check_metrics(z, doc['results'][slot-1])
                    costs.append(z['service_ms'])
                    runs[50, mode, seed, k, method] = dict(z, slot=slot)
                stable += max(costs) <= 1.25*min(costs)
    assert len(runs) == 484 and len({f['source_sha256'] for s in SEEDS for f in fixed[s]}) == 550
    for m in METHODS:
        for mode in MODES:
            seq = [runs[50, mode, seed, 1, m]['slot'] for seed in SEEDS]
            assert sorted(seq) == list(range(1, 12))
    print(f'50 фото. 484 прогона, 24 200 назначений. Блоков с отношением не выше 1,25 — {stable} из 44.')
    return a['settings'], fixed, digests

def read_short(data, runs, settings, fixed):
    design = data.load('short/plan.json')
    assert design['finish'] and not design['smoke'] and design['settings'] == settings
    assert design['exe'] == EXE and design['runs'] == 352 and design['versions'] == 15840
    plan = design['plan']
    assert len(plan) == 88
    for a, b in zip(plan[:44], reversed(plan[44:])):
        assert dict(a, policies=a['policies'][::-1], **{'pass': 2}) == b
    for j, spec in enumerate(plan):
        obj = data.load(f'short/{j:03}.json')
        assert all(obj[k] == v for k, v in spec.items())
        seed, n, k, mode = (spec[f] for f in ('seed', 'size', 'pass', 'mode'))
        assert n in (10, 20) and k in (1, 2) and seed in SEEDS and mode in MODES
        methods = spec['policies']
        assert sorted(methods) == sorted(SHORT)
        report(obj['report'], methods, n, mode)
        batch = data.load(f'short/inputs-{seed}-{n}.json')
        items = batch['inputs']
        # У измеренной партии идентификатор задают состав и BatchId.
        # Номер генератора из Scenario относится только к имитационной модели.
        assert len(items) == n and batch['seed'] == seed and batch['size'] == n
        assert batch['id'] == obj['report']['plan']['batchId']
        assert obj['signature'] == batch['signature'] == sha('\n'.join(x['input'] for x in items).encode())
        assert obj['verifiedVersions'] == 12*n
        inputs = fixed[seed][:n]
        for x, f in zip(items, inputs):
            assert x['input'] == f['source_sha256'] and x['outputs'] == f['output_sha256'].split('|')
            for field in ('id', 'bytes', 'width', 'height'):
                assert x[field] == int(f[field])
            for field in ('prediction', 'lower', 'upper'):
                close(x[field], f[field+'_ms'])
        for slot, method in enumerate(methods, 1):
            attempt = obj['data'][method]
            z = timing(attempt['trace'], inputs, method, mode)
            check_metrics(z, attempt['metrics'])
            check_metrics(z, obj['report']['results'][slot-1])
            runs[n, mode, seed, k, method] = dict(z, slot=slot)
    assert len(runs) == 484 + 352
    print('10 и 20 фото. 352 прогона, 5 280 назначений. Проверены префиксы всех 11 наборов.')


def read_pool(data, settings, fixed, digests):
    design = data.load('workers/plan.json')
    assert design['finish'] and not design['smoke'] and design['exe'] == EXE
    assert design['common'] == settings
    plan = design['plan']
    assert len(plan) == 88 and plan[:44] == plan[44:][::-1]
    obs = []
    for k, (seed, label) in enumerate(plan):
        record = data.load(f'workers/{k:03}.json')
        assert (record['k'], record['seed'], record['policy']) == (k, seed, label)
        assert record['workers'] == int(label[0]) and record['collect'] == label.endswith('B')
        assert record['digest'] == digests[seed]
        files = record['files']
        assert len(files) == 50 and record['versions'] == 150
        if record['collect']:
            assert len({x['ready'] for x in files}) == 1
        assert sorted(x['order'] for x in files) == list(range(1, 51))
        assert sorted(x['id'] for x in files) == list(range(1, 51))
        for x in files:
            base = fixed[seed][x['id']-1]
            assert x['bytes'] == x['transferred'] == int(base['bytes'])
            close(x['prediction'], base['prediction_ms'])
            assert x['firstByte'] <= x['lastByte'] <= x['validated'] <= x['ready'] <= x['start'] < x['end']
        last = max(x['validated'] for x in files)
        if record['collect']:
            assert min(x['start'] for x in files) >= last
        # Измеряем пересечение интервалов занятости двух процессов по общим часам.
        free, overlap = [0, 0, 0], 0
        for x in sorted(files, key=lambda a: a['order']):
            s, e, i = x['start'], x['end'], x['worker']
            assert 1 <= i <= record['workers'] and s >= free[i]
            overlap += max(0, min(e, free[3-i])-s)
            free[i] = e
        assert max(free) == record['elapsed'] and 0 <= overlap <= max(free)
        mon = record['monitor']
        assert mon
        obs.append(dict(k=k, seed=seed, label=label, pass_id=1+(k >= 44),
            mean_end=mean(x['end'] for x in files),
            mean_after_admission=mean(x['end']-x['ready'] for x in files),
            mean_wait=mean(x['start']-x['ready'] for x in files),
            mean_service=mean(x['end']-x['start'] for x in files),
            span=max(free), bytes=sum(x['transferred'] for x in files),
            initial_ms=min(x['firstByte'] for x in files), verified_ms=last,
            started_before=sum(x['start'] < last for x in files),
            overlap_pct=100*overlap/max(free), decision_us=mean(x['decisionUs'] for x in files),
            cpu_sample=mean(x['cpu'] for x in mon),
            max_ws_mib=max(x['memory'] for x in mon)/(2**20), samples=len(mon)))
    assert sum(o['bytes'] for o in obs) == 87005460*8
    groups = defaultdict(list)
    for o in obs:
        groups[o['seed'], o['label']].append(o)
    assert len(groups) == 44 and all(len(g) == 2 for g in groups.values())

    def values(label, key):
        return [mean(x[key] for x in groups[i, label]) for i in SEEDS]

    summary, effects = [], []
    for label in POOL:
        subset = [o for o in obs if o['label'] == label]
        summary.append(dict(label=label, **{k: mean(values(label, k)) for k in list(obs[0])[4:]},
            max_observed_ws_mib=max(b['max_ws_mib'] for b in subset),
            total_bytes=sum(b['bytes'] for b in subset)))
    for a, b in [('2-B', '1-B'), ('2-S', '1-S'), ('1-S', '1-B'), ('2-S', '2-B')]:
        for metric in ('mean_end', 'mean_after_admission', 'mean_wait', 'mean_service', 'span', 'verified_ms'):
            effects.append(dict(candidate=a, reference=b, metric=metric,
                                **paired(values(a, metric), values(b, metric))))
    print(f"Обычная студия. 88 партий, 4 400 назначений, {sum(x['samples'] for x in obs)} наблюдений за ресурсами.")
    return obs, summary, effects


def aggregate(runs):
    physical, contrasts, differences, short, by_set = [], [], [], [], []
    pairs = [(seed, k) for seed in SEEDS for k in (1, 2)]
    for mode in MODES:
        for n in (10, 20, 50):
            def row(seed, k, method):
                return runs[n, mode, seed, k, method]

            def avg(method, field='mean_ms'):
                return [mean(row(seed, k, method)[field] for k in (1, 2)) for seed in SEEDS]

            def both(method, field='mean_ms'):
                return [row(seed, k, method)[field] for seed, k in pairs]

            def same(method, seed, k):
                return row(seed, k, method)['ids'] == row(seed, k, RANGE)['ids']

            def wins(method):
                return sum(y < x for y, x in zip(both(RANGE), both(method)))

            for method in SHORT:
                stat = paired(avg(RANGE), avg(method))
                del stat['n']
                large = avg(method, 'large')
                short.append(dict(mode=mode, size=n, method=method, **stat,
                    same=sum(same(method, seed, k) for seed, k in pairs),
                    total_passes=22, pass_wins=wins(method), span=mean(avg(method, 'duration_ms')),
                    mean_service=mean(avg(method, 'service_ms')), large_wait=mean(avg(method, 'large_mean_wait_ms')),
                    min_large=min(large), max_large=max(large)))
                for seed in SEEDS:
                    x, y = [row(seed, k, method) for k in (1, 2)]
                    by_set.append(dict(mode=mode, size=n, method=method, seed=seed, large=x['large'],
                        first=x['mean_ms'], second=y['mean_ms'], mean=(x['mean_ms']+y['mean_ms'])/2,
                        span=(x['duration_ms']+y['duration_ms'])/2, service=(x['service_ms']+y['service_ms'])/2,
                        same=sum(same(method, seed, k) for k in (1, 2))))
            if n < 50:
                continue
            for method in sorted(METHODS, key=lambda m: mean(avg(m))):
                for metric in ('mean_ms','p99_large_wait_ms','duration_ms','large_mean_wait_ms','mean_wait_ms','service_ms'):
                    contrasts.append(dict(mode=mode, method=method, metric=metric,
                                     **paired(avg(RANGE, metric), avg(method, metric))))
                physical.append(dict(mode=mode, method=method, **paired(avg(RANGE), avg(method)),
                    p99=mean(avg(method, 'p99_large_wait_ms')), span=mean(avg(method, 'duration_ms')),
                    late=mean(avg(method, 'late')), same_order=sum(same(method, s, k) for s, k in pairs),
                    wins_runs=wins(method), show1=both(method)[0], show2=both(method)[1],
                    busy_both=mean(both(method, 'busy_both'))))
                for seed, k in pairs:
                    x, y = row(seed, k, RANGE), row(seed, k, method)
                    for i, (a, b) in enumerate(zip(x['events'], y['events']), 1):
                        if a['id'] != b['id']:
                            differences.append(dict(mode=mode, method=method, seed=seed, run=k, step=i,
                                range_id=a['id'], other_id=b['id'], range_ms=a['start'], other_ms=b['start'],
                                range_reason=a['reason'], other_reason=b['reason']))
                            break
    return dict(physical=physical, contrasts=contrasts, divergences=differences, small_comparison=short,
                small_by_set=by_set, small_example=[x for x in by_set if x['seed'] == SEEDS[0]])

class Source:
    def __init__(self, bundle, folder):
        self.bundle, self.folder = bundle, folder

    def read(self, file):
        return self.bundle.read(file) if self.folder is None else (self.folder/file).read_bytes()

    def csv(self, file):
        return read_csv(self.read(file))

    def load(self, file):
        return json.loads(self.read(file).decode('utf-8-sig'))


def print_results(tables):
    print('\nВыигрыш по среднему на снимок, мс. Положительный знак в пользу Range.')
    for x in tables['small_comparison']:
        if x['method'] == RANGE:
            continue
        mode = 'сразу' if x['mode'] == 'together' else 'по 5 '
        print(f"{mode} {x['size']}  {x['method']:16} {x['gain']:+8.2f}  "
              f"95% [{x['low']:+8.2f}, {x['high']:+8.2f}]  "
              f"побед {x['wins']:2}/11, общих порядков {x['same']:2}/22")
    for mode in MODES:
        ranking = [x['method'] for x in tables['physical'] if x['mode'] == mode]
        print(f"{mode}, 50 снимков. Лидер по среднему {ranking[0]}, место Range {ranking.index(RANGE)+1} из 11.")
    print('\nВремя на снимок от создания партии сервером')
    for x in tables['pool_pairs']:
        if x['metric'] == 'mean_end':
            print(f"{x['candidate']} к {x['reference']}  {x['mean']:.2f} против {x['ref']:.2f} мс, "
                  f"сокращение {x['pct']:.2f}%")


def main():
    if not __debug__:
        raise SystemExit('Запустите без -O и без PYTHONOPTIMIZE.')
    ap = argparse.ArgumentParser(description=__doc__)
    source = ap.add_mutually_exclusive_group()
    source.add_argument('--extracted', type=Path, help='папка с распакованным data.zip')
    source.add_argument('--new', type=Path, help='новый результат Repeat.ps1 с main, workers и short')
    ap.add_argument('--export', type=Path, help='новая папка для полученных таблиц')
    ap.add_argument('--numpy', action='store_true', help='дополнительно сверить генератор выборок с NumPy')
    ap.add_argument('--build-sha256', help='SHA-256 of your locally built Studio binary, only for --new')
    args = ap.parse_args()
    if args.build_sha256 is not None:
        if not args.new or len(args.build_sha256) != 64 or any(
                c not in '0123456789abcdefABCDEF' for c in args.build_sha256):
            ap.error('--build-sha256 requires --new and a 64-digit hexadecimal SHA-256')
        global EXE
        EXE = args.build_sha256.lower()
    file = HOME/'data.zip'
    assert sha(file.read_bytes()) == ARCHIVE, 'Изменился архив первичных результатов'
    with zipfile.ZipFile(file) as archive:
        assert archive.testzip() is None
        if args.extracted:
            for name in archive.namelist():
                assert (args.extracted/name).read_bytes() == archive.read(name), name
        matrix = archive.read('bootstrap.csv')
        assert sha(matrix) == MATRIX
        global draws
        draws = [tuple(map(int, row)) for row in csv.reader(io.StringIO(matrix.decode('ascii')))]
        assert len(draws) == 10000 and all(len(r) == 11 and 0 <= min(r) <= max(r) <= 10 for r in draws)
        if args.numpy:
            import numpy as np
            assert np.array_equal(draws, np.random.default_rng(25122026).integers(11, size=(10000, 11)))
            print('Все 110 000 индексов совпали с NumPy.')
        data = Source(archive, args.extracted or args.new)
        runs = {}
        settings, fixed, digests = read_main(data, runs)
        read_short(data, runs, settings, fixed)
        pool_runs, pool_summary, pool_pairs = read_pool(data, settings, fixed, digests)
        tables = aggregate(runs)
        tables.update(pool_summary=pool_summary, pool_pairs=pool_pairs)
        print_results(tables)
        if not args.new:
            verify_rows(pool_runs, data.csv('workers/pool_runs.csv'), 'pool_runs')
            for name, rows in tables.items():
                verify_rows(rows, read_csv((HOME/'tables'/(name+'.csv')).read_bytes()), name)
            print(f'\nВсе {len(tables)} сводных файлов совпали. Строк сводок — {sum(map(len, tables.values()))}.')
        else:
            print('\nРассчитаны новые измерения. Время и места могут отличаться от архивных.')
        if args.export:
            args.export.mkdir(parents=True, exist_ok=False)
            for name, rows in tables.items():
                write_csv(args.export/(name+'.csv'), rows)
            print('Таблицы сохранены в новой папке.')


if __name__ == '__main__':
    main()
