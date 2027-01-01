"""Проверка электронного приложения 05. Python 3.10+, только стандартная библиотека.
Запуск из любой папки: python -B -X utf8 check.py
Архив открывается на чтение. Внешние программы и вложенные скрипты не запускаются.
"""
from pathlib import Path
from statistics import median
from collections import Counter, defaultdict

from math import exp, expm1, log, isclose
from zipfile import ZipFile
from hashlib import sha256
import csv
import io
import json

if not __debug__:
    raise RuntimeError("Запустите Python без -O, с включёнными проверками assert")
HERE = Path(__file__).resolve().parent
HASH = "cc80eba2db97acbea6b62099b4bb41dc53b21b7ecd7f760840bb59c009001f13"
SIZES = (10,20,50,100,200,500,1000,2000,5000,10000)
SEEDS = range(361001,362001)
PRICES = (0,1,10,100,1000)
R, B5, B2 = "Range", "Boost-5000@6000", "Boost-2400@6000"
RULES = ("FIFO","SPJF+T","Interval+T","SPJF@6000", B5, B2, "Step", R)
TABLES = ("prefixes.csv","boost-grid.csv","model-summary.csv","service-summary.csv",
          "demo-361001.csv","first_places.json","dispatch_cost.csv","sensitivity.csv",
          "example14.json","trace14.csv")

def rows(name):
    with archive.open(name) as raw:
        with io.TextIOWrapper(raw, encoding="utf-8-sig", newline="") as src:
            yield from csv.DictReader(src, strict=True)

def load(name):
    return json.loads(archive.read(name).decode("utf-8-sig"))

def index(source, keys, count):
    result = {}
    for row in source:
        key = tuple(row[x] for x in keys)
        assert key not in result, ("Повтор ключа", key)
        result[key] = row
    assert len(result) == count, (keys, count, len(result))
    return result

def close(a,b,tolerance=1e-8):
    assert isclose(float(a),float(b),rel_tol=0,abs_tol=tolerance), (a,b)

def membership():
    names = archive.namelist()
    assert len(names) == len(set(names)) and archive.testzip() is None
    records = archive.read("SHA256.txt").decode("utf-8").splitlines()
    hashes = {name:h for h,name in (r.split("  ",1) for r in records)}
    assert len(records) == len(hashes) and set(names) == set(hashes) | {"SHA256.txt"}
    for name,h in hashes.items():
        assert sha256(archive.read(name)).hexdigest() == h, name
    for name in TABLES:
        assert (HERE/name).read_bytes() == archive.read("tables/"+name), name
    for name in ("config.json","runs.csv","delays.csv"):
        assert hashes["control/"+name] == load("control/manifest.json")["sha256"][name].lower()
    cfg = load("control/config.json")
    assert tuple(cfg["names"]) == RULES and cfg["jobs"] == 10000 and cfg["seeds"][0] == SEEDS.start
    first = load("tables/first_places.json")
    assert first["prices"] == hashes["timing/cost.csv"] and first["control"] == hashes["control/runs.csv"]
    print(f"Целостность ZIP и {len(TABLES)} открытых таблиц подтверждена.")

def score(rule, item):
    a,d,p,lo,hi,big = item
    if rule == "FIFO":
        return a
    if rule in ("SPJF+T","Interval+T","SPJF@6000"):
        return p
    tau = 5000 if rule == B5 else 2400
    base = a + tau * log(-expm1(-p/tau))
    if rule == R:
        s = 1 if hi <= 250 else 0 if lo >= 250 else log(250/lo) / log(hi/lo)
        return base - 8000*s
    if rule == "Step":
        return base - 8000*(p <= 250)
    return base

def schedule(jobs,rule,n,scored):
    # Номера снимков начинаются с 1. Время их фактической обработки не участвует в выборе.
    waiting = list(range(1,n+1))
    free, trace = [0,0], []
    protected = late = big_late = wait = big_wait = total = mixed = 0
    different = Counter()
    def choose(policy):
        head = ready[0]
        if policy == "FIFO":
            return head, False
        if t-jobs[head][0] >= (3000 if policy in ("Interval+T","SPJF+T") else 6000):
            return head, True
        chosen = min(ready,key=scored[policy].__getitem__)
        if policy == "Interval+T" and any(jobs[i][3]<=jobs[chosen][4] for i in ready if i<chosen):
            return head, False
        return chosen, False
    while waiting:
        t = max(min(free),jobs[waiting[0]][0])
        worker = 0 if free[0] <= t else 1
        ready = [i for i in waiting if jobs[i][0] <= t]
        item, aged = choose(rule)
        if rule == R:
            mixed += not aged and jobs[ready[0]][0] != jobs[ready[-1]][0]
            for other in RULES:
                different[other] += choose(other)[0] != item
        waiting.remove(item)
        a,d,_,_,_,big = jobs[item]
        w = t - a
        free[worker] = t+d
        trace.append((item,worker+1,t,t+d))
        protected += aged
        late += w>6000
        big_late += big and w>6000
        wait += w
        big_wait += w*big
        total += w+d
    stats = dict(sum_ms=total,wait_sum_ms=wait,party_ms=max(free),over_6000=late,
                 large_over_6000=big_late,large_wait_sum_ms=big_wait,protected=protected)
    return trace,stats,mixed,different

