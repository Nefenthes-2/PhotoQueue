using System.Diagnostics;
using System.Text;

namespace Studio;

// Each counter belongs to one OS process. An idle sample advances the
// baseline, and replacing a worker resets only that worker's baseline.
internal struct CpuCounter
{
    private double last;
    internal double Read(double total)
    {
        double delta = Math.Max(0,total-last);
        last = total;
        return delta;
    }
}

internal sealed class WorkerSlot(int number, ILogger logger) : IDisposable
{
    private Process? process;
    private CpuCounter cpu;
    private long touched = Stopwatch.GetTimestamp();
    private readonly Lock sync = new();
    public int Number => number;
    public Task? Active { get; set; }
    public bool Busy => Active is { IsCompleted: false };
    public bool Cold { get { lock (sync) return process is not { HasExited:false }; } }

    private Process Connect(out bool started, bool prime)
    {
        lock (sync)
        {
            started = process is not { HasExited: false };
            if (!started) return process!;
            process?.Dispose();
            string executable = Environment.ProcessPath!;
            var launch = new ProcessStartInfo(executable)
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8, CreateNoWindow = true, UseShellExecute = false,
                WorkingDirectory = AppContext.BaseDirectory
            };
            if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                launch.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "PhotoQueue.Studio.dll"));
            launch.ArgumentList.Add("--worker");
            if (prime) launch.ArgumentList.Add("--prime");
            launch.Environment["VIPS_CONCURRENCY"] = "1";
            process = Process.Start(launch) ?? throw new IOException("Не удалось запустить обработчик.");
            cpu = default;
            process.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data)) logger.LogWarning("Worker {Slot} {Line}", Number, e.Data);
            };
            process.BeginErrorReadLine();
            return process;
        }
    }

    private async Task<(Process Worker,double StartupMs)> Ready(CancellationToken token, bool prime = false)
    {
        long start = Stopwatch.GetTimestamp();
        var worker = Connect(out bool started, prime);
        if (!started) return (worker,0);
        if (await worker.StandardOutput.ReadLineAsync(token) != "ready")
            throw new IOException("Обработчик не подтвердил готовность.");
        Interlocked.Exchange(ref touched, Stopwatch.GetTimestamp());
        return (worker,Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    public async Task Prepare()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await Ready(timeout.Token, prime:true);
        }
        catch (Exception ex)
        {
            // A failed warm-up must never cause a photo to disappear. The first
            // dispatch can retry a cold start via the normal failure path.
            logger.LogWarning(ex, "Unable to warm slot {Slot}", Number);
            Dispose();
        }
    }

    public async Task<Rendered> Execute(Render job, CancellationToken token, CancellationToken stop = default)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            stop.ThrowIfCancellationRequested();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token,stop);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            var (worker,startup) = await Ready(timeout.Token);
            await worker.StandardInput.WriteLineAsync(Json.Write(job).AsMemory(), timeout.Token);
            var line = await worker.StandardOutput.ReadLineAsync(timeout.Token);
            Interlocked.Exchange(ref touched, Stopwatch.GetTimestamp());
            if (line == null) throw new IOException("Обработчик неожиданно завершился.");
            var rendered = Json.Read<Rendered>(line);
            return rendered.Times == null ? rendered : rendered with { Times = rendered.Times with { StartupMs = startup } };
        }
        catch (Exception ex)
        {
            bool cancelled = token.IsCancellationRequested || stop.IsCancellationRequested;
            if (!cancelled) logger.LogError(ex, "Worker {Slot}", Number);
            Dispose();
            return new([], cancelled ? "Остановлено." : ex is OperationCanceledException
                ? "Обработка заняла больше 3 минут." : "Обработчик завершился с ошибкой. Следующий снимок откроется в новом процессе.");
        }
    }

    public (long Bytes, double CpuDelta, int Threads) ReadResources(bool detailed)
    {
        lock (sync)
        {
            if (process == null) return default;
            try
            {
                process.Refresh();
                var elapsed = cpu.Read(process.TotalProcessorTime.TotalMilliseconds);
                return detailed ? (process.WorkingSet64, elapsed, process.Threads.Count) : (0L, elapsed, 0);
            }
            catch (InvalidOperationException) { return default; }
            catch (System.ComponentModel.Win32Exception) { return default; }
        }
    }

    public void RetireIfIdle()
    {
        lock (sync)
        {
            if (!Busy && process != null && Stopwatch.GetElapsedTime(Interlocked.Read(ref touched)).TotalSeconds > 60)
                Dispose();
        }
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (process == null) return;
            try
            {
                if (!process.HasExited)
                {
                    try { process.StandardInput.Close(); } catch (IOException) { /* broken pipe */ }
                    if (!process.WaitForExit(300))
                    {
                        process.Kill();
                        // Let the OS release scratch files before directory cleanup.
                        if (!process.WaitForExit(3000)) logger.LogWarning("Worker {Slot} is still closing",Number);
                    }
                }
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception e) { logger.LogWarning(e,"Cannot stop worker {Slot}",Number); }
            finally
            {
                process.Dispose();
                process = null;
            }
        }
    }
}
