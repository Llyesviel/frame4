namespace BookingService.Models;

/// <summary>
/// Состояния машины состояний процесса бронирования.
/// Соответствуют диаграмме преподавателя: Новый -> ЗаявкаПринята ->
/// РесурсЗабронирован -> ДоступВыдан -> Завершён, плюс терминальные
/// КомпенсацияВыполнена и Ошибка.
/// </summary>
public enum ProcessState
{
    New = 0,
    RequestAccepted = 1,
    ResourceBooked = 2,
    AccessGranted = 3,
    Completed = 4,
    Compensated = 5,
    Failed = 6
}

public enum ProcessEventType
{
    Accept = 0,
    Book = 1,
    GrantAccess = 2,
    Complete = 3
}
