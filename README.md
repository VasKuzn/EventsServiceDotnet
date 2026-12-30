# REST API для управления событиями

Решение `EventsService.slnx` содержит три независимо запускаемых HTTP API. В `src/` каждый сервис разделён на проекты `Domain`, `Application`, `Infrastructure` и `Presentation`.

| Сервис | Публичные маршруты | База для локального запуска | Swagger |
| --- | --- | --- | --- |
| `UsersService` | `/auth/register`, `/auth/login` | `events_users` | `http://localhost:5101/swagger` |
| `EventsService` | `/events`, `/events/{id}`, `/events/top` | `events_catalog` | `http://localhost:5102/swagger` |
| `BookingsService` | `/events/{id}/book`, `/bookings/{id}` | `events_bookings` | `http://localhost:5103/swagger` |

У каждого сервиса свой `DbContext` и миграции в `Infrastructure/DataAccess/Migrations`. Бронь хранит ID пользователя и события, а сервис событий ведёт собственный учёт мест.

## JWT и права доступа

JWT выдаёт UsersService через `POST /auth/login`. EventsService и BookingsService проверяют подпись HS256, срок действия, издателя и аудиторию. Во всех трёх конфигурациях должны совпадать `Jwt:Secret`, `Jwt:Issuer` и `Jwt:Audience`. По умолчанию токен действует 60 минут.

| Запросы | Доступ |
| --- | --- |
| `GET /events`, `GET /events/{id}`, `GET /events/top` | Публичный |
| `POST /events`, `PUT /events/{id}`, `DELETE /events/{id}` | JWT с ролью `Admin` |
| `POST /events/{id}/book` | Действительный JWT, владелец назначается из `sub` |
| `GET /bookings/{id}`, `DELETE /bookings/{id}` | Владелец или `Admin` |

Events и Bookings проверяют JWT локально. Запрос к защищённому маршруту без действительного токена получает `401 Unauthorized`. Пользователь с действительным токеном и ролью `User` получает `403 Forbidden` при попытке изменить события.

Учебная регистрация с ролью `Admin` доступна в окружении `Development` при `Registration:AllowAdmin=true`. В Compose этот параметр задаёт `ALLOW_ADMIN_REGISTRATION`. При выключенной настройке запрос на регистрацию с ролью `Admin` получает `403`.

## Подтверждение и отмена через Kafka

- BookingsService принимает бронь со статусом `Pending` и проверяет лимит активных броней по собственной БД. Владельцы и администраторы могут читать и отменять записи даже после удаления события из каталога.
- Фоновый обработчик меняет статус на `Confirmed` и в той же транзакции сохраняет уведомление в таблицу `booking_outbox`. После коммита отдельный обработчик отправляет JSON в топик `booking-confirmed` с ID события в качестве ключа. Запись удаляется из очереди после подтверждения доставки брокером.
- EventsService читает уведомления и списывает места. Повторное сообщение с тем же ID брони обрабатывается один раз. Подписчик логирует и пропускает уведомления об отсутствующем или начавшемся событии и брони, для которых не хватило мест. Статус `Confirmed` в API броней отражает состояние в BookingsService, а доступные места обновляются отдельно, после обработки сообщения.
- Отмена отправляется в топик `booking-cancelled`. EventsService возвращает ранее списанные места ровно один раз. Если отмена пришла раньше подтверждения, позднее подтверждение пропускается.

Оба контракта и имена топиков находятся в `EventsService.Contracts`. При старте EventsService создаёт оба топика с тремя разделами и повторяет попытку в фоне при временной недоступности Kafka.

API работают со своими базами. Межсервисный обмен идёт через Kafka без HTTP-вызовов между сервисами. Продюсер в BookingsService зарегистрирован как singleton и освобождает клиент Kafka при остановке. Подписчик в EventsService создаёт отдельный scope для каждого сообщения и фиксирует смещение после обработки.

## Кеширование событий

