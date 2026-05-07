# frame4

# Практическое занятие №4 — Веб-служба бронирования переговорки

Учебная ASP.NET Core 8 веб-служба, моделирующая процесс из четырёх шагов,
устойчивая к повторной доставке событий и частичным сбоям. Сервис
наблюдаем: по журналам и показателям видно, что произошло, на каком шаге
и почему.

Реализация соответствует диаграммам преподавателя: машине состояний
(`Новый → ЗаявкаПринята → РесурсЗабронирован → ДоступВыдан → Завершён`
плюс `Ошибка` и `КомпенсацияВыполнена`) и потоку обработки события
(идентификатор корреляции → проверка идемпотентности → переход →
возможная компенсация → журнал → метрики → ответ).

## Состав репозитория

```
4frames/
├── BookingService.sln
├── README.md                 # этот файл
├── REPORT.md                 # пошаговая инструкция по оформлению отчёта
├── task.md                   # исходное задание
├── src/BookingService/       # основной проект ASP.NET Core 8
└── tests/BookingService.Tests/   # xUnit тесты (9 шт.)
```

## Требования

- .NET SDK, способный собрать `net8.0` (подойдёт .NET 8 SDK или выше,
  например .NET 10 SDK — проверено на `10.0.200-preview`).
- Windows / Linux / macOS — зависимостей от ОС нет.

## Сборка и запуск

```powershell
# Из корня репозитория
dotnet restore
dotnet build BookingService.sln -c Release
dotnet test  BookingService.sln --nologo
dotnet run --project src/BookingService/BookingService.csproj
```

После запуска API доступно на `http://localhost:5080`.
Swagger UI: `http://localhost:5080/swagger`.

## Машина состояний

| Событие        | Из состояния        | В состояние         |
|----------------|---------------------|---------------------|
| `Accept`       | `New`               | `RequestAccepted`   |
| `Book`         | `RequestAccepted`   | `ResourceBooked`    |
| `GrantAccess`  | `ResourceBooked`    | `AccessGranted`     |
| `Complete`     | `AccessGranted`     | `Completed`         |

Сбой шага:

- На шаге `GrantAccess` срабатывает **компенсация** — откат брони, процесс
  переходит в терминальное состояние `Compensated`, увеличивается
  счётчик `booking.compensations`.
- На других шагах процесс переходит в терминальное состояние `Failed`.

Состояния `Completed`, `Failed`, `Compensated` — терминальные,
дальнейшие события на них отклоняются.

## HTTP API

### POST `/api/events` — принять событие

Заголовок (не обязательный): `X-Correlation-Id: <любая строка>`.
Если не задан — будет сгенерирован сервисом и возвращён в ответе.

Тело:

```json
{
  "processKey": "ROOM-42",
  "idempotencyKey": "ev-001",
  "event": "Accept",
  "simulateFailure": false
}
```

Поле `event` — одно из: `Accept`, `Book`, `GrantAccess`, `Complete`.

Ответ:

```json
{
  "processKey": "ROOM-42",
  "correlationId": "a1b2c3...",
  "state": "RequestAccepted",
  "duplicate": false,
  "compensated": false,
  "failed": false,
  "error": null,
  "latencyMs": 3
}
```

### GET `/api/processes/{processKey}` — снэпшот процесса и история переходов

### GET `/api/processes` — список всех процессов в памяти

### GET `/metrics` — JSON с показателями

```json
{
  "transitions_ok": 3,
  "transitions_fail": 1,
  "duplicates": 2,
  "compensations": 1,
  "step_latency_ms": {
    "Accept": { "count": 1, "avgMs": 2.1, "minMs": 2.1, "maxMs": 2.1 }
  }
}
```

Те же метрики публикуются через `System.Diagnostics.Metrics` под именем
Meter'а `BookingService` и подхватываются любым совместимым
экспортёром (OpenTelemetry, `dotnet-counters` и т. п.):

```powershell
dotnet tool install --global dotnet-counters
dotnet-counters monitor -n BookingService --counters BookingService
```

### GET `/health/live` — проверка живости

Всегда возвращает `Healthy` пока процесс жив.

### GET `/health/ready` — проверка готовности

Становится `Unhealthy` при критической деградации:

