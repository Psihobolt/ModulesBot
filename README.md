# Агентская разработка: Telegram-бот + Mini App (Claude Code)

## Что внутри
```
CLAUDE.md                              — общие правила, стек, структура, модульность
.claude/agents/
  architect.md                         — спецификация + вопросы (opus)
  backend-developer.md                 — .NET: домен, API, бот, EF Core (sonnet)
  frontend-developer.md                — Mini App: React + TS (sonnet)
  tester.md                            — xUnit / WebApplicationFactory / Vitest (sonnet)
  critic.md                            — независимая проверка, read-only (opus)
.claude/skills/
  telegram-mini-app/SKILL.md           — initData, deep links, тема, кнопки
  bot-module/SKILL.md                  — контракт IBotModule, структура и чек-лист модуля
.claude/commands/feature.md            — оркестрация цикла
docs/product/movie-night.md            — бриф первого модуля + этапы
docs/tasks/_TEMPLATE.md                — шаблон спецификации
```
Агенты = роли (кто делает). Скиллы = знания (как правильно), их читают несколько ролей.

## Старт
0. Установите .NET 10 SDK (`dotnet --list-sdks` → 10.0.x) и Node.js LTS.
1. Скопируйте в корень пустого репозитория (включая `.mcp.json`), `git init`.
1a. Context7: получите ключ на context7.com (без ключа работает, но с жёсткими лимитами), задайте
    переменную окружения `CONTEXT7_API_KEY`. При первом запуске `claude` подтвердите сервер из `.mcp.json`,
    проверьте `/mcp` — `context7` должен быть `connected`.
    Вместо переменной окружения ключ можно положить в `.claude/settings.local.json` (`env.CONTEXT7_API_KEY`) —
    файл игнорируется git.
    Важно: сервер должен называться именно `context7` — от этого зависят имена инструментов
    `mcp__context7__*` в агентах. Если ставите Context7 как плагин, имена будут другими — поправьте строку
    `tools:` в агентах или просто удалите её (тогда агент получит все инструменты сессии).
2. Заполните таблицу ответов в `docs/product/movie-night.md`.
3. Создайте двух ботов в BotFather (рабочий и тестовый), для тестового — `/newapp`.
4. `claude` → `/agents` (должно быть 5) → `/feature Этап 0 из docs/product/movie-night.md: каркас платформы без модулей`.
5. Дальше — этапы 1–4 по одному, после каждого проверяйте вручную в Telegram; изменения — через ветку и PR (см. `CLAUDE.md`,
   «Ветки и pull request»).

## Если меняете стек фронтенда
Замените React/Vite в `CLAUDE.md`, `frontend-developer.md`, `tester.md` (Vitest) и команды сборки.

## Локальный запуск
1. Токен тестового бота (BotFather) — только в user-secrets, не в коде и не в репозитории:
   ```
   dotnet user-secrets set "Bot:Token" "<токен>" --project src/Bot.Host
   ```
   Секрет webhook (`^[A-Za-z0-9_-]{1,256}$`) — тоже только в user-secrets / env:
   ```
   dotnet user-secrets set "Bot:WebhookSecret" "<случайная строка>" --project src/Bot.Host
   ```
   Без `Bot:Token` и `Bot:WebhookSecret` Host не стартует (ошибка называет ключ).
2. Mini App открывается в Telegram только по HTTPS — поднимите туннель на порт Host (`http://localhost:5080`),
   например `cloudflared tunnel --url http://localhost:5080` или `ngrok http 5080`.
2a. Адрес туннеля — в `Bot:PublicUrl` (`dotnet user-secrets set "Bot:PublicUrl" "https://<туннель>" --project src/Bot.Host`).
   При старте Host сам регистрирует webhook (`<PublicUrl>/bot/webhook`) и список команд бота в Telegram
   (отключается `Bot:SetupOnStartup=false`). Кнопка меню бота настраивается вручную в BotFather.
