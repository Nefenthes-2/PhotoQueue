namespace Scheduling;

// No field in this contract exposes the actual service time or size class.
public readonly record struct Ticket(int Id, long Arrival, double Prediction, double Lower, double Upper);
public readonly record struct Choice(Ticket Ticket, double Score, int Position, int Length, string Reason,
    int ProtectedCount, int CandidateId);

public static class Policies
{
    public const string Default = "Range";
    public static readonly string[] All =
    [
        Default, "Range+Cutoff50", "FIFO", "SPJF", "SPJF+T", "SPJF@6000", "Interval+T",
        "Boost-5000@6000", "Boost-2400@6000", "Step", "Cutoff50+T"
    ];

    public static double Fraction(Ticket x)
    {
        if (x.Upper <= 250) return 1;
        if (x.Lower >= 250) return 0;
        var low = Math.Log(x.Lower);
        var high = Math.Log(x.Upper);
        return high == low ? 0.5 : Math.Clamp((Math.Log(250) - low) / (high - low), 0, 1);
    }

    private static double Boost(Ticket x, double scale)
    {
        var p = x.Prediction / scale;
        var log = p < 1e-7 ? Math.Log(x.Prediction) - Math.Log(scale) - p / 2
            : Math.Log(1 - Math.Exp(-p));
        return x.Arrival + scale * log;
    }

    public static double Score(string policy, Ticket x) => policy switch
    {
        "Range" or "Range+Cutoff50" => Boost(x, 2400) - 8000 * Fraction(x),
        "Step" => Boost(x, 2400) - (x.Prediction <= 250 ? 8000 : 0),
        "Boost-5000@6000" => Boost(x, 5000),
        "Boost-2400@6000" => Boost(x, 2400),
        "FIFO" => x.Arrival,
        "SPJF" or "SPJF+T" or "SPJF@6000" or "Interval+T" or "Cutoff50+T" => x.Prediction,
        _ => throw new ArgumentOutOfRangeException(nameof(policy))
    };
}

// Single owner. Ties are stable in (arrival, id) order. A successful Pop is
// the only operation allowed to advance a closed cohort (e.g. after a memory check).
public sealed class ReadyQueue
{
    private readonly record struct Entry(Ticket Ticket, double Score);
    private Entry[] data = new Entry[32];
    private readonly string policy;
    private readonly int threshold;
    private readonly bool cutoff;
    private int head, remaining;
    public int Count { get; private set; }

    public ReadyQueue(string policy)
    {
        if (!Policies.All.Contains(policy)) throw new ArgumentException("Неизвестный метод.");
        this.policy = policy;
        cutoff = policy is "Range+Cutoff50" or "Cutoff50+T";
        threshold = policy switch
        {
            "FIFO" or "SPJF" => -1,
            "SPJF+T" or "Interval+T" or "Range+Cutoff50" or "Cutoff50+T" => 3000,
            _ => 6000
        };
    }

    public void Add(Ticket ticket)
    {
        if (ticket.Id <= 0 || ticket.Arrival < 0 || !(ticket.Lower > 0 &&
            ticket.Lower <= ticket.Prediction && ticket.Prediction <= ticket.Upper && double.IsFinite(ticket.Upper)))
            throw new ArgumentException("Некорректный прогноз или номер.");
        if (Count > 0)
        {
            var last = data[head + Count - 1].Ticket;
            if (ticket.Arrival < last.Arrival || ticket.Arrival == last.Arrival && ticket.Id <= last.Id)
                throw new ArgumentException("Нарушен порядок поступления.");
        }
        if (head + Count == data.Length)
        {
            if (Count * 2 > data.Length) Array.Resize(ref data, data.Length * 2);
            Array.Copy(data, head, data, 0, Count);
            head = 0;
        }
        data[head + Count++] = new(ticket, Policies.Score(policy, ticket));
    }

    public Choice Peek(long now)
    {
        if (Count == 0 || data[head + Count - 1].Ticket.Arrival > now)
            throw new InvalidOperationException("Очередь пуста или содержит ещё не принятые задания.");
        long age = now - data[head].Ticket.Arrival;
        Choice Pick(int index, string reason, int group = 0, int? candidate = null) =>
            new(data[head + index].Ticket, data[head + index].Score, index, Count, reason, group,
                data[head + (candidate ?? index)].Ticket.Id);

        if (policy == "FIFO") return Pick(0, "fifo");
        if (remaining > 0 || (threshold >= 0 && age >= threshold))
        {
            if (!cutoff) return Pick(0, "aging", 1);
            // Close the group once. It may outlive the age of its original head.
            int group = remaining;
            if (group == 0)
            {
                long first = data[head].Ticket.Arrival;
                while (group < Count && data[head + group].Ticket.Arrival - first <= 50) group++;
            }
            if (age >= 6000) return Pick(0, "aging", group);
            int shortest = 0;
            for (int i = 1; i < group; i++)
                if (data[head + i].Ticket.Prediction < data[head + shortest].Ticket.Prediction) shortest = i;
            return Pick(shortest, "cohort", group);
        }
        int best = 0;
        for (int i = 1; i < Count; i++)
            if (data[head + i].Score < data[head + best].Score) best = i;
        if (policy == "Interval+T" && best > 0)
        {
            for (int i = 0; i < best; i++)
                if (data[head + best].Ticket.Upper >= data[head + i].Ticket.Lower)
                    return Pick(0, "overlap", candidate: best);
            return Pick(best, "separated");
        }
        return Pick(best, policy is "SPJF" or "SPJF+T" or "SPJF@6000" or "Interval+T" or "Cutoff50+T"
            ? "shortest" : "rank");
    }

    public void Pop(Choice choice)
    {
        int i = choice.Position;
        if (choice.Length != Count || (uint)i >= Count || data[head + i].Ticket != choice.Ticket)
            throw new InvalidOperationException("Решение устарело.");
        remaining = cutoff ? Math.Max(0, choice.ProtectedCount - 1) : 0;
        int tail = Count - i - 1;
        if (i <= tail)
        {
            if (i != 0) Array.Copy(data, head, data, head + 1, i);
            head++;
        }
        else Array.Copy(data, head + i + 1, data, head + i, tail);
        if (--Count == 0) head = 0;
    }
}
