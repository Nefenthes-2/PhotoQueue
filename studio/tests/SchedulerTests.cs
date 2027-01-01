using System.Security.Cryptography;
using System.Text;
using Scheduling;
using Xunit;

namespace Tests;

public class SchedulerTests
{
    [Fact]
    public void OriginalTraceMatchesAtEveryDispatch()
    {
        string[] names = ["main", "four", "bursts", "adjacent", "noisy", "exact", "moderate"];
        var expected = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "trace.sha256"));
        Assert.Equal(56, expected.Length);
        int checkedRows = 0;
        for (int i = 0; i < names.Length; i++)
        {
            string mode = names[i];
            var scenario = new Scenario(Seed: 361001 + i * 10000, Workers: mode == "four" ? 4 : 2,
                Load: mode == "moderate" ? .85 : .97, Sigma: mode == "exact" ? 0 : mode == "noisy" ? .9 : .45,
                Irregular: mode is "bursts" or "adjacent", Adjacent: mode == "adjacent");
            var input = scenario.Generate();
            foreach (var line in expected.Where(l => l.StartsWith(mode + "/")))
            {
                var policy = line.Split(' ')[0].Split('/')[1];
                var run = Experiment.Run(input, scenario.Workers, policy, input.Length);
                var rows = new StringBuilder();
                foreach (var s in run.Trace)
                    rows.Append(s.Order).Append(',').Append(s.Id).Append(',').Append(s.Start)
                        .Append(',').Append(s.Worker).Append(',').Append(s.Position).Append('\n');
                var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(rows.ToString())));
                Assert.Equal(line, mode + "/" + policy + " " + hash);
                checkedRows += run.Trace.Count;
            }
        }
        Assert.Equal(560000, checkedRows);
    }

    [Fact]
    public void ControlMeasurementsMatch()
    {
        var metrics = Experiment.Run(new Scenario().Generate(), 2, "Range").Metrics;
        Assert.Equal(2414.568, metrics.Mean, 3);
        Assert.Equal(9495, metrics.LargeP99);
        Assert.Equal(1963941, metrics.Duration);
    }

    [Fact]
    public void TiesAndBoundaries()
    {
        var q = new ReadyQueue("Range");
        q.Add(new(1, 0, 1000, 500, 1400));
        q.Add(new(2, 0, 100, 50, 140));
        q.Add(new(3, 0, 100, 50, 140));
        Assert.Equal(2, q.Peek(5999).Ticket.Id);
        Assert.Equal(1, q.Peek(6000).Ticket.Id);
        Assert.Equal(1, Policies.Fraction(new(1, 0, 250, 250, 250)));
        Assert.Equal(0, Policies.Fraction(new(1, 0, 251, 251, 251)));
        Assert.Equal(.5, Policies.Fraction(new(1, 0, 250, 125, 500)), 9);
        var strict = new ReadyQueue("Interval+T");
        strict.Add(new(1, 0, 500, 200, 520));
        strict.Add(new(2, 0, 100, 80, 200));
        Assert.Equal("overlap", strict.Peek(100).Reason);
    }

    [Fact]
    public void ClosedGroupNeverAdmitsLateArrivals()
    {
        var q = new ReadyQueue("Range+Cutoff50");
        q.Add(new(1, 0, 500, 500, 500));
        q.Add(new(2, 50, 200, 200, 200));
        q.Add(new(3, 51, 10, 10, 10));
        var selected = q.Peek(3000);
        Assert.Equal(2, selected.Ticket.Id);
        Assert.Equal(2, selected.ProtectedCount);
        q.Pop(selected);
        q.Add(new(4, 3002, 1, 1, 1));
        Assert.Equal(1, q.Peek(3010).Ticket.Id);
        Assert.Equal("aging", q.Peek(6000).Reason);
    }

    [Fact]
    public void ArrayCompactionKeepsStableMinimum()
    {
        var random = new Random(11);
        var expected = new List<Ticket>();
        var q = new ReadyQueue("SPJF");
        for (int id = 1; id <= 5000; id++)
        {
            var ticket = new Ticket(id, id, random.Next(1, 100), 1, 100);
            expected.Add(ticket);
            q.Add(ticket);
            if (id % 10 == 0) continue;
            var pick = q.Peek(id);
            Assert.Equal(expected.MinBy(x => x.Prediction), pick.Ticket);
            q.Pop(pick);
            expected.RemoveAt(pick.Position);
        }
    }
}
