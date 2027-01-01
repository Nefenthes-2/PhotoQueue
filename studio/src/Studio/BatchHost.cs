using System.Diagnostics;
using System.Threading.Channels;
using Scheduling;

namespace Studio;

internal sealed partial class BatchHost : BackgroundService
{
    public const long Budget = 1536L * 1024 * 1024;
    private readonly Lock gate = new();
    private readonly Storage storage;
    private readonly DateTimeOffset sessionStarted = DateTimeOffset.UtcNow;
    private readonly Dictionary<string, Batch> batches = new();
    private readonly WorkerSlot[] slots;
    private readonly ILogger<BatchHost> logger;
    private readonly Channel<bool> wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private readonly SemaphoreSlim transfers = new(6);
    private long incoming;
    private Batch? current;
    private bool measuring;

    public BatchHost(Storage storage, ILogger<BatchHost> logger)
    {
        this.storage = storage;
        this.logger = logger;
        slots = Enumerable.Range(1, 8).Select(i => new WorkerSlot(i, logger)).ToArray();
        foreach (var (info, photos, monitor, forecast) in storage.Load())
        {
            var history = info.ReferenceBatch is string prior && batches.TryGetValue(prior, out var previous)
                ? previous.Files : null;
            batches.Add(info.Id, new(storage, info, photos, monitor, forecast, history));
        }
    }

    public Overview Create(CreateBatch request)
    {
        request.Validate();
        lock (gate)
        {
            if (staging) throw new InvalidOperationException("Идёт проверка демонстрационного набора.");
            if (measuring) throw new InvalidOperationException("Сначала завершите замер на файлах в разделе экспериментов.");
            if (batches.Values.Count(b => !b.Terminal) >= 5)
                throw new InvalidOperationException("Сначала завершите или отмените одну из пяти активных партий.");
            string id = Guid.NewGuid().ToString("N");
            var created = DateTimeOffset.UtcNow;
            var title = string.IsNullOrWhiteSpace(request.Title) ? $"Партия {created.ToLocalTime():dd.MM · HH:mm}" : request.Title.Trim();
            Forecast? forecast = null;
            if (request.Settings.Learn)
            {
                forecast = batches.Values.Where(b => b.Terminal && !b.Info.Recovered &&
                        b.Info.Seed.HasValue == request.Seed.HasValue && b.Files.All(x => x.State == "done") &&
                        Forecast.Compatible(b.Info.Settings, request.Settings))
                    .OrderByDescending(b => b.Info.Created).Select(b => Forecast.Train(b.Info, b.Files))
                    .FirstOrDefault(f => f != null);
            }
            // The operational predictor can use smaller batches than the
            // separately calibrated, held-out regression. Never mix generated
            // inputs with imports or select an unfinished or recovered batch.
            Batch? previous = request.Settings.Adaptive && forecast == null
                ? batches.Values.Where(b => b.Terminal && !b.Info.Recovered &&
                    b.Info.Seed.HasValue == request.Seed.HasValue && b.Info.Created < created &&
                    b.Files.Length >= request.Settings.Workers + 4 && b.Files.All(p => p.State == "done") &&
                    b.Info.Settings.Recipe.Watermark == request.Settings.Recipe.Watermark &&
                    Forecast.Compatible(b.Info.Settings,request.Settings)).MaxBy(b=>b.Info.Created)
                : null;
            // An earlier session may have run under a different CPU or disk load.
            // Never hand the queue its absolute times before validating the rate.
            bool verify = previous != null && (previous.Info.Created < sessionStarted ||
                previous.Info.TimingMode == null || (created-previous.Info.Created).TotalMilliseconds -
                previous.Overview().Elapsed > 60000 ||
                slots.Take(Math.Min(request.Files.Length,request.Settings.Workers)).Any(s=>s.Cold));
            var info = new BatchInfo(id, title, created, request.Settings, request.Seed, request.Pattern,
                Training: forecast?.Training, ReferenceBatch: previous?.Info.Id,
                TimingMode: request.Settings.Adaptive ? "adaptive" : "fixed", VerifyReference: verify);
            var files = request.Files.Select((s, i) => new Photo(i + 1, s.Name, s.Bytes)).ToArray();
            var batch = new Batch(storage, info, files, model: forecast, previous:previous?.Files);
            batches.Add(id, batch);
            if (request.Settings.Adaptive && batches.Values.All(b => b == batch || b.Terminal) && slots.All(s=>!s.Busy))
                PrepareWorkers(batch);
            return batch.Overview();
        }
    }

