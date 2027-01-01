using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PhotoQueue.Bounds;
using PhotoQueue.Core;
using PhotoQueue.Sim;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = Encoding.UTF8;
const int H = 2;

try
{
    if (args is ["horizon", var stage, var horizon, var grid, var limits, var directory, .. var finalists])
    {
        HorizonStudy.Run(stage,horizon,grid,limits,directory,finalists);
        return 0;
    }
    if (args is ["confirm", var fixedConfig, var fixedPrior, var confirmFolder])
    {
        ConfirmStudy.Run(fixedConfig,fixedPrior,confirmFolder);
        return 0;
    }
    if (args is ["benefit", var step, var benefitFile, var modelFile, var costFolder, .. var parameters])
    {
        BenefitStudy.Run(step,benefitFile,modelFile,costFolder,parameters);
        return 0;
    }
    if (args is ["evidence", var evidenceConfig, var priorEvidence, var evidenceFolder])
    {
        GuardEvidence.Run(evidenceConfig,priorEvidence,evidenceFolder);
        return 0;
    }
    if (args is ["timings" or "rankTiming", var priorTiming, var timingFolder])
    {
        GuardEvidence.Timings(priorTiming,timingFolder,args[0]=="rankTiming");
        return 0;
    }
    if (args is ["guard", var guardConfig, var ceilingConfig, var guardFolder])
    {
        GuardStudy.Run(guardConfig, ceilingConfig, guardFolder);
        return 0;
    }
    if (args is ["ceiling", var capPlan, var capOutput])
    {
        CeilingStudy.Run(capPlan, capOutput);
        return 0;
    }
    if (args is ["rivals", var phase, var plan, var folder, .. var chosen])
    {
        RivalStudy.Run(phase, plan, folder, chosen);
        return 0;
    }
    if (args is ["arrivals", var design, var destination])
    {
        ArrivalStudy.Run(design, destination);
        return 0;
    }
    if (args.Length != 2)
        throw new ArgumentException("Укажите configs/bounds.json и новую папку.");
    ExperimentConfig config = ExperimentConfig.Read(args[0]);
    if (config.Workers is not [2] || config.BatchSizes is not [10] || config.Loads is not [0.97] ||
        config.MaxWaitMs != 3000 || config.LargeShare != 0.2 || config.IrregularArrivals || config.AdjacentSizes ||
        config.WriteTrace || config.Jobs != 1000 || config.Coverage != 0.9 || config.CalibrationCount != 2000 ||
        config.Repetitions != 300 || config.FirstSeed != 171001 || !config.Sigmas.SequenceEqual([0, .15, .45, .90]))
        throw new ArgumentException("Для проверки зафиксированы параметры configs/bounds.json.");
    string path = Directory.CreateDirectory(args[1]).FullName;
    if (Directory.EnumerateFileSystemEntries(path).Any()) throw new IOException("Нужна новая или пустая папка.");
    string FileIn(string name) => Path.Combine(path, name);
    File.Copy(args[0], FileIn("config.json"));
    int count = 0;
    using (var stream = new FileStream(FileIn("bounds.csv"), FileMode.CreateNew))
    using (var members = new StreamWriter(new FileStream(FileIn("members.csv"), FileMode.CreateNew)))
    using (var groups = new StreamWriter(new FileStream(FileIn("groups.csv"), FileMode.CreateNew)))
    using (var csv = new StreamWriter(stream, new UTF8Encoding(false)))
    {
        members.WriteLine("seed,group,index,id,service,lower,upper,other_lower,elapsed,residual");
        groups.WriteLine("seed,group,size,moves,covered,fifo_wait,policy_wait");
        csv.WriteLine("seed,sigma,ratio,variant,mean_ms,p99_ms,end_ms,openings,attempts,expired,nominal," +
                      "equal_eligible,coupled_eligible,moves,positive_wait,positive_score,equal_states,covered," +
                      "nonpositive_uncovered,sum_gain_ms,sum_penalty_ms,groups,changed,group_wins," +
                      "group_ties,group_losses,group_covered,group_wait_gain_ms");
        foreach (double sigma in config.Sigmas)
        {
            for (int seed = config.FirstSeed; seed < config.FirstSeed + config.Repetitions; seed++)
            {
                var sample = Workload.Generate(seed, config.Jobs, 2, 10, .97, sigma, config.Coverage, config.CalibrationCount);
                var fifo = Simulator.Run(sample.Jobs, 2, Policy.Fifo, measure: false);
                var spjf = Simulator.Run(sample.Jobs, 2, Policy.Spjf, config.MaxWaitMs, measure: false);
                double ratio = Math.Exp(2 * sample.LogRadius);
                foreach (var variant in Enum.GetValues<Variant>())
                {
                    IReadOnlyList<Dispatch>? expected = variant switch
                    {
                        Variant.Fifo => fifo,
                        Variant.Spjf => spjf,
                        _ => null
                    };
                    var d = new Diagnostics();
                    var trace = sigma == 0.45 && variant == Variant.Pair ? new Journal(seed, members, groups) : null;
                    Outcome r = Trial.Run(sample.Jobs, variant, config.MaxWaitMs, H, d, expected, trace);
                    var g = d.Groups;
                    csv.WriteLine(string.Join(",", seed, sigma, ratio, variant, (double)r.Sum / config.Jobs,
                        r.P99, r.End, d.Openings, d.Attempts, d.Expired, d.Nominal, d.EligibleEqual, d.EligibleCoupled,
                        d.Moves, d.PositiveWait, d.PositiveScore, d.EqualStates, d.Covered, d.MissedScore,
                        d.SumWaitGain, d.SumPenalty, g.Count, g.Changed, g.Wins, g.Ties, g.Losses, g.Covered, g.Gain));
                    count++;
                }
            }
            Console.WriteLine($"σ = {sigma}. Записано {count} прогонов.");
        }
    }
    var manifest = new
    {
        schema = 1, horizon = H, runs = count, build = typeof(BoundedMove).Module.ModuleVersionId,
        coreBuild = typeof(Scheduler).Module.ModuleVersionId, simBuild = typeof(Workload).Module.ModuleVersionId,
        runtime = Environment.Version.ToString(),
        sha256 = new[] { "config.json", "bounds.csv", "members.csv", "groups.csv" }.ToDictionary(f => f,
            f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(FileIn(f)))))
    };
    using var file = new FileStream(FileIn("manifest.json"), FileMode.CreateNew);
    JsonSerializer.Serialize(file, manifest, ExperimentConfig.JsonOptions);
    Console.WriteLine(path);
    return 0;
}
catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException
    or ArgumentException or OverflowException or InvalidDataException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
