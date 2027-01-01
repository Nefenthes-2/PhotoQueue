using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using PhotoQueue.Lab;

var builder = WebApplication.CreateBuilder(args);
if (!int.TryParse(builder.Configuration["port"] ?? "5274", out int port) || port is < 1024 or > 65535)
{
    Console.Error.WriteLine("Порт должен быть целым числом от 1024 до 65535.");
    return 2;
}
string url = $"http://127.0.0.1:{port}";
bool open = builder.Configuration["open"] == "true";
builder.WebHost.ConfigureKestrel(server =>
{
    server.Listen(IPAddress.Loopback, port);
    server.Limits.MaxRequestBodySize = 64 * 1024;
    server.AddServerHeader = false;
});
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    o.SerializerOptions.RespectRequiredConstructorParameters = true;
    o.SerializerOptions.RespectNullableAnnotations = true;
});
builder.Logging.SetMinimumLevel(LogLevel.Warning);
var app = builder.Build();
app.Use(async (context, next) =>
{
    var request = context.Request;
    if (request.Host.Host is not ("127.0.0.1" or "localhost") ||
        (request.Headers.Origin.Count > 0 && request.Headers.Origin != $"http://{request.Host}"))
    {
        context.Response.StatusCode = 403;
        return;
    }
    context.Response.Headers.ContentSecurityPolicy =
        "default-src 'self'; style-src 'self' 'unsafe-inline'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.CacheControl = "no-store";
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();
Archive.MapReports(app);

var limit = new SemaphoreSlim(2);
app.MapPost("/api/simulate", (LabRequest request, CancellationToken token) =>
    Calculate(() => Laboratory.Simulate(request, token),token));
app.MapPost("/api/priority", (PriorityRequest request, CancellationToken token) =>
    Calculate(() => PriorityLab.Run(request, token),token));

async Task<IResult> Calculate<T>(Func<T> compute, CancellationToken token)
{
    if (!await limit.WaitAsync(0, token))
        return Results.Json(new { error = "Лаборатория занята. Повторите запуск через несколько секунд." }, statusCode: 429);
    try
    {
        var result = compute();
        return Results.Json(result);
    }
    catch (Exception ex) when (ex is ArgumentException or OverflowException or JsonException)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
    finally { limit.Release(); }
}

app.Lifetime.ApplicationStarted.Register(() =>
{
    Console.WriteLine($"PhotoQueue   ·   {url}   ·   Для остановки нажмите Ctrl+C");
    if (!open) return;
    try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
    catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
    {
        Console.WriteLine($"Откройте {url} в браузере вручную.");
    }
});
try
{
    await app.RunAsync();
    return 0;
}
catch (IOException)
{
    Console.Error.WriteLine($"Не удалось запустить сервер на {url}. Возможно, он уже работает.");
    Console.Error.WriteLine(@"Для другого порта выполните .\run.ps1 lab -Port 5280");
    return 1;
}
