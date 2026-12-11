# MasterDataService

> Сервис мастер-данных промышленного предприятия: заводы, оборудование, датчики (теги), единицы измерения и формулы. Публикует изменения в Kafka для подписчиков через **Outbox-паттерн** с гарантией at-least-once.

---

## 📖 Зачем нужен

**MasterDataService** — это **мастер-система** (справочник) для промышленного предприятия. В отличие от оперативных сервисов (SCADA, историки, аналитика), здесь хранятся **медленно меняющиеся справочные данные**:

- какие заводы существуют
- какое оборудование стоит на каждом заводе
- какие датчики (теги) привязаны к оборудованию
- в каких единицах они измеряются
- по каким формулам считаются

**Зачем это отдельным сервисом?** В типичной промышленной архитектуре десятки систем нуждаются в этих данных: SCADA, BI-аналитика, MDM-хаб, кеш-слой, интеграция с 1С, мобильное приложение. Дёргать их всех по HTTP — плохо (один упал → всё встало, нет истории изменений, нет replay). Поэтому MasterDataService:

1. Хранит справочник в **PostgreSQL**.
2. **Публикует каждое изменение** в Kafka-топик `equipment-events`.
3. Гарантирует, что события **не потеряются**, даже если Kafka лежит — через **Outbox-паттерн**.

Другие сервисы подписываются на топик и строят свои read-модели, кеши, индексы.

### Ключевые сценарии

- **Создание/обновление/удаление оборудования** → HTTP API → БД + Outbox → Kafka.
- **Чтение справочника** → HTTP API → БД (без событий — GET не меняет состояние).
- **Kafka недоступна** → API продолжает принимать write, события ждут в таблице `OutboxMessages`, фоновый воркер доставит их, когда Kafka вернётся.

---

## 🏗 Архитектура

Проект построен по принципам **Clean Architecture** с разделением на слои и направлением зависимостей «внутрь»:

```
Domain ← Application ← Infrastructure ← API
```

- **Domain** — сущности и доменные события. **Не зависит ни от чего.**
- **Application** — бизнес-логика (`EquipmentService`), DTO, интерфейсы репозиториев (`IRepository<T>`, `IOutboxWriter`), валидаторы. Зависит только от Domain.
- **Infrastructure** — реализации: EF Core (`AppDbContext`, `GenericRepository<T>`), Kafka (`KafkaMessageProducer`), Outbox (`OutboxWriter`, `OutboxProcessor`), миграции. Зависит от Application и Domain.
- **API (`MasterDataService`)** — ASP.NET Core, контроллеры, middleware, DI-контейнер, `Program.cs`. Зависит от всех.

![Архитектура](docs/images/architecture.png)


### Поток запроса `POST /api/equipment`

```
HTTP POST /api/equipment
  │
  ▼
EquipmentController  ── FluentValidation (400 при ошибке)
  │
  ▼
EquipmentService.CreateAsync
  │
  ├── IRepository<Plant>.GetByIdAsync (проверка FK)
  ├── IRepository<Equipment>.AddAsync
  ├── IOutboxWriter.AddAsync ("CreateEquipmentEvent", payload)
  └── IRepository.SaveChangesAsync   ← ОДНА транзакция: Equipment + Outbox
       │
       ▼
   PostgreSQL
       │
       ▼  (раз в 5 секунд)
OutboxProcessor (BackgroundService)
  │  SELECT ... WHERE ProcessedAt IS NULL
  │           FOR UPDATE SKIP LOCKED
  ▼
KafkaMessageProducer.ProduceAsync → Kafka topic `equipment-events`
  │
  ▼
UPDATE OutboxMessages SET ProcessedAt = NOW()
```

![sequence-диаграмма запроса POST /api/equipment](docs/images/sequence.png)

### Outbox-паттерн — зачем

**Проблема dual-write:** если писать в БД и Kafka по отдельности, при падении одной из сторон данные и события расходятся.

**Решение:**

1. В **той же транзакции**, что и бизнес-данные, пишем строку в `OutboxMessages`.
2. Фоновый `OutboxProcessor` раз в 5 секунд выбирает необработанные сообщения с `FOR UPDATE SKIP LOCKED` (безопасно при нескольких инстансах сервиса) и публикует в Kafka.
3. После успеха ставит `ProcessedAt = NOW()`. При ошибке — `RetryCount++`, `LastError`.
4. `RetryCount < 50` — защита от бесконечного цикла.

