using System.Collections.Concurrent;
using BookingService.Models;

namespace BookingService.Services;

/// <summary>
/// Потокобезопасное in-memory хранилище процессов.
/// </summary>
public sealed class InMemoryProcessStore : IProcessStore
{
    private readonly ConcurrentDictionary<string, ProcessInstance> _processes = new();

    public ProcessInstance GetOrCreate(string processKey)
    {
        if (string.IsNullOrWhiteSpace(processKey))
        {
            throw new ArgumentException("processKey is required", nameof(processKey));
        }

        return _processes.GetOrAdd(processKey, static key => new ProcessInstance
        {
            ProcessKey = key
        });
    }

    public ProcessInstance? Get(string processKey)
    {
        return _processes.TryGetValue(processKey, out var value) ? value : null;
    }

    public IReadOnlyCollection<ProcessInstance> All() => _processes.Values.ToArray();
}
