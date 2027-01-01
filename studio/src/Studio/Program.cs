using System.Net;
using System.Diagnostics;
using System.Text;
using Scheduling;
using Studio;

if (args is ["--worker"] or ["--worker","--prime"])
{
    Console.InputEncoding = new UTF8Encoding(false);
    Console.OutputEncoding = new UTF8Encoding(false);
    Imaging.Worker(args.Length==2);
    return;
}

if (Console.IsOutputRedirected) Console.OutputEncoding = new UTF8Encoding(false);
int port = int.TryParse(Environment.GetEnvironmentVariable("PHOTOQUEUE_PORT"), out int custom)
    && custom is > 1024 and <= 65535 ? custom : 5184;
string local = $"http://127.0.0.1:{port}";
bool open = args.Contains("--open");
bool stop = args.Contains("--stop");
bool isolated = args.Contains("--isolated");
if (isolated && stop)
{
    Console.Error.WriteLine("Завершите отдельный сеанс в его окне запуска (Ctrl+C).");
    Environment.ExitCode = 2;
    return;
}
// Let Kestrel bind an unused loopback port atomically. An isolated launch
// must never reuse another Studio, even if --open or PHOTOQUEUE_DATA is set.
if (isolated) port = 0;
void OpenStudio()
{
    try { Process.Start(new ProcessStartInfo(local) { UseShellExecute = true }); }
    catch (Exception) { Console.WriteLine($"Откройте {local} в браузере."); }
}
if (!isolated && (open || stop))
{
    using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(4) };
    try
    {
        var status = await client.GetFromJsonAsync<System.Text.Json.JsonElement>(local + "/api/system");
        if (status.GetProperty("product").GetString() != "PhotoQueue")
            throw new InvalidOperationException("Порт уже занят.");
        if (stop)
        {
            client.DefaultRequestHeaders.Add("X-PhotoQueue", "studio");
            using var response = await client.PostAsync(local + "/api/shutdown", null);
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine("Завершите или приостановите партии и остановите активный эксперимент.");
                Environment.ExitCode = 2;
            }
        }
        else OpenStudio();
        return;
    }
    catch (HttpRequestException) { if (stop) return; }
    catch (Exception)
    {
        Console.WriteLine($"Порт {port} занят или сервер не отвечает.");
        Environment.ExitCode = 1;
        return;
    }
}
var root = isolated ? Directory.CreateTempSubdirectory("pq-showcase-").FullName :
    Environment.GetEnvironmentVariable("PHOTOQUEUE_DATA") ??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhotoQueueStudio", "Data");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args.Where(a => a is not ("--open" or "--isolated")).ToArray(), ContentRootPath = AppContext.BaseDirectory, WebRootPath = "wwwroot"
});
builder.WebHost.ConfigureKestrel(server =>
{
    server.Listen(IPAddress.Loopback, port);
    server.AddServerHeader = false;
    server.Limits.MaxRequestBodySize = BatchHost.ChunkSize;
    server.Limits.MaxConcurrentConnections = 80;
});
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
builder.Services.AddSingleton(_ => new Storage(root));
builder.Services.AddSingleton<BatchHost>();
builder.Services.AddHostedService(s => s.GetRequiredService<BatchHost>());
builder.Services.AddSingleton<Laboratory>();
var app = builder.Build();
app.Use(async (context, next) =>
{
    var req = context.Request;
    var res = context.Response;
    res.Headers.XContentTypeOptions = "nosniff";
    res.Headers["Referrer-Policy"] = "no-referrer";
    res.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
    res.Headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self' blob: data:; style-src 'self' 'unsafe-inline'; font-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    if (req.Host.Host is not ("127.0.0.1" or "localhost") || req.Host.Port != port ||
        (req.Headers["Sec-Fetch-Site"] == "cross-site" && req.Path.StartsWithSegments("/api")) ||
        (req.Method is not ("GET" or "HEAD") && req.Headers["X-PhotoQueue"] != "studio"))
    {
        res.StatusCode = 403;
        return;
    }
    if (req.Path.StartsWithSegments("/api")) res.Headers.CacheControl = "no-store";
    try { await next(); }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
    catch (Exception ex) when (!res.HasStarted)
    {
        res.StatusCode = ex switch
        {
            ArgumentException or BadHttpRequestException => 400,
            KeyNotFoundException or FileNotFoundException => 404,
            InvalidOperationException or OperationCanceledException => 409,
            BusyException => 429,
            _ => 500
        };
        if (res.StatusCode == 429) res.Headers.RetryAfter = "1";
        if (res.StatusCode == 500) app.Logger.LogError(ex, "Request failed at {Route}", req.Path);
        await res.WriteAsJsonAsync(new { error = res.StatusCode == 500
            ? "Внутренняя ошибка сервиса. Проверьте свободное место и журнал запуска." : ex.Message });
    }
});
app.UseDefaultFiles();
app.UseStaticFiles();
var api = app.MapGroup("/api");
api.MapGet("/system", (Storage store) => new
{
    product = "PhotoQueue", version = "1.2", build = "1.2.0", policies = Policies.All, cpu = Environment.ProcessorCount,
    adaptive = true, sampleSet = Directory.Exists(Showcase.Folder) ? Showcase.Seed : (int?)null,
    defense = File.Exists(Path.Combine(AppContext.BaseDirectory,"wwwroot","defense","index.html")),
    free = store.Available, memoryBudget = BatchHost.Budget, fileLimit = CreateBatch.FileLimit,
    batchLimit = CreateBatch.BatchLimit, maxFiles = CreateBatch.Limit, chunk = BatchHost.ChunkSize,
    storage = store.Root, isolated
});
api.MapGet("/batches", (BatchHost host) => host.List());
api.MapPost("/shutdown", (BatchHost host, Laboratory lab, HttpContext ctx) =>
{
    if (host.Preparing || host.List().Any(b => b.Running > 0 || b.State is not ("done" or "errors" or "cancelled" or "paused")) ||
        lab.List().Any(e => e.State == "running"))
        throw new InvalidOperationException("Завершите или приостановите работу перед остановкой сервера.");
    ctx.Response.OnCompleted(() => { app.Lifetime.StopApplication(); return Task.CompletedTask; });
    return Results.Ok();
});
api.MapPost("/showcase", (BatchHost host, CancellationToken token) => host.StartExample(token));
api.MapPost("/batches", (CreateBatch spec, BatchHost host) => host.Create(spec));
var batches = api.MapGroup("/batches/{id}");
batches.MapGet("", (BatchHost host, string id, int? page, int? size, string? state, string? search, bool? ordered)
    => host.View(id, page ?? 0, size ?? 30, state, search, ordered ?? false));
