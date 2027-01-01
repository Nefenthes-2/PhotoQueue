using System.Text.Json;
using System.Text.Json.Serialization;
using Scheduling;

namespace Studio;

public sealed record Rendition(int Width, int Height, string Format, int Quality);
public sealed record Recipe(string Name, Rendition[] Versions, string Fit = "inside", string Background = "#ffffff",
    bool Transparent = false, string Watermark = "", string Prefix = "")
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 64 || Versions is not { Length: >= 1 and <= 5 }
            || Versions.Any(x => x is null || x.Width is < 32 or > 4096 || x.Height is < 32 or > 4096 ||
                x.Quality is < 1 or > 100 || x.Format is not ("jpg" or "webp" or "png"))
            || Fit is not ("inside" or "cover" or "pad") || Background is not { Length: 7 } ||
            Background[0] != '#' || !Background.Skip(1).All(Uri.IsHexDigit)
            || Watermark is null || Watermark.Length > 64 || Watermark.Any(char.IsControl)
            || Prefix is null || Prefix.Length > 48 || Prefix.Any(ch => !char.IsLetterOrDigit(ch) && ch is not ('-' or '_')))
            throw new ArgumentException("Проверьте размеры, формат, качество, фон и подпись. В префиксе допустимы буквы, цифры, дефис и подчёркивание.");
    }
}

public record Settings(Recipe Recipe, string Policy = "Range", int Workers = 2, int Threads = 1,
    bool Collect = false, int Parallel = 3, bool SmallFirst = true, bool Learn = false,
    [property:JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Adaptive = false)
{
    public void Validate()
    {
        if (!Policies.All.Contains(Policy) || Workers is < 1 or > 8 || Threads is < 1 or > 8 ||
            Workers * Threads > 8 || Parallel is < 1 or > 6 || Recipe is null)
            throw new ArgumentException("Допустимо до 8 потоков кодека суммарно и до 6 загрузок.");
        Recipe.Validate();
    }
}

public record SourceSpec(string Name, long Bytes);
public record CreateBatch(string Title, SourceSpec[] Files, Settings Settings, int? Seed = null, string? Pattern = null)
{
    public const int Limit = 2000;
    public const int FileLimit = 50 * 1024 * 1024;
    public const long BatchLimit = 4L * 1024 * 1024 * 1024;
    public void Validate()
    {
        if (Title is null || Title.Length > 96 || Settings is null || Files is not { Length: >= 1 and <= Limit } ||
            Files.Any(f => f is null || string.IsNullOrWhiteSpace(f.Name) || f.Name.Length > 240 ||
                f.Name.Any(char.IsControl) || f.Name.Contains('/') || f.Name.Contains('\\') ||
                f.Bytes is < 0 or > FileLimit || (Seed == null && f.Bytes == 0)) ||
            Files.Sum(x => x.Bytes) > BatchLimit || Seed is < 0 or > 2_000_000_000 ||
            (Seed != null && Pattern is not ("small" or "mixed" or "large")))
            throw new ArgumentException("Проверьте параметры партии. До 2 000 файлов, 50 МиБ на файл и 4 ГиБ исходников на партию.");
        Settings.Validate();
    }
}

public record OutputFile(int Version, string Name, long Bytes, int Width, int Height, string Sha256, string Format);
public record Photo(int Id, string Name, long Bytes)
{
    public string State { get; init; } = "pending";
    public string? Error { get; init; }
    public string? Sha256 { get; init; }
    public long Received { get; init; }
    public long Transferred { get; init; }
    public long? FirstByte { get; init; }
    public long? LastByte { get; init; }
    public long? Validated { get; init; }
    public long? Ready { get; init; }
    public int Sequence { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public string? Format { get; init; }
    public double Prediction { get; init; }
    public double? BasePrediction { get; init; }
    public double? ReferencePrediction { get; init; }
    public string? ReferenceSource { get; init; }
    public string? AdmissionSource { get; init; }
    public Reading? Dispatch { get; init; }
    public ProcessingTimes? Times { get; init; }
    public bool Calibrated { get; init; }
    public double Lower { get; init; }
    public double Upper { get; init; }
    public long Memory { get; init; }
    public int Order { get; init; }
    public int Worker { get; init; }
    public long? Start { get; init; }
    public long? End { get; init; }
    public double? Rank { get; init; }
    public int Position { get; init; }
    public int Queue { get; init; }
    public int Candidate { get; init; }
    public int Group { get; init; }
    public string? Reason { get; init; }
    public double DecisionUs { get; init; }
    public OutputFile[] Outputs { get; init; } = [];
    [JsonIgnore] public Ticket Ticket => new(Sequence, Ready!.Value, Prediction, Lower, Upper);
    [JsonIgnore] public bool Terminal => State is "done" or "failed" or "cancelled";
    [JsonIgnore] public bool Large => (long)Width * Height >= 4_000_000;
}

public record BatchInfo(string Id, string Title, DateTimeOffset Created, Settings Settings, int? Seed,
    string? Pattern, bool Paused = false, bool Cancelled = false, bool Recovered = false, Training? Training = null,
    string? ReferenceBatch = null, long WarmupMs = 0, string? TimingMode = null, bool VerifyReference = false,
    string? SampleDigest = null);
public sealed record Reading(double Ms, string Source, int Observations, bool First, bool Repeat, double Scale);
public sealed record ProcessingTimes(double DecodeMs, double PreviewMs, double RenderMs, double VerifyMs,
    double StartupMs = 0);
public record ResourcePoint(long Time, double Cpu, long Memory, int Threads, int Running, int Waiting, long BytesPerSec);
public record Overview(BatchInfo Info, string State, int Total, int Uploaded, int Done, int Failed, int Cancelled,
    int Running, int Queued, long Received, long Bytes, long OutputBytes, long Elapsed, int[] Cover);
public record BatchView(Overview Summary, int Matched, Photo[] Files, Photo[] Active, Photo[] Timeline,
    ResourcePoint[] Monitor, long Reserved, Measurements? Metrics, long Version, ForecastCheck? Forecast);
public sealed record ForecastCheck(double MeanAbsoluteError, double Coverage, int Applied, double MeanDecisionUs,
    double MeanService, double MeanAfterValidation);

internal static class Json
{
    internal static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    internal static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);
    internal static T Read<T>(string text) => JsonSerializer.Deserialize<T>(text, Options)!;
}
