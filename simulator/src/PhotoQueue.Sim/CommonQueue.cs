using PhotoQueue.Core;

namespace PhotoQueue.Sim;

/// <summary>Пробы на неизменной траектории FIFO. В выбор не передаётся время обработки.</summary>
public sealed class CommonQueue
{
    public readonly record struct CountsByChoice(long Decisions, long Wrong, long Tied, long Inversions, long PairTies);

    private readonly Dictionary<(string Policy, int K, int Passed), CountsByChoice> counts = [];
    public IReadOnlyDictionary<(string Policy, int K, int Passed), CountsByChoice> Counts => counts;

    public void Observe(IReadOnlyList<Dispatch> fifo, IReadOnlyList<Method> methods,
        CancellationToken cancellation = default)
    {
        if (fifo.Any(x => x.Reason != Reason.Fifo))
            throw new ArgumentException("Для общей очереди требуется журнал FIFO.", nameof(fifo));

        // FIFO сохраняет порядок (поступление, id), включая назначения в один момент.
        // Очередь для шага i состоит из уже поступивших заданий начиная с fifo[i].
        int next = 0;
        var waiting = new List<Pending>();
        for (int i = 0; i < fifo.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            long now = fifo[i].StartMs;
            while (next < fifo.Count && fifo[next].Job.Request.ArrivalMs <= now)
                waiting.Add(fifo[next++].Job.Request);
            if (waiting.Count != fifo[i].QueueLength || waiting[0].Id != fifo[i].Job.Request.Id)
                throw new InvalidOperationException("Состав очереди расходится с журналом FIFO.");

            foreach (var method in methods)
            {
                if (method.Rule == Policy.Fifo) continue;
                // Пробы описывают только выбор до срабатывания T. Внутренний
                // порядок защищённых групп сравниваем по их собственным траекториям.
                var d = Scheduler.Choose(waiting, now, method.Rule, method.Threshold, method.Curve);
                if (d.CandidateIndex == 0) continue;
                long service = fifo[i + d.Index].Job.ServiceMs;
                int wrong = 0, tied = 0;
                for (int j = 0; j < d.Index; j++)
                {
                    long prior = fifo[i + j].Job.ServiceMs;
                    if (service > prior) wrong++;
                    if (service == prior) tied++;
                }
                var key = (method.Name, d.CandidateIndex, d.Index);
                counts.TryGetValue(key, out var previous);
                counts[key] = new(previous.Decisions + 1,
                    previous.Wrong + (wrong > 0 ? 1 : 0),
                    previous.Tied + (wrong == 0 && tied > 0 ? 1 : 0),
                    previous.Inversions + wrong, previous.PairTies + tied);
            }
            waiting.RemoveAt(0);
        }
    }
}
