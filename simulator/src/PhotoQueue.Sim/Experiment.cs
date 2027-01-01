using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using PhotoQueue.Core;

namespace PhotoQueue.Sim;

public sealed record ExperimentProgress(long Completed, long Total, Scenario Scenario, bool Calibrating);

public static class Experiment
{
    public static long Run(ExperimentConfig config, string outputDirectory,
        Action<ExperimentProgress>? progress = null, CancellationToken cancellation = default)
    {
        config.Validate();
        long total = StudyPlan.CountRuns(config);
        cancellation.ThrowIfCancellationRequested();
        Directory.CreateDirectory(outputDirectory);
        if (Directory.EnumerateFileSystemEntries(outputDirectory).Any())
            throw new IOException("Папка результатов не пуста. Укажите новую папку для этой серии.");

        string Output(string name) => Path.Combine(outputDirectory, name);
        using (var stream = new FileStream(Output("config.json"), FileMode.CreateNew))
            JsonSerializer.Serialize(stream, config, ExperimentConfig.JsonOptions);

        // Результат с manifest.json можно анализировать. При прерывании останутся
        // только исходные таблицы без признака успешного завершения.
        long completed = 0;
        var cache = new Dictionary<(int Seed, double Sigma), Calibration>();
        var profiles = new Dictionary<int, ServiceProfile>();
        var conditional = new Dictionary<(int Seed, double Sigma, int Quantum), ConditionalTable>();
        string[] stages = StudyPlan.StageNames(config);
        using (var writer = new ResultWriter(outputDirectory, config))
        {
            Calibration Calibrate(int seed, double sigma, bool training = false)
            {
                if (cache.TryGetValue((seed, sigma), out var saved)) return saved;
                var fit = Workload.Calibrate(seed, sigma, config.Coverage, config.CalibrationCount,
                    config.Jobs, config.CompareMethods);
                cache.Add((seed, sigma), fit);
                if (!training && fit.Curve is not null) writer.Calibration(seed, sigma, fit.Curve);
                return fit;
            }

            WarmUp(config);
            foreach (var scenario in StudyPlan.Scenarios(config))
            {
                cancellation.ThrowIfCancellationRequested();
                Match[]? control = null;
                Match[]? gainControl = null;
                var common = config.ProbeFifo ? new CommonQueue() : null;
                if (config.MatchStreams > 0)
                {
                    progress?.Invoke(new(completed, total, scenario, true));
                    var samples = Enumerable.Range(config.MatchFirstSeed, config.MatchStreams)
                        .Select(seed => scenario.Create(config, seed, Calibrate(seed, scenario.Sigma, true)))
                        .ToArray();
                    control = StudyPlan.FitControl(samples, scenario.Workers, config.MaxWaitMs, cancellation,
                        byAcceptance: config.MatchByAcceptance);
                    writer.Control(scenario, null, control[0]);
                    writer.Control(scenario, config.MaxWaitMs, control[1]);
                    if (config.IncludeMinGain)
                    {
                        gainControl = StudyPlan.FitControl(samples, scenario.Workers, config.MaxWaitMs,
                            cancellation, Policy.MinGain, config.MatchByAcceptance);
                        writer.Control(scenario, null, gainControl[0], "MinGain");
                        writer.Control(scenario, config.MaxWaitMs, gainControl[1], "MinGain");
                    }
                }

                for (int repeat = 0; repeat < config.Repetitions; repeat++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    int seed = config.FirstSeed + repeat;
                    var fit = Calibrate(seed, scenario.Sigma);
                    var sample = scenario.Create(config, seed, fit);
                    var methods = StudyPlan.Methods(config.MaxWaitMs, sample.Curve, control,
                        config.IncludeMinGain, gainControl, config.IncludeCohorts, config.IncludeTieBreaks,
                        config.IncludeArrivalWindows).ToArray();
                    foreach (var method in methods)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        var log = method.Run(sample.Jobs, scenario.Workers);
                        writer.Schedule(scenario, seed, method, config.Coverage, sample.LogRadius, log);
                        if (method.Rule == Policy.Fifo) common?.Observe(log, methods, cancellation);
                        completed++;
                    }

                    if (config.QuantaMs is not null)
                    {
                        if (config.IncludeResidual && !profiles.ContainsKey(seed))
                        {
                            profiles[seed] = Workload.CreateProfile(seed, config.CalibrationCount, config.LargeShare,
                                config.AdjacentSizes);
                            writer.Profile(seed, profiles[seed]);
                        }
                        profiles.TryGetValue(seed, out var profile);
                        foreach (int quantum in config.QuantaMs)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            var key = (seed, scenario.Sigma, quantum);
                            if (!conditional.TryGetValue(key, out var table) && config.IncludeConditional)
                            {
                                long start = Stopwatch.GetTimestamp();
                                table = new ConditionalTable(profile!, quantum, sample.ErrorRms);
                                long ticks = Stopwatch.GetTimestamp() - start;
                                conditional.Add(key, table);
                                writer.Conditional(seed, scenario.Sigma, quantum, sample.ErrorRms, table, ticks);
                            }
                            foreach (int cost in config.ResumeCostsMs!)
                            foreach (string stage in stages)
                            foreach (long? threshold in new long?[] { null, config.MaxWaitMs })
                            {
                                if (stage == "Window" && !threshold.HasValue) continue;
                                cancellation.ThrowIfCancellationRequested();
                                var log = CheckpointSimulator.Run(sample.Jobs, scenario.Workers, quantum,
                                    cost, threshold, repeated: stage != "Checkpoint",
                                    profile: StudyPlan.StagePriority(stage, profile, table), window: stage == "Window");
                                writer.Checkpoint(scenario, seed, quantum, cost, threshold, log, sample.Jobs.Length, stage);
                                completed++;
                            }
                        }
                    }
                    progress?.Invoke(new(completed, total, scenario, false));
                }
                if (common is not null) writer.Common(scenario, common);
            }
        }

        cancellation.ThrowIfCancellationRequested();
        if (completed != total) throw new InvalidOperationException("Серия выполнена не полностью.");
        var checksums = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string path in Directory.EnumerateFiles(outputDirectory))
        {
            using var stream = File.OpenRead(path);
            checksums[Path.GetFileName(path)] = Convert.ToHexString(SHA256.HashData(stream));
        }
        var manifest = new
        {
            schema = 2,
            runs = completed,
            runtime = RuntimeInformation.FrameworkDescription,
            os = RuntimeInformation.OSDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            stopwatchFrequency = Stopwatch.Frequency,
            coreBuild = typeof(Scheduler).Module.ModuleVersionId,
            simBuild = typeof(Experiment).Module.ModuleVersionId,
            sha256 = checksums
        };
        using (var stream = new FileStream(Output("manifest.json"), FileMode.CreateNew))
            JsonSerializer.Serialize(stream, manifest, ExperimentConfig.JsonOptions);
        return completed;
    }

    private static void WarmUp(ExperimentConfig config)
    {
        var jobs = Workload.Counterexample();
        var curve = config.CompareMethods ? MarginCurve.Constant(0) : null;
        foreach (var method in StudyPlan.Methods(config.MaxWaitMs, curve, includeMinGain: config.IncludeMinGain,
            includeCohorts: config.IncludeCohorts, includeTieBreaks: config.IncludeTieBreaks,
            includeArrivalWindows: config.IncludeArrivalWindows))
            method.Run(jobs, 2);
        if (config.QuantaMs is not null) CheckpointSimulator.Run(jobs, 2, 200, 1);
    }
}