- вручную установленный флаг (`POST /api/admin/degrade?value=true`), либо
- доля ошибок по переходам ≥ порога (`Readiness:ErrorRateThreshold`,
  по умолчанию `0.5`), при наличии достаточного числа измерений
  (`Readiness:MinSamplesForRateCheck`, по умолчанию `10`).

### POST `/api/admin/degrade?value=true|false`

Вручную переключает флаг деградации для демонстрации проверки
готовности.

## Демонстрация (PowerShell, `curl.exe`)

```powershell
$base = "http://localhost:5080"

# Счастливый путь
curl.exe -s -X POST "$base/api/events" -H "Content-Type: application/json" `
  -H "X-Correlation-Id: cor-happy" `
  -d '{"processKey":"ROOM-42","idempotencyKey":"e1","event":"Accept"}'

curl.exe -s -X POST "$base/api/events" -H "Content-Type: application/json" `
  -H "X-Correlation-Id: cor-happy" `
  -d '{"processKey":"ROOM-42","idempotencyKey":"e2","event":"Book"}'

# Повторная доставка того же события — состояние НЕ меняется
curl.exe -s -X POST "$base/api/events" -H "Content-Type: application/json" `
  -H "X-Correlation-Id: cor-happy" `
  -d '{"processKey":"ROOM-42","idempotencyKey":"e2","event":"Book"}'

# Сбой на шаге GrantAccess → компенсация, состояние Compensated
curl.exe -s -X POST "$base/api/events" -H "Content-Type: application/json" `
  -H "X-Correlation-Id: cor-happy" `
  -d '{"processKey":"ROOM-42","idempotencyKey":"e3","event":"GrantAccess","simulateFailure":true}'

# Снэпшот
curl.exe -s "$base/api/processes/ROOM-42"

# Метрики и health
curl.exe -s "$base/metrics"
curl.exe -s "$base/health/live"
curl.exe -s "$base/health/ready"

# Ручная деградация → /health/ready вернёт 503
curl.exe -s -X POST "$base/api/admin/degrade?value=true"
curl.exe -s -o NUL -w "%{http_code}`n" "$base/health/ready"
curl.exe -s -X POST "$base/api/admin/degrade?value=false"
```

## Журналирование и корреляция

- Middleware `CorrelationIdMiddleware` извлекает заголовок
  `X-Correlation-Id` или генерирует новый, прокидывает его в log scope
  и кладёт обратно в ответ.
- Машина состояний открывает вложенный scope с
  `processKey`, `idempotencyKey`, `event`, поэтому каждая запись
  журнала содержит полный контекст.
- В журнал попадают: удачные переходы, повторные доставки (duplicates),
  сбои шагов, выполненные компенсации и отклонённые недопустимые
  переходы.

## Тесты

`tests/BookingService.Tests` — 9 тестов xUnit:

- счастливый путь по всем четырём шагам;
- идемпотентность при повторной доставке;
- компенсация при сбое `GrantAccess`;
- сбой на других шагах без компенсации;
- отклонение недопустимого перехода без изменения состояния;
- отклонение событий в терминальном состоянии;
- `DegradationMonitor` — ручной флаг, превышение доли ошибок, порог
  числа измерений.

```powershell
dotnet test BookingService.sln --nologo
```

## Соответствие функциональному минимуму

| Требование задания | Реализация |
|---|---|
| ≥ 4 состояния и переходы по событиям | `ProcessState` (7 состояний), `BookingStateMachine.GetExpectedTransition` |
| Хранение состояния в памяти по ключу процесса | `InMemoryProcessStore` (`ConcurrentDictionary`) |
| Идемпотентность по ключу, повтор не меняет состояние | `InMemoryIdempotencyStore`, ветка `Duplicate` в `BookingStateMachine.Handle` |
| Одна компенсация, откат шага при сбое следующего | Компенсация `ResourceBooked → Compensated` при сбое `GrantAccess` |
| Журнал переходов, повторов, компенсаций с корреляцией | `ILogger` + `CorrelationIdMiddleware` + log scopes |
| Liveness и Readiness, readiness падает при деградации | `/health/live`, `/health/ready`, `ReadinessHealthCheck`, `DegradationMonitor` |
| Метрики: успехи, ошибки, повторы, компенсации, задержки | `BookingMetrics` + `/metrics` + Meter `BookingService` |
