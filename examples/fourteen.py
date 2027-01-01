"""Replay the three decisions in the 14-job example. Python 3.10+, no packages."""
from dataclasses import dataclass
import json
from math import expm1, log
from pathlib import Path

DATA = Path(__file__).resolve().parents[1] / "experiments" / "replay" / "example14.json"


@dataclass(frozen=True)
class Request:
    id: int
    arrived: int
    prediction: int
    lower: int
    upper: int


def choose(ready, now, method):
    """Only admission times and predictions are visible to the dispatcher."""
    head = ready[0]
    cutoff = 3000 if method in ("SPJF+T", "Interval+T") else 6000
    if method == "FIFO" or now - head.arrived >= cutoff:
        return head
    if method in ("SPJF+T", "SPJF@6000", "Interval+T"):
        candidate = min(ready, key=lambda x: x.prediction)
        if method == "Interval+T":
            for earlier in ready:
                if earlier == candidate:
                    break
                if candidate.upper >= earlier.lower:
                    return head
        return candidate
    if method not in ("Range", "Step", "Boost-2400@6000", "Boost-5000@6000"):
        raise ValueError(method)
    tau = 5000 if method == "Boost-5000@6000" else 2400

    def score(job):
        base = job.arrived + tau * log(-expm1(-job.prediction / tau))
        if method == "Range":
            if job.upper <= 250:
                return base - 8000
            if job.lower >= 250:
                return base
            share = log(250 / job.lower) / log(job.upper / job.lower)
            return base - 8000 * share
        if method == "Step" and job.prediction <= 250:
            return base - 8000
        return base

    return min(ready, key=score)  # Stable on ties, preserving arrival order.


def run(jobs, method):
    waiting = [Request(**{k: row[k] for k in Request.__annotations__}) for row in jobs]
    waiting.sort(key=lambda j: (j.arrived, j.id))
    durations = {row["id"]: row["service"] for row in jobs}
    free = [0, 0]
    total, steps = 0, []
    while waiting:
        now = max(min(free), waiting[0].arrived)
        worker = next(i for i, t in enumerate(free) if t <= now)
        job = choose([j for j in waiting if j.arrived <= now], now, method)
        waiting.remove(job)
        free[worker] = now + durations[job.id]
        total += free[worker] - job.arrived
        steps.append(dict(id=job.id, worker=worker + 1, start=now, end=free[worker]))
    return steps, total


def check():
    data = json.loads(DATA.read_text(encoding="utf-8-sig"))
    jobs = data["jobs"]
    if len(jobs) != 14 or len(data["modes"]) != 8:
        raise ValueError("Unexpected size of the worked example")
    print("Method             At 1100/3100/5100    Sum (ms)   Mean (ms)   #14 ready")
    totals = {}
    for mode in data["modes"]:
        method = mode["method"]
        steps, total = run(jobs, method)
        if steps != mode["steps"] or total / len(jobs) != mode["mean"]:
            raise ValueError(f"{method} differs from the C# trace")
        picks = [s["id"] for s in steps if s["start"] in (1100, 3100, 5100)]
        if len(picks) != 3 or steps[-1]["id"] != 14:
            raise ValueError("Missing decision or final job")
        i, j, k = picks
        if total != 11908 + 32 * (i == 3) + 44 * (j == 7) + 40 * (k == 12):
            raise ValueError("Mismatch with RangeAudit.objective")
        totals[method] = total
        print(f"{method:<20} {i:>3} {j:>4} {k:>4} {total:>11} {total/14:>11.3f} {steps[-1]['end']:>11}")
    if len(totals) != 8 or totals["Range"] != 11908 or totals["Boost-5000@6000"] != 11948:
        raise ValueError("Unexpected total")
    print("All 112 assignments match. The example uses an externally specified radius ln(2).")


if __name__ == "__main__":
    check()
