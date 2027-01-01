# PhotoQueue

[Русский](README.md) · **English**　|　[Quick example](examples/fourteen.py) · [Proofs](proofs/Index.md) · [Data](https://github.com/Nefenthes-2/PhotoQueue/releases/tag/v1.0.0) · [Service source](studio/)

**Can the same two workers deliver product photos sooner?** PhotoQueue changes the dispatch order. A worker takes one original and creates all requested versions. We measure the time from queue admission to the completion of the last version of each image, then average across images.

- In a simulation of **10 million jobs**, Range achieved the lowest mean among eight policies. It saved **25.77 ms per image (0.565%)** over a previously tuned Boost 5000.
- When **20 images** were admitted together and actually encoded, Range beat FIFO on all 11 test sets. The mean saving was **221.20 ms per image (20.84%)**. Both Boost variants chose exactly the same order as Range in this experiment.

## One dispatch decision

At 5100 ms one worker is free. Image #11 has waited a second and needs 120 ms of processing. Image #12 has just arrived with a prediction of 80 ms. Boost 5000 picks #12. Range keeps #11 first.

![Two schedules on two workers. Image 14 finishes at 5340 ms with Range and 5380 ms with Boost 5000.](docs/figures/example.en.svg)

When #14 arrives, a worker has just become available under Range. Both workers are busy under Boost 5000. The earlier choice changes how long a later image waits. This [constructed 14-job example](docs/example.md) uses exact predictions and an externally specified interval radius. The saving is **40 ms in total**, or 2.86 ms per image.

Check all 112 assignments from the repository root with Python 3.10+ and no packages or network access.

~~~console
python examples/fourteen.py
~~~

## How Range works

Each time a worker becomes free, the scheduler considers all admitted jobs. If the oldest has waited at least 6000 ms, it goes first. Otherwise, the lowest rank wins. Admission order breaks ties.

$$
R_j = a_j + 2400\ln\left(1-e^{-\widehat p_j/2400}\right) - 8000s_j.
$$

Here $a_j$ is arrival time and $\widehat p_j$ is predicted service time in milliseconds. The value $s_j$ is the fraction of the prediction interval **on a logarithmic scale** below 250 ms. A larger fraction gives the job a larger priority boost. For a point interval, the correction is 8000 ms at or below 250 ms and zero above it.

Range belongs to the [Boost family introduced by Yu and Scully](https://arxiv.org/abs/2404.08826). This project studies one continuous correction in a multi-worker system. With a common interval radius it preserves the order among simultaneous arrivals. It affects choices between jobs admitted at different times. The fraction $s_j$ does not itself specify a probability.

[Rank calculation in C#](simulator/src/PhotoQueue.Sim/IntervalRank.cs) · [Service queue](studio/src/Scheduling/ReadyQueue.cs) · [Order changes](proofs/PhotoQueue/RankChange.lean)

## Simulation

The main comparison covers 1,000 streams of 10,000 jobs each. All policies received identical inputs. The model uses two workers at 97% load, a 20% share of large jobs and log-scale prediction errors with standard deviation $\sigma=0.45$. The main simulation assigns zero time to dispatch decisions.

| Policy | Mean response time, ms | Range saving, ms per image |
|---|---:|---:|
| FIFO | 5300.00 | 766.48 |
| SPJF with a 3 s age cutoff | 5058.44 | 524.92 |
| Boost 5000 with a 6 s age cutoff | 4559.28 | 25.77 |
| Step with a hard 250 ms threshold | 4556.24 | 22.73 |
| **Range** | **4533.52** | — |

Range beat Boost 5000 in **963 of 1,000** streams and placed strictly first among all eight policies in 932. The paired 95% bootstrap interval for the saving over Boost 5000 was **[24.67, 26.92] ms**. All differences were computed before rounding. [All eight policies](experiments/model/summary.csv) · [Paired contrasts](experiments/model/pairs.csv)

![Range savings on the first N jobs of the same streams. The difference is near zero at 20 jobs and 24.81 ms at 500.](docs/figures/horizon.en.svg)

At 20 jobs, Range and Boost 5000 tied on mean response time in 974 of 1,000 streams. At 500 jobs, Range won in 743 streams. Each point uses [a prefix of the same underlying streams](experiments/replay/prefixes.csv). Intervals for this exploratory analysis were recomputed separately.

**Cost to large jobs.** The average of the per-stream 99th percentiles of large-job waiting time increased by 33.17 ms relative to SPJF with a 3 s age cutoff. The upper confidence limit was 40.21 ms, inside the specified 50 ms tolerance. Four of six additional scenarios failed this check. With exact predictions, Boost 5000 was faster by 9.70 ms. The 6 s cutoff prevents further overtakes of the oldest job but cannot guarantee a start within 6 s for every job.

[Scenarios and limitations](experiments/model/Режимы.csv) · [Dispatch cost sensitivity](experiments/replay/dispatch_cost.csv) · [Protocols in Russian](experiments/model/Протоколы.md)

## Actual image encoding

PhotoQueue Studio used two worker processes to produce three versions of each synthetic product image. The time to prepare and transfer the input files is outside the measurement. Each set ran twice with different policy orders. Output hashes were checked against references.

![FIFO minus Range for each set of 20 images admitted together, from 88 to 510 ms per image.](docs/figures/sets.en.svg)

The mean time for the 20-image sets fell from **1061.54 to 840.33 ms**. Each Boost variant matched Range's dispatch order in all 22 paired runs. Timing differences between these policies cannot establish an ordering advantage in this experiment.

At 50 images, SPJF without an age cutoff led all 11 policies. Range came seventh with simultaneous admission and fifth with staggered admission. Its mean response time fell by 22.37% and 26.02% relative to FIFO, respectively. The choice of policy depends on the workload and the acceptable wait for large images.

[Per-set data](experiments/studio/tables/small_by_set.csv) · [All policies at 50 images](experiments/studio/tables/physical.csv) · [Building Studio on Windows x64](studio/README.md)

## Reproduction

Run each command independently from the repository root.

| Task | Requirements | Command |
|---|---|---|
| Check the example, headline results and paired intervals | Python 3.10+ | `python tools/check.py` |
| Build all proofs | Lean 4.36.0 via elan | `lake build` |
| Audit axiom dependencies of 403 declarations | Python and Lean | `python tools/verify_proofs.py` |
| Rerun 92 tests and 12,800 simulation runs | Python and .NET SDK 9 | `python tools/reproduce.py` |
| Download and verify the release logs | Python and GitHub access | `python tools/fetch_data.py` |

[Detailed instructions](experiments/README.md) · [Index of 403 declarations](proofs/Index.md) · [Continuous integration](https://github.com/Nefenthes-2/PhotoQueue/actions)

Lean checks statements about ranks, schedules and losses under their stated hypotheses. The [connection to exponentials and logarithms](docs/example.md) is established analytically. The C# implementations, numerical results and image service are tested separately.

## Author and citation

[Михаил Кривошапко](https://github.com/Nefenthes-2) (Mikhail Krivoshapko) · Priority scheduling for parallel processing of product images, 2027.

[Cite the software](CITATION.cff) · [MIT for the author's code and proofs](LICENSE) · [Third-party notices](studio/licenses/NOTICE.txt)
