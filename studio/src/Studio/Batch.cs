using System.Diagnostics;
using Scheduling;

namespace Studio;

// All mutations are serialized by the host. File transfers, native codecs and
// downloads run outside that critical section. Snapshots contain immutable photos.
internal sealed class Batch
{
    private readonly Storage storage;
    private readonly Stopwatch clock;
    private readonly long offset;
    private readonly ReadyQueue waiting;
    private readonly Dictionary<int, int> bySequence = [];
    private readonly Queue<ResourcePoint> monitor;
    private int accepted, issued;
    private Measurements? finishedStats;
    private ForecastCheck? forecastCheck;
    private readonly Forecast? forecast;
    private readonly AdaptiveForecast? adaptive;

    public BatchInfo Info { get; private set; }
    public Photo[] Files { get; }
    public HashSet<int> Uploading { get; } = [];
    public CancellationTokenSource Cancellation { get; } = new();
    public int Readers { get; set; }
    public long Reserved { get; private set; }
    public long Now => offset + clock.ElapsedMilliseconds;
    public long Version { get; private set; } = 1;
    public int Running { get; private set; }
    public int Waiting => waiting.Count;
    public bool Terminal => Files.All(x => x.Terminal);
    public bool Eligible => !Info.Paused && !Info.Cancelled && Waiting > 0 &&
        (!Info.Settings.Collect || Files.All(x => x.Terminal || x.Ready.HasValue));
    public int Transfers => Files.Count(x => x.State is "pending" or "uploading");

    public Batch(Storage storage, BatchInfo info, Photo[] files, ResourcePoint[]? stats = null, Forecast? model = null,
        IEnumerable<Photo>? previous = null, Stopwatch? started = null)
    {
        clock = started ?? Stopwatch.StartNew();
        this.storage = storage;
        forecast = model;
        Info = info;
        Files = files;
        if (info.Settings.Adaptive && !Terminal)
        {
            adaptive = new(info.Settings.Recipe, previous, info.VerifyReference || stats != null);
            foreach (var done in files.Where(p=>p.State=="done").OrderBy(p=>p.End)) adaptive.Observe(done);
        }
        monitor = new(stats ?? []);
        waiting = new(info.Settings.Policy);
        offset = stats == null ? 0 : Math.Max((long)(DateTimeOffset.UtcNow - Info.Created).TotalMilliseconds,
            Files.Max(p => p.End ?? p.Start ?? p.Ready ?? p.LastByte ?? 0));
        if (stats == null)
        {
            if (info.SampleDigest != null)
            {
                if (!info.Settings.Collect || info.Settings.Adaptive || info.Settings.Learn ||
                    files.Length != Showcase.Count || info.SampleDigest != Showcase.Digest)
                    throw new InvalidDataException("Проверьте параметры демонстрационного набора.");
                for (int i=0;i<files.Length;i++)
                {
                    var p = files[i];
                    files[i] = Describe(p,new Header(p.Format!,p.Width,p.Height));
                }
                ReleaseCollected();
            }
            storage.Save(info, files, forecast: model);
            return;
        }
        accepted = Files.Max(x => x.Sequence);
        issued = Files.Max(x => x.Order);
        if (Terminal) return;
        Info = Info with { Paused = true, Recovered = true };
        foreach (var p in Files)
        {
            string dir = storage.Folder(info.Id, p.Id);
            if (p.State == "running")
                Files[p.Id - 1] = p with { State = "queued", Start = null, Order = 0, Worker = 0, Reason = null, Dispatch = null, Times = null };
            if (p.State == "uploading")
            {
                string partial = Path.Combine(dir, "part");
                long bytes = File.Exists(partial) ? new FileInfo(partial).Length : 0;
                Files[p.Id - 1] = p with { Received = bytes >= p.Bytes ? 0 : bytes };
            }
        }
        foreach (var p in Files.Where(p => p.State == "queued" && p.Ready.HasValue).OrderBy(p => p.Sequence)) Enqueue(p);
        storage.Save(Info, Files);
    }

    public Photo FileAt(int id) => id > 0 && id <= Files.Length ? Files[id - 1]
        : throw new KeyNotFoundException("Файл не найден.");

    public void Prepared(long duration)
    {
        Info = Info with { WarmupMs = duration };
        storage.Save(Info, []);
        Version++;
    }

    private void Enqueue(Photo p)
    {
        waiting.Add(p.Ticket);
        bySequence[p.Sequence] = p.Id;
    }

    private void ReleaseCollected()
    {
        long release = Now;
        foreach (var item in Files.Where(x => x.State == "queued"))
        {
            var ready = item with { Ready = release, Sequence = ++accepted };
            Files[item.Id - 1] = ready;
            Enqueue(ready);
        }
    }

