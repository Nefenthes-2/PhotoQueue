"""Независимая сверка PhotoQueue по CSV из архива, Python 3.10+ без пакетов."""
import argparse
import csv
import hashlib
import io
import json
import math
import random
import sys
import zipfile
from collections import defaultdict
from functools import lru_cache
from operator import itemgetter
from pathlib import Path
from statistics import median

HOME = Path(__file__).resolve().parent
SHA256 = "eac10608ae6bd12f7dfbe64b2ba1c391c985ca833ad40443c6281a5c241f93cf"
B, R, S = "Boost-5000@6000", "Range", "SPJF+T"
NAMES = ("FIFO", S, "Interval+T", "SPJF@6000", B, "Boost-2400@6000", "Step", R)
JOBS = 10_000
DESIGN = {
    "main": (361001, 1000, "Основной"),
    "four": (371001, 100, "Четыре процесса"),
    "bursts": (381001, 100, "Случайные периоды"),
    "adjacent": (391001, 100, "Случайные периоды и соседние диапазоны"),
    "noisy": (401001, 100, "Ошибка σ = 0,9"),
    "exact": (411001, 100, "Точные прогнозы"),
    "moderate": (421001, 100, "Нагрузка 85 %"),
}
CONFIRM = "results/confirm/"
TRAIN = "results/horizon/train/"


def need(ok, what):
    if not ok:
        raise ValueError(f"Расхождение — {what}")


def check(row, **values):
    for k, expected in values.items():
        found = row[k]
        ok = (found == str(expected) if isinstance(expected, (str, bool))
              else math.isclose(float(found), expected, rel_tol=0, abs_tol=1e-8))
        need(ok, f"{row.get('mode', '')} {row.get('method', '')} {k} = {found} вместо {expected}")


def raw(z, key):
    return z.read("PhotoQueue/" + key)


def records(z, key):
    with z.open("PhotoQueue/" + key) as payload:
        with io.TextIOWrapper(payload, encoding="utf-8-sig", newline="") as src:
            yield from csv.DictReader(src)


def checked_archive():
    path = HOME / "PhotoQueue.zip"
    need(hashlib.sha256(path.read_bytes()).hexdigest() == SHA256, "изменён архив PhotoQueue.zip")
    return zipfile.ZipFile(path)


def input_checks(z):
    need(z.testzip() is None, "контрольная сумма ZIP")
    n = 0
    for key in z.namelist():
        if key.endswith("/manifest.json"):
            prefix = key.rsplit("/", 1)[0] + "/"
            for name, hexdigest in json.loads(z.read(key))["sha256"].items():
                need(hashlib.sha256(z.read(prefix + name)).hexdigest() == hexdigest.lower(), prefix + name)
                n += 1
    need(n == 44, "состав первичных таблиц и настроек")
    plan = json.loads(raw(z, "configs/confirm.json"))
    need(tuple(plan["names"]) == NAMES and tuple(plan["modes"]) == tuple(DESIGN), "методы и режимы")
    need(list(zip(plan["seeds"], plan["counts"], strict=True)) == [v[:2] for v in DESIGN.values()],
         "начальные значения")
    need([plan[k] for k in ("jobs", "control", "target", "cutoffMs", "shiftMs", "scaleMs",
                            "deadlineMs", "toleranceMs")] == [JOBS, B, R, 250, 8000, 2400, 6000, 50],
         "условия итогового опыта")


@lru_cache(maxsize=2)
def samples(n):
    rng = random.Random(72425)
    return [itemgetter(*rng.choices(range(n), k=n)) for _ in range(1000)]


def interval(values, unit=1):
    # Целочисленные суммы. Деление происходит один раз после выбора ранга.
    sums = sorted(sum(sample(values)) for sample in samples(len(values)))
    return sums[24] / (len(values)*unit), sums[974] / (len(values)*unit)


def avg(values, unit=1):
    return sum(values) / (len(values)*unit)


def delta(a, b):
    return [x-y for x, y in zip(a, b, strict=True)]


def dec(x, digits):
    return f"{x:.{digits}f}".replace(".", ",")


def flags(yes):
    return "да" if yes else "нет"