3. В BotFather для тестового бота: `/newapp` → URL приложения = адрес туннеля.
4. Фронтенд, вариант A (раздаёт Host): `cd webapp && npm run build`, затем `dotnet run --project src/Bot.Host`.
   Host раздаёт `webapp/dist` (путь меняется ключом `WebApp:DistPath`).
   Вариант B (разработка): `cd webapp && npm run dev` — Vite проксирует `/api` на `http://localhost:5080`;
   Host при этом запущен отдельно, туннель указывает на dev-сервер Vite; `/bot` (webhook) тоже проксируется на Host.
   Для туннеля добавьте его хост в `server.allowedHosts` в `webapp/vite.config.ts`
   (например `['.trycloudflare.com']`; ведущая точка разрешает домен и поддомены; `true` не использовать — риск DNS rebinding);
   по умолчанию Vite отвечает «Blocked request» на чужие хосты.
5. БД — SQLite `data/bot.db` (путь относительно ContentRoot Host, т.е. `src/Bot.Host/data/bot.db`), миграции применяются при старте.
   Путь меняется ключом `ConnectionStrings:Default`.

## Секреты и конфигурация
Секреты не хранятся в репозитории: ни в коде, ни в `appsettings*.json`, ни в документации. Локально — user-secrets или
переменные окружения, на сервере — `/etc/multibot/multibot.env` (шаблон — `deploy/server/multibot.env.example`, права 600).

| Ключ | Секрет | Локально | Сервер |
|---|---|---|---|
| `Bot:Token` | да | user-secrets / переменная `Bot__Token` | да (`Bot__Token`) |
| `Bot:WebhookSecret` | да | user-secrets / переменная `Bot__WebhookSecret` | да (`Bot__WebhookSecret`) |
| `Bot:PublicUrl` | нет | user-secrets / переменная `Bot__PublicUrl` | да (`Bot__PublicUrl`) |
| `Bot:Username` | нет | user-secrets / переменная `Bot__Username` | да (`Bot__Username`) |
| `Bot:MiniAppShortName` | нет | user-secrets / переменная `Bot__MiniAppShortName` | нет |
| `Bot:SetupOnStartup` | нет | user-secrets / переменная `Bot__SetupOnStartup` | нет |
| `Bot:ReplyTimeout` | нет | user-secrets / переменная `Bot__ReplyTimeout` | нет |
| `MovieNight:InviteLifetime` | нет | user-secrets / переменная `MovieNight__InviteLifetime` | нет |
| `MovieNight:Tmdb:AccessToken` | да | user-secrets / переменная `MovieNight__Tmdb__AccessToken` | да (`MovieNight__Tmdb__AccessToken`) |
| `Workout:OwnerTelegramId` | нет | user-secrets / переменная `Workout__OwnerTelegramId`, опционально | опционально (`Workout__OwnerTelegramId`) |
| `WebApp:DistPath` | нет | переменная `WebApp__DistPath` (по умолчанию `webapp/dist`) | да (`WebApp__DistPath`) |
| `ConnectionStrings:Default` | нет | переменная `ConnectionStrings__Default` (по умолчанию `data/bot.db`) | да (`ConnectionStrings__Default`) |
| `CONTEXT7_API_KEY` | да | переменная окружения или `.claude/settings.local.json` (`env.CONTEXT7_API_KEY`); только для разработки агентами | нет |
| `ASPNETCORE_ENVIRONMENT` | нет | не требуется | да (`ASPNETCORE_ENVIRONMENT`) |
| `ASPNETCORE_URLS` | нет | `launchSettings.json` | да (`ASPNETCORE_URLS`) |
| `Logging:LogLevel:Microsoft.EntityFrameworkCore` | нет | `appsettings.json` (`Warning`) | нет |

