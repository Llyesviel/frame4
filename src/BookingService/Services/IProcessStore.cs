using BookingService.Models;

namespace BookingService.Services;

/// <summary>
/// Хранилище процессов по ключу процесса. Реализация должна быть
/// потокобезопасной и поддерживать атомарное обновление состояния.
/// </summary>
public interface IProcessStore
{
    ProcessInstance GetOrCreate(string processKey);
    ProcessInstance? Get(string processKey);
    IReadOnlyCollection<ProcessInstance> All();
}
