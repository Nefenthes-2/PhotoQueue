using PhotoQueue.Core;

namespace PhotoQueue.Sim;

public readonly record struct Scenario(int Workers, int BatchSize, double Load, double Sigma)
{
    internal Workload Create(ExperimentConfig config, int seed, Calibration calibration) =>
        Workload.Generate(seed, config.Jobs, Workers, BatchSize, Load, Sigma, config.LargeShare, calibration,
            config.AdjacentSizes, config.IrregularArrivals, config.BatchStepMs);
}

public sealed record Method(string Name, Policy Rule, long? Threshold, MarginCurve? Curve,
    ProtectionOrder Order = ProtectionOrder.Oldest, int ArrivalWindowMs = 0)
{
    public IReadOnlyList<Dispatch> Run(IReadOnlyList<Job> jobs, int workers, bool measure = true) =>
        Simulator.Run(jobs, workers, Rule, Threshold, Curve, measure, Order, ArrivalWindowMs);
}

public sealed record Match(double LogGap, double? TargetRate, double? MatchedRate, int Evaluations);

public static class StudyPlan
{
    public static IEnumerable<Scenario> Scenarios(ExperimentConfig config) =>
        from workers in config.Workers
        from batch in config.BatchSizes
        from load in config.Loads
        from sigma in config.Sigmas
        select new Scenario(workers, batch, load, sigma);

    public static IEnumerable<Method> Methods(long maxWaitMs, MarginCurve? curve = null,
        IReadOnlyList<Match>? control = null, bool includeMinGain = false, IReadOnlyList<Match>? gainControl = null,
        bool includeCohorts = false, bool includeTieBreaks = false, bool includeArrivalWindows = false)
    {
        yield return new("FIFO", Policy.Fifo, null, null);
        for (int protection = 0; protection <= 1; protection++)
        {
            long? t = protection == 0 ? null : maxWaitMs;
            string suffix = t.HasValue ? "+T" : "";
            yield return new("SPJF" + suffix, Policy.Spjf, t, null);
            yield return new("Interval" + suffix, Policy.Interval, t, null);
            if (includeCohorts && t.HasValue)
            {
                yield return new("SameTime+T", Policy.Spjf, t, null, ProtectionOrder.SameTime);
                yield return new("Cohort+T", Policy.Spjf, t, null, ProtectionOrder.Cohort);
                yield return new("CohortPrefix+T", Policy.Spjf, t, null, ProtectionOrder.CohortPrefix);
                if (includeTieBreaks)
                {
                    yield return new("Cutoff+T", Policy.Spjf, t, null, ProtectionOrder.Cutoff);
                    yield return new("LastLPT+T", Policy.Spjf, t, null, ProtectionOrder.LastLPT);
                    yield return new("CutoffLPT+T", Policy.Spjf, t, null, ProtectionOrder.CutoffLPT);
                    if (includeArrivalWindows)
                    {
                        yield return new("Cutoff50+T", Policy.Spjf, t, null, ProtectionOrder.Cutoff, 50);
                        yield return new("Cutoff50LPT+T", Policy.Spjf, t, null, ProtectionOrder.CutoffLPT, 50);
                    }
                }
            }
            if (curve is null) continue;
            yield return new("IntervalK" + suffix, Policy.IntervalK, t, curve);
            yield return new("Prefix" + suffix, Policy.Prefix, t, null);
            yield return new("Adaptive" + suffix, Policy.Adaptive, t, curve);
            if (control is not null)
                yield return new("Matched" + suffix, Policy.Adaptive, t,
                    MarginCurve.Constant(control[protection].LogGap));
            yield return new("Gain" + suffix, Policy.Gain, t, curve);
            if (includeMinGain) yield return new("MinGain" + suffix, Policy.MinGain, t, curve);
            if (gainControl is not null)
                yield return new("MatchedGain" + suffix, Policy.Adaptive, t,
                    MarginCurve.Constant(gainControl[protection].LogGap));
        }
    }