- Автообновление сервера — `/etc/multibot/updater.env` (шаблон `deploy/server/updater.env.example`, права 600, владелец root); `GITHUB_TOKEN` — секрет, нужен только для приватного репозитория (fine-grained, Contents: Read-only).
- Переменные `VITE_*` попадают в клиентский бандл — секреты в них запрещены.
- При утечке: токен бота — BotFather `/revoke`; секрет webhook — новый `openssl rand -hex 32` и перезапуск сервиса;
  ключ Context7 — перевыпуск на context7.com.
- Автотест-сканер секретов (`tests/Bot.Platform.Tests/RepositoryHygiene/`) входит в `dotnet test`; отдельно:
  `dotnet test --filter RepositoryHygiene` (тесты гигиены), сканер секретов отдельно —
  `dotnet test --filter "FullyQualifiedName~RepositorySecretsTests"`.

## CI, ветки и релизы
- `main` защищена: изменения попадают в неё только через pull request (squash merge) с зелёной проверкой `build`.
  Правила — `CLAUDE.md`, «Ветки и pull request».
- `ci` (`.github/workflows/ci.yml`): запускается на PR в `main`, push в `main`, вручную и из `release`. Job `build`:
  actionlint, `dotnet build -warnaserror`, `dotnet test --nologo`, `dotnet format --verify-no-changes`,
  `npm ci`/`build`/`test`/`lint` в `webapp`, проверка отсутствия внешних адресов в `index.html`. Имя обязательной
  проверки — `build`.
- `release` (`.github/workflows/release.yml`): только вручную из ветки `main` — Actions → release → Run workflow,
  версия `vX.Y.Z`. Прогоняет `ci`, собирает self-contained архив `linux-x64` (`multibot.tar.gz` + `.sha256`) и
  публикует GitHub Release. Развёртывание — автоматическое: сервер примерно раз в 5 минут забирает последний релиз
  (`deploy/server/multibot-update.sh`), при неудаче откатывается; см. `DEPLOY_CHECKLIST.md`, раздел «Релиз из GitHub».

Ручные настройки GitHub (кодом не задаются, делает владелец репозитория):
1. **Ruleset для `main`** (Settings → Rules → Rulesets → New branch ruleset, target: default branch, Enforcement:
   Active, bypass list — пустой): Restrict deletions; Block force pushes; Require a pull request before merging
   (required approvals = 0 — разработчик один; при появлении второго — 1); Require status checks to pass → `build`
   (Require branches to be up to date — вкл.); Require linear history. Для приватного репозитория на бесплатном
   плане rulesets не применяются — тогда правило держится только процессом.
2. **Settings → General → Pull Requests:** оставить только «Allow squash merging» (default commit message — «Pull
   request title»), выключить merge commits и rebase merging; включить «Automatically delete head branches».
3. **Settings → Actions → General:** Workflow permissions = «Read repository contents and packages permissions»;
   выключить «Allow GitHub Actions to create and approve pull requests»; Fork PR workflows — «Require approval for
   all outside collaborators».
4. **Settings → Environments → New environment `release`:** Deployment branches and tags → Selected branches →
   `main`. Секретов не требуется (публикация — `GITHUB_TOKEN`).
5. Проверка: после первого PR в Rulesets → Insights видно, что прямой push в `main` отклонён.

## Модуль MovieNight (`src/Modules/MovieNight`)
Этап 1: группы (создание, ссылка-приглашение, вступление, порядок участников, выход, переименование, исключение
владельцем). Ссылки-приглашения временные (`MovieNight:InviteLifetime`, по умолчанию 10 минут): каждое нажатие
«Пригласить» создаёт новую ссылку, на экране группы ссылка не хранится; по истёкшей ссылке вступить нельзя, а её
создателю бот пишет об этом (один раз на ссылку). Исключённый участник вернуться по обычной ссылке не может — только по
ссылке, которую владелец группы создал после исключения. API — `/api/movienight`, таблицы `movienight_*` (история
миграций `__ef_migrations_movienight`), миграции применяются при старте; старые бессрочные ссылки после миграции
считаются истёкшими. Ссылки-приглашения строятся только при заданном `Bot:Username` (иначе в `GroupDto.invites.enabled =
false`: на экране группы вместо кнопок текст «Ссылка-приглашение недоступна», а при старте в журнале предупреждение);
желательно задать и `Bot:MiniAppShortName` (см. раздел ниже). Уведомления («Петя теперь в группе…») получают только пользователи, открывавшие
Mini App или писавшие боту.

