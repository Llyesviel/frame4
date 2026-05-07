using System.Diagnostics;
using BookingService.Models;
using BookingService.Observability;

namespace BookingService.Services;

/// <summary>
/// Машина состояний процесса бронирования.
/// Реализует переходы: New -> RequestAccepted -> ResourceBooked ->
/// AccessGranted -> Completed. При сбое на шаге GrantAccess выполняется
/// компенсация, откатывающая бронь (ResourceBooked -> Compensated).
/// Любой иной сбой ведёт в состояние Failed.
///
/// Обрабатывает идемпотентность: повторная доставка события с тем же
/// IdempotencyKey возвращает ранее сохранённый ответ и не меняет состояние.
///
/// Все операции логируются со сквозным идентификатором корреляции.
/// </summary>
public sealed class BookingStateMachine
{
    private readonly IProcessStore _store;
    private readonly IIdempotencyStore _idempotency;
    private readonly BookingMetrics _metrics;
    private readonly ILogger<BookingStateMachine> _logger;

    // Блокировки на уровне ключа процесса, чтобы параллельные события
    // одного процесса не повреждали состояние.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> _locks = new();

    public BookingStateMachine(
        IProcessStore store,
        IIdempotencyStore idempotency,
        BookingMetrics metrics,
        ILogger<BookingStateMachine> logger)
    {
        _store = store;
        _idempotency = idempotency;
        _metrics = metrics;
        _logger = logger;
    }