EventsService использует Cache-Aside. При промахе сервис читает данные из PostgreSQL и записывает результат в Redis. Если Redis недоступен, сервис пишет предупреждение в лог и обслуживает запрос через PostgreSQL.

Адрес Redis и сроки жизни ключей заданы в секции `Redis` файла `appsettings.json`. Значения можно переопределить переменными окружения `Redis__ConnectionString`, `Redis__EventTtl` и `Redis__TopEventsTtl`. TTL задаются положительными интервалами в формате `чч:мм:сс`.

| Маршрут | Ключ Redis | TTL | Стратегия |
| --- | --- | --- | --- |
| `GET /events/{id}` | `event:{id}` | 30 секунд | Карточку часто читают повторно, а число свободных мест может измениться между запросами. Короткий TTL ограничивает срок хранения устаревшей карточки, если удалить ключ сразу не удалось. |
| `GET /events/top` | `events:top10` | 2 минуты | Рейтинг допускает небольшое устаревание при изменении событий и бронирований. Следующий запрос после истечения TTL пересчитает его в PostgreSQL. |

`GET /events/top` возвращает до 10 событий в порядке убывания доли проданных мест `(total_seats - available_seats) / total_seats`. При равной доле события упорядочиваются по времени начала, затем по идентификатору.

При обновлении и удалении события сервис сначала фиксирует изменения в PostgreSQL, затем удаляет `event:{id}`. Та же последовательность применяется при обработке подтверждения и отмены брони из Kafka. После удаления ключа следующий запрос читает актуальные данные из PostgreSQL и снова заполняет кеш, если событие существует. Если процесс остановится между коммитом и удалением ключа, PostgreSQL сохранит изменения, а кеш обновится при первом чтении после истечения TTL.

## Запуск в Docker

[Compose](compose.yaml) запускает три API, три отдельных PostgreSQL, Kafka и Redis. Каждый API собирается своим многоступенчатым Dockerfile из каталога сервиса в `src/`. После применения миграций API отвечает на `GET /health`. Одноразовый контейнер `kafka-volume-init` назначает владельца тома Kafka и завершается с кодом `0`.

Контейнер `eventapi-redis` использует образ `redis:7.2-alpine` и проверяет готовность командой `redis-cli ping`. EventsService обращается к нему по адресу `redis:6379` и может запускаться при недоступном Redis.

Из каталога с решением создайте локальный `.env`, если его ещё нет:

```powershell
if (-not (Test-Path .env)) { Copy-Item .env.example .env }
```

Заполните `JWT_SECRET` случайным значением длиной от 32 байт и задайте три пароля PostgreSQL в `USERS_DB_PASSWORD`, `EVENTS_DB_PASSWORD` и `BOOKINGS_DB_PASSWORD`. Для ключа и паролей подойдут случайные шестнадцатеричные строки. Один набор `JWT_SECRET`, `JWT_ISSUER` и `JWT_AUDIENCE` передаётся всем API. Для учебного прогона укажите `ALLOW_ADMIN_REGISTRATION=true`, как в `.env.example`. Docker читает значения из `.env`, который исключён из Git.

```powershell
docker compose up -d --build --wait
docker compose ps
```

Swagger с кнопкой **Authorize** доступен по адресам из таблицы. Вставляйте JWT без префикса `Bearer`. Если одновременно запущены локальные API, можно выбрать другие порты через `USERS_PORT`, `EVENTS_PORT` и `BOOKINGS_PORT` в `.env`. В сети Compose API обращаются к своим базам по именам `users-db`, `events-db` и `bookings-db`, а Events и Bookings используют `KAFKA_BOOTSTRAP_SERVERS` со значением `kafka:29092` по умолчанию.

Команда `docker compose down` останавливает стек и сохраняет тома с данными.

## Локальный запуск

Для запуска API из терминала или IDE понадобятся .NET SDK 10, PostgreSQL и Kafka. Для кеширования карточек и рейтинга событий можно запустить Redis вместе с брокером.

