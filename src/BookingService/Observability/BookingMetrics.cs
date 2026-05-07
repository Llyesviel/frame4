using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using BookingService.Models;

namespace BookingService.Observability;

/// <summary>
/// Показатели процесса, предусмотренные заданием:
/// - счётчики успешных и ошибочных переходов,
/// - счётчик повторных доставок (идемпотентных срабатываний),
/// - счётчик компенсаций,
/// - грубая оценка задержки по шагам (гистограмма).
/// Наряду с экспортом в OpenTelemetry/Meter API, значения доступны через
/// эндпоинт /metrics для наглядной проверки преподавателем.
/// </summary>
public sealed class BookingMetrics
{
    public const string MeterName = "BookingService";

    private readonly Meter _meter;
    private readonly Counter<long> _transitionsOk;
    private readonly Counter<long> _transitionsFail;
    private readonly Counter<long> _duplicates;
    private readonly Counter<long> _compensations;
    private readonly Histogram<double> _stepLatencyMs;

    // Зеркальные "читаемые" значения для /metrics.
    private long _transitionsOkValue;
    private long _transitionsFailValue;
    private long _duplicatesValue;
    private long _compensationsValue;
    private readonly ConcurrentDictionary<string, LatencyAggregate> _stepLatency = new();

    public BookingMetrics()
    {
        _meter = new Meter(MeterName, "1.0.0");
        _transitionsOk = _meter.CreateCounter<long>("booking.transitions.ok", unit: "1",
            description: "Количество успешных переходов машины состояний");
        _transitionsFail = _meter.CreateCounter<long>("booking.transitions.fail", unit: "1",
            description: "Количество ошибочных переходов машины состояний");
        _duplicates = _meter.CreateCounter<long>("booking.events.duplicate", unit: "1",
            description: "Количество повторных доставок событий, отклонённых идемпотентностью");
        _compensations = _meter.CreateCounter<long>("booking.compensations", unit: "1",
            description: "Количество выполненных компенсаций");
        _stepLatencyMs = _meter.CreateHistogram<double>("booking.step.latency", unit: "ms",
            description: "Задержка обработки шага, миллисекунды");
    }

    public void TransitionSucceeded(ProcessEventType evt, double latencyMs)
    {
        Interlocked.Increment(ref _transitionsOkValue);
        _transitionsOk.Add(1, KeyValuePair.Create<string, object?>("event", evt.ToString()));
        RecordLatency(evt, latencyMs);
    }

    public void TransitionFailed(ProcessEventType evt, double latencyMs)
    {
        Interlocked.Increment(ref _transitionsFailValue);
        _transitionsFail.Add(1, KeyValuePair.Create<string, object?>("event", evt.ToString()));
        RecordLatency(evt, latencyMs);
    }

    public void DuplicateIgnored()
    {
        Interlocked.Increment(ref _duplicatesValue);
        _duplicates.Add(1);
    }

    public void CompensationPerformed()
    {
        Interlocked.Increment(ref _compensationsValue);
        _compensations.Add(1);
    }

    private void RecordLatency(ProcessEventType evt, double latencyMs)
    {
        _stepLatencyMs.Record(latencyMs, KeyValuePair.Create<string, object?>("event", evt.ToString()));
        _stepLatency.AddOrUpdate(evt.ToString(),
            _ => new LatencyAggregate(1, latencyMs, latencyMs, latencyMs),
            (_, agg) => agg.Add(latencyMs));
    }

    public MetricsSnapshot Snapshot()
    {
        var latency = _stepLatency.ToDictionary(
            kv => kv.Key,
            kv => new LatencySnapshot(kv.Value.Count, Math.Round(kv.Value.TotalMs / Math.Max(1, kv.Value.Count), 2),
                Math.Round(kv.Value.MinMs, 2), Math.Round(kv.Value.MaxMs, 2)));

        return new MetricsSnapshot(
            Interlocked.Read(ref _transitionsOkValue),
            Interlocked.Read(ref _transitionsFailValue),
            Interlocked.Read(ref _duplicatesValue),
            Interlocked.Read(ref _compensationsValue),
            latency);
    }

    private sealed class LatencyAggregate
    {
        public long Count;
        public double TotalMs;
        public double MinMs;
        public double MaxMs;

        public LatencyAggregate(long count, double total, double min, double max)
        {
            Count = count; TotalMs = total; MinMs = min; MaxMs = max;
        }

        public LatencyAggregate Add(double value)
        {
            lock (this)
            {
                Count++;
                TotalMs += value;
                if (value < MinMs) MinMs = value;
                if (value > MaxMs) MaxMs = value;
            }
            return this;
        }
    }
}

public sealed record MetricsSnapshot(
    long TransitionsOk,
    long TransitionsFail,
    long Duplicates,
    long Compensations,
    IReadOnlyDictionary<string, LatencySnapshot> StepLatencyMs);

public sealed record LatencySnapshot(long Count, double AvgMs, double MinMs, double MaxMs);