batches.MapDelete("", (BatchHost host, string id) => host.Delete(id));
batches.MapPost("/control/{action}", (BatchHost host, string id, string action) => host.Control(id, action));
batches.MapGet("/files/{file:int}", (BatchHost host, string id, int file) => host.PhotoAt(id, file));
batches.MapPost("/files/{file:int}/skip", (BatchHost host, string id, int file) => host.Skip(id, file));
batches.MapPut("/files/{file:int}", (BatchHost host, string id, int file, long offset, long size,
    string sha256, HttpRequest request) => host.Upload(id, file, offset, size, sha256, request));
batches.MapGet("/files/{file:int}/{variant}", (BatchHost host, string id, int file, string variant, bool? download)
    => host.Download(id, file, variant, download == true));
batches.MapGet("/results.zip", (BatchHost host, string id, HttpContext ctx) => host.Archive(id, ctx));
batches.MapGet("/photos.csv", (BatchHost host, string id) => Exports.Photos(host.Files(id)));
batches.MapGet("/manifest", (BatchHost host, string id) => host.Files(id)
    .Select(p => new { p.Id, p.Name, p.Bytes, p.State, p.Received, p.Sha256 }));
batches.MapGet("/events", async (BatchHost host, string id, HttpContext ctx) =>
{
    long last = -1;
    ctx.Response.ContentType = "text/event-stream";
    var token = ctx.RequestAborted;
    using var interval = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
    while (!app.Lifetime.ApplicationStopping.IsCancellationRequested && await interval.WaitForNextTickAsync(token))
    {
        long revision;
        try { revision = host.Revision(id); }
        catch (KeyNotFoundException) { return; }
        if (last == revision) continue;
        await ctx.Response.WriteAsync($"data: {revision}\n\n", token);
        await ctx.Response.Body.FlushAsync(token);
        last = revision;
    }
});
api.MapGet("/experiments", (Laboratory lab) => lab.List());
api.MapPost("/experiments", (Laboratory lab, Plan plan) => lab.Start(plan));
var experiments = api.MapGroup("/experiments/{id}");
experiments.MapGet("", (Laboratory lab, string id) => lab.Read(id).Report);
experiments.MapDelete("", (Laboratory lab, string id) => lab.Delete(id));
experiments.MapGet("/comparison.csv", (Laboratory lab, string id) => Exports.Trials(lab.Read(id)));
experiments.MapGet("/trace", (Laboratory lab, string id, string method, int? iteration) =>
    lab.Trace(id, method, iteration ?? 0, 150));
experiments.MapGet("/trace.csv", (Laboratory lab, string id, string method, int? iteration) =>
    Exports.Trace(lab.Trace(id, method, iteration ?? 0, int.MaxValue)));
app.Lifetime.ApplicationStarted.Register(() =>
{
    if (isolated)
    {
        local = app.Urls.Single();
        port = new Uri(local).Port;
        Console.WriteLine($"Отдельный сеанс. Временное хранилище {root}");
    }
    Console.WriteLine($"PhotoQueue Studio · {local} · Ctrl+C для остановки");
    if (open) OpenStudio();
});
app.Run();
