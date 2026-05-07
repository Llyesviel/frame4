namespace BookingService.Observability;

/// <summary>
/// Отслеживает критическую деградацию сервиса для проверки готовности.
/// Состояние может быть переведено в "деградацию" вручную (через админ API)
/// либо автоматически при превышении доли ошибок.
/// </summary>
public sealed class DegradationMonitor
{
    private int _manualDegraded;
    private readonly double _errorRateThreshold;
    private readonly int _minSamples;

    public DegradationMonitor(double errorRateThreshold = 0.5, int minSamples = 10)
    {
        _errorRateThreshold = errorRateThreshold;
        _minSamples = minSamples;
    }

    public void SetDegraded(bool value) => Interlocked.Exchange(ref _manualDegraded, value ? 1 : 0);

    public bool IsManualDegraded => Interlocked.CompareExchange(ref _manualDegraded, 0, 0) == 1;

    public (bool degraded, string? reason) Evaluate(MetricsSnapshot metrics)
    {
        if (IsManualDegraded)
        {
            return (true, "manual_degradation_flag");
        }

        var total = metrics.TransitionsOk + metrics.TransitionsFail;
        if (total >= _minSamples)
        {
            var rate = (double)metrics.TransitionsFail / Math.Max(1, total);
            if (rate >= _errorRateThreshold)
            {
                return (true, $"error_rate={rate:F2} >= {_errorRateThreshold:F2} (samples={total})");
            }
        }

        return (false, null);
    }
}
