using Scheduling;

namespace Studio;

internal sealed record Plan(Scenario Scenario, string[] Policies, string? BatchId = null, string? Label = null,
    bool Measure = false, int Versions = 0, int Threads = 0, int ReleaseEveryMs = 0, int ReleaseGroup = 5,
    string? SampleDigest = null, string? TimingMode = null, bool OriginalIds = false);
internal sealed record Trial(string Method, int Iteration, Measurements Values);
internal sealed record Aggregate(string Method, double Mean, double Wait, double P95, double? LargeP99,
    double? LargeWait, double Late, double? LargeLate, double Duration, double MaxWait, double Reordered,
    double Protected, double AvgQueue, double Difference, double? Error95);
internal sealed record Report(string Id, DateTimeOffset Created, Plan Plan, string State, int Completed,
    int Total, Aggregate[] Results, string? Error = null);
internal sealed record ArchiveReport(Report Report, Trial[] Trials, Sample[]? Samples,
    Dictionary<string, Assignment[]>? Actual = null, int[]? ReplayFileIds = null);

internal sealed class Laboratory(Storage storage, BatchHost host, IHostApplicationLifetime lifetime, ILogger<Laboratory> log)
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, ArchiveReport> history = storage.Reports().Select(Json.Read<ArchiveReport>)
        .ToDictionary(x => x.Report.Id);
    private CancellationTokenSource? active;
    // One active experiment. The hot path writes a counter. Only the HTTP
    // reader makes a progress snapshot, with no report allocation per file.
    private int measuredCount;
    private Report Progress(Report report) => report.State=="running" && report.Plan.Measure
        ? report with { Completed=Volatile.Read(ref measuredCount) } : report;
    public Report[] List()
    {
        lock (gate) return history.Values.Select(x => Progress(x.Report)).OrderByDescending(x => x.Created).ToArray();
    }
    public ArchiveReport Read(string id)
    {
        lock (gate)
        {
            if (!history.TryGetValue(id, out var item)) throw new KeyNotFoundException("Опыт не найден.");
            return item.Report.State=="running" && item.Report.Plan.Measure
                ? item with { Report=Progress(item.Report) } : item;
        }
    }

    public Report Start(Plan plan)
    {
        if (plan.Policies is not { Length: >= 1 and <= 11 } || plan.Policies.Any(x => !Policies.All.Contains(x))
            || plan.Policies.Distinct().Count() != plan.Policies.Length || plan.Scenario == null)
            throw new ArgumentException("Выберите один или несколько разных методов.");
        Sample[]? replay = null;
        int[]? replayIds = null;
        if (plan.BatchId != null)
        {
            var batch = host.ExperimentInputs(plan.BatchId,plan.Measure);
            replay = batch.Data;
            replayIds = batch.FileIds;
            plan = plan with
            {
                Scenario = new(Count: batch.Count, Workers: batch.Info.Settings.Workers),
                Label = batch.Info.Title, Versions = batch.Info.Settings.Recipe.Versions.Length,
                Threads = batch.Info.Settings.Threads, SampleDigest=batch.Info.SampleDigest,
                TimingMode=batch.Info.TimingMode, OriginalIds=true
            };
        }
        else if (plan.Measure) throw new ArgumentException("Для измерения нужна партия.");
        else plan = plan with { Label = null, Versions = 0, Threads = 0, SampleDigest=null, TimingMode=null, OriginalIds=false };
        plan.Scenario.Validate();
        if (plan.ReleaseGroup is < 1 or > 2000 || plan.ReleaseEveryMs is < 0 or > 60000 ||
            (!plan.Measure && plan.ReleaseEveryMs != 0) ||
            (long)((plan.Scenario.Count - 1) / plan.ReleaseGroup) * plan.ReleaseEveryMs > 600000)
            throw new ArgumentException("Для замера укажите от 1 до 2 000 снимков в группе, шаг до 60 с и не более 10 мин до допуска последней группы.");
        lock (gate)
        {
            if (active != null) throw new InvalidOperationException("Другой опыт ещё не закончен.");
            var id = Guid.NewGuid().ToString("N");
            var measurement = plan.Measure ? new Measurement(storage, host, plan.BatchId!, id, log) : null;
            var report = new Report(id, DateTimeOffset.UtcNow, plan, "running", 0,
                (plan.Measure ? plan.Scenario.Count : plan.Scenario.Repeats) * plan.Policies.Length, []);
            Volatile.Write(ref measuredCount,0);
            history.Add(id, new(report, [], replay, ReplayFileIds:replayIds));
            active = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
            var token = active.Token;
            _ = Task.Run(() => Calculate(report, replay, replayIds, measurement, token));
            return report;
        }
    }

    private async Task Calculate(Report report, Sample[]? replay, int[]? replayIds, Measurement? measurement, CancellationToken token)
    {
        var trials = new List<Trial>();
        var plan = report.Plan;
        var scenario = plan.Scenario;
        ArchiveReport? finished = null;
        try
        {
            Dictionary<string, Assignment[]>? actual = null;
            if (measurement != null)
            {
                await using (measurement)
                {
                    actual = [];
                    await measurement.Warmup(token);
                    foreach (string method in plan.Policies)
                    {
                        int earlier = trials.Count * scenario.Count;
                        var run = await measurement.Run(method, plan.ReleaseGroup, plan.ReleaseEveryMs,
                            count => Volatile.Write(ref measuredCount, earlier+count), token);
                        actual.Add(method, run.Trace.ToArray());
                        trials.Add(new(method, 0, run.Metrics));
                    }
                }
                report = Progress(report);
            }
            else for (int i = 0; i < scenario.Repeats; i++)
            {
                var data = replay ?? scenario.Generate(i);
                foreach (string method in plan.Policies)
                {
                    token.ThrowIfCancellationRequested();
                    var result = Experiment.Run(data, scenario.Workers, method, token: token);
                    trials.Add(new(method, i, result.Metrics));
                    report = report with { Completed = trials.Count };
                    lock (gate) history[report.Id] = new(report, [], replay);
                }
            }

            var reference = trials.Where(t => t.Method == plan.Policies[0]).ToArray();
            var aggregates = trials.GroupBy(t => t.Method).Select(g =>
            {
                var data = g.Select(t => t.Values).ToArray();
                var paired = data.Select((m, i) => m.Mean - reference[i].Values.Mean).ToArray();
                var delta = paired.Average();
                // Normal approximation for independent paired runs, never individual photos.
                double? half = data.Length >= 30
                    ? 1.96 * Math.Sqrt(paired.Sum(x => (x - delta) * (x - delta)) / (data.Length - 1) / data.Length)
                    : null;
                return new Aggregate(g.Key, data.Average(x => x.Mean), data.Average(x => x.Wait),
                    data.Average(x => x.P95), data.Average(x => x.LargeP99), data.Average(x => x.LargeWait),
                    data.Average(x => 100d * x.Late / x.Count),
                    data.Average(x => x.LargeCount == 0 ? (double?)null : 100d * x.LargeLate / x.LargeCount),
                    data.Average(x => x.Duration), data.Max(x => x.MaxWait), data.Average(x => x.Reordered),
                    data.Average(x => x.Protected), data.Average(x => x.AvgQueue), delta, half);
            }).ToArray();
            token.ThrowIfCancellationRequested();
            var resultArchive = new ArchiveReport(report with { State = "done", Results = aggregates }, trials.ToArray(), replay, actual, replayIds);
            storage.SaveReport(report.Id, Json.Write(resultArchive));
            finished = resultArchive;
        }
        catch (Exception ex)
        {
            var cancelled = ex is OperationCanceledException;
            if (!cancelled) log.LogError(ex, "Simulation failed");
            finished = new(Progress(report) with
            {
                State = cancelled ? "cancelled" : "failed", Error = cancelled ? null :
                    ex is InvalidDataException ? ex.Message : "Расчёт прерван из-за ошибки."
            }, [], replay, ReplayFileIds:replayIds);
        }
        finally
        {
            lock (gate)
            {
                if (finished != null) history[report.Id] = finished;
                active?.Dispose();
                active = null;
            }
        }
    }

    public RunResult Trace(string id, string method, int iteration, int take)
    {
        var stored = Read(id);
        var plan = stored.Report.Plan;
        if (stored.Report.State != "done" || !plan.Policies.Contains(method) || iteration < 0 || iteration >= plan.Scenario.Repeats)
            throw new ArgumentException("Нет такого прогона.");
        if (stored.Actual != null)
        {
            var values = stored.Trials.First(t => t.Method == method).Values;
            return new(values, stored.Actual[method].Take(take).ToList(), values.Duration);
        }
        var result = Experiment.Run(stored.Samples ?? plan.Scenario.Generate(iteration), plan.Scenario.Workers,
            method, Math.Min(take, plan.Scenario.Count));
        if (stored.ReplayFileIds is { } ids) RestoreFileIds(result.Trace,ids);
        return result;
    }

    // Simulation tickets must stay in admission order for stable ties. Restore
    // manifest identifiers for the UI and CSV only after all choices are made.
    internal static void RestoreFileIds(List<Assignment> trace, int[] ids)
    {
        for (int i=0;i<trace.Count;i++)
        {
            var x=trace[i];
            trace[i]=x with { Id=ids[x.Id-1], Candidate=ids[x.Candidate-1] };
        }
    }

    public void Delete(string id)
    {
        lock (gate)
        {
            if (Read(id).Report.State == "running")
            {
                active?.Cancel();
                return;
            }
            storage.Delete(id, true);
            history.Remove(id);
        }
    }
}
