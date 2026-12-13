# REST API для управления событиями

Решение `EventsService.slnx` содержит три независимо запускаемых HTTP API. В `src/` каждый сервис разделён на проекты `Domain`, `Application`, `Infrastructure` и `Presentation`.

| Сервис | Публичные маршруты | База для локального запуска | Swagger |
| --- | --- | --- | --- |
| `UsersService` | `/auth/register`, `/auth/login` | `events_users` | `http://localhost:5101/swagger` |
| `EventsService` | `/events`, `/events/{id}` | `events_catalog` | `http://localhost:5102/swagger` |
| `BookingsService` | `/events/{id}/book`, `/bookings/{id}` | `events_bookings` | `http://localhost:5103/swagger` |

У каждого сервиса свой `DbContext` и миграции в `Infrastructure/DataAccess/Migrations`. Бронь хранит ID пользователя и события, а сервис событий ведёт собственный учёт мест.

## Подтверждение и отмена через Kafka

- BookingsService проверяет пользователя через UsersService и принимает бронь со статусом `Pending`. Лимит активных броней проверяется по собственной БД. Владельцы и администраторы могут читать и отменять записи даже после удаления события из каталога.
- Фоновый обработчик меняет статус на `Confirmed` и в той же транзакции сохраняет уведомление в таблицу `booking_outbox`. После коммита отдельный обработчик отправляет JSON в топик `booking-confirmed` с ID события в качестве ключа. Запись удаляется из очереди после подтверждения доставки брокером.
- EventsService читает уведомления и списывает места. Повторное сообщение с тем же ID брони обрабатывается один раз. Подписчик логирует и пропускает уведомления об отсутствующем или начавшемся событии и брони, для которых не хватило мест. Статус `Confirmed` в API броней отражает состояние в BookingsService, а доступные места обновляются отдельно, после обработки сообщения.
- Отмена отправляется в топик `booking-cancelled`. EventsService возвращает ранее списанные места ровно один раз. Если отмена пришла раньше подтверждения, позднее подтверждение пропускается.

Оба контракта и имена топиков находятся в `EventsService.Contracts`. При старте EventsService создаёт оба топика с тремя разделами и повторяет попытку в фоне при временной недоступности Kafka.

## Локальный запуск

Понадобятся .NET SDK 10, PostgreSQL и Kafka. Запустите локальный брокер из каталога с решением:

```powershell
docker compose up -d kafka
```

Для запущенных на компьютере API адрес Kafka по умолчанию — `localhost:9092`. Для контейнеров в сети Compose используйте `kafka:29092`. Укажите адрес в `Kafka:BootstrapServers` сервисов Events и Bookings. EventsService использует группу `Kafka:ConsumerGroup` со значением `events-service` по умолчанию. Все экземпляры EventsService, работающие с одной БД, должны использовать одно и то же имя группы.

При первом запуске создайте три базы через pgAdmin или выполните команды в `psql`:

```sql
CREATE DATABASE events_users;
CREATE DATABASE events_catalog;
CREATE DATABASE events_bookings;
```

Роль из строки подключения должна иметь доступ к своей базе и право создавать таблицы. Каждый API применяет свои миграции при старте.

### Секреты и подключения

У каждого проекта `*.Presentation` есть свой файл `secrets.json` в профиле пользователя. В Visual Studio откройте его через **Manage User Secrets** в контекстном меню проекта. В Windows файлы находятся в `%APPDATA%\Microsoft\UserSecrets\<UserSecretsId>\secrets.json`. [Документация ASP.NET Core User Secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets?view=aspnetcore-10.0)

| Проект | `UserSecretsId` | База |
| --- | --- | --- |
| `UsersService.Presentation` | `EventsServiceDotnet.Users` | `events_users` |
| `EventsService.Presentation` | `EventsServiceDotnet.Events` | `events_catalog` |
| `BookingsService.Presentation` | `EventsServiceDotnet.Bookings` | `events_bookings` |

Пример для сервиса пользователей. Во всех трёх файлах используйте одинаковый `Jwt:Secret`. Для UsersService и BookingsService дополнительно задайте одинаковый `InternalApi:Key`. Для этих двух ключей сгенерируйте разные случайные значения длиной от 32 байт каждое. В строке подключения укажите учётные данные PostgreSQL и базу соответствующего сервиса.

