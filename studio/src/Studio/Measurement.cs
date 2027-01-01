using System.Diagnostics;
using Scheduling;

namespace Studio;

// Re-encode the SAME immutable sources for each method. Exactly one worker pool
// is warmed up and kept for the whole experiment. Each slot reuses its own scratch
// directory, so the disk bound depends on the number of slots, not the batch size.
internal sealed class Measurement : IAsyncDisposable
{
    private readonly Storage storage;
    private readonly BatchHost host;
    private readonly BatchInfo info;
    private readonly Photo[] photos;
    private readonly WorkerSlot[] slots;
    private readonly string scratch;
    private readonly Action release;
    private readonly ILogger logger;
    private readonly CancellationTokenSource failure = new();
    private readonly Task<Completed>?[] flying;
    private readonly string[] folders;
    private readonly string[] originals;
    private readonly record struct Completed(Photo Source, Choice Choice, int Order, long Start, long End);

    public Measurement(Storage storage, BatchHost host, string batchId, string experimentId, ILogger logger)
    {
        this.storage = storage;
        this.host = host;
        this.logger = logger;
        scratch = Path.Combine(storage.Root, "scratch", experimentId);
        (info, photos, release) = host.ReserveForMeasurement(batchId);
        slots = Enumerable.Range(1, info.Settings.Workers).Select(i => new WorkerSlot(i, logger)).ToArray();
        flying = new Task<Completed>?[slots.Length];
        folders = slots.Select(s=>Path.Combine(scratch,s.Number.ToString())).ToArray();
        originals = photos.Select(p=>Path.Combine(storage.Folder(info.Id,p.Id),"source")).ToArray();
    }

    private async Task<Completed> Encode(WorkerSlot slot, Photo p, Stopwatch clock, CancellationToken token,
        Choice choice=default, int order=0, long start=0)
    {
        var job = new Render(folders[slot.Number-1], p, info.Settings.Recipe, info.Settings.Threads, originals[p.Id-1]);
        var result = await slot.Execute(job, token, failure.Token);
        var stop = clock.ElapsedMilliseconds;
        token.ThrowIfCancellationRequested();
        failure.Token.ThrowIfCancellationRequested();
        if (result.Error != null) throw new InvalidDataException($"Файл № {p.Id}. {result.Error}");
        if (!p.Outputs.SequenceEqual(result.Files))
            throw new InvalidDataException($"Результат для файла № {p.Id} отличается по размеру или SHA-256. Сравнение остановлено.");
        return new(p, choice, order, start, stop);
    }

    public async Task Warmup(CancellationToken token)
    {
        await host.RetireBatchPool(token);
        if (storage.Available < 512L * 1024 * 1024 + slots.Length * photos.Max(p => p.Outputs.Sum(o => o.Bytes)))
            throw new InvalidDataException("Для временных версий недостаточно места.");
        foreach (var folder in folders) Directory.CreateDirectory(folder);
        // Sequential warmup also respects the memory limit for very large sources.
        var smallest = photos.MinBy(x => x.Memory)!;
        foreach (var slot in slots)
            await Encode(slot, smallest, Stopwatch.StartNew(), token);
    }

    public async Task<RunResult> Run(string policy, int group, int intervalMs, Action<int> progress, CancellationToken token)
    {
        var queue = new ReadyQueue(policy);
        var trace = new Assignment[photos.Length];
        var stats = new Statistics(photos.Length);
        long reserved = 0;
        int issued = 0, admitted = 0;
        var awaited = new Task[slots.Length+1];
        Task? arrivalTimer = null;
        long wakeAt = -1;
        // The schedule is a fixed input to every real run. A worker waking up late
        // still owes the job its wait since the scheduled instant of admission.
        long Arrival(int index) => (long)(index / group) * intervalMs;
        void Admit(long now)
        {
            while (admitted < photos.Length && Arrival(admitted) <= now)
            {
                var p = photos[admitted];
                queue.Add(new(p.Id, Arrival(admitted), p.Prediction, p.Lower, p.Upper));
                admitted++;
            }
        }
        Admit(0);
        var clock = Stopwatch.StartNew();
        while (stats.Count < photos.Length)
        {
            token.ThrowIfCancellationRequested();
            foreach (var slot in slots)
            {
                if (flying[slot.Number-1] is not { IsCompleted:true } task) continue;
                var (p, pick, order, start, end) = await task;
                flying[slot.Number-1] = null;
                reserved -= p.Memory;
                long arrival = Arrival(p.Id - 1);
                stats.Add(arrival, start, end, p.Large, pick.Position, pick.ProtectedCount, pick.Length);
                trace[order - 1] = new(order, p.Id, slot.Number, start, end, arrival, pick.Length,
                    pick.Position, pick.Reason, pick.Score, p.Prediction, p.Lower, p.Upper, p.Large, pick.CandidateId, pick.ProtectedCount);
                progress(stats.Count);
            }
            foreach (var slot in slots)
            {
                if (flying[slot.Number-1] != null) continue;
                long now = clock.ElapsedMilliseconds;
                Admit(now);
                if (queue.Count == 0) break;
                var choice = queue.Peek(now);
                var p = photos[choice.Ticket.Id - 1];
                if (reserved + p.Memory > BatchHost.Budget) break;
                queue.Pop(choice);
                reserved += p.Memory;
                flying[slot.Number-1] = Encode(slot, p, clock, token, choice, ++issued, now);
            }
            int n=0;
            foreach (var task in flying) if (task != null) awaited[n++] = task;
            if (n == 0 && queue.Count != 0)
                throw new InvalidDataException("Размер снимка превышает бюджет обработки.");
            // At most one timer for the next arrival. Reuse it if a worker
            // finishes before that group, including when a memory cap binds.
            if (admitted < photos.Length && n < slots.Length)
            {
                var next = Arrival(admitted);
                var gap = next - clock.ElapsedMilliseconds;
                if (gap <= 0) continue;
                if (next != wakeAt || arrivalTimer == null || arrivalTimer.IsCompleted)
                {
                    wakeAt = next;
                    arrivalTimer = Task.Delay((int)gap, token);
                }
                awaited[n++] = arrivalTimer;
            }
            if (n == 1) await awaited[0];
            else if (n > 1) await Task.WhenAny(awaited.AsSpan(0,n));
        }
        return new(stats.Finish(), trace.ToList(), clock.Elapsed.TotalMilliseconds);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            failure.Cancel();
            try { await Task.WhenAll(flying.OfType<Task>()); } catch (Exception ex) { logger.LogDebug(ex, "Stopping test workers"); }
            foreach (var slot in slots) slot.Dispose();
            failure.Dispose();
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
        }
        finally { release(); }
    }
}
