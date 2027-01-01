using System.Security;
using System.Diagnostics;
using System.Security.Cryptography;
using NetVips;
using Image = NetVips.Image;
using Vips = NetVips.NetVips;

namespace Studio;

// The worker needs only identity and decoded dimensions. Queue state, predictions,
// prior timings and reference hashes never travel through the worker pipe.
internal sealed record RenderInput(int Id, string Name, int Width, int Height, string Format);
[method: System.Text.Json.Serialization.JsonConstructor]
internal sealed record Render(string Directory, RenderInput Photo, Recipe Recipe, int Threads, string? Original = null)
{
    public Render(string directory, Photo p, Recipe recipe, int threads, string? original = null)
        : this(directory,new RenderInput(p.Id,p.Name,p.Width,p.Height,p.Format!),recipe,threads,original) {}
}
internal sealed record Rendered(OutputFile[] Files, string? Error = null, ProcessingTimes? Times = null);

internal static class Imaging
{
    // Load the message serializers and image pipeline on a tiny synthetic file
    // before advertising readiness. This is measured in the batch startup time.
    // No original, personal data or timing observation enters the predictor.
    private static void Prime()
    {
        Vips.Concurrency = 1;
        var dir = Directory.CreateTempSubdirectory("pq-prime-");
        try
        {
            using var black = Image.Black(80,60,bands:3);
            string source = Path.Combine(dir.FullName,"source");
            black.Jpegsave(source,keep:Enums.ForeignKeep.None);
            var sample = new Photo(1,"sample.jpg",new FileInfo(source).Length)
                { Format="jpg", Width=80, Height=60 };
            var recipe = new Recipe("Warmup",[new(96,96,"jpg",85)],Fit:"pad");
            var job = Json.Read<Render>(Json.Write(new Render(dir.FullName,sample,recipe,1)));
            var files = ConvertFile(job, out var times);
            _ = Json.Write(new Rendered(files,Times:times));
        }
        finally { dir.Delete(recursive:true); }
    }