```json
{
  "Jwt": {
    "Secret": "<секрет подписи JWT>"
  },
  "InternalApi": {
    "Key": "<ключ внутренних HTTP-запросов>"
  },
  "ConnectionStrings": {
    "Database": "Host=localhost;Port=5432;Database=events_users;Username=postgres;Password=<пароль>"
  }
}
```

Файл можно заполнить через терминал. Следующие команды создадут или обновят `secrets.json` сервиса пользователей. Для остальных сервисов подставьте их путь к проекту и имя базы из таблицы.

```powershell
$usersProject = 'src/UsersService/UsersService.Presentation/UsersService.Presentation.csproj'
dotnet user-secrets set 'Jwt:Secret' '<секрет подписи JWT>' --project $usersProject
dotnet user-secrets set 'InternalApi:Key' '<ключ внутренних HTTP-запросов>' --project $usersProject
dotnet user-secrets set 'ConnectionStrings:Database' 'Host=localhost;Port=5432;Database=events_users;Username=postgres;Password=<пароль>' --project $usersProject
```

### Запуск API

Откройте три терминала в каталоге с `EventsService.slnx`. Каждый проект `*.Presentation` содержит профиль запуска с окружением `Development`. Этот профиль загружает User Secrets и включает Swagger при обычном `dotnet run` и запуске проекта из Visual Studio.

**Терминал 1. Пользователи**

```powershell
dotnet run --project src/UsersService/UsersService.Presentation
```

**Терминал 2. События**

```powershell
dotnet run --project src/EventsService/EventsService.Presentation
```

**Терминал 3. Брони**

```powershell
dotnet run --project src/BookingsService/BookingsService.Presentation
```

При нестандартном порте UsersService укажите его адрес в `secrets.json` сервиса броней под ключом `Services:Users`.

### Первый запрос

1. В Swagger сервиса пользователей вызовите `POST /auth/register`. Для создания событий укажите `"role": "Admin"`.
2. Вызовите `POST /auth/login` с теми же логином и паролем и скопируйте `token`.
3. В Swagger сервиса событий нажмите **Authorize**, вставьте токен и создайте событие через `POST /events`. В Swagger сервиса броней авторизуйтесь тем же токеном и вызовите `POST /events/{id}/book` с ID созданного события.
4. Проверьте `GET /bookings/{id}` до перехода в `Confirmed`, а затем `availableSeats` в `GET /events/{id}`. После `DELETE /bookings/{id}` место вернётся, когда EventsService обработает отмену.

## Directory.Build.props

[Файл `src/Directory.Build.props`](src/Directory.Build.props) задаёт общие настройки сборки для проектов под `src/`. MSBuild автоматически ищет этот файл вверх по дереву от каталога каждого `.csproj` и импортирует ближайший. [Документация MSBuild](https://learn.microsoft.com/visualstudio/msbuild/customize-by-directory)

- `TargetFramework=net10.0` задаёт целевую платформу .NET 10.
- `ImplicitUsings=enable` включает стандартные директивы `using`, которые генерирует SDK.
- `Nullable=enable` включает анализ ссылок, которые могут содержать `null`.

Проекты под `tests/` находятся вне `src/` и задают эти свойства в своих `.csproj`.

## Тесты

Юнит-тесты в `tests/Services.UnitTests` проверяют доменные правила и сценарии авторизации, событий и броней, а также JSON-контракт. Они запускаются без PostgreSQL и Docker.

```powershell
dotnet test tests/Services.UnitTests/Services.UnitTests.csproj
```

`dotnet test EventsService.slnx` запускает юнит-тесты и сквозные тесты трёх API. Сквозные тесты по умолчанию поднимают PostgreSQL и Kafka через Docker. Для проверки с отдельными тестовыми экземплярами задайте `EVENTS_SERVICE_TEST_POSTGRES` строкой подключения к роли с правом создания баз и `EVENTS_SERVICE_TEST_KAFKA` адресом брокера. Тесты создают и удаляют собственные базы со случайными именами и используют отдельную группу потребителей Kafka.