**Гарантия:** at-least-once. Событие не потеряется, даже если Kafka лежит часами.

![Outbox-паттерн](docs/images/outbox-pattern.png)

---

## 🗄 Схема базы данных

PostgreSQL, EF Core 8. Таблицы:


![ER-Диаграмма БД](docs/images/db_schema.png)

---

## Технологический стек

<div align="left">
  <img src="https://skillicons.dev/icons?i=cs,dotnet,postgres,kafka,redis,docker" height="40" alt="C#, .NET 8, PostgreSQL 15, Apache Kafka 3.7, Redis 7.2, Docker" />
</div>

## 🧪 Тесты

Есть **Unit-тесты** на бизнес-логику `EquipmentService` — 5 тестов, покрывают критические сценарии:

| Тест | Что проверяет |
|---|---|
| `CreateAsync_WithValidPlant_SavesEquipmentAndOutbox` | Успешное создание: `AddAsync` + `SaveChangesAsync` + запись в outbox с правильным payload |
| `CreateAsync_WithMissingPlant_ThrowsArgumentException` | Если `PlantId` не существует → `ArgumentException`, **без записи** в БД и outbox |
| `UpdateAsync_WithExistingEquipment_PublishesOutbox` | Успешное обновление: событие `UpdateEquipmentEvent` уходит в outbox |
| `UpdateAsync_WithMissingEquipment_ReturnsNull` | Если `Equipment` не найден → `null`, **без записи** в outbox |
| `DeleteAsync_WithExistingEquipment_RemovesAndPublishesOutbox` | Удаление: `Delete` + событие `DeleteEquipmentEvent` |

**Ключевая идея:** тесты проверяют, что запись в outbox происходит **только при успешной бизнес-операции** — это и есть гарантия outbox-паттерна.

### Запуск тестов

```bash
dotnet test tests/Application.Tests/Application.Tests.csproj
```



### Что ещё предстоит (roadmap)

- **Integration-тесты**  — Testcontainers + `WebApplicationFactory`: реальные Postgres + Kafka в контейнерах, полный e2e-сценарий `POST → БД → Outbox → Kafka`.
- **API-тесты** — контрактные тесты эндпоинтов.
- **Нагрузочное тестирование** — k6/NBomber.

---

## 🚀 Инструкция по запуску

### Предварительные требования

