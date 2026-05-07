using System.Collections.Concurrent;
using BookingService.Models;

namespace BookingService.Services;

public sealed class InMemoryIdempotencyStore : IIdempotencyStore
{
    private readonly ConcurrentDictionary<string, EventResponse> _cache = new(StringComparer.Ordinal);

    public bool TryGet(string processKey, string idempotencyKey, out EventResponse? cached)
    {
        var key = BuildKey(processKey, idempotencyKey);
        if (_cache.TryGetValue(key, out var value))
        {
            cached = value;
            return true;
        }

        cached = null;
        return false;
    }

    public void Save(string processKey, string idempotencyKey, EventResponse response)
    {
        _cache[BuildKey(processKey, idempotencyKey)] = response;
    }

    private static string BuildKey(string processKey, string idempotencyKey)
        => $"{processKey}::{idempotencyKey}";
}
