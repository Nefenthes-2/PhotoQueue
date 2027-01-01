using System.Text.Json;
using System.Text.Json.Serialization;

namespace PhotoQueue.Sim;

public sealed record ExperimentConfig(
    int Jobs, int Repetitions, int FirstSeed, int[] Workers, int[] BatchSizes,
    double[] Loads, double[] Sigmas, double Coverage, int CalibrationCount,
    long MaxWaitMs, bool WriteTrace,
    bool CompareMethods = false, double LargeShare = 0.2,
    int MatchStreams = 0, int MatchFirstSeed = 30001,
    int[]? QuantaMs = null, int[]? ResumeCostsMs = null, bool IncludeStages = false,
    bool IncludeMinGain = false, bool IncludeResidual = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? LabProtect = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IncludeConditional = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IncludeWindow = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool MatchByAcceptance = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ProbeFifo = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool AdjacentSizes = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IrregularArrivals = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IncludeCohorts = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IncludeTieBreaks = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IncludeArrivalWindows = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int BatchStepMs = 0)
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    public static ExperimentConfig Read(string path)
    {
        var config = JsonSerializer.Deserialize<ExperimentConfig>(File.ReadAllText(path), JsonOptions)
            ?? throw new JsonException("В файле нет конфигурации.");
        config.Validate();
        return config;
    }

    public void Validate()
    {
        static void ValidateSet<T>(T[] values, Func<T, bool> condition, string name)
        {
            if (values is not { Length: > 0 } || !values.All(condition)
                || values.Distinct().Count() != values.Length)
                throw new ArgumentException($"Проверьте {name}. Нужен непустой набор допустимых значений без повторений.");
        }

        if (Jobs < 1 || Repetitions < 1 || CalibrationCount < 1)
            throw new ArgumentException("jobs, repetitions и calibrationCount должны быть положительными.");
        if (FirstSeed < 0 || (long)FirstSeed + Repetitions - 1 >= int.MaxValue)
            throw new ArgumentException("Значения seed должны укладываться в диапазон от 0 до 2147483646.");
        if (MatchStreams < 0 || MatchFirstSeed < 0 || (long)MatchFirstSeed + MatchStreams - 1 >= int.MaxValue)
            throw new ArgumentException("Проверьте диапазон seed для настройки постоянной ширины.");
        if (MatchStreams > 0 && (!CompareMethods || ((long)MatchFirstSeed < (long)FirstSeed + Repetitions
            && (long)FirstSeed < (long)MatchFirstSeed + MatchStreams)))
            throw new ArgumentException("Для Matched включите compareMethods и разделите seed настройки и проверки.");
        if (MatchByAcceptance && MatchStreams == 0)
            throw new ArgumentException("Для подбора по доле разрешённых попыток задайте matchStreams.");
        if (!(LargeShare >= 0 && LargeShare <= 1))
            throw new ArgumentException("largeShare должна быть от 0 до 1.");
        if (IncludeMinGain && !CompareMethods)
            throw new ArgumentException("Для MinGain включите compareMethods.");
        if (IncludeTieBreaks && !IncludeCohorts)
            throw new ArgumentException("Для вариантов порядка равных поступлений включите includeCohorts.");
        if (IncludeArrivalWindows && !IncludeTieBreaks)
            throw new ArgumentException("Для сравнения окон приёма включите includeTieBreaks.");
        ArgumentOutOfRangeException.ThrowIfNegative(BatchStepMs);
        if (IncludeResidual && !IncludeStages)
            throw new ArgumentException("Для сравнения Residual включите includeStages.");
        if (IncludeConditional && !IncludeResidual)
            throw new ArgumentException("Для Posterior и Index включите includeResidual.");
        if (IncludeWindow && !IncludeConditional)
            throw new ArgumentException("Для Window включите includeConditional.");
        if ((QuantaMs is null) != (ResumeCostsMs is null) || (IncludeStages && QuantaMs is null))
            throw new ArgumentException("Для Checkpoint нужны одновременно quantaMs и resumeCostsMs.");
        if (QuantaMs is not null)
        {
            ValidateSet(QuantaMs, q => q > 0, "quantaMs");
            ValidateSet(ResumeCostsMs!, c => c >= 0, "resumeCostsMs");
        }
        if (!(Coverage > 0 && Coverage <= 1))
            throw new ArgumentException("coverage должна быть больше 0 и не больше 1.");
        if (MaxWaitMs < 0)
            throw new ArgumentException("maxWaitMs должен быть неотрицательным.");
        ValidateSet(Workers, w => w > 0, "workers");
        ValidateSet(BatchSizes, b => b > 0, "batchSizes");
        ValidateSet(Loads, r => double.IsFinite(r) && r > 0, "loads");
        ValidateSet(Sigmas, s => double.IsFinite(s) && s >= 0, "sigmas");
        if (Jobs > Array.MaxLength || CalibrationCount > Array.MaxLength)
            throw new ArgumentException("Число заданий или наблюдений превышает допустимую длину массива.");
        // Максимальный модуль Z при 31-битном источнике в преобразовании Бокса — Мюллера.
        double maxZ = Math.Sqrt(2 * Math.Log(int.MaxValue));
        if (Sigmas.Max() * 3 * maxZ + Math.Log(1800d * Jobs) >= Math.Log(double.MaxValue))
            throw new ArgumentException("Слишком большое σ приведёт к переполнению прогнозов.");
        double maxIntervalFactor = IrregularArrivals ? Math.Log(int.MaxValue) : 1;
        if (Jobs * Workload.MeanServiceMs(LargeShare, AdjacentSizes) * maxIntervalFactor
            / Loads.Min() / Workers.Min() + (double)BatchStepMs * (Math.Min(Jobs, BatchSizes.Max()) - 1) >= long.MaxValue)
            throw new ArgumentException("Слишком малая нагрузка для выбранного числа заданий.");
    }
}
