using PhotoQueue.Core;
using PhotoQueue.Sim;

namespace PhotoQueue.Lab;

public sealed record ManualJob(int Arrival, int Service, double Forecast);

public sealed record LabRequest(
    string Example, int Jobs, int Workers, int BatchSize, double Load, double Sigma, double LargeShare,
    double Coverage, int Seed, int MaxWaitMs, bool Protect, int QuantumMs, int ResumeCostMs,
    int Repetitions, ManualJob[]? Items = null, int CalibrationCount = 2000, int MatchStreams = 0,
    int MatchFirstSeed = 30001, bool MatchByAcceptance = false, bool AdjacentSizes = false,
    bool IrregularArrivals = false, int BatchStepMs = 0)
{
    internal void Validate()
    {
        if (Example is not ("stream" or "manual" or "counter"))
            throw new ArgumentException("Выберите смешанный поток, контрольный пример или свою очередь.");
        if (Jobs is < 1 or > 1000 || Workers is < 1 or > 16 || BatchSize is < 1 or > 1000)
            throw new ArgumentException("В лаборатории доступны 1–1 000 заданий и 1–16 исполнителей.");
        if (!(Load >= 0.1 && Load <= 2 && Sigma >= 0 && Sigma <= 2 &&
            LargeShare >= 0 && LargeShare <= 1 && Coverage >= 0.5 && Coverage <= 1))
            throw new ArgumentException("Проверьте параметры потока и прогноза.");
        if (Seed < 0 || (long)Seed + Repetitions > int.MaxValue || Repetitions is < 1 or > 30)
            throw new ArgumentException("Проверьте начальное значение и число повторов.");
        if (MaxWaitMs is < 0 or > 120000 || QuantumMs is < 40 or > 2000 ||
            ResumeCostMs is < 0 or > 1000)
            throw new ArgumentException("Проверьте порог ожидания, квант и цену возобновления.");
        if (Example != "stream" && Repetitions != 1)
            throw new ArgumentException("Для заданной вручную очереди используется один повтор.");
        if (BatchStepMs is < 0 or > 1000)
            throw new ArgumentException("Задайте шаг приёма внутри группы от 0 до 1 000 мс.");
        if (Example != "stream" && (AdjacentSizes || IrregularArrivals || BatchStepMs != 0))
            throw new ArgumentException("Режимы генератора доступны только в смешанном потоке.");
        if (CalibrationCount is < 1 or > 5000 || MatchStreams is < 0 or > 8 || MatchFirstSeed < 0 ||
            (long)MatchFirstSeed + MatchStreams > int.MaxValue)
            throw new ArgumentException("В лаборатории доступны 1–5 000 наблюдений и до 8 потоков подбора.");
        if (MatchByAcceptance && MatchStreams == 0)
            throw new ArgumentException("Для подбора по доле разрешённых попыток задайте число потоков настройки.");
        if (MatchStreams > 0 && (Example != "stream" ||
            MatchFirstSeed < Seed + Repetitions && Seed < MatchFirstSeed + MatchStreams))
            throw new ArgumentException("Для контроля задайте смешанный поток и разные диапазоны seed для настройки и проверки.");
        if (Example == "manual" && (Items is not { Length: > 0 and <= 64 } ||
            Items.Any(x => x is null || x.Arrival is < 0 or > 600000 || x.Service is < 1 or > 10000
                || !(x.Forecast > 0 && x.Forecast <= 100000))))
            throw new ArgumentException("Укажите 1–64 задания. Время поступления от 0 до 600 000 мс, работа 1–10 000 мс, прогноз до 100 000 мс.");
    }
}

public static class Laboratory
{
    // В ответе сохраняется одно расписание на метод. Остальные повторы нужны
    // для сводных чисел и парных разностей. Никаких пользовательских файлов сервер не читает.
    public static object Simulate(LabRequest settings, CancellationToken token)
    {
        settings.Validate();
        var rows = new List<object>();
        var paths = new Dictionary<string, object>();
        var risk = new Dictionary<string, int[][]>();
        var probes = new CommonQueue();
        object? first = null;
        long? threshold = settings.Protect ? settings.MaxWaitMs : null;
        double sigma = settings.Example == "counter" ? 0 : settings.Sigma;
        var matches = new Dictionary<string, Match>();
        Match[]? adaptive = null, minGain = null;
        if (settings.MatchStreams > 0)
        {
            var training = Enumerable.Range(settings.MatchFirstSeed, settings.MatchStreams)
                .Select(seed => Sample(settings, seed, sigma)).ToArray();
            adaptive = StudyPlan.FitControl(training, settings.Workers, settings.MaxWaitMs, token,
                byAcceptance: settings.MatchByAcceptance);
            minGain = StudyPlan.FitControl(training, settings.Workers, settings.MaxWaitMs, token, Policy.MinGain,
                settings.MatchByAcceptance);
            matches["Matched"] = adaptive[settings.Protect ? 1 : 0];
            matches["MatchedGain"] = minGain[settings.Protect ? 1 : 0];
        }