def scores(jobs):
    return {m:{i:score(m,x) for i,x in jobs.items()} for m in RULES}

def example():
    data = load("tables/example14.json")
    jobs = {a["id"]: (a["arrived"],a["service"],a["prediction"],a["lower"],a["upper"],a["service"]>=800)
            for a in data["jobs"]}
    assert sorted(jobs) == list(range(1,15))
    assert all(d==p==lo*2==hi/2 for a,d,p,lo,hi,b in jobs.values())
    ranked = scores(jobs)
    trace = index(rows("tables/trace14.csv"),("method","step"),112)
    totals = {}
    for mode in data["modes"]:
        rule = mode["method"]
        path,stats,_,_ = schedule(jobs,rule,14,ranked)
        assert stats["protected"] == 0 and len(mode["steps"]) == 14
        assert mode["mean"] == stats["sum_ms"]/14
        for k,(i,w,t,end) in enumerate(path,1):
            assert mode["steps"][k-1] == dict(id=i,worker=w,start=t,end=end)
            row = trace[rule,str(k)]
            a,d,p,lo,hi,big = jobs[i]
            assert list(map(float,list(row.values())[2:])) == [i,a,p,lo,hi,w,t,d,end,t-a,end-a]
        z = [(i%2==0) for i,_,t,_ in path if t in (1100,3100,5100)]
        assert len(z) == 3
        assert stats["sum_ms"] == 11908 + 32*(1-z[0]) + 44*(1-z[1]) + 40*z[2]
        totals[rule] = stats["sum_ms"]
    assert set(totals)==set(RULES) and totals[R]==11908
    assert totals[B5]-totals[R]==40 and totals[B2]-totals[R]==76
    print("Пример 14. Совпало 112 назначений. По сумме Range экономит 40 мс у Boost 5000 и 76 мс у Boost 2400.")

def controller():
    def main(name):
        return index((a for a in rows("control/"+name) if a["mode"]=="main"),("seed","method"),8000)
    old, delays = main("runs.csv"), main("delays.csv")
    full = index(rows("result/model-control.csv"),("seed","method"),8000)
    for k,item in full.items():
        source, late = old[k],delays[k]
        assert item["matched"] == "1"
        for col, field in (("sum_ms","sum_ms"),("large","large"),("protected","protected"),
                           ("p99_large_wait_ms","p99_ms"),("max_wait_ms","max_ms"),("party_ms","party_ms"),
                           ("at_least_6000","old")):
            assert item[col] == source[field], (k,col)
        assert int(item["over_6000"]) == int(late["large_late"])+int(late["small_late"])
    return full

