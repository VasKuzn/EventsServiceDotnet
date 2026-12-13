# REST API для управления событиями

Решение `EventsService.slnx` содержит три независимо запускаемых HTTP API. В `src/` каждый сервис разделён на проекты `Domain`, `Application`, `Infrastructure` и `Presentation`.

| Сервис | Публичные маршруты | База для локального запуска | Swagger |
| --- | --- | --- | --- |
| `UsersService` | `/auth/register`, `/auth/login` | `events_users` | `http://localhost:5101/swagger` |
| `EventsService` | `/events`, `/events/{id}` | `events_catalog` | `http://localhost:5102/swagger` |
| `BookingsService` | `/events/{id}/book`, `/bookings/{id}` | `events_bookings` | `http://localhost:5103/swagger` |

У каждого сервиса свой `DbContext` и миграции в `Infrastructure/DataAccess/Migrations`. Бронь хранит ID пользователя и события. Сервис событий учитывает резервирование по ID брони, чтобы повторный запрос не изменил число мест дважды. При временной недоступности сервиса событий фоновый обработчик повторяет резервирование или возврат места.

Удаление события убирает его из каталога. При обращении к связанной брони API возвращает `404`. Такая бронь не учитывается в лимите, а запись о ней сохраняется в БД сервиса броней.

Проект `EventsService.Contracts` подключён к сервисам броней и событий. Он определяет топик `booking-confirmed` и контракт `BookingConfirmed` с идентификаторами брони, события и пользователя, количеством мест и временем подтверждения. Проверка пользователя, резервирование и возврат мест работают через внутренние HTTP-вызовы.

## Локальный запуск

Понадобятся .NET SDK 10 и запущенный PostgreSQL. При первом запуске создайте три базы через pgAdmin или выполните команды в `psql`:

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

Пример для сервиса пользователей. Во всех трёх файлах используйте одну и ту же пару ключей. Для `Jwt:Secret` и `InternalApi:Key` сгенерируйте два разных случайных значения длиной от 32 байт каждое. В строке подключения укажите учётные данные PostgreSQL и базу соответствующего сервиса.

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

При нестандартных портах укажите адреса соседних API в `secrets.json` сервиса броней под ключами `Services:Users` и `Services:Events`.

### Первый запрос

1. В Swagger сервиса пользователей вызовите `POST /auth/register`. Для создания событий укажите `"role": "Admin"`.
2. Вызовите `POST /auth/login` с теми же логином и паролем и скопируйте `token`.
3. В Swagger сервиса событий нажмите **Authorize**, вставьте токен и создайте событие через `POST /events`. В Swagger сервиса броней авторизуйтесь тем же токеном и вызовите `POST /events/{id}/book` с ID созданного события.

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

`dotnet test EventsService.slnx` запускает юнит-тесты и сквозные тесты трёх API. Сквозные тесты по умолчанию поднимают PostgreSQL через Docker. Для отдельного тестового экземпляра PostgreSQL без Docker задайте `EVENTS_SERVICE_TEST_POSTGRES` строкой подключения к роли с правом создания баз. Тесты создают и удаляют собственные базы со случайными именами.
