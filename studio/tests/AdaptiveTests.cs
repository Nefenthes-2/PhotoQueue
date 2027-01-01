using Studio;
using Xunit;

namespace Tests;

public class AdaptiveTests
{
    private static readonly Recipe Square = new("Card",[new(1200,1200,"jpg",85)],Fit:"pad");
    private static Photo Observation(int id,long duration,long end,bool first=false) =>
        new(id,"input.jpg",123000) { Worker=1, Order=id, Width=900, Height=600, Format="jpg",
            State="done", Start=end-duration, End=end, Sha256=id.ToString("x64"),
            Prediction=100, BasePrediction=100, ReferencePrediction=100, AdmissionSource="initial",
            Dispatch=new(100,"initial",0,first,false,1) };

    [Fact]
    public void NoObservationFromFutureSameMillisecondSameFileFailedOrColdJob()
    {
        var model = new AdaptiveForecast(Square);
        var target = Observation(6,999,1800) with { State="queued", Start=null, End=null, Dispatch=null };
        model.Observe(Observation(1,70,100));
        model.Observe(Observation(2,80,150));
        model.Observe(Observation(3,10,140) with { State="failed" });
        model.Observe(Observation(4,140,165,first:true));
        model.Observe(Observation(5,25,400));
        model.Observe(Observation(6,19,130));
        var before = model.Estimate(target,150);
        Assert.Equal(1,before.Observations);
        Assert.Equal(100,before.Ms);
        var atStart = model.Estimate(target,180);
        Assert.Equal("live",atStart.Source);
        Assert.Equal(2,atStart.Observations);
        Assert.Equal(75,atStart.Ms,6);
        Assert.Equal(100,target.Prediction);
        Assert.Equal(3,model.Estimate(target,401).Observations);
        Assert.Equal(75,atStart.Ms,6);
    }

    [Fact]
    public void HistoryDeduplicatesByHashAndSeparatesStartsAndSteadyState()
    {
        var rows = new[]{Observation(1,1200,1201),Observation(2,90,1300),Observation(3,110,1420)};
        var legacy = rows.Select(p=>p with { Dispatch=null }).Append(rows[1] with { Order=4,End=1440,Start=1330 });
        var model = new AdaptiveForecast(Square,legacy);
        Assert.Equal((100d,"reference"),model.Reference(rows[1]));
        Assert.Equal("similar",model.Reference(rows[0]).Source);
        Assert.Equal("similar",model.Reference(Observation(10,400,400)).Source);
        Assert.Equal(1200,model.Estimate(rows[2],100,true).Ms);
        Assert.Equal(100,model.Estimate(rows[2],100).Ms);
        var primed = new AdaptiveForecast(Square,[rows[1],rows[2]]);
        Assert.Equal((90d,"reference"),primed.Reference(rows[1]));
    }

    [Fact]
    public void RecentSpeedUsesEightUniqueCompletionsAndTheUnmodifiedReference()
    {
        var model = new AdaptiveForecast(Square);
        for(int i=1;i<=12;i++)model.Observe(Observation(i,i<5?50:200,500+i*300) with { Prediction=180 });
        model.Observe(Observation(12,5,4400));
        var target = Observation(42,1,1) with { AdmissionSource="reference", ReferencePrediction=90 };
        var est = model.Estimate(target,4500);
        Assert.Equal(8,est.Observations);
        Assert.True(est.Repeat);
        Assert.Equal(2,est.Scale,6);
        Assert.Equal(180,est.Ms,6);
        var learned = target with { Calibrated=true, Prediction=321 };
        Assert.Equal((321d,"learned"),model.Reference(learned));
    }

    [Fact]
    public void EarlierSessionCanOnlyContributeAfterThreeCurrentMeasurements()
    {
        var model = new AdaptiveForecast(Square,verifyReference:true);
        var p = Observation(9,1,1) with { ReferenceSource="reference", ReferencePrediction=300 };
        var admission = model.Estimate(p,0);
        Assert.Equal("unconfirmed",admission.Source);
        Assert.Equal(100,admission.Ms);
        Assert.False(admission.Repeat);
        p = p with { AdmissionSource=admission.Source, Prediction=admission.Ms };
        for (int i=1;i<=3;i++)
            model.Observe(Observation(i,75,100*i) with { ReferencePrediction=300 });
        Assert.Equal(100,model.Estimate(p,300).Ms);
        var reading = model.Estimate(p,301);
        Assert.True(reading.Repeat);
        Assert.Equal(75,reading.Ms,6);
        Assert.Equal(100,p.Prediction);
    }

    [Fact]
    public void DispatchAndStageTimesSurviveReloadWithoutChangingTheTicket()
    {
        var dir = Directory.CreateTempSubdirectory("pq-adaptive-");
        try
        {
            var cfg = new Settings(Square,Adaptive:true);
            var info = new BatchInfo(Guid.NewGuid().ToString("N"),"Stored",DateTimeOffset.UtcNow,cfg,null,null,
                TimingMode:"adaptive");
            var times = new ProcessingTimes(2,3,7,1);
            Photo selected;
            using (var db = new Storage(dir.FullName))
            {
                var b = new Batch(db,info,[new(1,"a.jpg",123000)],previous:[Observation(1,137,300)]);
                b.Prepared(208);
                b.BeginTransfer(b.FileAt(1),123000,1.ToString("x64"));
                b.Received(1,0,123000,1,1,new("jpg",900,600));
                var ticket = b.FileAt(1).Ticket;
                selected = b.Take(1,BatchHost.Budget)!;
                Assert.Equal(ticket,selected.Ticket);
                Assert.Equal(137,selected.Prediction);
                Assert.Equal(137,selected.Dispatch!.Ms);
                Assert.Equal("reference",selected.AdmissionSource);
                b.Finish(selected,new Rendered([],Times:times));
            }
            using var storage = new Storage(dir.FullName);
            var read = Assert.Single(storage.Load());
            Assert.Equal(208,read.Info.WarmupMs);
            var file = Assert.Single(read.Files);
            Assert.Equal("done",file.State);
            Assert.Equal(selected.Dispatch,file.Dispatch);
            Assert.Equal(selected.Ticket,file.Ticket);
            Assert.Equal(selected.Rank,file.Rank);
            Assert.Equal(times,file.Times);
        }
        finally { dir.Delete(recursive:true); }
    }
}
