using Studio;
using NetVips;
using Xunit;

namespace Tests;

public class ServiceTests
{
    public ServiceTests() => Cache.Max = 0; // same as the worker, no stale loads after reusing a test path
    private static readonly Recipe Square = new("Квадрат", [new(180, 180, "jpg", 90)], Fit:"pad");
    private static readonly Settings Settings = new(Square);
    private static readonly BatchInfo Info = new(Guid.NewGuid().ToString("N"), "Test", DateTimeOffset.UtcNow, Settings, null, null);

    [Fact]
    public void SettingsAreBounded()
    {
        Assert.Throws<ArgumentException>(() => (Settings with { Policy = "other" }).Validate());
        Assert.Throws<ArgumentException>(() => (Settings with { Threads = 8, Workers = 2 }).Validate());
        Assert.Throws<ArgumentException>(() => (Square with { Prefix = "../file" }).Validate());
        Assert.Throws<ArgumentException>(() => (Square with { Versions = [new(50000, 50, "png", 80)] }).Validate());
        Assert.Throws<ArgumentException>(() => new CreateBatch("A", [new("../../photo.webp", 1)], Settings).Validate());
        Assert.Throws<ArgumentException>(() => new CreateBatch("A", [new("photo.png", 0)], Settings).Validate());
        Assert.Throws<ArgumentException>(() => new CreateBatch("A", [new("fake.jpg", 0)], Settings, 1, "other").Validate());
    }

    [Fact]
    public void PredictionExcludesAllSeenDataAndColdStarts()
    {
        var items = Enumerable.Range(1, 42).Select(i => new Photo(i, "demo.jpg", 100000)
        {
            State="done", Start=0, End=i <= 2 ? 60000 : 100, Worker=i%2+1, Width=900, Height=600,
            Format="jpg", Order=i, Sha256=i.ToString("x64")
        }).ToArray();
        Assert.Null(Forecast.Train(Info, items.Take(41)));
        var model = Forecast.Train(Info, items)!;
        Assert.Equal(30, model.Training.FitCount);
        Assert.Equal(10, model.Training.CalibrationCount);
        Assert.Equal(40, model.Exclude.Count);
        var h = new Header("jpg",900,600);
        double initial = Predictor.Estimate(h,Square,100000).Prediction;
        var known = model.Predict(h,100000,initial,items[8].Sha256!);
        Assert.False(known.Applied);
        Assert.Equal(initial,known.Prediction);
        var unseen = model.Predict(h,100000,initial,"new");
        Assert.True(unseen.Applied);
        Assert.Equal(100,unseen.Prediction,6);
        Assert.Equal(1,unseen.Factor,6);
        Assert.False(Forecast.Compatible(Settings,Settings with { Workers=4 }));
    }

    [Fact]
    public void PredictorsFitTheMemoryBudgetForTheLargestAcceptedInput()
    {
        var estimate=Predictor.Estimate(new("png",10000,5000),
            Square with { Versions = [new(4096,4096,"webp",100)] },CreateBatch.FileLimit);
        Assert.InRange(estimate.Reservation,1,BatchHost.Budget);
    }

    [Fact]
    public void HeaderRejectsLargeBeforeDecode()
    {
        var file = Path.GetTempFileName();
        try
        {
            var bytes = Convert.FromHexString("89504E470D0A1A0A0000000D4948445200002710000027100806000000000000");
            File.WriteAllBytes(file, bytes);
            Assert.Throws<InvalidDataException>(() => Header.Inspect(file));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void ExifRotationAndStrippingAreObservable()
    {
        using var scratch = new TempFolder();
        using var black = Image.Black(120,80,bands:3);
        byte[] jpeg = black.JpegsaveBuffer(keep:Enums.ForeignKeep.None);
        // APP1, little endian TIFF, one SHORT orientation value 6.
        byte[] orientation = Convert.FromHexString("FFE1002245786966000049492A0008000000010012010300010000000600000000000000");
        var source = Path.Combine(scratch.Directory,"source");
        File.WriteAllBytes(source, [..jpeg.AsSpan(0,2),..orientation,..jpeg.AsSpan(2)]);
        Assert.Equal(new Header("jpg",120,80),Header.Inspect(source));
        var job = new Render(scratch.Directory,new Photo(1,"a.jpg",jpeg.Length) { Format="jpg",Width=120,Height=80 },
            Square with { Fit="inside" },1);
        var output = Assert.Single(Imaging.ConvertFile(job));
        Assert.Equal((80,120),(output.Width,output.Height));
        using var read = Image.Jpegload(Path.Combine(scratch.Directory,"v1.jpg"));
        Assert.Equal(0,read.GetTypeOf("exif-data"));
    }

    [Fact]
    public void TransparentPaddingAndSolidBackgroundWork()
    {
        using var scratch = new TempFolder();
        using var black = Image.Black(240,120,bands:3);
        black.Pngsave(Path.Combine(scratch.Directory,"source"));
        var photo = new Photo(1,"a.png",0) { Format="png",Width=240,Height=120 };
        var recipe = Square with { Versions = [new(180,180,"png",90)], Transparent=true };
        Imaging.ConvertFile(new(scratch.Directory,photo,recipe,1));
        using(var result = Image.Pngload(Path.Combine(scratch.Directory,"v1.png")))
        {
            Assert.True(result.HasAlpha());
            Assert.Equal(0,result.Getpoint(0,0)[3]);
            Assert.Equal(255,result.Getpoint(90,90)[3]);
        }
        Imaging.ConvertFile(new(scratch.Directory,photo,recipe with { Transparent=false,Background="#00ff00" },1));
        using var solid = Image.PngloadBuffer(File.ReadAllBytes(Path.Combine(scratch.Directory,"v1.png")));
        Assert.False(solid.HasAlpha());
        Assert.Equal(255,solid.Getpoint(0,0)[1]);
        Assert.Equal(0,solid.Getpoint(90,90)[1]);
    }

    [Fact]
    public void ClosingUploadsWithAnErrorReleasesTheCollectedGroup()
    {
        using var scratch = new TempFolder();
        using var store = new Storage(scratch.Directory);
        var info = Info with { Settings = Settings with { Collect=true } };
        var b = new Batch(store,info,[new(1,"a",1),new(2,"b",1),new(3,"c",1)]);
        b.Received(2,0,1,1,1,new("png",100,100));
        Assert.False(b.Eligible);
        b.Received(1,0,1,1,1,new("png",100,100));
        b.Fail(3,"Corrupt");
        Assert.True(b.Eligible);
        Assert.Equal(b.FileAt(1).Ready,b.FileAt(2).Ready);
        Assert.Equal(1,b.Take(1,BatchHost.Budget)!.Id);
    }

    private sealed class TempFolder : IDisposable
    {
        public string Directory { get; } = System.IO.Directory.CreateTempSubdirectory("pq-unit-").FullName;
        public void Dispose() => System.IO.Directory.Delete(Directory,true);
    }
}
