using System.Text.Json.Serialization;
using BookingService.HealthChecks;
using BookingService.Middleware;
using BookingService.Observability;
using BookingService.Services;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

// --- Сериализация: enum'ы выводим строками, чтобы ответы были читаемы ---
builder.Services.AddControllers()
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        o.JsonSerializerOptions.WriteIndented = true;
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// --- Службы приложения ---
builder.Services.AddSingleton<IProcessStore, InMemoryProcessStore>();
builder.Services.AddSingleton<IIdempotencyStore, InMemoryIdempotencyStore>();
builder.Services.AddSingleton<BookingMetrics>();
builder.Services.AddSingleton<DegradationMonitor>(sp =>
{
    var cfg = sp.GetRequiredService<IConfiguration>().GetSection("Readiness");
    var threshold = cfg.GetValue("ErrorRateThreshold", 0.5);
    var minSamples = cfg.GetValue("MinSamplesForRateCheck", 10);
    return new DegradationMonitor(threshold, minSamples);
});
builder.Services.AddSingleton<BookingStateMachine>();

// --- Health checks: liveness и readiness ---
builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy("process is alive"),
        tags: new[] { "live" })
    .AddCheck<ReadinessHealthCheck>("readiness",
        failureStatus: HealthStatus.Unhealthy,
        tags: new[] { "ready" });

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Middleware корреляции должно быть как можно раньше.
app.UseMiddleware<CorrelationIdMiddleware>();

// --- Health endpoints: live всегда OK при работе процесса, ready может падать
//     при критической деградации. ---
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = r => r.Tags.Contains("live"),
    ResponseWriter = HealthResponseWriter.WriteJson
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = r => r.Tags.Contains("ready"),
    ResponseWriter = HealthResponseWriter.WriteJson
});

app.MapControllers();

app.Run();

// Поднятие Program для WebApplicationFactory в тестах (если понадобится).
public partial class Program { }

/// <summary>
/// Пишет JSON для health endpoint, включая список проверок и данные.
/// </summary>
internal static class HealthResponseWriter
{
    public static Task WriteJson(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        var payload = new
        {
            status = report.Status.ToString(),
            totalDurationMs = report.TotalDuration.TotalMilliseconds,
            entries = report.Entries.ToDictionary(
                kv => kv.Key,
                kv => new
                {
                    status = kv.Value.Status.ToString(),
                    description = kv.Value.Description,
                    data = kv.Value.Data
                })
        };
        return context.Response.WriteAsJsonAsync(payload);
    }
}