def unpack_runs(z, prefix, design, names):
    # Один и тот же номер потока должен встречаться ровно по одному разу на правило.
    groups = {m: {k: {} for k in names} for m in design}
    sizes = {}
    for row in records(z, prefix + "runs.csv"):
        mode, k, i = row["mode"], row["method"], int(row["seed"])
        d = groups[mode][k]
        x = {f:int(v) for f,v in row.items() if f not in ("mode","seed","method")}
        need(i not in d and x["jobs"] == JOBS and 0 < x["large"] < JOBS, (mode, k, i))
        need(sizes.setdefault((mode, i), x["large"]) == x["large"], "непарная выборка")
        need(0 <= x["p99_ms"] <= x["max_ms"] < x["party_ms"]
             and 0 < x["sum_ms"] <= x["jobs"]*x["party_ms"], "времена")
        d[i] = x
    for m, group in groups.items():
        first, count = design[m][:2]
        for k, d in group.items():
            need(set(d) == set(range(first, first+count)), f"полнота {m} {k}")
    return groups


def series(rows, field):
    return [rows[seed][field] for seed in sorted(rows)]


def grid(z):
    rules = list(records(z, TRAIN + "rules.csv"))
    names = [r["method"] for r in rules]
    need(len(names) == len(set(names)) == 667, "размер сетки")
    group = unpack_runs(z, TRAIN, {"train": (311001, 100)}, names)["train"]
    expected = list(records(z, "results/horizon/selection.csv"))
    frozen = json.loads(raw(z, "results/horizon/selection.json"))
    need(hashlib.sha256(raw(z, TRAIN + "runs.csv")).hexdigest() == frozen["runsSha256"], "подбор")
    ref = series(group[S], "p99_ms")
    valid = []
    table = [["№ в сетке","Семейство","Правило","До готовности, мс","Сдвиг P99 к SPJF+T, мс",
              "Низ 95 %, мс","Верх 95 %, мс","Допуск","Выбрано"]]
    for j, (name, rule, row) in enumerate(zip(names, rules, expected, strict=True), 1):
        times = series(group[name], "sum_ms")
        diffs = delta(series(group[name], "p99_ms"), ref)
        low, high = interval(diffs)
        mean = avg(times, JOBS)
        check(row, method=name, family=rule["family"], n=100, mean=mean, p99_change=avg(diffs),
              p99_low=low, p99_high=high, admissible=(high <= 50))
        if high <= 50:
            valid.append((sum(times), j, name))
        table.append([j, rule["family"], name, dec(mean,6), dec(avg(diffs),2), dec(low,2),
                      dec(high,2), flags(high <= 50), flags(name == B)])
    need(len(valid) == frozen["allowed"] == 629 and min(valid)[2] == frozen["baseline"] == B,
         "число допустимых настроек и выбор соперника")
    print(f"Подбор на 100 потоках. Допустимы {len(valid)} из {len(names)}, выбран {B}.")
    return table


