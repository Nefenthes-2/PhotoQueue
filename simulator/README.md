# PhotoQueue simulator · Модель очереди

[Reproduction instructions](../experiments/README.md) · [Protocol](../experiments/model/Протоколы.md) · [Raw per-stream results](../experiments/model/runs.csv)

The [confirmation plan](configs/confirm.json) fixes the methods, modes, stream counts and seeds. [Ceiling settings](configs/ceiling.json) supply the remaining model constants. The C# sources, solution and configurations here come from the frozen model snapshot in the data release. Restore uses [NuGet.Config](NuGet.Config) without external package feeds. The simulator targets .NET 9. Studio has a separate .NET 10 build.

Основная серия использует потоки 361001–362000. Подбор соперника и проверка оказались в разных сериях. К каждому из 1000 потоков применяются восемь правил. Номер задания соответствует устойчивому порядку по моменту поступления и исходному номеру. Если одновременно свободны несколько процессов, каждое следующее решение принимается после удаления только что выданного задания.

| File | Role |
|---|---|
| [ConfirmStudy.cs](src/PhotoQueue.Bounds/ConfirmStudy.cs) | Fixed plan and paired simulation loop |
| [Workload.cs](src/PhotoQueue.Sim/Workload.cs) | Jobs, predictions and calibration |
| [Simulator.cs](src/PhotoQueue.Core/Simulator.cs) | Admission, dispatch, completion events and logging |
| [PriorityPlan.cs](src/PhotoQueue.Sim/PriorityPlan.cs) | Policy selection and Boost implementation |
| [IntervalRank.cs](src/PhotoQueue.Sim/IntervalRank.cs) | Range and Step scores |
| [IntervalRankTests.cs](tests/PhotoQueue.Tests/IntervalRankTests.cs) | Thresholds, equalities, example and cross-checks |

The main workload uses groups of 10, with arrivals 1 ms apart inside each group. Group spacing targets 97% load for two workers. Durations are uniform integer milliseconds within the ranges 80–220 and 800–1800. Large jobs occur with probability 0.2. The prediction is the duration multiplied by lognormal noise. The common radius is calibrated on 2,000 other draws per stream at nominal coverage 90%.

Условие «крупный снимок» задаёт генератор. Выбор опирается на прогноз и доступные границы. Фактическая длительность нужна модели для события завершения. Показатель P99 относится к ожиданию до первого запуска. Для каждого потока берут элемент с номером `ceil(0.99 × количество крупных)` в отсортированном списке ожиданий, затем усредняют значения потоков. Защита старейшего ограничивает новые обгоны. Уже накопленное ожидание может превышать порог.

From the repository root, `python tools/reproduce.py` runs the model and matches the reference rows. The [full archive audit](../experiments/model/verify.py) additionally checks the tuning grid, decision traces and paired statistics. The optional local [lab](src/PhotoQueue.Lab/Program.cs) is a research interface. Some historical report views need files from the original release archive.
