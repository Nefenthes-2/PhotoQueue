using System.Buffers.Binary;

namespace Studio;

// Only inspect container metadata in the HTTP process. All codecs run in worker processes.
public readonly record struct Header(string Format, int Width, int Height)
{
    public const long MaxPixels = 50_000_000;
    public static Header Inspect(string path)
    {
        using var file = File.OpenRead(path);
        Span<byte> h = stackalloc byte[32];
        if (file.Length < 32) throw Invalid();
        file.ReadExactly(h);
        if (h[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) && h[12..16].SequenceEqual("IHDR"u8))
        {
            var result = Check("png", BinaryPrimitives.ReadUInt32BigEndian(h[16..]), BinaryPrimitives.ReadUInt32BigEndian(h[20..]));
            file.Position = 8;
            while (file.Position + 8 <= file.Length)
            {
                file.ReadExactly(h[..8]);
                var n = BinaryPrimitives.ReadUInt32BigEndian(h);
                if (h[4..8].SequenceEqual("acTL"u8)) throw new InvalidDataException("Анимация не поддерживается.");
                if (h[4..8].SequenceEqual("IDAT"u8)) return result;
                file.Position += n + 4L;
            }
            throw Invalid();
        }
        if (h[..4].SequenceEqual("RIFF"u8) && h[8..12].SequenceEqual("WEBP"u8))
        {
            if (h[12..16].SequenceEqual("VP8X"u8))
            {
                if ((h[20] & 2) != 0) throw new InvalidDataException("Анимация не поддерживается.");
                return Check("webp", 1 + Read24(h[24..]), 1 + Read24(h[27..]));
            }
            if (h[12..16].SequenceEqual("VP8L"u8) && h[20] == 0x2f)
            {
                uint dims = BinaryPrimitives.ReadUInt32LittleEndian(h[21..]);
                return Check("webp", 1 + (dims & 16383), 1 + ((dims >> 14) & 16383));
            }
            if (h[12..16].SequenceEqual("VP8 "u8) && h[23] == 157 && h[24] == 1 && h[25] == 42)
                return Check("webp", BinaryPrimitives.ReadUInt16LittleEndian(h[26..]) & 16383,
                    BinaryPrimitives.ReadUInt16LittleEndian(h[28..]) & 16383);
        }
        if (h[0] == 255 && h[1] == 216)
        {
            file.Position = 2;
            while (file.Position + 9 <= file.Length)
            {
                if (file.ReadByte() != 255) throw Invalid();
                int marker;
                do marker = file.ReadByte(); while (marker == 255);
                if (marker is < 0 or 0xda or 0xd9 || file.Position + 7 > file.Length) break;
                file.ReadExactly(h[..2]);
                int size = BinaryPrimitives.ReadUInt16BigEndian(h);
                if (size < 2) throw Invalid();
                if (marker is >= 0xc0 and <= 0xc3)
                {
                    file.ReadExactly(h[..5]);
                    return Check("jpg", BinaryPrimitives.ReadUInt16BigEndian(h[3..]), BinaryPrimitives.ReadUInt16BigEndian(h[1..]));
                }
                file.Position += size - 2;
            }
        }
        throw Invalid();
    }

    private static int Read24(ReadOnlySpan<byte> b) => b[0] + (b[1] << 8) + (b[2] << 16);
    private static InvalidDataException Invalid() => new("Повреждённый или неподдерживаемый файл. Нужен JPEG, PNG или WebP.");
    private static Header Check(string format, long w, long h)
    {
        if (w is <= 0 or > 32768 || h is <= 0 or > 32768 || w * h > MaxPixels)
            throw new InvalidDataException("Снимок должен быть не больше 50 Мп и 32 768 пикселей по стороне.");
        return new(format, (int)w, (int)h);
    }
}

public static class Predictor
{
    // Transparent baseline. Coefficients are initial estimates, not measured percentiles.
    public static (double Prediction, long Reservation) Estimate(Header h, Recipe recipe, long bytes)
    {
        long pixels = (long)h.Width * h.Height;
        // Account for per-file IO/IPC, hashing and the separate WebP thumbnail.
        // This is a startup prior, tuned on the local 120-file development batch.
        double ms = 55 + Math.Min(pixels, 90_000) / 1e6 * 150
            + pixels / 1e6 * (h.Format switch { "png" => 12, "webp" => 16, _ => 6 }) + bytes / 1e6 * 2;
        long largest = 0;
        foreach (var v in recipe.Versions)
        {
            long area = (long)v.Width * v.Height;
            if (recipe.Fit == "inside") area = Math.Min(pixels, area);
            largest = Math.Max(largest, area);
            ms += 3 + area / 1e6 * (v.Format switch { "png" => 56, "webp" => 95, _ => 10 })
                * (v.Format == "png" ? 1 : .65 + v.Quality / 180d);
            if (recipe.Watermark.Length != 0) ms += 5;
        }
        return (ms, 48L * 1024 * 1024 + pixels * 16 + largest * 20 + bytes);
    }
}