def event_rows(z, runs, summary):
    names = ("choices","errors","moves","inversions","ties")
    fields = ("large_late","small_late","large_excess","small_excess",
              "first_late","crossings","first_excess","cross_excess")
    totals = defaultdict(lambda: defaultdict(int))
    for file, keys in (("delays", fields), ("overtakes", names)):
        seen = set()
        for row in records(z, CONFIRM + file + ".csv"):
            m,k,i = row["mode"],row["method"],int(row["seed"])
            x = runs[m][k][i]
            need((m,k,i) not in seen, "дубли " + file)
            seen.add((m,k,i))
            values = [int(row[f]) for f in keys]
            need(min(values)>=0, "отрицательный счётчик")
            if file == "delays":
                a,b,c,d,e,f,g,h = values
                need(a+b == e+f and c+d == g+h and a <= x["large"] and b <= JOBS-x["large"]
                     and (a > x["large"]//100) == (x["p99_ms"] > 6000), "разбиение опозданий")
            else:
                a,b,c,d,e = values
                need(b<=a<=JOBS and b<=d and a<=c and d+e<=c and (k!="FIFO" or c==0), "обгоны")
            for f, v in zip(keys, values, strict=True):
                totals[m,k][f] += v
        need(len(seen)==12800, "число событий " + file)
    blocks = defaultdict(dict)
    for row in records(z, CONFIRM + "blocks.csv"):
        m,k,b,i = row["mode"],row["method"],int(row["block"]),int(row["seed"])
        need(i in runs[m][k] and 1<=b<=10 and i not in blocks[m,k,b], "разбиение на блоки")
        blocks[m,k,b][i] = int(row["p99_ms"])
    by_block = {(r["mode"],r["method"],int(r["block"])):r
                for r in records(z, CONFIRM + "blocks_summary.csv")}
    need(len(by_block)==len(blocks)==560, "полнота сводок по блокам")
    out = [["Режим","Код","Правило","Заданий","Решения с обгоном","Решения с ошибкой",
            "Доля решений с ошибкой, %","Обойдённые пары","Инверсии","Равные длительности",
            "Доля инверсий, %","Позже 6 с","Крупные","Остальные","При первом рассмотрении",
            "После обгона","Сумма превышений, мс","Крупные, мс","Остальные, мс",
            "При первом рассмотрении, мс","После обгона, мс","Потоки со сдвигом P99 свыше 50 мс",
            "Блоки со сдвигом P99 свыше 50 мс","Блоков всего"]]
    for m, k in summary:
        counts = totals[m,k]
        excess_blocks = 0
        for b in range(1,11):
            a, ref = blocks[m,k,b], blocks[m,S,b]
            need(a.keys()==ref.keys()==runs[m][k].keys(), "сопоставимость блоков")
            diffs = [a[i]-ref[i] for i in a]
            above = sum(x>50 for x in diffs)
            check(by_block[m,k,b], n=len(a), p99_change=avg(diffs), over50=above)
            excess_blocks += above
        late = counts["large_late"]+counts["small_late"]
        excess = counts["large_excess"]+counts["small_excess"]
        n = len(runs[m][k])
        check(summary[m,k], **{f:counts[f] for f in fields}, **{"pair_"+f:counts[f] for f in names},
              all_late=late, excess_per_job=excess/(JOBS*n), block_excess=excess_blocks, blocks=10*n)
        choices, errors, moves, inversions, ties = [counts[f] for f in names]
        out.append([DESIGN[m][2],m,k,n*JOBS,choices,errors,dec(100*errors/choices,4) if choices else "",
                    moves,inversions,ties,dec(100*inversions/moves,4) if moves else "",
                    late,counts["large_late"],counts["small_late"],counts["first_late"],counts["crossings"],
                    excess,counts["large_excess"],counts["small_excess"],counts["first_excess"],
                    counts["cross_excess"],int(summary[m,k]["over50"]),excess_blocks,10*n])
    return out


def primary(z):
    runs = unpack_runs(z, CONFIRM, DESIGN, NAMES)
    summary = {(r["mode"], r["method"]):r for r in records(z, CONFIRM + "summary.csv")}
    pairs = {(r["mode"], r["reference"]):r for r in records(z, CONFIRM + "pairs.csv")}
    need(len(pairs) == len(summary) == 56, "число строк контроля")
    events = event_rows(z, runs, summary)
    by_method = [["Правило", "До готовности, мс", "Партия, мс", "P99 крупных, мс",
                  "Сдвиг P99 к SPJF+T, мс", "Верх 95 % сдвига, мс", "Допуск",
                  "Задержка правила минус Range, мс", "Низ 95 %, мс", "Верх 95 %, мс",
                  "Победы Range", "Ничьи", "Поражения Range", "Позже 6 с", "Из них крупных"]]
    by_mode = [["Режим", "Код", "Потоки", "Лучшее среднее у", "Среднее Range, мс", "Среднее Boost 5000, мс",
                "Boost 5000 минус Range, мс", "Низ 95 %, мс", "Верх 95 %, мс", "Победы Range над Boost 5000",
                "Сдвиг P99 Range к SPJF+T, мс", "Верх 95 % сдвига, мс", "Допуск", "Range строго первый"]]
    by_seed = [["Начальное значение","Крупных", *[k+", мс" for k in NAMES], "Boost 5000 минус Range, мс",
                "Step минус Range, мс","Сдвиг P99 Range к SPJF+T, мс","Range строго первый"]]
    for mode, group in runs.items():
        first, n, title = DESIGN[mode]
        times = {k:series(d, "sum_ms") for k,d in group.items()}
        tails = {k:series(d, "p99_ms") for k,d in group.items()}
        sole = [times[R][i] < min(times[k][i] for k in NAMES if k != R) for i in range(n)]
        for k in NAMES:
            row = summary[mode,k]
            d = delta(tails[k], tails[S])
            lo, hi = interval(d)
            mean = avg(times[k], JOBS)
            party = avg(series(group[k], "party_ms"))
            check(row, n=n, mean=mean, party=party, p99=avg(tails[k]), p99_change=avg(d),
                  p99_low=lo, p99_high=hi, admissible=hi <= 50, over50=sum(x>50 for x in d))
            diff = delta(times[k], times[R])
            a, b = interval(diff, JOBS)
            wins, ties = sum(x>0 for x in diff), diff.count(0)
            check(pairs[mode,k], method=R, n=n, gain=avg(diff,JOBS), gain_pct=100*sum(diff)/sum(times[k]),
                  median=median(diff)/JOBS, low=a, high=b, wins=wins, ties=ties, losses=n-wins-ties)
            if mode == "main":
                by_method.append([k,dec(mean,7),dec(party,3),dec(avg(tails[k]),3),dec(avg(d),3),
                                  dec(hi,3),flags(hi<=50),dec(avg(diff,JOBS),7),dec(a,7),dec(b,7),
                                  wins,ties,n-wins-ties,int(row["all_late"]),int(row["large_late"])])
        winner = ", ".join(k for k in NAMES if sum(times[k]) == min(sum(t) for t in times.values()))
        q = delta(tails[R],tails[S])
        gain = delta(times[B],times[R])
        low, high = interval(gain, JOBS)
        top = interval(q)[1]
        by_mode.append([title,mode,n,winner,dec(avg(times[R],JOBS),7),dec(avg(times[B],JOBS),7),
                        dec(avg(gain,JOBS),7),dec(low,7),dec(high,7),sum(x>0 for x in gain),dec(avg(q),3),
                        dec(top,3),flags(top<=50),sum(sole)])
        if mode == "main":
            for j in range(n):
                by_seed.append([first+j,group[R][first+j]["large"],
                                *[dec(times[k][j]/JOBS,4) for k in NAMES],dec(gain[j]/JOBS,4),
                                dec((times["Step"][j]-times[R][j])/JOBS,4),q[j],flags(sole[j])])
            need(sum(sole) == 932 and sum(x>0 for x in gain) == 963 and top <= 50 and low>0,
                 "итог основной проверки")
            print(f"Range {dec(avg(times[R],JOBS),2)} мс. Boost 5000 минус Range "
                  f"{dec(avg(gain,JOBS),2)} мс. 95%-й интервал от {dec(low,2)} до {dec(high,2)} мс.")
            print(f"Побед над Boost 5000 {sum(x>0 for x in gain)} из {n}. "
                  f"Строгих первых мест {sum(sole)} из {n}.")
            print(f"Сдвиг P99 к SPJF+T {dec(avg(q),2)} мс. Верхняя граница {dec(top,2)} мс.")
    need(runs["exact"][R] == runs["exact"]["Step"], "проверка точного прогноза")
    print("Сверены 12 800 строк по семи режимам, 56 сводок и 56 парных сравнений.")
    return runs, {"Правила.csv":by_method, "Режимы.csv":by_mode, "Потоки.csv":by_seed, "События.csv":events}


def stability(z, runs):
    # Вспомогательный бутстрэп с независимым начальным значением, только для основной серии.
    g = runs["main"]
    audit = {r["metric"]:r for r in records(z, CONFIRM+"sensitivity.csv")}
    columns = [
        ("gain", B, R, "sum_ms", JOBS),
        ("target_p99", R, S, "p99_ms", 1),
        ("control_p99", B, S, "p99_ms", 1),
    ]
    values = [delta(series(g[k], field), series(g[j], field)) for _,k,j,field,_ in columns]
    sums = [[],[],[]]
    rng = random.Random(3122026)
    for _ in range(20_000):
        choose = itemgetter(*(rng.randrange(1000) for i in range(1000)))
        for out, seq in zip(sums,values,strict=True):
            out.append(sum(choose(seq)))
    for (name,_,_,_,unit), row, out in zip(columns,values,sums,strict=True):
        out.sort()
        check(audit[name], repeats=20000, mean=avg(row,unit), low=out[499]/(unit*1000),
              high=out[19499]/(unit*1000))
    print("Сверены 20 000 дополнительных парных выборок по 1 000 потоков.")


def score(method, a, p, left, right):
    if method not in (B,"Boost-2400@6000","Step",R):
        return p
    tau = 5000 if method == B else 2400
    base = a + tau*math.log(-math.expm1(-p/tau))
    if method == "Step":
        return base - 8000*(p <= 250)
    if method == R:
        s = 1 if right<=250 else 0 if left>=250 else math.log(250/left)/math.log(right/left)
        return base - 8000*s
    return base


def replay(z, runs):
    # В архиве сохранены задания и полные расписания первого потока каждого режима.
    data = defaultdict(list)
    for r in records(z, CONFIRM + "jobs.csv"):
        key = r["mode"]
        need(int(r["seed"]) == DESIGN[key][0] and int(r["id"]) == len(data[key])+1, "вход " + key)
        data[key].append((int(r["arrival_ms"]),float(r["prediction"]),float(r["lower"]),
                          float(r["upper"]),int(r["service_ms"]),int(r["large"])))
    def original(name):
        return {(r["mode"],r["method"]):r for r in records(z, CONFIRM+name+".csv")
                if int(r["seed"]) == DESIGN[r["mode"]][0]}
    delays, overtakes = original("delays"), original("overtakes")
    count = 0
    log = iter(records(z, CONFIRM + "trace.csv"))
    for mode, group in runs.items():
        jobs = data[mode]
        need(len(jobs)==JOBS, "число заданий " + mode)
        for k in NAMES:
            # При равенстве min сохраняет первый элемент очереди в порядке приёма.
            ranks = [score(k, *job[:4]) for job in jobs]
            threshold = 3000 if k in ("SPJF+T", "Interval+T") else 6000
            free = [0]*(4 if mode=="four" else 2)
            waiting, large = [], []
            counters = defaultdict(int)
            pos = total = 0
            old_head = False
            for step in range(1, JOBS+1):
                now = min(free)
                if not waiting:
                    now = max(now, jobs[pos][0])
                while pos<JOBS and jobs[pos][0]<=now:
                    waiting.append(pos)
                    pos += 1
                worker = next(i for i,t in enumerate(free) if t<=now)
                age = now-jobs[waiting[0]][0]
                chosen = 0
                if k!="FIFO" and age<threshold:
                    best = min(waiting, key=ranks.__getitem__)
                    chosen = waiting.index(best)
                    if k=="Interval+T" and any(jobs[best][3]>=jobs[j][2] for j in waiting[:chosen]):
                        chosen = 0
                if age>6000:
                    need(chosen==0, "старейший после отсечки")
                    counters["crossings" if old_head else "first_late"] += 1
                    counters["cross_excess" if old_head else "first_excess"] += age-6000
                old_head = chosen>0
                i = waiting.pop(chosen)
                row = next(log)
                need((row["mode"],row["method"],int(row["step"]),int(row["id"]),int(row["worker"]),
                      int(row["start_ms"]),int(row["position"]),int(row["age_ms"])) ==
                     (mode,k,step,i+1,worker+1,now,chosen,age), (mode,k,step))
                a, _, _, _, duration, is_large = jobs[i]
                if chosen:
                    earlier = [jobs[j][4] for j in waiting[:chosen]]
                    errors = sum(x<duration for x in earlier)
                    counters["choices"] += 1
                    counters["errors"] += int(errors>0)
                    counters["moves"] += chosen
                    counters["inversions"] += errors
                    counters["ties"] += earlier.count(duration)
                if now-a>6000:
                    kind = "large" if is_large else "small"
                    counters[kind+"_late"] += 1
                    counters[kind+"_excess"] += now-a-6000
                free[worker] = now + duration
                total += free[worker]-a
                if is_large:
                    large.append(now-a)
                count += 1
            for row in (delays[mode,k], overtakes[mode,k]):
                check(row, **{f:counters[f] for f in row if f not in ("mode","seed","method")})
            q = sorted(large)[(99*len(large)+99)//100-1]
            check(group[k][DESIGN[mode][0]], large=len(large), p99_ms=q, sum_ms=total,
                  party_ms=max(free)-jobs[0][0])
    need(next(log,None) is None and count == 560000, "длина расписаний")
    print("Проверены все 560 000 назначений по 56 сохранённым расписаниям.")


def tables(z):
    input_checks(z)
    selected = grid(z)
    runs, data = primary(z)
    data["Подбор.csv"] = selected
    return runs, data


def verify_files(data):
    for name, rows in data.items():
        with (HOME/name).open(encoding="utf-8-sig", newline="") as src:
            source = csv.reader(src, delimiter=";")
            for number, expected in enumerate(rows,1):
                need(next(source,None) == list(map(str,expected)), f"{name}, строка {number}")
            need(next(source,None) is None, f"{name}, лишние строки")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--full", action="store_true",
                        help="Дополнительно сверить 20 000 выборок и расписания первых потоков.")
    args = parser.parse_args()
    with checked_archive() as z:
        runs, data = tables(z)
        verify_files(data)
        if args.full:
            stability(z,runs)
            replay(z,runs)
    print("Архив и пять таблиц приложения согласованы.")


if __name__ == "__main__":
    try:
        main()
    except (OSError,ValueError,KeyError,StopIteration,zipfile.BadZipFile,csv.Error) as err:
        sys.exit(f"Проверка остановлена. {err}")