def lengths(full):
    cal = index(rows("result/model-calibration.csv"),("seed",),1000)
    for seed in SEEDS:
        row = cal[str(seed),]
        assert row["calibration_n"]=="2000" and row["quantile_order"]=="1800"
        close(exp(float(row["radius"])),row["upper_factor"])
        close(exp(-float(row["radius"])),row["lower_factor"])
    keys = ("n","method")
    table = index(rows("tables/prefixes.csv"),keys,80)
    summary = index(rows("tables/model-summary.csv"),keys,80)
    grid = index(rows("tables/boost-grid.csv"),("n",),10)
    public = defaultdict(dict)
    for line in rows("result/model-streams.csv"):
        seed,n,m = line["seed"],int(line["n"]),line["method"]
        k = (seed,m)
        assert line["mode"]=="main" and line["pass"]=="0" and n in SIZES and k not in public[n]
        assert int(line["sum_ms"]) == int(line["work_ms"])+int(line["wait_sum_ms"])
        if n==10000:
            for field in ("sum_ms","large","party_ms","protected","over_6000"):
                assert line[field] == full[k][field]
        public[n][k] = tuple(int(line[x]) for x in ("sum_ms","party_ms","large","wait_sum_ms",
                            "large_wait_sum_ms","over_6000","large_over_6000","protected","changed_steps"))
    audit = index(load("studio/audit.json")["results"],("mode",),10)
    counts = []
    for n in SIZES:
        s = str(n)
        runs = public[n]
        interactive = index(rows(f"studio/{s}.csv"),("seed","method"),8000)
        assert runs.keys()==interactive.keys()
        report = load(f"studio/{s}.json")
        plan = report["plan"]
        assert not plan["measure"] and tuple(plan["policies"]) == RULES and not plan["batchId"]
        assert report["state"]=="done" and report["completed"]==report["total"]==8000
        assert plan["scenario"]==dict(count=n,seed=361001,workers=2,load=.97,sigma=.45,
                                      largeShare=.2,burst=10,repeats=1000,irregular=False,adjacent=False)
        for k,row in interactive.items():
            total,span,big,wait,big_wait,late,big_late,aged,_ = runs[k]
            assert int(row["iteration"])+361000==int(k[0]) and row["count"]==s
            assert row["workers"]=="2" and row["source"]=="synthetic"
            assert (span,big,late,big_late,aged)==tuple(int(row[f]) for f in
                   ("duration_ms","large","late","large_late","protected"))
            close(row["mean_ms"],total/n)
            close(row["mean_wait_ms"],wait/n)
            if big:
                close(row["large_mean_wait_ms"],big_wait/big)
            else:
                assert not row["large_mean_wait_ms"] and not row["p99_large_wait_ms"]
            if n==10000:
                assert row["p99_large_wait_ms"]==full[k]["p99_large_wait_ms"]
                assert row["max_wait_ms"]==full[k]["max_wait_ms"]
        sums = {m:[runs[str(i),m][0] for i in SEEDS] for m in RULES}
        sole = sum(all(sums[R][i]<sums[m][i] for m in RULES if m!=R) for i in range(1000))
        means = {m:sum(x)/(n*1000) for m,x in sums.items()}
        order = sorted(RULES,key=means.get)
        assert audit[s,]["leader"]==order[0] and audit[s,]["rank"]==1+order.index(R)
        close(audit[s,]["range"],means[R])
        agg = index(report["results"],("method",),8)
        for m in RULES:
            item, fullrow = table[s,m], summary[s,m]
            diff = [u-v for u,v in zip(sums[m],sums[R])]
            gain = sum(diff)/(n*1000)
            for val in (item["mean"],fullrow["mean_ms"],agg[m,]["mean"]):
                close(val,means[m])
            close(agg[m,]["duration"],sum(runs[str(i),m][1] for i in SEEDS)/1000)
            close(item["gain"],gain)
            close(fullrow["range_gain_ms"],gain)
            assert int(item["wins"])==int(fullrow["range_wins_seeds"])==sum(x>0 for x in diff)
            assert int(item["ties"])==int(fullrow["ties_seeds"])==diff.count(0)
            assert int(item["range_first"])==sole and int(fullrow["gain_sum_ms"])==sum(diff)
            if m in (B2,B5):
                tag = "2400" if m==B2 else "5000"
                g = grid[s,]
                assert int(g["gain_sum_ms_"+tag])==sum(diff)
                assert int(g["different_orders_"+tag])==sum(runs[str(i),m][8]>0 for i in SEEDS)
                close(g["range_gain_ms_"+tag],gain)
        counts.append(sole)
    assert counts==[0,0,17,124,309,577,727,838,922,932], counts
    print("Модель. Сверены 80 000 строк Studio и 8 000 полных контролей.")
    for n in (20,50,100,500,10000):
        row = table[str(n),B5]
        print(f"  n={n:5}   Boost 5000 − Range {float(row['gain']):+9.5f} мс   побед {row['wins']:>3}/1000   первых мест {row['range_first']:>3}")

