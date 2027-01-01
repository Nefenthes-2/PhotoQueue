"""Verify the small example, paired results and Studio summaries without downloads."""
import csv
import json
from math import isclose
from pathlib import Path
from random import Random
from statistics import fmean
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
EXP = ROOT / "experiments"
R, B, S = "Range", "Boost-5000@6000", "SPJF+T"


def require(ok, message):
    if not ok:
        raise ValueError(message)


def close(expected, actual, label):
    require(isclose(float(expected), float(actual), rel_tol=0, abs_tol=1e-8),
            f"{label}: expected {expected}, found {actual}")


def csv_rows(name):
    with (EXP / name).open(encoding="utf-8-sig", newline="") as stream:
        return list(csv.DictReader(stream, strict=True))


def table(name, *keys):
    result = {}
    for row in csv_rows(name):
        key = tuple(row[k] for k in keys)
        require(key not in result, f"Duplicate {key} in {name}")
        result[key] = row
    return result


def confirm():
    plan = json.loads((ROOT / "simulator/configs/confirm.json").read_text(encoding="utf-8-sig"))
    methods, size = plan["names"], plan["jobs"]
    runs = table("model/runs.csv", "mode", "seed", "method")
    summaries = table("model/summary.csv", "mode", "method")
    pairs = table("model/pairs.csv", "mode", "reference")
    require((len(runs), len(summaries), len(pairs)) == (12800, 56, 56), "Wrong model table size")
    passed = []
    for mode, start, n in zip(plan["modes"], plan["seeds"], plan["counts"], strict=True):
        seeds = [str(x) for x in range(start, start + n)]
        totals = {m: [int(runs[mode, i, m]["sum_ms"]) for i in seeds] for m in methods}
        tails = {m: [int(runs[mode, i, m]["p99_ms"]) for i in seeds] for m in methods}
        for seed in seeds:
            sizes = {int(runs[mode, seed, m]["jobs"]) for m in methods}
            large = {int(runs[mode, seed, m]["large"]) for m in methods}
            require(sizes == {size} and len(large) == 1, f"Unpaired seed {mode}/{seed}")
        for m in methods:
            row, pair = summaries[mode, m], pairs[mode, m]
            label = f"{mode}/{m}"
            require(pair["method"] == R, label)
            close(fmean(totals[m]) / size, row["mean"], label + " mean")
            close(fmean(tails[m]), row["p99"], label + " P99")
            close(fmean(tails[m]) - fmean(tails[S]), row["p99_change"], label + " P99 change")
            diff = [x - y for x, y in zip(totals[m], totals[R])]
            close(fmean(diff) / size, pair["gain"], label + " paired gain")
            close(100 * sum(diff) / sum(totals[m]), pair["gain_pct"], label + " relative gain")
            for key, value in [("wins", sum(d > 0 for d in diff)), ("ties", diff.count(0)),
                               ("losses", sum(d < 0 for d in diff))]:
                close(value, pair[key], label + " " + key)
        if float(summaries[mode, R]["p99_high"]) <= plan["toleranceMs"]:
            passed.append(mode)
        if mode == "main":
            first = sum(all(totals[R][i] < totals[m][i] for m in methods if m != R) for i in range(n))
            require(first == 932 and int(pairs[mode, B]["wins"]) == 963, "Win count")
            # The preselected contrast resamples whole paired streams, never individual jobs.
            gain = [(x - y) / size for x, y in zip(totals[B], totals[R])]
            change = [x - y for x, y in zip(tails[R], tails[S])]
            values = [[], []]
            rng = Random(72425)
            for _ in range(1000):
                idx = rng.choices(range(n), k=n)
                for dest, observations in zip(values, (gain, change)):
                    dest.append(fmean(observations[i] for i in idx))
            for samples, record, prefix in [(values[0], pairs[mode, B], ""),
                                             (values[1], summaries[mode, R], "p99_")]:
                samples.sort()
                close(samples[24], record[prefix + "low"], prefix + "lower confidence limit")
                close(samples[974], record[prefix + "high"], prefix + "upper confidence limit")
            print(f"Model: {n} paired streams x {size} jobs. Range strictly first in {first}.")
            print(f"Boost 5000 - Range: {fmean(gain):.4f} ms, paired 95% CI "
                  f"[{values[0][24]:.2f}, {values[0][974]:.2f}].")
            print(f"Large-job P99 vs SPJF+T: {fmean(change):+.2f} ms, paired 95% CI "
                  f"[{values[1][24]:.2f}, {values[1][974]:.2f}].")
    require(passed == ["main", "bursts", "adjacent"], "P99 screen changed")
    print("All 12,800 model rows checked against 56 summaries and 56 paired comparisons.")


def studio():
    rows = table("studio/tables/small_by_set.csv", "mode", "size", "method", "seed")
    comparisons = table("studio/tables/small_comparison.csv", "mode", "size", "method")
    # The compact table includes the four shared policies from the 50-image runs.
    require(len(rows) == 264 and len(comparisons) == 24, "Small-set table size")
    for (mode, size, method), pair in comparisons.items():
        def sample(m):
            return [rows[mode, size, m, str(s)] for s in range(361001, 361012)]
        target, baseline = sample(R), sample(method)
        for job in target + baseline:
            close((float(job["first"]) + float(job["second"])) / 2, job["mean"], "Pass average")
        gains = [float(b["mean"]) - float(t["mean"]) for t, b in zip(target, baseline)]
        close(fmean(gains), pair["gain"], "Measured difference")
        close(fmean(float(i["mean"]) for i in target), pair["mean"], "Range mean")
        close(fmean(float(i["mean"]) for i in baseline), pair["ref"], "Reference mean")
        close(sum(d > 0 for d in gains), pair["wins"], "Measured wins")
        close(sum(int(b["same"]) for b in baseline), pair["same"], "Equal orders")
    p = comparisons["together", "20", "FIFO"]
    require(p["wins"] == "11" and all(comparisons["together", "20", b]["same"] == "22"
                                     for b in (B, "Boost-2400@6000")), "20-image comparison")
    print(f"Studio, 20 images admitted together: FIFO - Range = {float(p['gain']):.2f} ms. "
          "Both Boost variants reproduce the Range order in 22/22 paired runs each.")
    full = csv_rows("studio/tables/physical.csv")
    for mode in ("together", "paced"):
        items = sorted((m for m in full if m["mode"] == mode), key=lambda x: float(x["ref"]))
        require(len(items) == 11 and items[0]["method"] == "SPJF", f"50 images, {mode}")
        place = [m["method"] for m in items].index(R) + 1
        require(place == (7 if mode == "together" else 5), f"50 images, {mode}, rank")
        print(f"Studio, 50 images, {mode}: SPJF first, Range {place} of 11.")


if __name__ == "__main__":
    subprocess.run([sys.executable, "-B", "-X", "utf8", str(ROOT / "examples/fourteen.py")], check=True)
    confirm()
    studio()
