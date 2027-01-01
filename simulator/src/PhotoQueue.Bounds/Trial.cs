using System.Runtime.InteropServices;
using PhotoQueue.Core;

namespace PhotoQueue.Bounds;

public enum Variant { Fifo, Literal, Spjf, GroupLiteral, Equal, Coupled, Pair, PairEqual }

public readonly record struct Outcome(long Sum, long P99, long End, int Moves);

public sealed class Diagnostics
{
    public int Openings, Attempts, Expired, Nominal, EligibleEqual, EligibleCoupled, Moves;
    public int PositiveWait, PositiveScore, EqualStates, Covered, MissedScore;
    public double SumWaitGain, SumPenalty;
    public GroupAudit Groups { get; } = new();

    // Данные о факте открываются только ПОСЛЕ необратимого выбора варианта.
    internal void Record(ReadOnlySpan<Pending> pool, Assessment choice, bool accepted,
        Job[] data, long residual, OtherWorker other, int horizon)
    {
        Openings++;
        int j = choice.Position;
        if (j == 0) return;
        Attempts++;
        if (choice.Expired) Expired++;
        if (choice.LiteralScore > 0) Nominal++;
        if (choice.MovesEqual) EligibleEqual++;
        if (choice.MovesCoupled) EligibleCoupled++;
        if (!accepted) return;
        Moves++;

        bool covered = !other.Expired && residual >= other.Low && residual <= other.High;
        var f = new Schedule(0, 0, residual);
        var p = f.Push(data[pool[j].Id - 1].ServiceMs);
        for (int i = 0; i < pool.Length; i++)
        {
            Pending task = pool[i];
            long service = data[task.Id - 1].ServiceMs;
            covered &= task.LowerMs <= service && service <= task.UpperMs;
            f = f.Push(service);
            if (i != j) p = p.Push(service);
        }
        double gain = f.Wait - p.Wait, cost = f.Penalty(p, horizon);
        bool same = f.First == p.First && f.Second == p.Second;
        if (gain > 0) PositiveWait++;
        if (gain > cost) PositiveScore++;
        if (same) EqualStates++;
        SumWaitGain += gain;
        SumPenalty += cost;

        if (covered)
        {
            Covered++;
            if (gain <= cost || choice.MovesEqual && !same ||
                choice.CoupledLower is double lower && gain - cost + 1e-8 < lower)
                throw new InvalidDataException("Нарушена оценка при полном покрытии.");
        }
        else if (gain <= cost) MissedScore++;
    }
}

internal readonly record struct Launch(int Id, long Start, int Worker, int Position, int Protected);

/// <summary>Два исполнителя. Правила Pair и PairEqual принимают новое решение после каждого запуска.</summary>
public static class Trial
{
    public static Outcome Run(Job[] data, Variant variant, long threshold, int horizon,
        Diagnostics metrics, IReadOnlyList<Dispatch>? reference = null, Journal? journal = null)
        => Execute(data, variant, threshold, horizon, metrics, reference, journal);

    internal static Outcome Execute(Job[] data, Variant variant, long threshold, int horizon,
        Diagnostics metrics, IReadOnlyList<Dispatch>? reference = null, Journal? journal = null,
        List<Launch>? trace = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(threshold);
        ArgumentOutOfRangeException.ThrowIfNegative(horizon);
        if (!Enum.IsDefined(variant)) throw new ArgumentOutOfRangeException(nameof(variant));
        // Вход имеет порядок генератора. Id служит индексом только для сверки и исполнения.
        for (int i = 0; i < data.Length; i++)
            if (data[i].Request.Id != i + 1 ||
                i > 0 && data[i - 1].Request.ArrivalMs > data[i].Request.ArrivalMs)
                throw new ArgumentException("Ожидался порядок генератора.", nameof(data));

        long[] end = [0, 0];
        long[] start = [0, 0];
        var running = new Pending?[2];
        var waiting = new List<Pending>();
        var large = new List<long>();
        long total = 0;
        int next = 0, locked = 0;
        bool pair = variant is Variant.Pair or Variant.PairEqual;
        for (int step = 0; step < data.Length; step++)
        {
            // Если после простоя одновременно доступны оба исполнителя,
            // второе назначение не может оказаться раньше поступления группы.
            long firstArrival = waiting.Count == 0 ? data[next].Request.ArrivalMs : waiting[0].ArrivalMs;
            long now = Math.Max(Math.Min(end[0], end[1]), firstArrival);
            while (next < data.Length && data[next].Request.ArrivalMs <= now)
                waiting.Add(data[next++].Request);
            int w = end[0] <= now ? 0 : 1;
            int pick = 0, protectedCount = 0;
            bool fullQueue = variant is Variant.Fifo or Variant.Literal;
            if (locked > 0 && !pair) protectedCount = locked--;
            else if (!fullQueue && locked == 0 && now - waiting[0].ArrivalMs < threshold)
                pick = Scheduler.Choose(waiting, now, Policy.Spjf).Index;
            else
            {
                int n = waiting.Count;
                bool open = locked == 0;
                if (!fullQueue && open)
                {
                    n = 1;
                    while (n < waiting.Count && now - waiting[n].ArrivalMs >= threshold) n++;
                    locked = n;
                }
                if (!fullQueue) protectedCount = n = locked--;
                // Наблюдается только факт занятости соседа. Остаток оценивается по
                // его исходному интервалу и времени, прошедшему с начала обработки.
                OtherWorker other = end[1-w] <= now ? default : new(running[1-w], now - start[1-w]);
                ReadOnlySpan<Pending> pool = CollectionsMarshal.AsSpan(waiting)[..n];
                var score = pair ? BoundedMove.AssessPair(pool, other) : BoundedMove.Assess(pool, other, horizon);
                bool accept = variant switch
                {
                    Variant.Literal or Variant.GroupLiteral => score.MovesLiteral,
                    Variant.Equal or Variant.PairEqual => score.MovesEqual,
                    Variant.Coupled or Variant.Pair => score.MovesCoupled,
                    _ => false
                };
                if (accept) pick = score.Position;
                long residual = Math.Max(0, end[1-w] - now);
                if (pair)
                {
                    if (open) metrics.Groups.Start(pool, now, residual, other, data, journal);
                    metrics.Groups.Append(pool, now, residual, other, data, accept, journal);
                    if (n >= 2) metrics.Record(pool[..2], score, accept, data, residual, other, n - 2);
                }
                else metrics.Record(pool, score, accept, data, residual, other, horizon);
            }
            var item = waiting[pick];
            trace?.Add(new(item.Id, now, w + 1, pick, protectedCount));
            waiting.RemoveAt(pick);
            Job job = data[item.Id - 1];
            running[w] = item;
            start[w] = now;
            end[w] = checked(now + job.ServiceMs);
            total = checked(total + (end[w] - item.ArrivalMs));
            if (job.IsLarge) large.Add(now - item.ArrivalMs);
            if (reference is not null)
            {
                var d = reference[step];
                if (d.Worker != w + 1 || d.StartMs != now || d.Job != job)
                    throw new InvalidDataException($"Расхождение с основным симулятором на шаге {step}.");
            }
        }
        if (locked != 0 || data.Length == 0 || large.Count == 0 || metrics.Groups.Active)
            throw new InvalidDataException("Неполный поток.");
        large.Sort();
        return new(total, large[(int)Math.Ceiling(large.Count * 0.99) - 1], end.Max(), metrics.Moves);
    }
}