Этап 2 (часть 1): каталог и «Моя коллекция» (API и Mini App). Поиск по названию и добавление по ссылке TMDB/IMDb,
карточка тайтла, коллекция пользователя с защитой от дубликатов; данные TMDB и постеры хранятся в нашей БД (кэш поиска —
сутки), постеры отдаются через сервер с авторизацией initData. Нужен `MovieNight:Tmdb:AccessToken` — «API Read Access
Token» TMDB (аккаунт TMDB → Settings → API → «API Read Access Token»); без него Host стартует, а поиск отвечает
«Поиск фильмов не настроен» (в журнале при старте предупреждение). Заданное значение другого вида — Host не стартует.
Атрибуция: «Данные о фильмах — TMDB. This product uses the TMDB API but is not endorsed or certified by TMDB.»

## Модуль Workout · дневник тренировок

Личный режим для одного владельца по [спецификации 017](docs/tasks/017-workout-personal.md). В Mini App можно начать свободную силовую тренировку, выбрать или создать упражнение, записать и исправить подходы, продолжить занятие после повторного входа и открыть историю с фильтром по упражнению.

### Включение личного режима

Задайте `Workout:OwnerTelegramId` в серверной конфигурации, например через переменную окружения `Workout__OwnerTelegramId`. Значение должно быть положительным целым Telegram ID. Сервер сопоставляет его с ID из проверенного контекста Telegram при получении списка модулей и при каждом запросе к Workout. Без корректной настройки либо при несовпадении ID в Mini App открывается MovieNight, а API Workout закрыт для этого пользователя. При смене настройки записи остаются у исходного владельца. Возврат прежней настройки восстанавливает ему доступ. ID хранится на сервере.

Workout использует ту же SQLite из `ConnectionStrings:Default`. При старте Host применяет миграции из [каталога модуля](src/Modules/Workout/Persistence/Migrations), история ведётся в `__ef_migrations_workout`. Таблицы `workout_*` хранят дневники владельцев, упражнения, занятия, подходы и ключи операций. Первая миграция также добавляет системные упражнения.

### От экрана до данных

[WorkoutModule](src/Modules/Workout/WorkoutModule.cs) подключает серверный модуль и проверку доступа. [Регистрация Workout в Mini App](webapp/src/modules/workout/index.ts) открывает `/workout` для владельца. Запросы описаны в [клиенте Workout](webapp/src/modules/workout/api.ts) и [серверных DTO](src/Modules/Workout/Application/WorkoutContracts.cs), маршруты — в [WorkoutEndpoints](src/Modules/Workout/Api/WorkoutEndpoints.cs).

| Действие | Экран и контракт | Сервис и хранилище | Тест |
|---|---|---|---|
| Начать или продолжить | [WorkoutHome](webapp/src/modules/workout/Overview.tsx). `POST /api/workout/sessions`, `GET /api/workout/state` | `EfWorkoutService` хранит одно активное занятие на владельца | [Старт и сохранение состояния](tests/Modules.Workout.Tests/WorkoutMutationTests.cs), [восстановление после перезапуска](tests/Modules.Workout.Tests/WorkoutAccessTests.cs) |
| Выбрать упражнение и записать подход | [ExerciseCatalog](webapp/src/modules/workout/Catalog.tsx) и [ExerciseScreen](webapp/src/modules/workout/ExerciseScreen.tsx). `POST /api/workout/sessions/{id}/exercises`, `POST /api/workout/sessions/{id}/sets` | `EfWorkoutService` записывает изменение в SQLite с версией дневника и ключом операции | [Дубликаты, повтор и конфликт правки](tests/Modules.Workout.Tests/WorkoutMutationTests.cs), [сценарии интерфейса](webapp/src/modules/workout/__tests__/flows.test.tsx) |
| Завершить и найти занятие в истории | [ReviewWorkout](webapp/src/modules/workout/Finish.tsx) передаёт выбранный UTC-момент `finishedAt` в `POST /api/workout/sessions/{id}/finish`. История загружается из `GET /api/workout/history` | [EfWorkoutService](src/Modules/Workout/Persistence/EfWorkoutService.cs) сохраняет подтверждённое окончание. Время в записи отображается в часовом поясе занятия | [Окончание, границы и повтор](tests/Modules.Workout.Tests/WorkoutFinishTests.cs), [локальное время](webapp/src/modules/workout/__tests__/time.test.ts) |

