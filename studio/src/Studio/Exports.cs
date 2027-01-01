using System.Globalization;
using System.Text;
using Scheduling;

namespace Studio;

internal static class Exports
{
    private static string Cell(object? value)
    {
        if (value == null) return "";
        if (value is not string text) return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        if (text.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@') text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
    private static string Row(params object?[] values) => string.Join(',', values.Select(Cell));
    private static IResult Csv(string fileName, string header, IEnumerable<string> lines) =>
        Results.Stream(async stream =>
        {
            await using var target = new StreamWriter(stream, new UTF8Encoding(true), 65536, leaveOpen: true);
            await target.WriteLineAsync(header);
            foreach (var line in lines) await target.WriteLineAsync(line);
        }, "text/csv; charset=utf-8", fileName);

    public static IResult Photos(Photo[] photos) => Csv("photos.csv",
        "id,name,state,format,width,height,bytes,accepted_bytes,source_sha256,first_byte_ms,last_byte_ms,validated_ms,ready_ms,seq,order,worker,start_ms,end_ms,wait_ms,service_ms,latency_ms,large,prediction_ms,lower_ms,upper_ms,rank,reason,queue,position,candidate,group_size,decision_us,estimated_bytes,output_bytes,output_sha256,error,calibrated,base_prediction_ms,admission_source,dispatch_prediction_ms,dispatch_source,dispatch_observations,dispatch_scale,cold_start,prior_match,startup_ms,decode_ms,preview_ms,render_ms,verify_ms",
        photos.Select(p => Row(p.Id, p.Name, p.State, p.Format, p.Width, p.Height, p.Bytes, p.Received, p.Sha256,
            p.FirstByte, p.LastByte, p.Validated, p.Ready, p.Sequence, p.Order, p.Worker, p.Start, p.End, p.Start - p.Ready, p.End - p.Start,
            p.State == "done" ? p.End - p.Ready : null, p.Large, p.Prediction, p.Lower, p.Upper, p.Rank, p.Reason,
            p.Queue, p.Position, p.Candidate, p.Group, p.DecisionUs, p.Memory, p.Outputs.Sum(o => o.Bytes),
            string.Join('|', p.Outputs.Select(o => o.Sha256)), p.Error, p.Calibrated,
            p.BasePrediction,p.AdmissionSource,p.Dispatch?.Ms,p.Dispatch?.Source,p.Dispatch?.Observations,
            p.Dispatch?.Scale,p.Dispatch?.First,p.Dispatch?.Repeat,p.Times?.StartupMs,p.Times?.DecodeMs,
            p.Times?.PreviewMs,p.Times?.RenderMs,p.Times?.VerifyMs)));

    public static IResult Trials(ArchiveReport stored) => Csv("comparison.csv",
        "method,iteration,seed,workers,count,mean_ms,mean_wait_ms,p95_wait_ms,p99_large_wait_ms,large_mean_wait_ms,large,late,large_late,duration_ms,max_wait_ms,reordered,protected,avg_queue,source",
        stored.Trials.Select(t =>
        {
            var s = stored.Report.Plan.Scenario;
            var m = t.Values;
            return Row(t.Method, t.Iteration + 1, stored.Report.Plan.BatchId == null ? s.Seed + t.Iteration : null, s.Workers, m.Count,
                m.Mean, m.Wait, m.P95, m.LargeP99, m.LargeWait, m.LargeCount, m.Late, m.LargeLate, m.Duration, m.MaxWait,
                m.Reordered, m.Protected, m.AvgQueue, stored.Actual != null ? "measured" : stored.Samples == null ? "synthetic" : "replay");
        }));

    public static IResult Trace(RunResult run) => Csv("schedule.csv",
        "step,id,worker,ready_ms,start_ms,end_ms,service_ms,wait_ms,latency_ms,prediction_ms,lower_ms,upper_ms,rank,queue,position,reason,large,candidate,group_size",
        run.Trace.Select(s => Row(s.Order, s.Id, s.Worker, s.Arrival, s.Start, s.End, s.End - s.Start, s.Start - s.Arrival,
            s.End - s.Arrival, s.Prediction, s.Lower, s.Upper, s.Rank, s.Queue, s.Position, s.Reason, s.Large, s.Candidate, s.GroupSize)));
}
