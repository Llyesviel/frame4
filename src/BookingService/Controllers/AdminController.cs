using BookingService.Observability;
using Microsoft.AspNetCore.Mvc;

namespace BookingService.Controllers;

/// <summary>
/// Учебный административный контроллер: позволяет вручную включать и
/// выключать флаг критической деградации и просматривать показатели
/// через эндпоинт /metrics.
/// </summary>
[ApiController]
[Route("api/admin")]
public sealed class AdminController : ControllerBase
{
    private readonly DegradationMonitor _monitor;

    public AdminController(DegradationMonitor monitor) => _monitor = monitor;

    [HttpPost("degrade")]
    public IActionResult Degrade([FromQuery] bool value = true)
    {
        _monitor.SetDegraded(value);
        return Ok(new { degraded = value });
    }
}
