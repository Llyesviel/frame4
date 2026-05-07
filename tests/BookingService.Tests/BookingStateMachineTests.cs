using BookingService.Models;
using BookingService.Observability;
using BookingService.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookingService.Tests;

public class BookingStateMachineTests
{
    private static BookingStateMachine CreateSut(out BookingMetrics metrics)
    {
        metrics = new BookingMetrics();
        return new BookingStateMachine(
            new InMemoryProcessStore(),
            new InMemoryIdempotencyStore(),
            metrics,
            NullLogger<BookingStateMachine>.Instance);
    }

    private static EventResponse Send(BookingStateMachine sm, string p, string idem, ProcessEventType e,
        bool fail = false) =>
        sm.Handle(new EventRequest
        {
            ProcessKey = p,
            IdempotencyKey = idem,
            Event = e,
            SimulateFailure = fail
        }, correlationId: "cor-test");

    [Fact]
    public void Happy_path_walks_through_all_four_states()
    {
        var sm = CreateSut(out var metrics);

        Assert.Equal(ProcessState.RequestAccepted, Send(sm, "P1", "e1", ProcessEventType.Accept).State);
        Assert.Equal(ProcessState.ResourceBooked,  Send(sm, "P1", "e2", ProcessEventType.Book).State);
        Assert.Equal(ProcessState.AccessGranted,   Send(sm, "P1", "e3", ProcessEventType.GrantAccess).State);
        Assert.Equal(ProcessState.Completed,       Send(sm, "P1", "e4", ProcessEventType.Complete).State);

        var snap = metrics.Snapshot();
        Assert.Equal(4, snap.TransitionsOk);
        Assert.Equal(0, snap.TransitionsFail);
        Assert.Equal(0, snap.Duplicates);
        Assert.Equal(0, snap.Compensations);
    }

    [Fact]
    public void Duplicate_delivery_does_not_change_state_and_returns_same_result()
    {
        var sm = CreateSut(out var metrics);
        var first = Send(sm, "P2", "same-key", ProcessEventType.Accept);
        var second = Send(sm, "P2", "same-key", ProcessEventType.Accept);
        var third = Send(sm, "P2", "same-key", ProcessEventType.Book); // тот же ключ идемпотентности!

        Assert.False(first.Duplicate);
        Assert.True(second.Duplicate);
        Assert.True(third.Duplicate);
        Assert.Equal(ProcessState.RequestAccepted, first.State);
        Assert.Equal(ProcessState.RequestAccepted, second.State);
        Assert.Equal(ProcessState.RequestAccepted, third.State);

        var snap = metrics.Snapshot();
        Assert.Equal(1, snap.TransitionsOk);
        Assert.Equal(2, snap.Duplicates);
    }

    [Fact]
    public void Failure_on_GrantAccess_triggers_compensation_and_moves_to_Compensated()
    {
        var sm = CreateSut(out var metrics);
        Send(sm, "P3", "a", ProcessEventType.Accept);
        Send(sm, "P3", "b", ProcessEventType.Book);
        var result = Send(sm, "P3", "c", ProcessEventType.GrantAccess, fail: true);

        Assert.True(result.Failed);
        Assert.True(result.Compensated);
        Assert.Equal(ProcessState.Compensated, result.State);

        var snap = metrics.Snapshot();
        Assert.Equal(1, snap.Compensations);
        Assert.True(snap.TransitionsFail >= 1);
    }

    [Fact]
    public void Failure_on_other_step_moves_to_Failed_without_compensation()
    {
        var sm = CreateSut(out var metrics);
        var result = Send(sm, "P4", "a", ProcessEventType.Accept, fail: true);

        Assert.True(result.Failed);
        Assert.False(result.Compensated);
        Assert.Equal(ProcessState.Failed, result.State);

        var snap = metrics.Snapshot();
        Assert.Equal(0, snap.Compensations);
        Assert.Equal(1, snap.TransitionsFail);
    }

    [Fact]
    public void Invalid_transition_is_rejected_without_changing_state()
    {
        var sm = CreateSut(out _);
        var result = Send(sm, "P5", "a", ProcessEventType.Complete); // из New нельзя в Completed
        Assert.True(result.Failed);
        Assert.Equal(ProcessState.New, result.State);
        Assert.Contains("Недопустимый переход", result.Error);
    }

    [Fact]
    public void Terminal_state_rejects_further_events()
    {
        var sm = CreateSut(out _);
        Send(sm, "P6", "1", ProcessEventType.Accept);
        Send(sm, "P6", "2", ProcessEventType.Book);
        Send(sm, "P6", "3", ProcessEventType.GrantAccess);
        Send(sm, "P6", "4", ProcessEventType.Complete);

        var after = Send(sm, "P6", "5", ProcessEventType.Accept);
        Assert.True(after.Failed);
        Assert.Equal(ProcessState.Completed, after.State);
    }
}

public class DegradationMonitorTests
{
    [Fact]
    public void Manual_flag_marks_system_as_degraded()
    {
        var m = new DegradationMonitor();
        m.SetDegraded(true);
        var (degraded, _) = m.Evaluate(new MetricsSnapshot(0, 0, 0, 0,
            new Dictionary<string, LatencySnapshot>()));
        Assert.True(degraded);
    }

    [Fact]
    public void Error_rate_above_threshold_marks_degraded()
    {
        var m = new DegradationMonitor(errorRateThreshold: 0.5, minSamples: 10);
        var snap = new MetricsSnapshot(
            TransitionsOk: 4, TransitionsFail: 6,
            Duplicates: 0, Compensations: 0,
            StepLatencyMs: new Dictionary<string, LatencySnapshot>());
        var (degraded, reason) = m.Evaluate(snap);
        Assert.True(degraded);
        Assert.Contains("error_rate", reason);
    }

    [Fact]
    public void Below_min_samples_does_not_trigger()
    {
        var m = new DegradationMonitor(errorRateThreshold: 0.1, minSamples: 100);
        var snap = new MetricsSnapshot(1, 5, 0, 0, new Dictionary<string, LatencySnapshot>());
        var (degraded, _) = m.Evaluate(snap);
        Assert.False(degraded);
    }
}
