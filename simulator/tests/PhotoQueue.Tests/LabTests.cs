using System.Text.Json;
using PhotoQueue.Core;
using PhotoQueue.Lab;
using PhotoQueue.Sim;

internal static class LabTests
{
    private static readonly LabRequest Base = new("stream", 50, 2, 10, 0.85, 0.45, 0.2, 0.9, 5678,
        3000, true, 220, 5, 3, CalibrationCount: 80);

    private static JsonElement Json(LabRequest settings) => JsonSerializer.SerializeToElement(
        Laboratory.Simulate(settings, CancellationToken.None), new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static void Require(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Ошибка в ответе лаборатории.");
    }

    private static void Invalid(LabRequest request)
    {
        try { Laboratory.Simulate(request, CancellationToken.None); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Недопустимый сценарий принят.");
    }

    public static void Risk()
    {
        var data = Json(Base);
        var rows = data.GetProperty("rows").EnumerateArray().ToArray();
        var paths = data.GetProperty("paths");
        Require(rows.Length == 22 * Base.Repetitions && paths.GetProperty("MinGain+T").GetArrayLength() == Base.Jobs);
        Require(paths.GetProperty("CutoffLPT+T").GetArrayLength() == Base.Jobs);
        Require(paths.GetProperty("CohortPrefix+T").GetArrayLength() == Base.Jobs);
        var expected = new int[4, 4];
        foreach (var row in rows.Where(r => r.GetProperty("method").GetString() == "MinGain+T"))
        {
            var sample = Workload.Generate(row.GetProperty("seed").GetInt32(), Base.Jobs, Base.Workers, Base.BatchSize,
                Base.Load, Base.Sigma, Base.Coverage, Base.CalibrationCount, Base.LargeShare, true);
            var events = Simulator.Run(sample.Jobs, Base.Workers, Policy.MinGain, Base.MaxWaitMs, sample.Curve, false);
            Require(Statistics.From(events).MeanLatencyMs == row.GetProperty("mean").GetDouble());
            foreach (var e in events)
            foreach (int i in new[] { 0, 2 })
            {
                var passes = i == 0 ? e.Assigned : e.EarlierStart;
                if (passes.Count == 0) continue;
                int k = passes.Count == 1 ? 0 : passes.Count < 5 ? 1 : passes.Count < 10 ? 2 : 3;
                expected[k, i]++;
                expected[k, i + 1] += passes.Inversions > 0 ? 1 : 0;
            }
        }
        var actual = data.GetProperty("risk").GetProperty("MinGain+T");
        for (int k = 0; k < 4; k++)
        for (int field = 0; field < 4; field++)
            Require(actual[k][field].GetInt32() == expected[k, field]);
        var min = rows.Where(r => r.GetProperty("method").GetString() == "MinGain+T").ToArray();
        int Sum(int i) => actual.EnumerateArray().Sum(x => x[i].GetInt32());
        Require(Sum(4) == min.Sum(r => r.GetProperty("attempts").GetInt32()));
        Require(Sum(5) == Sum(0) && Sum(7) == Sum(8) && Sum(7) <= Sum(6) && Sum(9) <= Sum(8));
        Require(Sum(11) >= Sum(9) && Sum(11) <= Sum(10) && Sum(10) >= Sum(8));
        Require(actual[0][11].GetInt32() == actual[0][9].GetInt32());
        var spjf = data.GetProperty("risk").GetProperty("SPJF+T");
        for (int k = 0; k < 4; k++)
            Require(actual[k][6].GetInt32() == spjf[k][7].GetInt32());
    }

    public static void Export()
    {
        var data = Json(Base with { Protect = false, MatchStreams = 2, MatchByAcceptance = true,
            AdjacentSizes = true, IrregularArrivals = true });
        var cfg = data.GetProperty("config").Deserialize<ExperimentConfig>(ExperimentConfig.JsonOptions)!;
        cfg.Validate();
        Require(cfg.MatchStreams == 2 && cfg.LabProtect == false && cfg.IncludeWindow &&
            cfg.MatchByAcceptance && cfg.ProbeFifo);
        Require(cfg.FirstSeed == Base.Seed && cfg.CalibrationCount == Base.CalibrationCount);
        Require(cfg.AdjacentSizes && cfg.IrregularArrivals);
        var paths = data.GetProperty("paths");
        Require(paths.TryGetProperty("MatchedGain", out _) && !paths.TryGetProperty("Window+T", out _));
        Require(data.GetProperty("matches").GetProperty("Matched").GetProperty("evaluations").GetInt32() > 0);
        Require(cfg.IncludeCohorts && !paths.TryGetProperty("Cohort+T", out _));
        Require(cfg.IncludeTieBreaks && !paths.TryGetProperty("CutoffLPT+T", out _));
        Require(StudyPlan.CountRuns(cfg) == 38 * Base.Repetitions);
    }

    public static void Arrivals()
    {
        var s = Base with { BatchStepMs = 1, MaxWaitMs = 75 };
        var data = Json(s);
        var cfg = data.GetProperty("config").Deserialize<ExperimentConfig>(ExperimentConfig.JsonOptions)!;
        cfg.Validate();
        Require(cfg.IncludeArrivalWindows && cfg.BatchStepMs == 1);
        var sample = Workload.Generate(cfg.FirstSeed,cfg.Jobs,cfg.Workers[0],cfg.BatchSizes[0],cfg.Loads[0],
            cfg.Sigmas[0],cfg.Coverage,cfg.CalibrationCount,cfg.LargeShare,true,batchStepMs:cfg.BatchStepMs);
        var paths = data.GetProperty("paths");
        Require(paths.GetProperty("Cutoff50LPT+T").GetArrayLength() == cfg.Jobs);
        var log = Simulator.Run(sample.Jobs,s.Workers,Policy.Spjf,s.MaxWaitMs,measure:false,
            order:ProtectionOrder.Cutoff,arrivalWindowMs:50);
        Require(log.Any(d=>d.ProtectedRemaining>1));
        Require(paths.GetProperty("Cutoff50+T").EnumerateArray().Select(d=>d.GetProperty("id").GetInt32())
            .SequenceEqual(log.Select(d=>d.Job.Request.Id)));
        Require(paths.GetProperty("Cutoff+T").EnumerateArray().Select(d=>d.GetProperty("id").GetInt32())
            .SequenceEqual(paths.GetProperty("SPJF+T").EnumerateArray().Select(d=>d.GetProperty("id").GetInt32())));
        Invalid(s with { BatchStepMs = -1 });
        Invalid(s with { BatchStepMs = 1001 });
    }

    public static void Inputs()
    {
        var manual = Base with { Example = "manual", Jobs = 2, Repetitions = 1, Items =
            [new(1000, 20, 40), new(0, 50, 25)] };
        var data = Json(manual);
        Require(data.GetProperty("config").ValueKind == JsonValueKind.Null);
        Require(data.GetProperty("paths").GetProperty("FIFO")[0].GetProperty("id").GetInt32() == 2);
        Invalid(Base with { Seed = 30000, MatchStreams = 2 });
        Invalid(Base with { Sigma = double.NaN });
        Invalid(Base with { Workers = 0 });
        Invalid(Base with { Jobs = 1001 });
        Invalid(Base with { CalibrationCount = 0 });
        Invalid(Base with { MatchStreams = 9 });
        Invalid(Base with { MatchByAcceptance = true });
        Invalid(manual with { MatchStreams = 1 });
        Invalid(manual with { AdjacentSizes = true });
        Invalid(manual with { IrregularArrivals = true });
        Invalid(manual with { BatchStepMs = 1 });
        Invalid(manual with { Items = [new(0, 10, 0)] });
        Invalid(manual with { Items = [new(0, 10, double.NaN)] });
    }

    public static void Demo()
    {
        var data = Json(Base with { Example = "counter", Protect = false, Repetitions = 1 });
        var means = data.GetProperty("rows").EnumerateArray().ToDictionary(
            r => r.GetProperty("method").GetString()!, r => r.GetProperty("mean").GetDouble());
        Require(means["FIFO"] == 3000 && means["Interval"] == 22000d / 7 && means["SPJF"] == means["Interval"]);
        Require(means["Posterior"] == means["Index"]);
    }

    public static void Cancel()
    {
        try { Laboratory.Simulate(Base, new CancellationToken(true)); }
        catch (OperationCanceledException) { return; }
        throw new InvalidOperationException("Лаборатория не остановлена.");
    }
}