    public EventResponse Handle(EventRequest request, string correlationId)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ProcessKey))
            throw new ArgumentException("processKey is required", nameof(request));
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
            throw new ArgumentException("idempotencyKey is required", nameof(request));

        using var scope = _logger.BeginScope(new Dictionary<string, object>
        {
            ["correlationId"] = correlationId,
            ["processKey"] = request.ProcessKey,
            ["idempotencyKey"] = request.IdempotencyKey,
            ["event"] = request.Event.ToString()
        });

        // Проверка идемпотентности по ключу: повтор должен быть проигнорирован
        // и вернуть тот же результат без изменения состояния.
        if (_idempotency.TryGet(request.ProcessKey, request.IdempotencyKey, out var cached) && cached is not null)
        {
            _metrics.DuplicateIgnored();
            _logger.LogInformation(
                "Повторная доставка события: идемпотентность сработала, состояние не изменяется. State={State}",
                cached.State);
            return new EventResponse
            {
                ProcessKey = cached.ProcessKey,
                CorrelationId = correlationId,
                State = cached.State,
                Duplicate = true,
                Compensated = cached.Compensated,
                Failed = cached.Failed,
                Error = cached.Error,
                LatencyMs = cached.LatencyMs
            };
        }

        var gate = _locks.GetOrAdd(request.ProcessKey, static _ => new object());
        lock (gate)
        {
            // Повторная проверка под блокировкой на случай гонки.
            if (_idempotency.TryGet(request.ProcessKey, request.IdempotencyKey, out var cached2) && cached2 is not null)
            {
                _metrics.DuplicateIgnored();
                return Duplicate(cached2, correlationId);
            }

            var instance = _store.GetOrCreate(request.ProcessKey);
            var from = instance.State;
            var sw = Stopwatch.StartNew();

            try
            {
                var (expectedFrom, to) = GetExpectedTransition(request.Event);

                if (IsTerminal(instance.State))
                {
                    var resp = Fail(instance, request, correlationId, sw,
                        $"Процесс находится в терминальном состоянии {instance.State}, событие {request.Event} невозможно");
                    return resp;
                }

                if (instance.State != expectedFrom)
                {
                    var resp = Fail(instance, request, correlationId, sw,
                        $"Недопустимый переход: из {instance.State} по событию {request.Event} (ожидалось из {expectedFrom})");
                    return resp;
                }

                // Имитация работы шага.
                if (request.SimulateFailure)
                {
                    throw new InvalidOperationException($"Сбой шага {request.Event} (симуляция)");
                }

                // Успешный переход.
                ApplyTransition(instance, from, to, request, correlationId, isCompensation: false, note: null);
                sw.Stop();
                _metrics.TransitionSucceeded(request.Event, sw.Elapsed.TotalMilliseconds);
                _logger.LogInformation(
                    "Переход выполнен: {From} -> {To} по событию {Event}, задержка {Latency} мс",
                    from, to, request.Event, sw.Elapsed.TotalMilliseconds);

                var response = new EventResponse
                {
                    ProcessKey = instance.ProcessKey,
                    CorrelationId = correlationId,
                    State = instance.State,
                    Duplicate = false,
                    Compensated = false,
                    Failed = false,
                    Error = null,
                    LatencyMs = (long)sw.Elapsed.TotalMilliseconds
                };
                _idempotency.Save(request.ProcessKey, request.IdempotencyKey, response);
                return response;
            }
            catch (Exception ex)
            {
                sw.Stop();
                return HandleFailure(instance, from, request, correlationId, sw, ex);
            }
        }
    }

    public ProcessSnapshot? GetSnapshot(string processKey)
    {
        var p = _store.Get(processKey);
        if (p is null) return null;
        return new ProcessSnapshot
        {
            ProcessKey = p.ProcessKey,
            State = p.State,
            CreatedAt = p.CreatedAt,
            UpdatedAt = p.UpdatedAt,
            History = p.History.ToArray()
        };
    }

    private static (ProcessState from, ProcessState to) GetExpectedTransition(ProcessEventType evt) => evt switch
    {
        ProcessEventType.Accept => (ProcessState.New, ProcessState.RequestAccepted),
        ProcessEventType.Book => (ProcessState.RequestAccepted, ProcessState.ResourceBooked),
        ProcessEventType.GrantAccess => (ProcessState.ResourceBooked, ProcessState.AccessGranted),
        ProcessEventType.Complete => (ProcessState.AccessGranted, ProcessState.Completed),
        _ => throw new ArgumentOutOfRangeException(nameof(evt), evt, "Неизвестное событие")
    };

    private static bool IsTerminal(ProcessState s)
        => s == ProcessState.Completed || s == ProcessState.Failed || s == ProcessState.Compensated;

    private void ApplyTransition(ProcessInstance instance, ProcessState from, ProcessState to,
        EventRequest request, string correlationId, bool isCompensation, string? note)
    {
        instance.State = to;
        instance.UpdatedAt = DateTimeOffset.UtcNow;
        instance.History.Add(new TransitionRecord(
            instance.UpdatedAt, from, to,
            isCompensation ? null : request.Event,
            correlationId, request.IdempotencyKey, isCompensation, note));
    }

    private EventResponse HandleFailure(ProcessInstance instance, ProcessState from,
        EventRequest request, string correlationId, Stopwatch sw, Exception ex)
    {
        _metrics.TransitionFailed(request.Event, sw.Elapsed.TotalMilliseconds);
        _logger.LogError(ex,
            "Сбой шага {Event} в состоянии {From}: {Message}",
            request.Event, from, ex.Message);

        // Согласно диаграмме преподавателя: сбой на шаге GrantAccess запускает
        // компенсацию — откат ранее выполненной брони.
        var compensated = false;
        if (request.Event == ProcessEventType.GrantAccess && from == ProcessState.ResourceBooked)
        {
            ApplyTransition(instance, from, ProcessState.Compensated, request, correlationId,
                isCompensation: true, note: "Откат брони после сбоя ВыдатьДоступ");
            _metrics.CompensationPerformed();
            _logger.LogWarning(
                "Компенсация выполнена: откат брони, новое состояние {State}",
                ProcessState.Compensated);
            compensated = true;
        }
        else
        {
            ApplyTransition(instance, from, ProcessState.Failed, request, correlationId,
                isCompensation: false, note: ex.Message);
            _logger.LogWarning(
                "Переход в состояние ошибки {State} без компенсации",
                ProcessState.Failed);
        }

        var response = new EventResponse
        {
            ProcessKey = instance.ProcessKey,
            CorrelationId = correlationId,
            State = instance.State,
            Duplicate = false,
            Compensated = compensated,
            Failed = true,
            Error = ex.Message,
            LatencyMs = (long)sw.Elapsed.TotalMilliseconds
        };
        _idempotency.Save(request.ProcessKey, request.IdempotencyKey, response);
        return response;
    }

    private EventResponse Fail(ProcessInstance instance, EventRequest request, string correlationId,
        Stopwatch sw, string reason)
    {
        sw.Stop();
        _metrics.TransitionFailed(request.Event, sw.Elapsed.TotalMilliseconds);
        _logger.LogWarning(
            "Недопустимое событие: {Reason}. Состояние не изменяется: {State}",
            reason, instance.State);

        var response = new EventResponse
        {
            ProcessKey = instance.ProcessKey,
            CorrelationId = correlationId,
            State = instance.State,
            Duplicate = false,
            Compensated = false,
            Failed = true,
            Error = reason,
            LatencyMs = (long)sw.Elapsed.TotalMilliseconds
        };
        _idempotency.Save(request.ProcessKey, request.IdempotencyKey, response);
        return response;
    }

    private static EventResponse Duplicate(EventResponse cached, string correlationId) => new()
    {
        ProcessKey = cached.ProcessKey,
        CorrelationId = correlationId,
        State = cached.State,
        Duplicate = true,
        Compensated = cached.Compensated,
        Failed = cached.Failed,
        Error = cached.Error,
        LatencyMs = cached.LatencyMs
    };
}