    private void Commit(Photo p)
    {
        Files[p.Id - 1] = p;
        // The optional barrier is an explicit admission rule. All files become
        // eligible at the same instant, in manifest order, after the last upload.
        // Keep the earlier validation timestamps for end-to-end measurements.
        if (Info.Settings.Collect && accepted == 0 && Transfers == 0 && Files.Any(x => x.State == "queued"))
        {
            ReleaseCollected();
            storage.Save(Info, Files);
        }
        else storage.Save(Info, [p], Terminal ? monitor.ToArray() : null);
        Version++;
    }

    public void Control(string action)
    {
        if (Terminal) throw new InvalidOperationException("Партия уже завершена.");
        if (Info.Cancelled) throw new InvalidOperationException("Выполняется остановка.");
        switch (action)
        {
            case "resume": Info = Info with { Paused = false }; break;
            case "pause": Info = Info with { Paused = true }; break;
            case "cancel":
                Info = Info with { Cancelled = true, Paused = false };
                Cancellation.Cancel();
                foreach (var p in Files)
                    if (!p.Terminal && p.State != "running")
                        Files[p.Id - 1] = p with { State = "cancelled", End = Now };
                break;
            default: throw new ArgumentException("Неизвестное действие.");
        }
        storage.Save(Info, Files, monitor.ToArray());
        Version++;
    }

    public void Fail(int id, string message)
    {
        var p = FileAt(id);
        if (!p.Terminal && p.State is "pending" or "uploading")
            Commit(p with { State = "failed", Error = message, End = Now });
    }

    public void BeginTransfer(Photo p, long size, string digest)
    {
        if (size is < 1 or > CreateBatch.FileLimit || (p.Bytes > 0 && size != p.Bytes) ||
            !IsDigest(digest) || (p.Sha256 != null && p.Sha256 != digest))
            throw new ArgumentException("Размер или SHA-256 не совпадает с заявленным файлом.");
        if (p.Bytes == 0 && Files.Sum(f => f.Bytes) + size > CreateBatch.BatchLimit)
            throw new ArgumentException("Превышен лимит исходников партии.");
        if (p.State == "pending")
            Commit(p with { State = "uploading", Bytes = size, Sha256 = digest });
    }

    public static bool IsDigest(string? hash) => hash is { Length: 64 } && hash.All(Uri.IsHexDigit);

    public void Received(int id, long offset, long length, long firstByte, long lastByte, Header? input)
    {
        var p = FileAt(id);
        if (p.Terminal) return;
        var updated = p with
        {
            Received = offset + length, Transferred = p.Transferred + length, FirstByte = p.FirstByte ?? firstByte,
            LastByte = lastByte
        };
        if (input is { } h)
        {
            updated = Describe(updated,h);
            if (!Info.Settings.Collect) Enqueue(updated);
        }
        Commit(updated);
    }

    private Photo Describe(Photo updated, Header h)
    {
        var estimate = Predictor.Estimate(h, Info.Settings.Recipe, updated.Bytes);
        var (predicted, factor, learned) = forecast?.Predict(h, updated.Bytes, estimate.Prediction, updated.Sha256!)
            ?? (estimate.Prediction, 2.2, false);
        updated = updated with
        {
            Width = h.Width, Height = h.Height, Format = h.Format, Validated = updated.Validated ?? Now,
            Ready = Info.Settings.Collect ? null : Now, State = "queued",
            Sequence = Info.Settings.Collect ? 0 : ++accepted, Prediction = predicted, Calibrated = learned,
            Lower = predicted / factor, Upper = predicted * factor,
            Memory = estimate.Reservation
        };
        if (adaptive != null)
        {
            updated = updated with { BasePrediction = estimate.Prediction };
            var (reference,source) = adaptive.Reference(updated);
            updated = updated with { ReferencePrediction = reference, ReferenceSource = source };
            var admission = adaptive.Estimate(updated, updated.Validated!.Value);
            // A separately calibrated regression retains its calibration
            // interval. Operational nearest-neighbour estimates keep the
            // conservative baseline factor; no confidence level is implied.
            double frozen = learned ? predicted : admission.Ms;
            updated = updated with { Prediction = frozen, Lower = frozen / factor, Upper = frozen * factor,
                AdmissionSource = admission.Source };
        }
        return updated;
    }