    // During upload each cold worker primes its codecs on one 80x60 synthetic
    // image. Keep this preparation visible in the batch clock and record it.
    private void PrepareWorkers(Batch batch)
    {
        var cold = slots.Take(Math.Min(batch.Files.Length,batch.Info.Settings.Workers)).Where(s=>s.Cold).ToArray();
        if (cold.Length == 0) return;
        long start = Stopwatch.GetTimestamp();
        async Task PrepareAll()
        {
            await Task.WhenAll(cold.Select(s=>Task.Run(s.Prepare)));
            lock (gate)
            {
                if (batches.ContainsKey(batch.Info.Id))
                    batch.Prepared((long)Math.Ceiling(Stopwatch.GetElapsedTime(start).TotalMilliseconds));
            }
        }
        var preparing = PrepareAll();
        foreach (var slot in cold) slot.Active = preparing;
        _ = preparing.ContinueWith(_ => wake.Writer.TryWrite(true), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    public Overview[] List()
    {
        lock (gate) return batches.Values.OrderByDescending(b => b.Info.Created).Select(b => b.Overview()).ToArray();
    }
    private Batch Find(string id) => batches.TryGetValue(id, out var b) ? b
        : throw new KeyNotFoundException("Партия не найдена.");
    public BatchView View(string id, int page, int size, string? state, string? search, bool ordered)
    {
        lock (gate) return Find(id).View(Math.Clamp(page, 0, 2000), Math.Clamp(size, 1, 200), state, search, ordered);
    }
    public long Revision(string id) { lock (gate) return Find(id).Version; }
    public Photo PhotoAt(string id, int file) { lock (gate) return Find(id).FileAt(file); }
    public Photo[] Files(string id) { lock (gate) return Find(id).Files.ToArray(); }
    public (Sample[]? Data, int[]? FileIds, BatchInfo Info, int Count) ExperimentInputs(string id, bool measure)
    {
        lock (gate)
        {
            var b = Find(id);
            if (!b.Terminal || b.Files.Any(p=>p.State!="done"))
                throw new InvalidOperationException("Нужна завершённая партия без ошибок.");
            // A physical run never consumes a simulated trace or service times.
            if (measure) return (null,null,b.Info,b.Files.Length);
            return (b.Replay(),b.Files.OrderBy(p=>p.Sequence).Select(p=>p.Id).ToArray(),b.Info,b.Files.Length);
        }
    }

    public (BatchInfo Info, Photo[] Files, Action Release) ReserveForMeasurement(string id)
    {
        lock (gate)
        {
            var b = Find(id);
            if (measuring || staging || batches.Values.Any(x => !x.Terminal))
                throw new InvalidOperationException("Сначала завершите активные партии, чтобы не смешивать нагрузки.");
            if (b.Files.Any(p => p.State != "done"))
                throw new InvalidOperationException("Выберите партию без ошибок.");
            var snapshot = Acquire(id);
            measuring = true;
            return (b.Info, snapshot.Files, () =>
            {
                lock (gate)
                {
                    snapshot.Release();
                    measuring = false;
                }
            });
        }
    }

    // Reservation blocks new batches. A cold start or the last worker callback
    // can still be unwinding. Wait outside the host lock, then retire the
    // ordinary pool before the dedicated, identically warmed pool starts.
    internal async Task RetireBatchPool(CancellationToken token)
    {
        Task[] pending;
        lock (gate)
        {
            if (!measuring) throw new InvalidOperationException("Сначала зарезервируйте партию.");
            pending = slots.Select(s => s.Active).OfType<Task>().Distinct().ToArray();
        }
        await Task.WhenAll(pending).WaitAsync(token);
        foreach (var slot in slots) slot.Dispose();
    }

    public Overview Control(string id, string action)
    {
        lock (gate)
        {
            var b = Find(id);
            b.Control(action);
            wake.Writer.TryWrite(true);
            return b.Overview();
        }
    }

    public void Skip(string id, int file)
    {
        lock (gate)
        {
            var b = Find(id);
            if (b.Uploading.Contains(file)) throw new InvalidOperationException("Сейчас идёт передача.");
            b.Fail(file, "Клиент не смог отправить файл.");
            wake.Writer.TryWrite(true);
        }
    }

    public void Delete(string id)
    {
        lock (gate)
        {
            var b = Find(id);
            if (!b.Terminal || b.Uploading.Count > 0 || b.Readers > 0)
                throw new InvalidOperationException("Дождитесь завершения обработки и скачивания или отмените партию.");
            var folder = storage.Folder(id);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            storage.Delete(id, false);
            batches.Remove(id);
            b.Cancellation.Dispose();
        }
    }

    public (Photo[] Files, Action Release) Acquire(string id)
    {
        lock (gate)
        {
            var b = Find(id);
            b.Readers++;
            return (b.Files.ToArray(), () => { lock (gate) b.Readers--; });
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        try
        {
            var dispatch = Dispatch(lifetime.Token);
            var observe = Observe(lifetime.Token);
            // A fault in either loop must surface even when the other loop is idle.
            await Task.WhenAny(dispatch,observe);
            lifetime.Cancel();
            await Task.WhenAll(dispatch,observe);
        }
        finally
        {
            try { await Task.WhenAll(slots.Select(s => s.Active ?? Task.CompletedTask)); }
            finally { foreach (var slot in slots) slot.Dispose(); }
        }
    }

    private async Task Dispatch(CancellationToken stopping)
    {
        while (await wake.Reader.WaitToReadAsync(stopping))
        {
            wake.Reader.TryRead(out _);
            lock (gate)
            {
                // A batch owns the pool while it has runnable or in-flight work.
                // A client with a stalled transfer cannot block another batch indefinitely.
                if (current == null || current.Running == 0 && !current.Eligible)
                    current = batches.Values.Where(b => b.Eligible).MinBy(b => b.Info.Created);
                if (current is not { Eligible: true } b) continue;
                foreach (var slot in slots.Take(Math.Min(b.Files.Length,b.Info.Settings.Workers)))
                {
                    if (slot.Busy || !b.Eligible) continue;
                    var p = b.Take(slot.Number, Budget - b.Reserved, slot.Cold);
                    if (p == null) break;
                    slot.Active = Task.Run(() => RunPhoto(b, p, slot, stopping));
                    _ = slot.Active.ContinueWith(_ => wake.Writer.TryWrite(true), CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                }
            }
        }
    }

    private async Task RunPhoto(Batch batch, Photo p, WorkerSlot worker, CancellationToken stopping)
    {
        var settings = batch.Info.Settings;
        var job = new Render(storage.Folder(batch.Info.Id, p.Id), p, settings.Recipe, settings.Threads);
        var result = await worker.Execute(job, batch.Cancellation.Token, stopping);
        lock (gate)
        {
            if (stopping.IsCancellationRequested) return; // resume this photo from disk on next start
            batch.Finish(p, result);
        }
    }

    private async Task Observe(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        using var self = Process.GetCurrentProcess();
        var serverCpu = new CpuCounter();
        serverCpu.Read(self.TotalProcessorTime.TotalMilliseconds);
        long lastBytes = 0, last = Stopwatch.GetTimestamp();
        while (await timer.WaitForNextTickAsync(token))
        {
            bool measuringBatches;
            lock (gate)
            {
                // Laboratory measurements own their own pool. Do not sample,
                // retire or attribute its activity to unrelated batch graphs.
                if (measuring) { last=0; continue; }
                foreach (var slot in slots) slot.RetireIfIdle();
                measuringBatches = last!=0 && batches.Values.Any(b => !b.Terminal && !b.Info.Paused);
            }
            self.Refresh();
            double cpu = serverCpu.Read(self.TotalProcessorTime.TotalMilliseconds);
            long memory = measuringBatches ? self.WorkingSet64 : 0;
            int threads = measuringBatches ? self.Threads.Count : 0;
            foreach (var slot in slots)
            {
                var resources = slot.ReadResources(measuringBatches);
                cpu += resources.CpuDelta;
                threads += resources.Threads;
                memory += resources.Bytes;
            }
            long now = Stopwatch.GetTimestamp();
            long bytes = Interlocked.Read(ref incoming);
            if (measuringBatches) lock (gate)
            {
                double elapsed = Stopwatch.GetElapsedTime(last,now).TotalMilliseconds;
                double percent = Math.Clamp(cpu * 100 / elapsed / Environment.ProcessorCount, 0, 100);
                foreach (var b in batches.Values.Where(x => !x.Terminal && !x.Info.Paused))
                    b.Record(new(b.Now, percent, memory, threads, b.Running, b.Waiting, (long)((bytes - lastBytes) * 1000 / elapsed)));
            }
            lastBytes = bytes;
            last = now;
        }
    }
}
