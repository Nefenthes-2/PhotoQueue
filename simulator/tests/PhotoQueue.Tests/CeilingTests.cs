using PhotoQueue.Core;
using PhotoQueue.Sim;

internal static class CeilingTests
{
    // На каждом старте восстанавливаем очередь независимо от журналируемого индекса.
    public static void Cap()
    {
        foreach (int workers in new[] {1,2,4})
        foreach (int width in new[] {0,50,1000})
        foreach (int seed in new[] {3,12,271,681})
        {
            // Первая сотня приходит почти одновременно. У каждого варианта
            // достаточно работы, чтобы действительно проверить границу 2T.
            var input = Workload.Generate(seed, 500, workers, 100, 1.1, .9, .9, 500,
                irregularArrivals:true, batchStepMs:1).Jobs;
            var history = new WaitMemory(10,100,3000,6000);
            var log = Simulator.Run(input,workers,Policy.Spjf,3000,measure:false,
                order:ProtectionOrder.Cutoff,arrivalWindowMs:width,memory:history);
            var left = new SortedSet<int>(input.Select(j => j.Request.Id));
            var waits = new List<long>();
            int cases = 0;
            foreach (var d in log)
            {
                long age = d.StartMs-input[left.Min-1].Request.ArrivalMs;
                long peak = Enumerable.Range(0,Math.Max(0,waits.Count-9)).Select(i=>waits.Skip(i).Take(10).Sum()/10)
                    .DefaultIfEmpty().Max();
                if (d.MemoryThresholdMs != Math.Clamp(peak-3000,3000,6000))
                    throw new InvalidOperationException("Порог не соответствует доступной истории.");
                if (age >= 6000)
                {
                    if (d.Job.Request.Id != left.Min) throw new InvalidOperationException("Обгон при возрасте от 2T.");
                    cases++;
                }
                if (age >= 3000 && age < d.MemoryThresholdMs && age + 3000 >= peak)
                    throw new InvalidOperationException("Неверное условие отсрочки.");
                left.Remove(d.Job.Request.Id);
                waits.Add(d.WaitMs);
                if (waits.Count>100) waits.RemoveAt(0);
            }
            if (cases==0) throw new InvalidOperationException("В тесте не достигнут порог 2T.");
        }
    }
}
