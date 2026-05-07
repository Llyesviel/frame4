using BookingService.Observability;
using Microsoft.AspNetCore.Mvc;

namespace BookingService.Controllers;

[ApiController]
[Route("metrics")]
public sealed class MetricsController : ControllerBase
{
    private readonly BookingMetrics _metrics;

    public MetricsController(BookingMetrics metrics) => _metrics = metrics;

    /// <summary>
    /// Текущие значения показателей в JSON-формате для наглядной проверки.
    /// </summary>
    [HttpGet]
    public IActionResult Get()
    {
        var snap = _metrics.Snapshot();
        return Ok(new
        {
            transitions_ok = snap.TransitionsOk,
            transitions_fail = snap.TransitionsFail,
            duplicates = snap.Duplicates,
            compensations = snap.Compensations,
            step_latency_ms = snap.StepLatencyMs
        });
    }
}
