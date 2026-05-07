using BookingService.Observability;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BookingService.HealthChecks;

/// <summary>
/// Проверка готовности (readiness) — становится неуспешной при критической
/// деградации: либо вручную установленный флаг, либо превышение доли ошибок.
/// </summary>
public sealed class ReadinessHealthCheck : IHealthCheck
{
    private readonly BookingMetrics _metrics;
    private readonly DegradationMonitor _monitor;

    public ReadinessHealthCheck(BookingMetrics metrics, DegradationMonitor monitor)
    {
        _metrics = metrics;
        _monitor = monitor;
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var snapshot = _metrics.Snapshot();
        var (degraded, reason) = _monitor.Evaluate(snapshot);
        var data = new Dictionary<string, object>
        {
            ["transitionsOk"] = snapshot.TransitionsOk,
            ["transitionsFail"] = snapshot.TransitionsFail,
            ["duplicates"] = snapshot.Duplicates,
            ["compensations"] = snapshot.Compensations
        };

        if (degraded)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy(
                $"Сервис деградировал: {reason}", data: data));
        }

        return Task.FromResult(HealthCheckResult.Healthy("Сервис готов", data));
    }
}