- **.NET 8 SDK** — [скачать](https://dotnet.microsoft.com/download/dotnet/8.0)
- **Docker** + **Docker Compose v2**
- (опционально) `dotnet-ef` для миграций: `dotnet tool install --global dotnet-ef`

### 1. Клонирование

```bash
git clone <repo-url>
cd MasterDataService
```

### 2. Поднять инфраструктуру

```bash
docker compose up -d postgres kafka debezium kafka-ui redis
```

Дождаться healthy:

```bash
docker compose ps
```

Все сервисы в статусе `Up (healthy)`.

### 3. Применить миграции

```bash
dotnet ef database update \
  --project src/Infrastructure \
  --startup-project MasterDataService
```

### 4. Запустить API

```bash
dotnet run --project MasterDataService
```

API будет на `http://localhost:5041` (порт из `launchSettings.json`).
Swagger UI: `http://localhost:5041/swagger`.

### 5. Проверить health

```bash
curl http://localhost:5041/health/live    # → 200 Healthy (процесс жив)
curl http://localhost:5041/health/ready   # → 200 Healthy (Postgres доступен)
curl http://localhost:5041/health/kafka   # → 200 Healthy (Kafka доступна)
```

**Логика:**
- `/health/live` — процесс жив, без проверки зависимостей (K8s не должен рестартовать pod)
- `/health/ready` — **только Postgres** (K8s шлёт трафик только когда БД доступна)
- `/health/kafka` — **Kafka отдельно** (для алертинга; падение Kafka не должно убирать pod из балансировки)

### 6. Создать первый завод (напрямую в БД, эндпоинта пока нет)

```bash
docker compose exec postgres psql -U postgres -d MasterDataDb -c \
  "INSERT INTO \"Plants\" (\"Id\", \"Name\", \"Code\") VALUES (gen_random_uuid(), 'Test Plant', 'PLANT-001') RETURNING \"Id\";"
```

Скопировать `Id` из вывода.

### 7. Создать оборудование через API

```bash
curl -X POST http://localhost:5041/api/equipment \
  -H 'Content-Type: application/json' \
  -d '{"plantId":"<вставь-UUID>","name":"Pump A1"}'
```

Ответ: `201 Created` с `EquipmentResponseDto`.

### 8. Проверить Outbox и Kafka

**В БД:**
```bash
docker compose exec postgres psql -U postgres -d MasterDataDb -c \
  'SELECT "EventType", "RetryCount", "ProcessedAt" FROM "OutboxMessages" ORDER BY "CreatedAt" DESC LIMIT 5;'
```
Через 5 секунд после создания `ProcessedAt` должен быть заполнен.

**В Kafka UI:** `http://localhost:8080` → Topics → `equipment-events` → Messages.

### 9. Полный запуск в Docker

```bash
docker compose up --build -d
```

| Сервис | Порт | Что |
|---|---|---|
| API | `5000`, `5001` | MasterDataService |
| PostgreSQL | `5432` | `MasterDataDb`, `postgres/postgres123` |
| Kafka | `9092` (external), `9093` (internal) | брокер |
| Debezium | `8083` | Kafka Connect (CDC) |
| Kafka UI | `8080` | UI для топиков |
| Redis | `6379` | кеш |

### 10. Остановить

```bash
docker compose down           # остановить
docker compose down -v        # остановить + удалить volumes (данные БД)
```

---

## 📂 Структура проекта

```
MasterDataService/
├── MasterDataService/                  
│   ├── Contollers/
│   │   └── EquipmentController.cs        
│   ├── Middleware/
│   │   └── ExceptionHandlingMiddleware.cs  
│   ├── Properties/
│   │   └── launchSettings.json
│   ├── appsettings.json                  
│   ├── appsettings.Development.json
│   ├── Program.cs                       
│   └── MasterDataService.csproj
│
├── src/
│   ├── Domain/                           
│   │   ├── Entities/
│   │   │   ├── Equipment.cs
│   │   │   ├── Formula.cs
│   │   │   ├── MeasurementUnit.cs
│   │   │   ├── Plant.cs
│   │   │   └── Tag.cs
│   │   └── Events/
│   │       ├── Events.cs                 # CreateEquipmentEvent, Update, Delete
│   │       └── IDomainEvent.cs
│   │
│   ├── Application/                      # Бизнес-логика
│   │   ├── DTOs/
│   │   │   ├── EquipmentCreateDto.cs
│   │   │   ├── EquipmentResponseDto.cs
│   │   │   └── EquipmentUpdateDto.cs
│   │   ├── Interfaces/
│   │   │   ├── IOutboxWriter.cs          # ← интерфейс здесь, реализация в Infrastructure
│   │   │   ├── Messaging/
│   │   │   │   └── IMessageProducer.cs
│   │   │   ├── Repositories/
│   │   │   │   └── IRepository.cs
│   │   │   └── Services/
│   │   │       └── IEquipmentService.cs
│   │   ├── Mappings/
│   │   │   └── MappingProfile.cs
│   │   ├── Services/
│   │   │   └── EquipmentService.cs       # главная бизнес-логика
│   │   └── Validators/
│   │       ├── EquipmentCreateDtoValidator.cs
│   │       └── EquipmentUpdateDtoValidator.cs
│   │
│   └── Infrastructure/                   # Адаптеры к внешнему миру
│       ├── Interfaces/
│       │   └── Repositories/
│       │       └── GenericRepository.cs
│       ├── Messaging/
│       │   └── KafkaMessageProducer.cs
│       ├── Migrations/                   # EF Core миграции
│       ├── Outbox/
│       │   ├── OutboxMessage.cs          # сущность outbox
│       │   ├── OutboxProcessor.cs        # BackgroundService
│       │   └── OutboxWriter.cs
│       └── Persistence/
│           ├── AppDbContext.cs
│           ├── Configurations/           # IEntityTypeConfiguration<>
│           ├── DesignTimeDbContextFactory.cs
│           └── Options/
│
├── tests/
│   └── Application.Tests/
│       ├── EquipmentServiceTests.cs      # 5 unit-тестов
│       └── Application.Tests.csproj
│
├── docker-compose.yml
├── Dockerfile
├── MasterDataService.sln
└── README.md
```

---

## 🔌 API

Базовый путь: `/api`. Swagger: `http://localhost:5041/swagger`.

### `Equipment`

| Метод | Путь | Описание | Тело |
|---|---|---|---|
| `GET` | `/api/equipment` | Все единицы оборудования | — |
| `GET` | `/api/equipment/{id}` | Одна по Id | — |
| `POST` | `/api/equipment` | Создать | `EquipmentCreateDto { plantId, name }` |
| `PUT` | `/api/equipment/{id}` | Обновить | `EquipmentUpdateDto { name }` |
| `DELETE` | `/api/equipment/{id}` | Удалить | — |

Пример:

```bash
curl -X POST http://localhost:5041/api/equipment \
  -H 'Content-Type: application/json' \
  -d '{"plantId":"08e5a172-...","name":"Pump A1"}'
```

Валидация (FluentValidation) → `400 Bad Request` с `application/problem+json` и ошибками по полям:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": { "Name": ["Name is required."] },
  "traceId": "00-9132df63..."
}
```

### События в Kafka

Топик: **`equipment-events`**. Ключ сообщения: `PlantId` (для партиционирования по заводам). Значение — JSON:

```json
{
  "EventType": "CreateEquipmentEvent",
  "EquipmentId": "18b224ae-ec6d-43d1-9e5a-8175e9ba6046",
  "PlantId": "08e5a172-df6d-46bd-8331-181403bc150a",
  "Name": "Pump A1",
  "Timestamp": "2026-12-10T22:04:32.6616857Z"
}
```

| Тип события | Триггер |
|---|---|
| `CreateEquipmentEvent` | `POST /api/equipment` |
| `UpdateEquipmentEvent` | `PUT /api/equipment/{id}` |
| `DeleteEquipmentEvent` | `DELETE /api/equipment/{id}` |

GET-эндпоинты **не публикуют** события (чтение не меняет состояние).

---

## 🛡 Production-фичи

- **Serilog** — структурные JSON-логи с `TraceId`, `Application`, `SourceContext`. Каждый HTTP-запрос логируется с duration (`UseSerilogRequestLogging`).
- **ExceptionHandlingMiddleware** — все исключения → RFC 7807 ProblemDetails с `traceId`, без голых `500` со stack trace.
- **Health checks** — `/health/live`, `/health/ready`, `/health/kafka` (см. выше).
- **Graceful degradation**:
  - Kafka упала → `/health/ready` остаётся `200`, API принимает `POST` за ~1 сек, событие ждёт в outbox.
  - Postgres упал → `/health/ready` → `503`, K8s отключает pod, но процесс не крашится, при восстановлении БД — автоматически подхватывает.
- **OutboxProcessor** переживает падение БД (try/catch в цикле, `OperationCanceledException` при shutdown → `break`, не роняет хост).
- **Kafka producer** — singleton, `MessageTimeoutMs=5s` (не виснет 5 минут), `SetLogHandler`/`SetErrorHandler` → Serilog (никакого сырого stderr-спама от librdkafka).

---

## 🗺 Roadmap

- [x] CRUD `Equipment` с проверкой FK на `Plant`
- [x] Outbox-паттерн с гарантией at-least-once
- [x] FluentValidation на DTO
- [x] Health checks, structured logging, ProblemDetails
- [x] Unit-тесты `EquipmentService`
- [ ] Integration-тесты (Testcontainers + `WebApplicationFactory`)
- [ ] CRUD для `Plant`, `Tag`, `MeasurementUnit`, `Formula`
- [ ] CI/CD (GitHub Actions: build → test → docker → deploy)
- [ ] OpenTelemetry (traces через Kafka headers, metrics, correlation)
- [ ] Avro/Protobuf + Schema Registry (schema evolution для подписчиков)
- [ ] Аутентификация (JWT / mTLS)
- [ ] Redis-кеш для read-эндпоинтов
- [ ] Обновление AutoMapper (16.2.0 имеет известные уязвимости NU1903; 16.x — коммерческая лицензия, рассмотреть альтернативы)
- [ ] Dead-letter queue для outbox-сообщений с `RetryCount >= 50`
- [ ] Метрики: размер outbox backlog, возраст старейшего сообщения

---

 