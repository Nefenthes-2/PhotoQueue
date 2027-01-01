using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualBasic.FileIO;
using Scheduling;
using Studio;
using Xunit;

namespace Tests;

public sealed class ShowcaseTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("pq-showcase-test-");
    private static string CheckFile(string file) => Path.Combine(AppContext.BaseDirectory, "checks", file);
    public void Dispose() => root.Delete(true);

    private static Dictionary<string,string>[] Manifest()
    {
        using var csv = new TextFieldParser(CheckFile("manifest.csv"), Encoding.UTF8);
        csv.SetDelimiters(",");
        var header = csv.ReadFields()!;
        var rows = new List<Dictionary<string,string>>();
        while (!csv.EndOfData)
        {
            var row = csv.ReadFields()!;
            Assert.Equal(header.Length,row.Length);
            rows.Add(header.Zip(row).ToDictionary(x=>x.First,x=>x.Second));
        }
        return rows.ToArray();
    }

    [Fact]
    public async Task OriginalSetEntersOneBarrierWithFreshForecastsAndNoResults()
    {
        // Do not start the dispatch loop. Test admission independently of encoding.
        using var store = new Storage(root.FullName);
        using var host = new BatchHost(store,NullLogger<BatchHost>.Instance);
        var b = await host.StartExample(CancellationToken.None);
        Assert.Equal("queued",b.State);
        Assert.Equal(50,b.Queued);
        Assert.Equal(Showcase.Seed,b.Info.Seed);
        Assert.Equal(Showcase.Digest,b.Info.SampleDigest);
        Assert.Equal("fixed",b.Info.TimingMode);
        Assert.Null(b.Info.Training);
        Assert.Null(b.Info.ReferenceBatch);
        var profile = Json.Read<Settings>(File.ReadAllText(CheckFile("profile.json")));
        b.Info.Settings.Validate();
        Assert.Equal(Json.Write(profile),Json.Write(b.Info.Settings));
        var all = host.Files(b.Info.Id);
        var rows = Manifest();
        Assert.Equal(rows.Length,all.Length);
        Assert.Equal(Showcase.Bytes,all.Sum(p=>p.Bytes));
        Assert.Equal(10,all.Count(p=>p.Large));
        Assert.Single(all.Select(p=>p.Ready).Distinct());
        foreach (var p in all)
        {
            var row = rows[p.Id-1];
            Assert.Equal(p.Id,p.Sequence);
            Assert.Equal(p.Name,row["name"]);
            Assert.Equal(p.Sha256,row["source_sha256"]);
            Assert.Equal(p.Bytes,long.Parse(row["bytes"],CultureInfo.InvariantCulture));
            Assert.Equal("queued",p.State);
            Assert.NotNull(p.Validated); Assert.True(p.Ready>=p.Validated);
            Assert.Null(p.FirstByte); Assert.Null(p.LastByte); Assert.Equal(0,p.Transferred);
            Assert.Null(p.End); Assert.Null(p.Start); Assert.Null(p.Dispatch); Assert.Null(p.Rank);
            Assert.Null(p.Times); Assert.Empty(p.Outputs); Assert.False(p.Calibrated);
            Assert.Equal(Predictor.Estimate(new Header(p.Format!,p.Width,p.Height),profile.Recipe,p.Bytes).Prediction,p.Prediction);
            Assert.Equal(double.Parse(row["prediction_ms"],CultureInfo.InvariantCulture),p.Prediction,8);
            Assert.Equal(double.Parse(row["lower_ms"],CultureInfo.InvariantCulture),p.Lower,8);
            Assert.Equal(double.Parse(row["upper_ms"],CultureInfo.InvariantCulture),p.Upper,8);
            Assert.True(File.Exists(Path.Combine(store.Folder(b.Info.Id,p.Id),"source")));
        }
        await Assert.ThrowsAsync<InvalidOperationException>(()=>host.StartExample(CancellationToken.None));
        Assert.Throws<InvalidOperationException>(()=>host.ExperimentInputs(b.Info.Id,true));
        host.Control(b.Info.Id,"cancel");
        var next = await host.StartExample(CancellationToken.None);
        Assert.NotEqual(b.Info.Id,next.Info.Id);
        Assert.Equal(all.Select(p=>p.Sha256),host.Files(next.Info.Id).Select(p=>p.Sha256));
        Assert.Equal(0,next.Done);
    }

    [Fact]
    public async Task CancelledStagingDoesNotRegisterAnIncompleteBatch()
    {
        using var store = new Storage(root.FullName);
        using var host = new BatchHost(store,NullLogger<BatchHost>.Instance);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>host.StartExample(new CancellationToken(true)));
        Assert.False(host.Preparing);
        Assert.Empty(host.List()); Assert.Empty(store.Load());
        Assert.Empty(root.EnumerateDirectories());
    }

    [Fact]
    public async Task AlteredOriginalWithTheSameNameAndLengthIsRejected()
    {
        var copy = root.CreateSubdirectory("originals");
        foreach (var name in Directory.GetFiles(Showcase.Folder))
            File.Copy(name,Path.Combine(copy.FullName,Path.GetFileName(name)));
        var photo = copy.EnumerateFiles("*.jpg").First();
        var bytes = File.ReadAllBytes(photo.FullName);
        bytes[^10] ^= 1;
        File.WriteAllBytes(photo.FullName,bytes);
        var error = await Assert.ThrowsAsync<InvalidDataException>(()=>Showcase.Stage(copy.FullName,
            Path.Combine(root.FullName,"batch"),Stopwatch.StartNew(),CancellationToken.None));
        Assert.Contains("Контрольная сумма",error.Message);
    }

    [Fact]
    public async Task PoolRetirementRequiresExclusiveReservationAndPreservesTheBatch()
    {
        using var store = new Storage(root.FullName);
        var id = Guid.NewGuid().ToString("N");
        // Reservation-only state fixture. No worker, timer or measurement is started.
        store.Save(new BatchInfo(id,"test",DateTimeOffset.UtcNow,Showcase.Profile(),null,null),
            [new Photo(1,"sample.jpg",33016) { State="done" }]);
        using var host = new BatchHost(store,NullLogger<BatchHost>.Instance);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>host.RetireBatchPool(CancellationToken.None));
        var reservation=host.ReserveForMeasurement(id);
        try
        {
            await host.RetireBatchPool(CancellationToken.None);
            Assert.Throws<InvalidOperationException>(()=>host.Delete(id));
            Assert.Throws<InvalidOperationException>(()=>host.ReserveForMeasurement(id));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>host.StartExample(CancellationToken.None));
            Assert.Single(host.List());
        }
        finally { reservation.Release(); }
        host.Delete(id);
        Assert.Empty(host.List());
    }

    [Fact]
    public void PipeCannotLeakAnEarlierForecastOrAnOutputHash()
    {
        var file = new Photo(2,"Камера.jpg",400) {
            Format="jpg",Width=80,Height=60,Sha256=new string('a',64),State="done",
            Start=12,End=45,Order=2,Prediction=33,Rank=11,
            Outputs=[new(1,"v1.webp",12,80,60,new string('b',64),"webp")]
        };
        var job = new Render(root.FullName,file,Showcase.Profile().Recipe,1);
        var text = Json.Write(job);
        foreach (var field in new[]{"prediction","sha256","outputs","start","end","rank","state","order"})
            Assert.DoesNotContain("\""+field+"\":",text);
        var read = Json.Read<Render>(text);
        Assert.Equal(job.Photo,read.Photo);
        Assert.Equal(Json.Write(job.Recipe),Json.Write(read.Recipe));
    }

    [Fact]
    public void CpuDeltasArePerProcessIncludingIdleAndNewWorkerSamples()
    {
        var server = new CpuCounter(); var worker = new CpuCounter();
        server.Read(12); worker.Read(20);
        Assert.Equal(2,server.Read(14));
        Assert.Equal(4,worker.Read(24));
        worker.Read(25);
        Assert.Equal(0,worker.Read(25));
        worker = default;
        Assert.Equal(3,worker.Read(3));
        Assert.Equal(0,server.Read(14));
    }

    [Fact]
    public void ReplayRestoresBothSelectedAndCandidateIdsAfterScheduling()
    {
        Sample[] input = [new(new(1,0,500,450,550),0,false),new(new(2,0,100,90,110),1,false),
            new(new(3,0,300,280,320),2,false)];
        int[] ids = [3,1,2];
        foreach (var method in Policies.All)
        {
            var result = Experiment.Run(input,1,method,3);
            var prior = result.Trace.ToArray();
            Laboratory.RestoreFileIds(result.Trace,ids);
            Assert.Equal(3,result.Trace.Count);
            for (int i=0;i<prior.Length;i++)
                Assert.Equal(prior[i] with { Id=ids[prior[i].Id-1], Candidate=ids[prior[i].Candidate-1] }, result.Trace[i]);
        }
    }

    [Fact]
    public void ThreeSourceFormatsProduceTheSameNineFilesAsTheReference()
    {
        // Correctness only. No queue, wall-time observations or performance assertions.
        NetVips.NetVips.Concurrency=1;
        foreach (var row in Manifest().GroupBy(r=>r["format"]).Select(g=>g.OrderBy(r=>int.Parse(r["bytes"],CultureInfo.InvariantCulture)).First()))
        {
            int id=int.Parse(row["id"],CultureInfo.InvariantCulture);
            string original=Path.Combine(Showcase.Folder,$"{id:D4}.{row["format"]}");
            var header=Header.Inspect(original);
            var folder=root.CreateSubdirectory(id.ToString()).FullName;
            var input=new RenderInput(id,row["name"],header.Width,header.Height,header.Format);
            var result=Imaging.ConvertFile(new Render(folder,input,Showcase.Profile().Recipe,1,original));
            Assert.Equal(3,result.Length);
            Assert.Equal(row["output_sha256"],string.Join('|',result.Select(x=>x.Sha256)));
            Assert.Equal(long.Parse(row["output_bytes"],CultureInfo.InvariantCulture),result.Sum(x=>x.Bytes));
            foreach (var output in result)
            {
                var path=Path.Combine(folder,$"v{output.Version}.{output.Format}");
                var info=Header.Inspect(path);
                Assert.Equal((output.Width,output.Height),(info.Width,info.Height));
                Assert.Equal(output.Sha256,Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))));
            }
        }
        Assert.Equal(3,root.EnumerateDirectories().Count());
    }
}
