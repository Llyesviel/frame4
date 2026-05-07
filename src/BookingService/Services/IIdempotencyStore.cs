using BookingService.Models;

namespace BookingService.Services;

/// <summary>
/// Хранилище результатов обработки событий по (ProcessKey, IdempotencyKey).
/// При повторной доставке события с тем же ключом идемпотентности служба
/// должна вернуть сохранённый ранее результат и не менять состояние.
/// </summary>
public interface IIdempotencyStore
{
    bool TryGet(string processKey, string idempotencyKey, out EventResponse? cached);
    void Save(string processKey, string idempotencyKey, EventResponse response);
}
