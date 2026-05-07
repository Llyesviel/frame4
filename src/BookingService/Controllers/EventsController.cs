using BookingService.Middleware;
using BookingService.Models;
using BookingService.Services;
using Microsoft.AspNetCore.Mvc;

namespace BookingService.Controllers;

[ApiController]
[Route("api/events")]
public sealed class EventsController : ControllerBase
{
    private readonly BookingStateMachine _sm;

    public EventsController(BookingStateMachine sm) => _sm = sm;

    /// <summary>
    /// Принимает событие от клиента, проверяет идемпотентность по
    /// (processKey, idempotencyKey), делает переход машины состояний либо
    /// запускает компенсацию при сбое. Возвращает ответ со сквозным
    /// идентификатором корреляции.
    /// </summary>
    [HttpPost]
    public ActionResult<EventResponse> Post([FromBody] EventRequest request)
    {
        if (request is null) return BadRequest(new { error = "body is required" });
        var correlationId = HttpContext.GetCorrelationId();
        try
        {
            var response = _sm.Handle(request, correlationId);
            return Ok(response);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message, correlationId });
        }
    }
}