        for (int repeat = 0; repeat < settings.Repetitions; repeat++)
        {
            token.ThrowIfCancellationRequested();
            int seed = settings.Seed + repeat;
            var input = Sample(settings, seed, sigma);
            var profile = Workload.CreateProfile(seed, settings.CalibrationCount, settings.LargeShare,
                settings.AdjacentSizes);
            var table = new ConditionalTable(profile, settings.QuantumMs, input.ErrorRms);
            if (repeat == 0)
            {
                first = new
                {
                    seed, input.LogRadius, input.ErrorRms,
                    ratios = input.Curve!.LogGaps.Select(Math.Exp),
                    profileMean = profile.Mean,
                    // Доступны только данные независимой калибровки для целых квантов.
                    profileRemaining = Enumerable.Range(0, 1 + 10000 / settings.QuantumMs)
                        .Select(i => profile.ObservedRemaining(i * settings.QuantumMs)).ToArray(),
                    jobs = input.Jobs.Select(x => new
                    {
                        x.Request.Id, arrival = x.Request.ArrivalMs, service = x.ServiceMs,
                        forecast = x.Request.PredictionMs, low = x.Request.LowerMs,
                        high = x.Request.UpperMs, large = x.IsLarge,
                        ranks = Enumerable.Range(0, table.Rows)
                            .Select(i => table.Evaluate(i * settings.QuantumMs, x.Request.PredictionMs)).ToArray()
                    })
                };
            }

            var methods = StudyPlan.Methods(settings.MaxWaitMs, input.Curve, adaptive, true, minGain,
                includeCohorts: true, includeTieBreaks: true, includeArrivalWindows: true)
                .Where(m => m.Rule == Policy.Fifo || m.Threshold == threshold).ToArray();
            foreach (var m in methods)
            {
                var log = m.Run(input.Jobs, settings.Workers, measure: false);
                if (m.Rule == Policy.Fifo) probes.Observe(log, methods, token);
                var stats = Statistics.From(log);
                var start = OvertakeStats.From(log, byStart: true);
                if (!risk.TryGetValue(m.Name, out var bins))
                    risk[m.Name] = bins = Enumerable.Range(0, 4).Select(_ => new int[12]).ToArray();
                foreach (var item in log)
                {
                    RecordCrossing(item.Assigned, bins, 0);
                    RecordCrossing(item.EarlierStart, bins, 2);
                    if (item.K == 0) continue;
                    var attempted = bins[Bin(item.K)];
                    attempted[4]++;
                    if (item.Overtaken) attempted[5]++;
                }
                rows.Add(new
                {
                    seed, method = m.Name, stage = false,
                    mean = stats.MeanLatencyMs, wait = stats.MeanWaitMs,
                    p95 = stats.P95LargeWaitMs, p99 = stats.P99LargeWaitMs, firstP99 = stats.P99LargeWaitMs,
                    makespan = stats.MakespanMs, stats.Passes.Attempts, stats.Passes.Overtakes,
                    stats.Passes.Wrong, stats.Passes.Tied, startPasses = start.Overtakes, startWrong = start.Wrong,
                    alternatives = log.Count(x => x.Alternative), aging = stats.AgingDispatches,
                    maxWait = log.Max(x => x.WaitMs), largestGroup = log.Max(x => x.ProtectedRemaining),
                    protectedPasses = log.Count(x => x.ProtectedRemaining > 0 && x.Overtaken),
                    protectedWrong = log.Count(x => x.ProtectedRemaining > 0 && x.Wrong)
                });
                if (repeat != 0) continue;
                paths[m.Name] = log.Select(d => new
                {
                    id = d.Job.Request.Id, w = d.Worker, at = d.StartMs, end = d.FinishMs,
                    candidate = d.CandidateId, d.K, passed = d.Assigned.Count, earlier = d.EarlierStart.Count,
                    inversions = d.Inversions, ties = d.Ties, startInversions = d.EarlierStart.Inversions,
                    reason = d.Reason.ToString(), d.ProtectedRemaining
                }).ToArray();
            }

            foreach (string stage in new[] { "Checkpoint", "Stages", "Residual", "Posterior", "Index", "Window" })
            {
                if (stage == "Window" && !settings.Protect) continue;
                string name = stage + (settings.Protect ? "+T" : "");
                var log = CheckpointSimulator.Run(input.Jobs, settings.Workers, settings.QuantumMs,
                    settings.ResumeCostMs, threshold, measure: false, repeated: stage != "Checkpoint",
                    profile: StudyPlan.StagePriority(stage, profile, table), window: stage == "Window");
                var stats = CheckpointStats.From(log);
                rows.Add(new
                {
                    seed, method = name, stage = true,
                    mean = stats.MeanLatencyMs, wait = stats.MeanTotalWaitMs,
                    p95 = stats.P95LargeTotalWaitMs, p99 = stats.P99LargeTotalWaitMs,
                    firstP99 = stats.P99LargeWaitMs, makespan = stats.MakespanMs,
                    stats.PausedJobs, stats.Interruptions, stats.TotalResumeCostMs,
                    aging = log.Count(x => x.Protected), committed = log.Count(x => x.Committed)
                });
                if (repeat != 0) continue;
                paths[name] = log.Select(d => new
                {
                    id = d.Job.Request.Id, w = d.Worker, at = d.StartMs, end = d.FinishMs, cost = d.CostMs,
                    work = d.WorkMs, d.Resume, d.Finished,
                    reason = d.Protected ? "Aging" : d.Committed ? "Commit" : d.Resume ? "Resume" : "Launch"
                }).ToArray();
            }
        }

