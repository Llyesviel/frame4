namespace BookingService.Models;

/// <summary>
/// Входящее событие от клиента.
/// </summary>
public sealed class EventRequest
{
    /// <summary>Ключ процесса — однозначно определяет конкретный процесс.</summary>
    public string ProcessKey { get; set; } = string.Empty;

    /// <summary>Ключ идемпотентности — однозначно определяет событие в рамках процесса.</summary>
    public string IdempotencyKey { get; set; } = string.Empty;

    /// <summary>Тип события: Accept | Book | GrantAccess | Complete.</summary>
    public ProcessEventType Event { get; set; }

    /// <summary>
    /// Если true — обработчик шага аварийно завершится. Используется для
    /// демонстрации компенсации и наблюдения за метриками ошибок.
    /// </summary>
    public bool SimulateFailure { get; set; }
}

/// <summary>
/// Ответ сервиса клиенту.
/// </summary>
public sealed class EventResponse
{
    public string ProcessKey { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public ProcessState State { get; set; }
    public bool Duplicate { get; set; }
    public bool Compensated { get; set; }
    public bool Failed { get; set; }
    public string? Error { get; set; }
    public long LatencyMs { get; set; }
}

public sealed class ProcessSnapshot
{
    public string ProcessKey { get; set; } = string.Empty;
    public ProcessState State { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public IReadOnlyList<TransitionRecord> History { get; set; } = Array.Empty<TransitionRecord>();
}
