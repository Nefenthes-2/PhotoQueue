# Can one fixed cutoff reproduce Range?

[По-русски](example.ru.md) · [Main results](../README.en.md) · [Inputs and schedules](../experiments/replay/example14.json) · [112 assignments](../experiments/replay/trace14.csv)

The example separates two families of ranks on one explicitly constructed stream. Two workers process one image at a time without preemption. At every dispatch, admit all arrivals up to that instant. Break rank ties by earlier admission, then smaller ID. After a launch reevaluate the remaining queue, including when a second worker is free.

## Three choices

| Jobs | Arrivals in ms | Durations and predictions in ms |
|---|---|---|
| 1, 2 | 0, 0 | 1100, 1500 |
| 3, 4 | 100, 1100 | 160, 128 |
| 5, 6 | 2000, 2000 | 1100, 1500 |
| 7, 8 | 2100, 3100 | 220, 176 |
| 9, 10 | 4000, 4000 | 1100, 1180 |
| 11, 12 | 4100, 5100 | 120, 80 |
| 13, 14 | 5220, 5260 | 80, 80 |

Use the interval $[p/2,2p]$ for each prediction $p$. Its radius on a log scale is $\ln 2$, chosen externally. A calibration based on a sample of exact predictions would instead give a point interval. The sensitivity experiment with exact predictions uses that second convention.

Let $I,J,K$ be 1 when the newer image is dispatched ahead of the older one at 1100, 3100 and 5100 ms, respectively. In all three decisions the older image has waited 1000 ms, so any fixed age cutoff applies to all three or none. The total response time equals

$$
\sum_i(C_i-a_i)=11908+32(1-I)+44(1-J)+40K.
$$

The first two swaps free a worker 32 and 44 ms earlier for the second member of each pair. The third swap delays job #14 by 40 ms. The two jobs of that pair still start at 5100 and 5180 ms in either order. The sum of their start times is unchanged.

![The final choice and its consequence](figures/example.en.svg)

[RankChange.full_cost](../proofs/PhotoQueue/RankChange.lean#L290) checks all eight sums of start times. [RangeAudit.objective](../proofs/PhotoQueue/RangeAudit.lean#L14) adds the work and subtracts the arrivals.

## Analytic step for Range

Write the base boost as $b_\tau(p)=-\tau\ln(1-e^{-p/\tau})$. For an older job of size $u$ and a newer one of size $v<u$, the uncorrected advantage is $g=b_\tau(v)-b_\tau(u)$. We have $0<g<\tau\ln(u/v)$ because $(1-e^{-x})/x$ decreases for positive $x$.

The interval share is

$$
s(p)=\min\left(1,\max\left(0,\frac{\ln 250-\ln p+\ln 2}{2\ln 2}\right)\right).
$$

For the first two pairs the difference in corrections is $4000\ln(5/4)/\ln 2>1000$ because $(5/4)^4>2$. Thus the newer job wins both times. For the third pair both corrections have saturated. At $\tau=2400$ the difference is below $2400\ln(3/2)<1000$. The bound follows from $\ln x<(x-1/x)/2$ for $x>1$ by differentiation. Consequently Range chooses $(1,1,0)$ and has total response time **11,908 ms**. [RangeAudit.range_case](../proofs/PhotoQueue/RangeAudit.lean#L24) takes those three inequalities as hypotheses.

## Why a fixed step cannot match all three choices

Consider ranks $a-b_\tau(p)-B\,\mathbf{1}_{p\le h}$ for a single scale $\tau>0$, bonus $B\ge0$, threshold $h$ and fixed age cutoff, including the case of no cutoff. The baseline advantage between $u=(n+1)c$ and $v=nc$ can be rewritten as

$$
g=F\left(\sum_{k=1}^n E_{kc}\right),\qquad E_x=e^{x/\tau},\quad F(y)=\tau\ln(1+1/y).
$$

This identity follows by summing a geometric series. The first two denominators are $E_{32}+E_{64}+E_{96}+E_{128}$ and $E_{44}+E_{88}+E_{132}+E_{176}$. Each exceeds $E_{40}+E_{80}$ for the third pair. Thus $g_1,g_2\le g_3$ for every common scale, since $F$ decreases. [RankChange.margins](../proofs/PhotoQueue/RankChange.lean#L234) checks the ordering given these monotonicity properties.

When the cutoff forces the oldest job, neither of the first two swaps happens. Otherwise, keeping the third pair in order implies $g_3\le1000$ because the step cannot penalize the shorter job. Each of the first two swaps then needs its own step advantage. This would require $h$ in both $[128,160)$ and $[176,220)$, which are disjoint.

The best fixed step therefore costs at least **11,940 ms**, with equality for $\tau=2400$, $h=180$, $B=8000$ and a 6000 ms cutoff. The fixed Step used in the simulation has $h=250$ and costs 11,984 ms. Boost 5000 costs 11,948 ms. The gaps to Range are **32, 76 and 40 ms in total**, respectively.

[Impossibility](../proofs/PhotoQueue/RankChange.lean#L263) · [Lower bound](../proofs/PhotoQueue/RangeAudit.lean#L32) · [Attainment](../proofs/PhotoQueue/RangeAudit.lean#L48) · [Step 250](../proofs/PhotoQueue/RangeAudit.lean#L59)

Lean verifies the order arguments and sums. The identities involving exp and log above are analytic. The claim concerns a single fixed step added to an exponential boost on this stream. It establishes neither optimality over arbitrary boost functions nor a workload-independent speedup.