    internal static void Worker(bool prime)
    {
        Cache.Max = 0;
        if (prime) Prime();
        int threads = 0;
        Console.WriteLine("ready");
        while (Console.ReadLine() is { } line)
        {
            try
            {
                var job = Json.Read<Render>(line);
                if (threads != job.Threads)
                {
                    Vips.Concurrency = job.Threads;
                    threads = job.Threads;
                }
                var outputs = ConvertFile(job, out var times);
                Console.WriteLine(Json.Write(new Rendered(outputs, Times: times)));
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.Message);
                Console.WriteLine(Json.Write(new Rendered([], e switch
                {
                    InvalidDataException => e.Message,
                    IOException => "Не удалось записать или прочитать файл. Проверьте свободное место.",
                    _ => "Не удалось преобразовать изображение. Проверьте целостность исходного файла."
                })));
            }
        }
    }

    private static Image Open(string path, string format) => format switch
    {
        "jpg" => Image.Jpegload(path, failOn: Enums.FailOn.Error),
        "png" => Image.Pngload(path, failOn: Enums.FailOn.Error),
        "webp" => Image.Webpload(path, failOn: Enums.FailOn.Error),
        _ => throw new InvalidDataException("Неизвестный формат.")
    };

    internal static OutputFile[] ConvertFile(Render job) => ConvertFile(job, out _);

    private static OutputFile[] ConvertFile(Render job, out ProcessingTimes times)
    {
        var clock = Stopwatch.StartNew();
        var p = job.Photo;
        var recipe = job.Recipe;
        var path = job.Original ?? Path.Combine(job.Directory, "source");
        using var original = Open(path, p.Format);
        if (original.Width != p.Width || original.Height != p.Height || original.Bands > 5)
            throw new InvalidDataException("Размер в заголовке не совпал с размером снимка.");
        using var rotated = original.Autorot();
        using var srgb = rotated.GetTypeOf("icc-profile-data") != 0
            ? rotated.IccTransform("srgb", embedded: true, depth: 8)
            : rotated.Colourspace(Enums.Interpretation.Srgb);
        using var decoded = srgb.CopyMemory();
        double decode = clock.Elapsed.TotalMilliseconds;
        using (var thumbnail = decoded.ThumbnailImage(300, height: 300, size: Enums.Size.Down))
            thumbnail.Webpsave(Path.Combine(job.Directory, "preview.webp"), q: 76, keep: Enums.ForeignKeep.None);
        double preview = clock.Elapsed.TotalMilliseconds - decode;
        double verify = 0;
        var files = new List<OutputFile>();
        var rgb = new double[] { Convert.ToByte(recipe.Background.Substring(1, 2), 16),
            Convert.ToByte(recipe.Background.Substring(3, 2), 16), Convert.ToByte(recipe.Background.Substring(5, 2), 16) };
        var name = recipe.Prefix.Length > 0 ? recipe.Prefix : SafeStem(p.Name);
        for (int i = 0; i < recipe.Versions.Length; i++)
        {
            var v = recipe.Versions[i];
            using var canvas = Fit(decoded, v, recipe, rgb);
            using var result = string.IsNullOrWhiteSpace(recipe.Watermark)
                ? canvas.Copy() : Stamp(canvas, recipe.Watermark);
            var dest = Path.Combine(job.Directory, $"v{i + 1}.{v.Format}");
            switch (v.Format)
            {
                case "jpg": result.Jpegsave(dest, q: v.Quality, optimizeCoding: true,
                    keep: Enums.ForeignKeep.None, background: rgb); break;
                case "png": result.Pngsave(dest, compression: 6, keep: Enums.ForeignKeep.None); break;
                case "webp": result.Webpsave(dest, q: v.Quality, effort: 3, keep: Enums.ForeignKeep.None); break;
                default: throw new InvalidDataException("Неизвестный формат.");
            }
            long verifyStart = Stopwatch.GetTimestamp();
            Header written = Header.Inspect(dest);
            if (written.Width != result.Width || written.Height != result.Height || written.Format != v.Format)
                throw new InvalidDataException("Ошибка проверки размера готовой версии.");
            using var file = File.OpenRead(dest);
            var digest = Convert.ToHexStringLower(SHA256.HashData(file));
            verify += Stopwatch.GetElapsedTime(verifyStart).TotalMilliseconds;
            string label = $"{name}_{p.Id:D4}_v{i + 1}_{result.Width}x{result.Height}.{v.Format}";
            files.Add(new(i + 1, label, file.Length, result.Width, result.Height, digest, v.Format));
        }
        times = new(decode,preview,Math.Max(0,clock.Elapsed.TotalMilliseconds-decode-preview-verify),verify);
        return files.ToArray();
    }

    internal static string SafeStem(string source)
    {
        string clean = new(Path.GetFileNameWithoutExtension(source)
            .Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').Take(72).ToArray());
        return clean.Length > 0 ? clean : "photo";
    }

    private static Image Fit(Image input, Rendition v, Recipe recipe, double[] rgb)
    {
        bool alpha = v.Format != "jpg" && recipe.Transparent;
        using var sized = recipe.Fit switch
        {
            "cover" => input.ThumbnailImage(v.Width, height: v.Height, crop: Enums.Interesting.Centre),
            "pad" => input.ThumbnailImage(v.Width, height: v.Height),
            _ => input.ThumbnailImage(v.Width, height: v.Height, size: Enums.Size.Down)
        };
        using var colors = (alpha, sized.HasAlpha()) switch
        {
            (false, true) => sized.Flatten(background: rgb),
            (true, false) => sized.Bandjoin(255),
            _ => sized.Copy()
        };
        if (recipe.Fit != "pad") return colors.Copy();
        return colors.Embed((v.Width - colors.Width) / 2, (v.Height - colors.Height) / 2, v.Width, v.Height,
            extend: Enums.Extend.Background, background: alpha ? [0d, 0, 0, 0] : rgb);
    }

    private static Image Stamp(Image image, string text)
    {
        int pad = Math.Max(1, Math.Min(image.Width, image.Height) / 28);
        int size = Math.Clamp(image.Width / 24, 10, 96);
        using var glyph = Image.Text(SecurityElement.Escape(text.Trim()), font: $"Segoe UI Bold {size}");
        using var mask = glyph.ThumbnailImage(Math.Max(1, image.Width * 2 / 3), height: Math.Max(1, image.Height / 7),
            size: Enums.Size.Down);
        using var linear = mask.Linear([0.55], [85]);
        using var alpha = linear.Cast(Enums.BandFormat.Uchar);
        using var letters = mask.Bandjoin([mask, mask, alpha]);
        using var rgba = letters.Copy(interpretation: Enums.Interpretation.Srgb);
        return image.Composite2(rgba, Enums.BlendMode.Over,
            x: Math.Max(0, image.Width - mask.Width - pad), y: Math.Max(0, image.Height - mask.Height - pad));
    }
}
