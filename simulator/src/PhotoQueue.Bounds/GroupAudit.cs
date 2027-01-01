using PhotoQueue.Core;

namespace PhotoQueue.Bounds;

/// <summary>Только для независимой проверки. Вызывается после решения планировщика.</summary>
public sealed record Journal(int Seed, TextWriter Members, TextWriter Groups);

public sealed class GroupAudit
{
    public int Count, Changed, Wins, Losses, Ties, Covered;
    public long Gain;
    public bool Active { get; private set; }
    private long opened, actualWait, fifoWait;
    private int size, moves;
    private bool covered;

    internal void Start(ReadOnlySpan<Pending> pool, long now, long residual, OtherWorker other,
        Job[] data, Journal? trace)
    {
        if (Active) throw new InvalidDataException("Предыдущая группа не закрыта.");
        Count++;
        Active = true;
        opened = now;
        actualWait = 0;
        size = pool.Length;
        moves = 0;
        covered = true;
        var fifo = new Schedule(0, 0, residual);
        for (int i = 0; i < pool.Length; i++)
        {
            Pending task = pool[i];
            long service = data[task.Id - 1].ServiceMs;
            fifo = fifo.Push(service);
            if (trace != null)
                trace.Members.WriteLine(string.Join(",", trace.Seed, Count, i, task.Id, service,
                    task.LowerMs, task.UpperMs, other.Running?.LowerMs ?? 0, other.ElapsedMs, residual));
        }
        fifoWait = checked((long)fifo.Wait);
    }

    internal void Append(ReadOnlySpan<Pending> pool, long now, long residual, OtherWorker other,
        Job[] data, bool accepted, Journal? trace)
    {
        if (!Active) throw new InvalidDataException("Группа не открыта.");
        actualWait += now - opened;
        if (accepted)
        {
            moves++;
            var a = pool[0];
            var b = pool[1];
            long p = data[a.Id - 1].ServiceMs, q = data[b.Id - 1].ServiceMs;
            // Именно эти оценки использованы при принятом обмене A и B.
            covered &= a.LowerMs <= p && p <= a.UpperMs && q <= b.UpperMs && residual >= other.Low;
        }
        if (pool.Length > 1) return;
        Active = false;
        long diff = fifoWait - actualWait;
        if (trace != null)
            trace.Groups.WriteLine(string.Join(",", trace.Seed, Count, size, moves, covered ? 1 : 0,
                fifoWait, actualWait));
        if (moves == 0)
        {
            if (diff != 0) throw new InvalidDataException("Изменение без перестановки.");
            return;
        }

        Changed++;
        Gain += diff;
        if (covered) Covered++;
        if (diff > 0) Wins++;
        else if (diff < 0) Losses++;
        else Ties++;
        if (covered && diff <= 0)
            throw new InvalidDataException("Нет выигрыша у группы с соблюдёнными оценками.");
    }
}
