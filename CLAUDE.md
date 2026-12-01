# Telegram-бот с Mini App — правила проекта

Платформа — модульный монолит: один хост (бот + API + Mini App), функциональность добавляется модулями.
Первый модуль — `MovieNight` (см. `docs/product/movie-night.md`).

## Стек
- Backend: .NET 10 (LTS), C# 14, ASP.NET Core (minimal API), Telegram.Bot, EF Core 10 + SQLite
  - `TargetFramework=net10.0`, SDK закреплён в `global.json` (10.0.x, `rollForward: latestFeature`)
  - общие настройки — в `Directory.Build.props`, версии пакетов — в `Directory.Packages.props` (Central Package Management)
  - nullable enabled, `TreatWarningsAsErrors=true`
  - современные BCL-конструкции (FrozenDictionary и т.п.) — только с явной причиной в комментарии
- Frontend (Mini App): React + TypeScript + Vite, официальный `telegram-web-app.js`
- Тесты: xUnit + NSubstitute (backend), Vitest + Testing Library (frontend)

## Структура
```
src/
  Bot.Host/                 — Program.cs, webhook, раздача webapp/dist, подключение модулей
  Bot.Platform/             — контракты платформы: IBotModule, авторизация initData,
                              IMessageSender, общий роутинг команд/колбэков
  Modules/
    MovieNight/             — модуль: Domain, Application, Api, Telegram, Persistence
tests/
  Bot.Platform.Tests/
  Modules.MovieNight.Tests/
webapp/
  src/platform/             — оболочка Mini App: инициализация WebApp, тема, API-клиент, роутинг
  src/modules/movie-night/  — экраны модуля
docs/
  product/                  — продуктовые брифы (пишет пользователь)
  tasks/                    — спецификации задач (пишет только architect)
```

## Правила модульности (обязательны)
- Модуль подключается одной строкой в Host: `builder.AddModule<MovieNightModule>()`.
- Модуль не ссылается на другие модули. Общение только через контракты `Bot.Platform`.
- У модуля свои: DbContext (своя схема/префикс таблиц), API-префикс `/api/<module>`, команды бота,
  фронтенд-папка `webapp/src/modules/<module>`, deep-link префикс `startapp=<module>_...`.
- Как создавать модуль — скилл `.claude/skills/bot-module/SKILL.md`.
- Всё про Mini App (initData, тема, кнопки, deep links) — скилл `.claude/skills/telegram-mini-app/SKILL.md`.

## Сверка с документацией библиотек (Context7)
Знания модели о библиотеках могут быть устаревшими (пример: в Telegram.Bot v22 переименованы методы,
`SendTextMessageAsync` → `SendMessage`). Поэтому:
- Разработчики ОБЯЗАНЫ сверять с Context7 каждое использование API внешней библиотеки, в котором нет
  100% уверенности: новые методы, конфигурация, атрибуты, расширения DI, миграции EF, API Vite/Vitest/React.
- Версию берут из `Directory.Packages.props` / `webapp/package.json` и ищут документацию именно этой версии.
- Порядок: `resolve-library-id` → `query-docs` с конкретным вопросом. BCL и синтаксис C# — без Context7.
- Нет библиотеки/версии в Context7 → официальная документация или README пакета, с отметкой в отчёте.
- Что сверено — перечисляется в отчёте агента (раздел `DOCS`).
Сервер подключён в `.mcp.json` под именем `context7`.

## Безопасность
- Каждый запрос Mini App к API авторизуется по `initData` с проверкой подписи на сервере.
  `initDataUnsafe` на клиенте — только для отображения, никогда для решений.
- Токен бота и ключи внешних API (TMDB, Кинопоиск, Context7) — только из конфигурации/секретов,
  не в коде и не в логах.
- Внешние API вызываются только с сервера; ответы кэшируются в БД; тесты не ходят в реальные API (моки/фейки провайдеров).
- Случайный выбор и любые решения, влияющие на нескольких пользователей, — только на сервере.

## Процесс
`/feature <описание>` → architect → (backend-developer ‖ frontend-developer ‖ tester) → critic.
- Источник правды — спецификация в `docs/tasks/`. Пробел в спеке → вопрос архитектору, не догадка.
- Разработчики не правят тесты, tester не правит production-код.
- Задача закрыта, когда: сборки чистые, все тесты зелёные, critic = `APPROVED`.
- Максимум 3 круга «critic → исправление», дальше — к пользователю.
- Preflight перед `/feature`: Context7 отвечает, `dotnet build -warnaserror` проходит на текущем состоянии.
  Сбой окружения (ключ Context7, NuGet-фид) решается до реализации, а не обходом флагов в агентах.
- Git — только через ветку задачи и pull request, см. «Ветки и pull request».
- Одна спецификация за раз: следующая пишется после `DONE` предыдущей (иначе её дорого сверять с кодом).
- Отклонения от текста спеки разработчики не решают сами: поле `DEVIATIONS`/`ISSUES` → architect.
- Одна спецификация — одна сессия: следующий `/feature` запускается в новой сессии (состояние — в спеке и git).
  Разбор инцидентов, настройка окружения и операции с историей git — не в сессии фичи.
- Агента продолжают сообщением только для правок по той же спеке, пока его контекст небольшой (ориентир — до
  150 тыс. токенов). Новый инцидент (например, падение CI) — новый агент.

## Ветки и pull request
- `main` защищена: коммиты, `push` и `push --force` в `main` запрещены. Изменения попадают в `main` только через
  pull request с зелёной проверкой CI `build` (`.github/workflows/ci.yml`).
- Одна спецификация = одна ветка = один PR. Ветка — от коммита, который уже есть в `origin/main`; имя
  `<type>/<NNN>-<slug>` (`feat/008-movienight-groups-app`, `chore/007-ci-release-pr-process`), без спеки — `<type>/<slug>`.
- Коммит, push ветки и создание PR (`gh pr create`; без `gh` — ссылка из вывода `git push`) — только по команде
  пользователя, их выполняет оркестратор. Merge PR — только пользователь в GitHub, способом squash merge (заголовок
  PR в Conventional Commits = коммит в `main`); агенты PR не мержат и не одобряют.
- Переписывать историю (`--force-with-lease`) можно только в своей ветке задачи до merge; `main` — никогда.
- Субагенты git не меняют: `commit`, `push`, `merge`, `rebase`, `reset`, `switch`/`checkout`, `branch`, `tag`,
  `stash`, `gh pr …` запрещены; чтение (`status`, `diff`, `log`, `show`) разрешено.
- Команды CI = раздел «Команды». Меняете команды — меняйте и `ci.yml` (сверяет тест `WorkflowTests`).

## Команды
- Backend: `dotnet build -warnaserror`, `dotnet test --nologo`, `dotnet format --verify-no-changes`
- Frontend: `cd webapp && npm run build && npm run test -- --run && npm run lint`
