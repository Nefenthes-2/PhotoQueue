using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Studio;

// Only the original images ship in the runtime example directory. In particular,
// this path never opens a report, a reference output, or a previous user's batch.
internal static class Showcase
{
    internal const int Seed = 361001;
    internal const int Count = 50;
    internal const long Bytes = 8167654;
    internal const string Digest = "40c33248f16d25767e5d544a7d5d07173b62333a00a03970590d6ef43646c409";
    internal static string Folder => Path.Combine(AppContext.BaseDirectory, "Samples", Seed.ToString());
    internal static Settings Profile() => new(new("Каталог магазина",
        [new(300,300,"webp",85),new(1200,1200,"webp",85),new(2400,2400,"jpg",85)]),
        Policy:"Range", Workers:2, Threads:1, Collect:true, Parallel:3, SmallFirst:true, Learn:false, Adaptive:false);

    private static readonly string[] Names = ["Кроссовок","Наушники","Парфюм","Камера","Сумка","Лампа"];

    internal static async Task<Photo[]> Stage(string directory, string destination, Stopwatch clock, CancellationToken token)
    {
        if (!Directory.Exists(directory)) throw new InvalidDataException("Папка демонстрационных снимков отсутствует.");
        var paths = Directory.GetFiles(directory).OrderBy(Path.GetFileName,StringComparer.Ordinal).ToArray();
        if (paths.Length != Count || paths.Sum(s => new FileInfo(s).Length) != Bytes)
            throw new InvalidDataException("Демонстрационный набор повреждён. Восстановите папку Samples из дистрибутива.");
        var photos = new Photo[Count];
        for (int i = 0; i < paths.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            string stem = (i+1).ToString("D4");
            string copy = Path.Combine(Directory.CreateDirectory(Path.Combine(destination,(i+1).ToString())).FullName,"source");
            await using (var file = File.OpenRead(paths[i]))
            await using (var output = new FileStream(copy,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                await file.CopyToAsync(output, token);
            var h = Header.Inspect(copy);
            if (Path.GetFileName(paths[i]) != $"{stem}.{h.Format}") throw new InvalidDataException("Неверный порядок демонстрационных снимков.");
            await using var saved = File.OpenRead(copy);
            var sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(saved,token));
            var name = $"{Names[(i+Seed)%Names.Length]}_{stem}.{h.Format}";
            photos[i] = new Photo(i+1,name,saved.Length)
            {
                Sha256=sha, Received=saved.Length, Width=h.Width, Height=h.Height, Format=h.Format,
                Validated=clock.ElapsedMilliseconds
            };
        }
        var joined = string.Join('\n', photos.Select(p=>p.Sha256));
        if (Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(joined))) != Digest)
            throw new InvalidDataException("Контрольная сумма демонстрационного набора не совпала. Обработка не начата.");
        return photos;
    }
}

internal sealed partial class BatchHost
{
    private bool staging;
    public bool Preparing { get { lock (gate) return staging; } }

    public async Task<Overview> StartExample(CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        var info = new BatchInfo(Guid.NewGuid().ToString("N"), "Демонстрация · 50 фото", DateTimeOffset.UtcNow,
            Showcase.Profile(), Showcase.Seed, "mixed", TimingMode:"fixed", SampleDigest:Showcase.Digest);
        var folder = storage.Folder(info.Id);
        lock (gate)
        {
            if (staging || measuring || batches.Values.Any(b => !b.Terminal))
                throw new InvalidOperationException("Сначала завершите активную партию или замер. Открыть их можно в истории и экспериментах.");
            if (storage.Available < 512L*1024*1024+Showcase.Bytes*4)
                throw new InvalidOperationException("Для демонстрации освободите не менее 550 МиБ на диске хранилища.");
            staging = true;
        }
        bool registered = false;
        try
        {
            var photos = await Showcase.Stage(Showcase.Folder,folder,clock,token);
            token.ThrowIfCancellationRequested();
            lock (gate)
            {
                // Commit only a fully verified local set. It uses the same predictor,
                // barrier, queue, workers and output checks as a browser upload.
                var batch = new Batch(storage,info,photos,started:clock);
                batches.Add(info.Id,batch);
                registered = true;
                wake.Writer.TryWrite(true);
                return batch.Overview();
            }
        }
        catch (InvalidDataException ex) { throw new InvalidOperationException(ex.Message,ex); }
        finally
        {
            lock (gate) staging = false;
            if (!registered && Directory.Exists(folder)) Directory.Delete(folder,true);
        }
    }
}