def replay():
    grouped = defaultdict(dict)
    for row in rows("inputs/results/assignments.csv"):
        key = tuple(row[x] for x in ("pass","seed","mode","method"))
        i = int(row["id"])
        assert i not in grouped[key] and int(row["end_ms"])-int(row["start_ms"])==int(row["service_ms"])>0
        assert int(row["ready_ms"])==(0 if key[2]=="together" else ((i-1)//5)*600)
        grouped[key][i] = row
    assert len(grouped)==484 and all(len(g)==50 for g in grouped.values())
    outcomes = index(rows("result/service-vectors.csv"),("pass","seed","mode","service_vector","n","method"),11616)
    groups = defaultdict(list)
    count = 0
    for key,source in grouped.items():
        p,s,mode,original = key
        branch = "series" if p=="1" else "reverse"
        raw = index(rows(f"inputs/{branch}/raw/{s}/{mode}/{original}.csv"),("id",),50)
        jobs = {}
        for i in range(1,51):
            row,before = source[i],raw[str(i),]
            for field,value in before.items():
                if field in ("prediction_ms","lower_ms","upper_ms","rank"):
                    close(value,row[field],.00000051)
                else:
                    assert value.lower()==row[field].lower(),(key,i,field)
            jobs[i] = (int(row["ready_ms"]),int(row["service_ms"]),float(row["prediction_ms"]),
                        float(row["lower_ms"]),float(row["upper_ms"]),row["large"].lower()=="true")
        ranked = scores(jobs)
        for n in SIZES[:3]:
            base,base_stats,mixed,different = schedule(jobs,R,n,ranked)
            for m in RULES:
                if m==R:
                    path,stats = base,base_stats.copy()
                else:
                    path,stats,_,_ = schedule(jobs,m,n,ranked)
                differences = [k for k in range(n) if base[k][0]!=path[k][0]]
                pos = differences[0] if differences else -1
                stats.update(changed_steps=len(differences),first_changed_step=pos+1,
                             first_range_id=base[pos][0] if pos>=0 else 0,
                             first_method_id=path[pos][0] if pos>=0 else 0,
                             changed_on_range_states=different[m],mixed_unprotected_range_states=mixed,
                             large=sum(jobs[i][5] for i in range(1,n+1)),work_ms=sum(jobs[i][1] for i in range(1,n+1)),
                             range_sum_ms=base_stats["sum_ms"],range_party_ms=base_stats["party_ms"])
                row = outcomes[key+(str(n),m)]
                for field,value in stats.items():
                    assert value==int(row[field]),(key,n,m,field)
                groups[mode,str(n),m].append(row)
                count += n
    assert count==309760 and len(groups)==48
    summary = index(rows("tables/service-summary.csv"),("mode","n","method"),48)
    demo = index(rows("tables/demo-361001.csv"),("mode","n","method"),48)
    for k,data in groups.items():
        mode,n,m = k
        single = [r for r in data if r["seed"]=="361001"]
        assert len(data)==242 and len(single)==22
        for obs,tab in ((data,summary[k]),(single,demo[k])):
            total = len(obs)
            by_seed = Counter()
            diffs = []
            for r in obs:
                d = int(r["sum_ms"])-int(r["range_sum_ms"])
                by_seed[r["seed"]] += d
                diffs.append(d)
            sums = lambda field: sum(int(r[field]) for r in obs)
            close(tab["range_gain_ms"],sum(diffs)/total/int(n))
            close(tab["mean_ms"],sums("sum_ms")/total/int(n))
            close(tab["range_mean_ms"],sums("range_sum_ms")/total/int(n))
            close(tab["mean_party_ms"],sums("party_ms")/total)
            close(tab["range_party_ms"],sums("range_party_ms")/total)
            close(tab["pooled_large_wait_ms"],sums("large_wait_sum_ms")/sums("large"))
            assert int(tab["different_orders"])==sum(int(r["changed_steps"])>0 for r in obs)
            assert int(tab["range_wins_vectors"])==sum(d>0 for d in diffs)
            assert int(tab["ties_vectors"])==diffs.count(0)
            assert int(tab["range_wins_seeds"])==sum(d>0 for d in by_seed.values())
            assert int(tab["gain_sum_ms"])==sum(diffs) and int(tab["late_count"])==sums("over_6000")
    for n in ("10","20","50"):
        for m in (B2,B5):
            assert summary["together",n,m]["different_orders"]=="0"
    print("Общие длительности. Независимо воспроизведены 11 616 расписаний, 309 760 назначений.")
    for n in ("10","20","50"):
        g = summary["paced",n,B5]
        print(f"  По пять, n={n}   Boost 5000 − Range {float(g['range_gain_ms']):+7.2f} мс   разных порядков {g['different_orders']:>3}/242")

def quantile(values,p):
    vals = sorted(values)
    position = (len(vals)-1)*p
    k = int(position)
    return vals[k] + (vals[k+1]-vals[k])*(position-k)

def timing(full):
    blocks = list(rows("timing/queue.csv"))
    assert len(blocks)==128
    probe = index(rows("timing/dispatch.csv"),("method",),8)
    published = index(rows("tables/dispatch_cost.csv"),("method",),8)
    for m in RULES:
        values = [r for r in blocks if r["method"]==m]
        raw,item = probe[m,],published[m,]
        assert len(values)==16 and {int(r["round"]) for r in values}==set(range(16))
        assert {int(r["count"]) for r in values}=={640000}
        assert len({r["checksum"] for r in values})==1
        assert Counter(int(r["slot"]) for r in values)==Counter({s:2 for s in range(8)})
        ns = [1000*float(r["total_us"])/int(r["count"]) for r in values]
        mem = [int(r["allocated"])/int(r["count"]) for r in values]
        for field,value in (("median_ns",median(ns)),("p25_ns",quantile(ns,.25)),("p75_ns",quantile(ns,.75)),
                            ("bytes_per_job",median(mem)),("probes",raw["n"]),("probe_p50_us",raw["p50_us"]),
                            ("probe_p95_us",raw["p95_us"]),("probe_p99_us",raw["p99_us"]),("max_us",raw["max_us"])):
            close(item[field],value)
        assert int(raw["n"])==20000
    info = published[R,]
    print(f"Очередь Range. Медиана {float(info['median_ns']):.2f} нс на выдачу, P99 пробы {info['probe_p99_us']} мкс.")
    costs = index(rows("timing/cost.csv"),("seed","method","charge_us"),12000)
    for (s,m),item in full.items():
        base = costs[s,m,"0"]
        for col,key in (("sum_us","sum_ms"),("makespan_us","party_ms"),("p99_us","p99_large_wait_ms")):
            assert int(base[col])==int(item[key])*1000
    first = index(rows("timing/first_by_stream.csv"),("seed","price_us"),5000)
    leaderboard = load("tables/first_places.json")
    assert tuple(leaderboard["refs"]) == RULES[:-1] and leaderboard["streams"]==1000
    winners = index(leaderboard["summary"],("price_us",),5)
    table = index(rows("tables/sensitivity.csv"),("price_us","reference"),20)
    total = {(m,p):[int(costs[str(s),m,str(p)]["sum_us"]) for s in SEEDS]
             for m in RULES for p in (PRICES if m==R else (0,))}
    def metrics(record,candidate,ref):
        diff = [u-v for u,v in zip(ref,candidate)]
        close(record["gain"],sum(diff)/1e10)
        close(record["mean"],sum(candidate)/1e10)
        close(record["ref"],sum(ref)/1e10)
        close(record["pct"],100*sum(diff)/sum(ref))
        assert int(record["n"])==len(diff)==1000
        assert int(record["wins"])==sum(x>0 for x in diff)
        assert int(record["ties"])==diff.count(0)
        assert int(record["losses"])==sum(x<0 for x in diff)
    for price in PRICES:
        p = str(price)
        candidate = total[R,price]
        place = 1+sum(sum(total[m,0])<sum(candidate) for m in RULES[:-1])
        tails = [int(costs[str(s),R,p]["p99_us"])-int(costs[str(s),"SPJF+T","0"]["p99_us"]) for s in SEEDS]
        for m in ("Step",B5,"FIFO","SPJF+T"):
            line = table[p,m]
            metrics(line,candidate,total[m,0])
            assert int(line["place"])==place
            close(line["p99_vs_spjf"],sum(tails)/1e6)
        best = []
        distribution = Counter()
        for i,s in enumerate(SEEDS):
            row = first[str(s),p]
            other = {m:total[m,0][i] for m in RULES[:-1]}
            low = min(other.values())
            best.append(low)
            r = candidate[i]
            assert int(row["range_sum_us"])==r and int(row["other_min_sum_us"])==low
            assert row["best_other"]=="|".join(m for m,v in other.items() if v==low)
            assert int(row["place"])==1+sum(v<r for v in other.values())
            assert int(row["equal"])==sum(v==r for v in other.values())
            close(row["gain_ms"],(low-r)/1e7)
            distribution[row["place"]] += 1
        winner = winners[price,]
        metrics(winner,candidate,best)
        assert distribution==winner["places"]
        print(f"  Цена {p:>4} мкс   Step − Range {float(table[p,'Step']['gain']):+8.2f} мс   место {place}, первых мест {winner['wins']:>3}")

if __name__=="__main__":
    path = HERE/"data.zip"
    if sha256(path.read_bytes()).hexdigest()!=HASH:
        raise ValueError("Контрольная сумма data.zip не совпала. Нужен исходный архив.")
    with ZipFile(path) as archive:
        membership()
        example()
        baseline = controller()
        lengths(baseline)
        replay()
        timing(baseline)
    print("Готово. Для отдельной сверки границ интервалов см. intervals.py в архиве.")