    public Photo? Take(int worker, long budget, bool cold = false)
    {
        long now = Now;
        var stamp = Stopwatch.GetTimestamp();
        var pick = waiting.Peek(now);
        var p = FileAt(bySequence[pick.Ticket.Id]);
        // Do not skip a selected large image to fill an idle slot.
        if (p.Memory > budget) return null;
        waiting.Pop(pick);
        double us = Stopwatch.GetElapsedTime(stamp).TotalMicroseconds;
        var selected = p with
        {
            State = "running", Start = now, Order = ++issued, Rank = pick.Score, Position = pick.Position,
            Queue = pick.Length, Candidate = bySequence[pick.CandidateId], Reason = pick.Reason,
            Group = pick.ProtectedCount, Worker = worker, DecisionUs = us,
            Dispatch = adaptive?.Estimate(p,now,cold)
        };
        Running++;
        Reserved += p.Memory;
        Commit(selected);
        return selected;
    }

    public void Finish(Photo p, Rendered result)
    {
        Reserved -= p.Memory;
        Running--;
        var state = Info.Cancelled ? "cancelled" : result.Error != null ? "failed" : "done";
        var completed = p with { State = state, End = Now, Error = Info.Cancelled ? null : result.Error,
            Times = result.Times, Outputs = state == "done" ? result.Files : [] };
        adaptive?.Observe(completed);
        Commit(completed);
    }

    public void Record(ResourcePoint point)
    {
        monitor.Enqueue(point);
        if (monitor.Count > 180) monitor.Dequeue();
        Version++;
    }

    public Overview Overview()
    {
        int ready = 0, done = 0, failed = 0, cancelled = 0, queued = 0;
        long bytes = 0, received = 0, output = 0, last = 0;
        List<int> cover = [];
        foreach (var p in Files)
        {
            bytes += p.Bytes;
            received += p.Received;
            if (p.Validated.HasValue || p.Ready.HasValue) ready++;
            if (p.End.HasValue) last = Math.Max(last, p.End.Value);
            switch (p.State)
            {
                case "done":
                    done++;
                    if (cover.Count < 3) cover.Add(p.Id);
                    foreach (var o in p.Outputs) output += o.Bytes;
                    break;
                case "failed": failed++; break;
                case "cancelled": cancelled++; break;
                case "queued": queued++; break;
            }
        }
        bool complete = done + failed + cancelled == Files.Length;
        string state = complete ? Info.Cancelled ? "cancelled" : failed > 0 ? "errors" : "done"
            : Info.Cancelled ? "stopping" : Info.Paused ? "paused"
            : Running > 0 ? "running" : Transfers > 0 ? "uploading" : "queued";
        return new(Info, state, Files.Length, ready, done, failed, cancelled, Running, queued, received, bytes, output,
            complete ? last : Now, cover.ToArray());
    }

    public BatchView View(int page, int size, string? state, string? search, bool ordered)
    {
        var summary = Overview();
        IEnumerable<Photo> query = Files;
        if (!string.IsNullOrEmpty(state))
            query = state == "pending" ? query.Where(p => p.State is "pending" or "uploading")
                : query.Where(p => p.State == state);
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(p => p.Name.Contains(search, StringComparison.OrdinalIgnoreCase));
        if (ordered) query = query.OrderBy(p => p.Order == 0 ? int.MaxValue : p.Order);
        var filtered = query.ToArray();
        if (Terminal && summary.Done > 0 && finishedStats == null)
        {
            var stats = new Statistics(summary.Done);
            var completed = Files.Where(x => x.State == "done").ToArray();
            foreach (var p in completed)
                stats.Add(p.Ready!.Value, p.Start!.Value, p.End!.Value, p.Large, p.Position, p.Group, p.Queue);
            finishedStats = stats.Finish();
            static long Actual(Photo p) => p.End!.Value - p.Start!.Value;
            forecastCheck = new(completed.Average(p => Math.Abs(Actual(p) - p.Prediction)),
                100d * completed.Count(p => Actual(p) >= p.Lower && Actual(p) <= p.Upper) / completed.Length,
                completed.Count(p => p.Calibrated), completed.Average(p => p.DecisionUs),
                completed.Average(Actual), completed.Average(p => p.End!.Value - (p.Validated ?? p.Ready!.Value)));
        }
        return new(summary, filtered.Length, filtered.Skip(page * size).Take(size).ToArray(),
            Files.Where(x => x.State == "running").OrderBy(x => x.Worker).ToArray(),
            Files.Where(x => x.Start.HasValue).OrderByDescending(x => x.Order).Take(100).Reverse().ToArray(),
            monitor.ToArray(), Reserved, finishedStats, Version, forecastCheck);
    }

    public Sample[] Replay()
    {
        if (!Terminal || Files.Any(x => x.State != "done"))
            throw new InvalidOperationException("Нужна завершённая партия без ошибок.");
        long first = Files.Min(p => p.Ready!.Value);
        return Files.OrderBy(p => p.Sequence).Select(p => new Sample(p.Ticket with { Arrival = p.Ready!.Value - first },
            checked((int)(p.End!.Value - p.Start!.Value)), p.Large)).ToArray();
    }
}
