using PhotoQueue.Core;

namespace PhotoQueue.Bounds;

/// <summary>О втором исполнителе известны только занятость, исходный прогноз и прошедшее время.</summary>
public readonly record struct OtherWorker(Pending? Running, long ElapsedMs)
{
    public double Low => Running is null ? 0 : Math.Max(0, Running.LowerMs - ElapsedMs);
    public double High => Running is null ? 0 : Math.Max(0, Running.UpperMs - ElapsedMs);
    public bool Expired => Running is not null && Running.UpperMs <= ElapsedMs;
}

/// <summary>Полные данные для проверки двух порядков на двух исполнителях.</summary>
public readonly record struct Schedule(double Wait, double First, double Second)
{
    public Schedule Push(double work)
    {
        double end = First + work;
        return new(Wait + First, Math.Min(end, Second), Math.Max(end, Second));
    }

    public double Penalty(Schedule alternative, int horizon)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(horizon);
        if (horizon == 0) return 0;
        double first = Math.Max(0, alternative.First - First);
        double next = Math.Max(first, alternative.Second - Second);
        return first + (horizon - 1) * next;
    }
}

public readonly record struct Assessment(int Position, double LiteralScore,
    double? EqualLower, double? CoupledLower, bool Expired)
{
    public bool MovesLiteral => Position > 0 && !Expired && LiteralScore > 0;
    public bool MovesEqual => Position > 0 && !Expired && EqualLower > 0;
    public bool MovesCoupled => Position > 0 && !Expired && CoupledLower > 0;
}

/// <summary>
/// Два исполнителя. Второй может быть свободен. Независимая от MinGain проверка
/// одного переноса. В доступных типах нет длительности, класса и времени освобождения.
/// </summary>
public static class BoundedMove
{
    // Округление наружу в двоичной шкале для целочисленной проверки строгих знаков.
    private const long Scale = 1024;
    private static long Down(double x) => checked((long)Math.Floor(x * Scale));
    private static long Up(double x) => checked((long)Math.Ceiling(x * Scale));

    // В парной проверке очередь — оставшаяся часть закрытой группы.
    // Горизонт пересчитывается после каждого назначения. Только A и B меняются местами.
    public static Assessment AssessPair(ReadOnlySpan<Pending> remaining, OtherWorker other)
    {
        if (remaining.IsEmpty) throw new ArgumentException("Нужна непустая группа.", nameof(remaining));
        ArgumentOutOfRangeException.ThrowIfNegative(other.ElapsedMs);
        if (remaining.Length == 1) return new(0, 0, null, null, other.Expired);
        var a = remaining[0];
        var b = remaining[1];
        int h = remaining.Length - 2;
        double r = other.Low;
        double separation = a.LowerMs - b.UpperMs;
        double delta = Math.Min(b.UpperMs, Math.Max(0, a.UpperMs - r));
        double required = b.UpperMs + Math.Max(0, h - 1) * delta;
        double bound = Math.Min(separation, r - required);
        return new(1, 0, a.UpperMs <= r ? separation : null, bound, other.Expired);
    }

    public static Assessment Assess(ReadOnlySpan<Pending> queue, OtherWorker other, int horizon)
    {
        if (queue.IsEmpty) throw new ArgumentException("Нужна непустая очередь.", nameof(queue));
        ArgumentOutOfRangeException.ThrowIfNegative(horizon);
        ArgumentOutOfRangeException.ThrowIfNegative(other.ElapsedMs);
        int j = 0;
        for (int i = 1; i < queue.Length; i++)
            if (queue[i].PredictionMs < queue[j].PredictionMs) j = i;
        if (j == 0) return new(0, 0, null, null, other.Expired);

        // Буквальная проверка использует разные реализации на вершинах прямоугольника.
        var f = new Schedule(0, 0, other.Low);
        var p = new Schedule(0, 0, other.High).Push(queue[j].UpperMs);
        for (int i = 0; i < queue.Length; i++)
        {
            f = f.Push(queue[i].LowerMs);
            if (i != j) p = p.Push(queue[i].UpperMs);
        }
        double literal = f.Wait - p.Wait - f.Penalty(p, horizon);
        if (other.Expired) return new(j, literal, null, null, true);

        checked
        {
            long l = 0, u = 0;
            for (int i = 0; i < j; i++)
            {
                l += Down(queue[i].LowerMs);
                u += Up(queue[i].UpperMs);
            }
            long q = Up(queue[j].UpperMs);
            long b = other.Running is null ? 0 : Math.Max(0, Down(other.Running.LowerMs) - Scale * other.ElapsedMs);
            long initial = u - Up(queue[j - 1].UpperMs);

            // До первого возможного расхождения все начала принадлежат свободному
            // исполнителю. При равенстве на последнем назначении порядок номеров не важен.
            if (initial + q > b) return new(j, literal, null, null, false);
            long suffix = queue.Length - j - 1;
            long delta = Math.Min(Math.Max(0, u - b), q);
            long cost = Math.Max(0L, suffix + horizon - 1) * delta;
            long bound = Math.Min(l, b - cost) - j * q;
            double? equal = u <= b ? (l - j * q) / (double)Scale : null;
            return new(j, literal, equal, bound / (double)Scale, false);
        }
    }
}
