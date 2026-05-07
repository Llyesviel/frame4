namespace BookingService.Models;

/// <summary>
/// Экземпляр процесса бронирования, хранящийся в памяти по ключу процесса.
/// </summary>
public sealed class ProcessInstance
{
    public required string ProcessKey { get; init; }
    public ProcessState State { get; set; } = ProcessState.New;
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<TransitionRecord> History { get; } = new();
}

public sealed record TransitionRecord(
    DateTimeOffset At,
    ProcessState From,
    ProcessState To,
    ProcessEventType? Event,
    string CorrelationId,
    string IdempotencyKey,
    bool IsCompensation,
    string? Note);