    public static long CountRuns(ExperimentConfig config)
    {
        int variants = 5 + (config.CompareMethods ? 8 : 0) + (config.MatchStreams > 0 ? 2 : 0);
        if (config.IncludeMinGain) variants += config.MatchStreams > 0 ? 4 : 2;
        if (config.IncludeCohorts) variants += 3;
        if (config.IncludeTieBreaks) variants += 3;
        if (config.IncludeArrivalWindows) variants += 2;
        long checkpoints = (2L * StageNames(config).Length - (config.IncludeWindow ? 1 : 0)) * (config.QuantaMs?.Length ?? 0)
            * (config.ResumeCostsMs?.Length ?? 0);
        return checked((variants + checkpoints) * config.Repetitions * config.Workers.Length
            * config.BatchSizes.Length * config.Loads.Length * config.Sigmas.Length);
    }

    public static string[] StageNames(ExperimentConfig config) => config.IncludeWindow
        ? ["Checkpoint", "Stages", "Residual", "Posterior", "Index", "Window"]
        : config.IncludeConditional ? ["Checkpoint", "Stages", "Residual", "Posterior", "Index"]
        : config.IncludeResidual ? ["Checkpoint", "Stages", "Residual"]
        : config.IncludeStages ? ["Checkpoint", "Stages"] : ["Checkpoint"];

    public static IStagePriority? StagePriority(string name, ServiceProfile? profile, ConditionalTable? table) =>
        name switch
        {
            "Checkpoint" or "Stages" => null,
            "Residual" => profile ?? throw new ArgumentNullException(nameof(profile)),
            "Posterior" or "Window" => table?.Posterior ?? throw new ArgumentNullException(nameof(table)),
            "Index" => table?.Index ?? throw new ArgumentNullException(nameof(table)),
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };

    // Подбор коэффициента проводится только на отведённых для этого потоках.
    // Данные проверочной серии в функцию не передаются. Критерий — совпадение
    // частоты перестановок, задержка и инверсии не используются при подборе.
    public static Match[] FitControl(IReadOnlyList<Workload> training, int workers, long maxWaitMs,
        CancellationToken cancellation, Policy targetPolicy = Policy.Adaptive, bool byAcceptance = false)
    {
        double maxGap = training.Max(x => x.Curve!.LogGaps[^1]);
        long total = training.Sum(x => (long)x.Jobs.Length);
        return [Fit(null), Fit(maxWaitMs)];

        Match Fit(long? threshold)
        {
            (long Passes, long Attempts) Count(MarginCurve? fixedCurve)
            {
                long passes = 0, attempts = 0;
                foreach (var sample in training)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var log = Simulator.Run(sample.Jobs, workers, fixedCurve is null ? targetPolicy : Policy.Adaptive, threshold,
                        fixedCurve ?? sample.Curve, measure: false);
                    foreach (var x in log)
                    {
                        if (x.K > 0) attempts++;
                        if (x.Overtaken) passes++;
                    }
                }
                return (passes, attempts);
            }

            var target = Count(null);
            if (byAcceptance && target.Attempts == 0) return new(0, null, null, 0);
            double targetRate = (double)target.Passes / (byAcceptance ? target.Attempts : total);
            double bestDistance = double.PositiveInfinity;
            double? closest = null;
            double gap = 0;
            int evaluations = 0;
            void Evaluate(double value)
            {
                var (passes, attempts) = Count(MarginCurve.Constant(value));
                evaluations++;
                if (byAcceptance && attempts == 0) return;
                double rate = (double)passes / (byAcceptance ? attempts : total);
                double distance = byAcceptance ? Math.Abs(rate - targetRate) : Math.Abs(passes - target.Passes);
                if (distance < bestDistance || (distance == bestDistance && value < gap))
                {
                    (gap, closest, bestDistance) = (value, rate, distance);
                }
            }

            // Состав очереди меняется при смене порога. Монотонность частоты
            // перестановок не предполагается, сначала проверяем всю грубую сетку.
            double step = maxGap / 12;
            for (int i = 0; i <= 12 && bestDistance > 0; i++) Evaluate(step * i);
            double center = gap;
            if (bestDistance > 0)
                for (int i = -3; i <= 3; i++)
                {
                    double point = center + step * i / 4;
                    if (i != 0 && point > 0 && point < maxGap) Evaluate(point);
                }
            return new(gap, targetRate, closest, evaluations);
        }
    }
}
