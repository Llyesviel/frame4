using BookingService.Services;
using Microsoft.AspNetCore.Mvc;

namespace BookingService.Controllers;

[ApiController]
[Route("api/processes")]
public sealed class ProcessesController : ControllerBase
{
    private readonly BookingStateMachine _sm;
    private readonly IProcessStore _store;

    public ProcessesController(BookingStateMachine sm, IProcessStore store)
    {
        _sm = sm;
        _store = store;
    }

    /// <summary>Возвращает снэпшот процесса по ключу.</summary>
    [HttpGet("{processKey}")]
    public IActionResult Get(string processKey)
    {
        var snap = _sm.GetSnapshot(processKey);
        if (snap is null) return NotFound(new { processKey, error = "process not found" });
        return Ok(snap);
    }

    /// <summary>Список всех процессов в памяти.</summary>
    [HttpGet]
    public IActionResult List()
    {
        var items = _store.All()
            .Select(p => new { p.ProcessKey, p.State, p.CreatedAt, p.UpdatedAt, Transitions = p.History.Count })
            .ToArray();
        return Ok(items);
    }
}