Серверные правила находятся в [Domain](src/Modules/Workout/Domain), настройки EF — в [WorkoutDbContext](src/Modules/Workout/Persistence/WorkoutDbContext.cs). Проверки из корня репозитория после установки зависимостей webapp:

```sh
dotnet test tests/Modules.Workout.Tests/Modules.Workout.Tests.csproj --nologo
(cd webapp && npm run test -- --run src/modules/workout)
```

Для ручной проверки откройте тестовое Mini App по HTTPS с аккаунта настроенного владельца. Запишите подход, закройте и снова откройте приложение, продолжите занятие, измените время окончания и сверьте его в сохранённой записи. С другого аккаунта проверьте вход в MovieNight. Для пилота доступны свободные тренировки в Mini App. Программы, запись из чата, офлайн-режим и аналитика описаны среди следующих этапов в [спецификации 017](docs/tasks/017-workout-personal.md#вне-скоупа).

## Ссылки на бота и Mini App (`Bot:Username`, `Bot:MiniAppShortName`)
Нужны для ссылок-приглашений (`IDeepLinks`); без `Bot:Username` ссылки не строятся (`null`), Host стартует как обычно.
- `Bot:Username` — имя бота **без** `@` (`^[A-Za-z][A-Za-z0-9_]{4,31}$`), видно в BotFather (`/mybots`).
- `Bot:MiniAppShortName` — short name Mini App: в BotFather `/newapp` (при создании просят short name; список —
  `/myapps`). Ссылка тогда `https://t.me/<бот>/<short name>?startapp=...`. Если не задан, ссылка ведёт на основное
  Mini App бота (BotFather → бот → Bot Settings → Configure Mini App / «Main Mini App»): `https://t.me/<бот>?startapp=...`.
- `Bot:ReplyTimeout` — срок ожидания текстового ответа пользователя (по умолчанию `00:10:00`, допустимо от 1 минуты до суток).
- `MovieNight:InviteLifetime` — срок действия ссылки-приглашения в группу MovieNight (по умолчанию `00:10:00`; целое число
  минут от `00:01:00` до `1.00:00:00`, иначе Host не стартует).
```
dotnet user-secrets set "Bot:Username" "<имя_бота>" --project src/Bot.Host
dotnet user-secrets set "Bot:MiniAppShortName" "<short_name>" --project src/Bot.Host
```

## telegram-web-app.js
Клиентский скрипт Telegram лежит в репозитории — `webapp/public/telegram-web-app.js` — и раздаётся нашим сервером
(`/telegram-web-app.js`, `Cache-Control: no-cache`); Mini App не обращается к `telegram.org`. Файл обновляется вручную:
1. скачать `https://telegram.org/js/telegram-web-app.js`;
2. заменить `webapp/public/telegram-web-app.js`;
3. пересобрать фронтенд (`cd webapp && npm run build`) и обновить строку ниже.

Версия: в самом файле нет номера версии (константа `webAppVersion = '6.0'` — значение по умолчанию, реальную версию
клиент сообщает в `tgWebAppVersion`; проверять `Telegram.WebApp.version` в клиенте). Дата последнего обновления файла:
2026-11-15.