        // На траектории FIFO учитываем допуск (6–7), ошибочные решения (8–9)
        // и отдельные пары с инверсией (10–11).
        foreach (var (key, counts) in probes.Counts)
        {
            var bins = risk[key.Policy];
            bins[Bin(key.K)][6] += checked((int)counts.Decisions);
            if (key.Passed == 0) continue;
            bins[Bin(key.K)][7] += checked((int)counts.Decisions);
            bins[Bin(key.Passed)][8] += checked((int)counts.Decisions);
            bins[Bin(key.Passed)][9] += checked((int)counts.Wrong);
            bins[Bin(key.Passed)][10] += checked((int)(counts.Decisions * key.Passed));
            bins[Bin(key.Passed)][11] += checked((int)counts.Inversions);
        }
        // Для повторения серии в консоли сохраняем обе версии защиты, как в полном протоколе.
        ExperimentConfig? config = settings.Example == "stream" ? new(
            settings.Jobs, settings.Repetitions, settings.Seed, [settings.Workers], [settings.BatchSize],
            [settings.Load], [sigma], settings.Coverage, settings.CalibrationCount, settings.MaxWaitMs, true,
            CompareMethods: true, LargeShare: settings.LargeShare,
            MatchStreams: settings.MatchStreams, MatchFirstSeed: settings.MatchFirstSeed,
            QuantaMs: [settings.QuantumMs], ResumeCostsMs: [settings.ResumeCostMs],
            IncludeStages: true, IncludeMinGain: true, IncludeResidual: true,
            LabProtect: settings.Protect, IncludeConditional: true, IncludeWindow: true,
            MatchByAcceptance: settings.MatchByAcceptance, ProbeFifo: true, IncludeCohorts: true, IncludeTieBreaks: true,
            AdjacentSizes: settings.AdjacentSizes, IrregularArrivals: settings.IrregularArrivals,
            IncludeArrivalWindows: true, BatchStepMs: settings.BatchStepMs) : null;
        return new { settings, first, rows, paths, config, risk, matches };
    }

    private static int Bin(int k) => k switch { 1 => 0, <= 4 => 1, <= 9 => 2, _ => 3 };

    // В группе k считаем пары знаменатель / числитель. Первые две пары —
    // ошибки среди обгонов по назначению и старту, следующая — обгоны среди попыток.
    private static void RecordCrossing(Crossings crossing, int[][] bins, int offset)
    {
        if (crossing.Count == 0) return;
        int group = Bin(crossing.Count);
        bins[group][offset]++;
        if (crossing.Wrong) bins[group][offset + 1]++;
    }

    private static Workload Sample(LabRequest s, int seed, double sigma)
    {
        if (s.Example == "stream")
            return Workload.Generate(seed, s.Jobs, s.Workers, s.BatchSize, s.Load, sigma, s.Coverage,
                s.CalibrationCount, s.LargeShare, compareMethods: true, s.AdjacentSizes, s.IrregularArrivals,
                s.BatchStepMs);

        int n = s.Example == "counter" ? 7 : s.Items!.Length;
        var fit = Workload.Calibrate(seed, sigma, s.Coverage, s.CalibrationCount, n, true);
        if (s.Example == "counter")
            return new(Workload.Counterexample(), 0, fit.Curve);
        var jobs = s.Items!.Select((x, i) => new Job(
            new Pending(i + 1, x.Arrival, x.Forecast, x.Forecast * Math.Exp(-fit.LogRadius),
                x.Forecast * Math.Exp(fit.LogRadius)), x.Service, x.Service >= 800))
            .OrderBy(x => x.Request.ArrivalMs).ThenBy(x => x.Request.Id).ToArray();
        return new(jobs, fit.LogRadius, fit.Curve, fit.ErrorRms);
    }
}
