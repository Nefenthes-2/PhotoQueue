using System.Globalization;
using PhotoQueue.Core;

namespace PhotoQueue.Sim;

/// <summary>CSV каждой серии имеют одни и те же ключи. Ключ потока — сценарий и seed.</summary>
internal sealed class ResultWriter : IDisposable
{
    private readonly List<StreamWriter> files = [];
    private readonly bool recordCohorts;
    private readonly StreamWriter runs, byK, byPassed;
    private readonly StreamWriter? trace, curves, matching, checkpoints, segments, profiles, conditional, common;

    public ResultWriter(string directory, ExperimentConfig config)
    {
        recordCohorts = config.IncludeCohorts;
        StreamWriter Open(string name, string header)
        {
            var stream = new FileStream(Path.Combine(directory, name + ".csv"), FileMode.CreateNew);
            var writer = new StreamWriter(stream);
            files.Add(writer);
            writer.WriteLine(header);
            return writer;
        }

        const string keys = "seed,workers,batch_size,load,sigma";
        const string counts = "attempts,overtakes,wrong_overtakes,tied_overtakes";
        try
        {
            runs = Open("runs", $"{keys},coverage,log_radius,policy,threshold_ms,jobs,large_jobs," +
                "mean_latency_ms,mean_wait_ms,p95_large_wait_ms,p99_large_wait_ms,makespan_ms," +
                $"mae_ms,observed_coverage,{counts},aging_dispatches,mean_decision_us," +
                "alternatives,earlier_overtakes,earlier_wrong,earlier_tied,simultaneous_pairs" +
                (recordCohorts ? ",max_wait_ms,protected_overtakes,protected_wrong,largest_protected_group" : ""));
            byK = Open("by_k", $"{keys},policy,k,{counts},alternatives");
            byPassed = Open("by_passed", $"{keys},policy,basis,k,overtakes,wrong_overtakes,tied_overtakes");
            if (config.ProbeFifo)
                common = Open("common", "workers,batch_size,load,sigma,policy,k,passed,decisions,wrong,tied,inversions,pair_ties");
            if (config.CompareMethods)
                curves = Open("margins", "seed,sigma,max_k,log_gap,required_ratio");
            if (config.MatchStreams > 0)
                matching = Open("matching", "workers,batch_size,load,sigma,threshold_ms," +
                    "log_gap,target_rate,matched_rate,evaluations,target_policy");
            if (config.WriteTrace && config.IncludeResidual)
                profiles = Open("profiles", "seed,service_ms,count");
            if (config.IncludeConditional)
                conditional = Open("conditional", "seed,sigma,quantum_ms,error_rms,rows,columns,fit_ticks");
            if (config.WriteTrace)
                trace = Open("trace", $"{keys},policy,job_id,worker,arrival_ms,start_ms,finish_ms,service_ms," +
                    "is_large,prediction_ms,lower_ms,upper_ms,queue_length,candidate_id,k,reason," +
                    "overtaken,inversions,ties,wait_ms,latency_ms,decision_ticks,passed,earlier_count," +
                    "earlier_inversions,earlier_ties" + (recordCohorts ? ",protected_remaining" : ""));
            if (config.QuantaMs is not null)
            {
                const string stageKeys = "policy,quantum_ms,resume_cost_ms,threshold_ms";
                checkpoints = Open("checkpoints", $"{keys},{stageKeys},jobs,mean_latency_ms,mean_wait_ms," +
                    "mean_total_wait_ms,p95_large_wait_ms,p99_large_wait_ms,p95_large_total_wait_ms," +
                    "p99_large_total_wait_ms,makespan_ms,paused_jobs,interruptions,total_resume_cost_ms,decisions,decision_us_per_job,committed");
                if (config.WriteTrace)
                    segments = Open("segments", $"{keys},{stageKeys},job_id,worker,start_ms,finish_ms," +
                        "work_ms,cost_ms,resume,finished,protected,decision_ticks,committed");
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Profile(int seed, ServiceProfile profile)
    {
        if (profiles is null) return;
        foreach (var (time, count) in profile.Histogram()) Row(profiles, seed, time, count);
    }

    public void Conditional(int seed, double sigma, int quantum, double error, ConditionalTable table, long ticks) =>
        Row(conditional!, seed, sigma, quantum, error, table.Rows, table.Columns, ticks);

    public void Calibration(int seed, double sigma, MarginCurve curve)
    {
        long k = 1;
        foreach (double gap in curve.LogGaps)
        {
            Row(curves!, seed, sigma, k, gap, Math.Exp(gap));
            k *= 2;
        }
    }

    public void Control(Scenario s, long? threshold, Match match, string target = "Adaptive") =>
        Row(matching!, s.Workers, s.BatchSize, s.Load, s.Sigma, threshold, match.LogGap,
            match.TargetRate, match.MatchedRate, match.Evaluations, target);

    public void Common(Scenario s, CommonQueue sample)
    {
        foreach (var (key, x) in sample.Counts.OrderBy(pair => pair.Key.Policy, StringComparer.Ordinal)
            .ThenBy(pair => pair.Key.K).ThenBy(pair => pair.Key.Passed))
            Row(common!, s.Workers, s.BatchSize, s.Load, s.Sigma, key.Policy, key.K, key.Passed,
                x.Decisions, x.Wrong, x.Tied, x.Inversions, x.PairTies);
    }

    public void Schedule(Scenario s, int seed, Method method, double coverage, double logRadius,
        IReadOnlyList<Dispatch> log)
    {
        var (workers, batch, load, sigma) = s;
        var stats = Statistics.From(log);
        var passes = stats.Passes;
        var earlier = OvertakeStats.From(log, byStart: true);
        int alternatives = log.Count(x => x.Alternative);
        long same = log.Sum(x => (long)x.Assigned.Count - x.EarlierStart.Count);
        Fields(runs, seed, workers, batch, load, sigma, coverage, logRadius, method.Name,
            method.Threshold, log.Count, stats.LargeJobs, stats.MeanLatencyMs, stats.MeanWaitMs,
            stats.P95LargeWaitMs, stats.P99LargeWaitMs, stats.MakespanMs, stats.MaeMs,
            stats.ObservedCoverage, passes.Attempts, passes.Overtakes, passes.Wrong, passes.Tied,
            stats.AgingDispatches, stats.MeanDecisionUs, alternatives, earlier.Overtakes,
            earlier.Wrong, earlier.Tied, same);
        if (recordCohorts)
        {
            runs.Write(',');
            Fields(runs, log.Max(x => x.WaitMs), log.Count(x => x.ProtectedRemaining > 0 && x.Overtaken),
                log.Count(x => x.ProtectedRemaining > 0 && x.Wrong), log.Max(x => x.ProtectedRemaining));
        }
        runs.WriteLine();

        // Исходный кандидат может получить отказ, а другой кандидат — обойти меньшую группу.
        foreach (var group in log.Where(x => x.K > 0).GroupBy(x => x.K).OrderBy(g => g.Key))
        {
            var p = OvertakeStats.From(group);
            Row(byK, seed, workers, batch, load, sigma, method.Name, group.Key,
                p.Attempts, p.Overtakes, p.Wrong, p.Tied, group.Count(x => x.Alternative));
        }
        if (passes.Overtakes > 0)
        {
            Passed("assigned", log.Select(x => x.Assigned));
            Passed("start", log.Select(x => x.EarlierStart));
        }
        void Passed(string basis, IEnumerable<Crossings> groups)
        {
            foreach (var group in groups.Where(x => x.Count > 0).GroupBy(x => x.Count).OrderBy(g => g.Key))
                Row(byPassed, seed, workers, batch, load, sigma, method.Name, basis, group.Key,
                    group.Count(), group.Count(x => x.Wrong), group.Count(x => x.Tied));
        }

        if (trace is null) return;
        foreach (var x in log)
        {
            var job = x.Job.Request;
            Fields(trace, seed, workers, batch, load, sigma, method.Name, job.Id, x.Worker,
                job.ArrivalMs, x.StartMs, x.FinishMs, x.Job.ServiceMs, x.Job.IsLarge ? 1 : 0,
                job.PredictionMs, job.LowerMs, job.UpperMs, x.QueueLength, x.CandidateId,
                x.K, x.Reason, x.Overtaken ? 1 : 0, x.Inversions, x.Ties,
                x.WaitMs, x.LatencyMs, x.DecisionTicks, x.Assigned.Count,
                x.EarlierStart.Count, x.EarlierStart.Inversions, x.EarlierStart.Ties);
            if (recordCohorts)
            {
                trace.Write(',');
                trace.Write(x.ProtectedRemaining.ToString(CultureInfo.InvariantCulture));
            }
            trace.WriteLine();
        }
    }

    public void Checkpoint(Scenario s, int seed, int quantum, int cost, long? threshold,
        IReadOnlyList<Segment> log, int count, string strategy)
    {
        var (workers, batch, load, sigma) = s;
        var stats = CheckpointStats.From(log);
        string name = strategy + (threshold.HasValue ? "+T" : "");
        Row(checkpoints!, seed, workers, batch, load, sigma, name, quantum, cost, threshold, count,
            stats.MeanLatencyMs, stats.MeanWaitMs, stats.MeanTotalWaitMs, stats.P95LargeWaitMs,
            stats.P99LargeWaitMs, stats.P95LargeTotalWaitMs, stats.P99LargeTotalWaitMs, stats.MakespanMs,
            stats.PausedJobs, stats.Interruptions, stats.TotalResumeCostMs, stats.Decisions, stats.DecisionUsPerJob,
            log.Count(x => x.Committed));
        if (segments is null) return;
        foreach (var x in log)
            Row(segments, seed, workers, batch, load, sigma, name, quantum, cost, threshold,
                x.Job.Request.Id, x.Worker, x.StartMs, x.FinishMs, x.WorkMs, x.CostMs, x.Resume ? 1 : 0,
                x.Finished ? 1 : 0, x.Protected ? 1 : 0, x.DecisionTicks, x.Committed ? 1 : 0);
    }

    // В таблицах только числа, перечисления и фиксированные названия методов.
    private static void Row(TextWriter writer, params object?[] fields)
    {
        Fields(writer, fields);
        writer.WriteLine();
    }

    private static void Fields(TextWriter writer, params object?[] fields)
    {
        for (int i = 0; i < fields.Length; i++)
        {
            if (i > 0) writer.Write(',');
            writer.Write(Convert.ToString(fields[i], CultureInfo.InvariantCulture));
        }
    }

    public void Dispose()
    {
        foreach (var file in files) file.Dispose();
    }
}