```powershell
docker compose up -d kafka redis
```

Для запущенных на компьютере API адрес Kafka по умолчанию — `localhost:9092`. Если поменяли `KAFKA_PORT`, используйте этот порт в `Kafka:BootstrapServers` сервисов Events и Bookings. EventsService использует группу `Kafka:ConsumerGroup` со значением `events-service` по умолчанию. Все экземпляры EventsService, работающие с одной БД, используют одно и то же имя группы.

При локальном запуске EventsService подключается к `localhost:6379`. Если поменяли внешний порт Redis через `REDIS_PORT`, укажите его в `Redis:ConnectionString` локального EventsService.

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

Пример для сервиса пользователей. Во всех трёх файлах используйте одинаковый `Jwt:Secret`. Если переопределяете `Jwt:Issuer` или `Jwt:Audience`, укажите одинаковые значения во всех трёх сервисах. В строке подключения укажите учётные данные PostgreSQL и базу соответствующего сервиса.

```json
{
  "Jwt": {
    "Secret": "<секрет подписи JWT>"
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
dotnet user-secrets set 'ConnectionStrings:Database' 'Host=localhost;Port=5432;Database=events_users;Username=postgres;Password=<пароль>' --project $usersProject
```

Для учебного прогона с регистрацией администратора включите её в UsersService.

```powershell
dotnet user-secrets set 'Registration:AllowAdmin' 'true' --project $usersProject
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

## Сквозная проверка

После запуска стека выполните из корня проекта:

```powershell
.\scripts\smoke-test.ps1
```

Скрипт регистрирует администратора и обычного пользователя и получает их JWT. Он проверяет `403` для `POST`, `PUT` и `DELETE` событий с токеном обычного пользователя и `401` для создания, чтения и отмены брони без токена. Затем он ждёт статус `Confirmed` и изменение `availableSeats` с `2` до `1`. В выводе будут ID созданных события и брони. Для нестандартных портов передайте адреса через параметры `-UsersUrl`, `-EventsUrl` и `-BookingsUrl`.

Ту же проверку можно пройти в Swagger:

1. В UsersService зарегистрируйте двух пользователей через `POST /auth/register`. Для администратора укажите `"role": "Admin"`. Получите оба токена через `POST /auth/login`.
2. В EventsService нажмите **Authorize** с токеном администратора и вызовите `POST /events` для события в будущем. Сохраните его ID и начальное значение `availableSeats`.
3. В BookingsService нажмите **Authorize** с токеном обычного пользователя и вызовите `POST /events/{id}/book`. Проверьте `GET /bookings/{id}` по ID брони до статуса `Confirmed`.
4. В EventsService дождитесь уменьшения `availableSeats` в `GET /events/{id}`. Списание выполняет подписчик Kafka, когда получает `BookingConfirmed`.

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

`dotnet test EventsService.slnx` запускает юнит-тесты и сквозные тесты трёх API. Сквозные тесты проверяют валидацию JWT и права доступа, наличие сообщения в Kafka, повторную доставку и отдельные базы. Тест outbox приостанавливает публикацию и убеждается, что бронь уже подтверждена в своей БД, а число мест меняется только после доставки сообщения.

Сквозные тесты по умолчанию поднимают PostgreSQL и Kafka через Docker. Для проверки с отдельными тестовыми экземплярами задайте `EVENTS_SERVICE_TEST_POSTGRES` строкой подключения к роли с правом создания баз и `EVENTS_SERVICE_TEST_KAFKA` адресом брокера. Тесты создают и удаляют собственные базы со случайными именами и используют отдельную группу потребителей Kafka.

По умолчанию сквозные тесты проверяют работу при недоступном Redis. Для прогона с кешем задайте `EVENTS_SERVICE_TEST_REDIS` строкой подключения к выделенному тестовому экземпляру Redis с пустым кешем.
