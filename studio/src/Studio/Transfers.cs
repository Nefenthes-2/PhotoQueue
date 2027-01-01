using System.Buffers;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Studio;

internal sealed partial class BatchHost
{
    internal const int ChunkSize = 2 * 1024 * 1024;
    public async Task<Photo> Upload(string id, int file, long offset, long size, string sha256, HttpRequest request)
    {
        if (request.ContentLength is not long length || length is < 1 or > ChunkSize ||
            offset < 0 || size < length || offset > size - length)
            throw new ArgumentException("Некорректный диапазон передачи.");
        sha256 = sha256.ToLowerInvariant();
        Batch batch;
        await transfers.WaitAsync(request.HttpContext.RequestAborted);
        try
        {
            lock (gate)
            {
                batch = Find(id);
                var p = batch.FileAt(file);
                if (batch.Info.Cancelled) throw new InvalidOperationException("Партия отменена.");
                if (p.Sha256 == sha256 && p.Bytes == size && (p.Received >= offset + length || p.Terminal))
                    return p; // duplicate confirmation after a dropped response
                if (p.Received != offset || p.Terminal || p.Ready.HasValue)
                    throw new InvalidOperationException("Проверьте подтверждённое смещение файла.");
                if (batch.Uploading.Contains(file)) throw new InvalidOperationException("Файл уже загружается.");
                if (batch.Uploading.Count >= batch.Info.Settings.Parallel || batch.Info.Paused ||
                    (!batch.Info.Settings.Collect && batch.Waiting >= 128 && offset == 0))
                    throw new BusyException();
                batch.BeginTransfer(p, size, sha256);
                batch.Uploading.Add(file);
            }
            try
            {
                using var token = CancellationTokenSource.CreateLinkedTokenSource(
                    request.HttpContext.RequestAborted, batch.Cancellation.Token);
                if (storage.Available < 512L * 1024 * 1024 + length)
                    throw new InvalidDataException("Недостаточно места для приёма файла.");
                var directory = Directory.CreateDirectory(storage.Folder(id, file)).FullName;
                var partial = Path.Combine(directory, "part");
                long first = -1;
                await using (var stream = new FileStream(partial, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None,
                    65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    if (stream.Length < offset) throw new InvalidDataException("Файл на диске короче подтверждённого смещения.");
                    stream.SetLength(offset);
                    stream.Position = offset;
                    byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);
                    try
                    {
                        long left = length;
                        while (left > 0)
                        {
                            int n = await request.Body.ReadAsync(buffer.AsMemory(0, (int)Math.Min(left, buffer.Length)), token.Token);
                            if (n == 0) throw new EndOfStreamException("Соединение прервалось.");
                            if (first < 0) first = batch.Now;
                            Interlocked.Add(ref incoming, n);
                            await stream.WriteAsync(buffer.AsMemory(0, n), token.Token);
                            left -= n;
                        }
                        await stream.FlushAsync(token.Token);
                    }
                    finally { ArrayPool<byte>.Shared.Return(buffer); }
                }
                long last = batch.Now;
                Header? header = null;
                if (offset + length == size)
                {
                    await using (var source = File.OpenRead(partial))
                    {
                        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(source, token.Token));
                        if (hash != sha256) throw new InvalidDataException("Проверка SHA-256 не прошла.");
                    }
                    header = Header.Inspect(partial);
                    File.Move(partial, Path.Combine(directory, "source"), true);
                }
                lock (gate)
                {
                    batch.Received(file, offset, length, first, last, header);
                    return batch.FileAt(file);
                }
            }
            catch (InvalidDataException ex)
            {
                lock (gate)
                {
                    batch.Fail(file, ex.Message);
                    return batch.FileAt(file);
                }
            }
            finally
            {
                lock (gate) batch.Uploading.Remove(file);
                wake.Writer.TryWrite(true);
            }
        }
        finally { transfers.Release(); }
    }

    private static string ContentType(string format) => format == "jpg" ? "image/jpeg" : "image/" + format;

    public IResult Download(string id, int file, string variant, bool attachment)
    {
        lock (gate)
        {
            Photo p = Find(id).FileAt(file);
            if (p.State != "done") throw new KeyNotFoundException("Версия пока недоступна.");
            string folder = storage.Folder(id, file);
            string path, format, name;
            switch (variant)
            {
                case "preview":
                    path = "preview.webp"; format = "webp"; name = path;
                    break;
                case "source":
                    path = "source"; format = p.Format!; name = Imaging.SafeStem(p.Name) + "." + format;
                    break;
                default:
                    if (!int.TryParse(variant, out int i) || i < 1 || i > p.Outputs.Length)
                        throw new KeyNotFoundException("Версия не найдена.");
                    var output = p.Outputs[i - 1];
                    format = output.Format; path = $"v{i}.{format}"; name = output.Name;
                    break;
            }
            return Results.File(File.Open(Path.Combine(folder, path), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete),
                ContentType(format), attachment ? name : null, enableRangeProcessing: true);
        }
    }

    public async Task Archive(string id, HttpContext context)
    {
        var (files, release) = Acquire(id);
        try
        {
            if (!files.Any(f => f.Outputs.Length > 0)) throw new InvalidOperationException("Готовых версий пока нет.");
            context.Response.ContentType = "application/zip";
            context.Response.Headers.ContentDisposition = $"attachment; filename=PhotoQueue-{id[..8]}.zip";
            // ZipArchive can emit short data descriptors synchronously even after OpenAsync.
            // Buffer those in the response pipe. Only asynchronous writes flush the pipe.
            await using var sink = new ZipSink(context.Response.BodyWriter);
            await using var zip = await ZipArchive.CreateAsync(sink, ZipArchiveMode.Create, true, null, context.RequestAborted);
            foreach (var p in files)
                foreach (var o in p.Outputs)
                {
                    var path = Path.Combine(storage.Folder(id, p.Id), $"v{o.Version}.{o.Format}");
                    var entry = zip.CreateEntry(o.Name, CompressionLevel.NoCompression);
                    await using var dst = await entry.OpenAsync(context.RequestAborted);
                    await using var src = File.OpenRead(path);
                    await src.CopyToAsync(dst, context.RequestAborted);
                }
        }
        finally { release(); }
    }
}

internal sealed class ZipSink(System.IO.Pipelines.PipeWriter writer) : Stream
{
    public override bool CanRead => false;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => writer.Write(buffer.AsSpan(offset, count));
    public override void Write(ReadOnlySpan<byte> buffer) => writer.Write(buffer);
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
        => await writer.WriteAsync(buffer, token);
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken token)
        => WriteAsync(buffer.AsMemory(offset, count), token).AsTask();
    public override void Flush() { }
    public override async Task FlushAsync(CancellationToken token) => await writer.FlushAsync(token);
    public override async ValueTask DisposeAsync()
    {
        await writer.FlushAsync();
        await base.DisposeAsync();
    }
}

internal sealed class BusyException() : Exception("Приём приостановлен. Повторите отправку с подтверждённого смещения.");
