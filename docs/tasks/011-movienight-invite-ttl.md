# 011 — MovieNight: временные ссылки-приглашения, запрет повторного входа исключённым; тихая анонимная авторизация

**Статус:** DONE
**Модуль:** movienight (existing) + платформа (`TelegramInitDataHandler`)
**Бриф:** docs/product/movie-night.md (Этап 1, замечания после проверки 010)
**Зависит от:** 004, 005, 010 (DONE). Ветка: `feat/011-movienight-invite-ttl`. Резерв 009 (рефактор «сценарии групп в
Application») не меняется.

## Исходное описание
1. «Когда добавил пользователя в группу, а потом его исключил, он может зайти по той же ссылке и заново добавиться в
   группу, хотя этого пользователя исключили. Стоит подумать о времени жизни ссылки, например, 10 минут и после этого
   ссылка становиться не доступна. Об этом надо уведомить обоих участников. Тогда в этом случае отображать ссылку не
   стоит в окне группы, а каждый раз генерировать с учетом лимита по времени и копировать его либо в буфер обмена,
   либо через поделиться.»
2. В журнале службы после старта каждые ~5 секунд: `info: Bot.Platform.Auth.TelegramInitDataHandler[7]
   TelegramInitData was not authenticated. Failure message: Missing`.

## Диагноз (текущее поведение по коду)
- **Приглашения (004 AC-11/AC-14, 010).** У группы один бессрочный код `Group.InviteCode` (уникальный индекс). Видят
  и отправляют его все участники; перевыпуск — только владелец (`POST /groups/{id}/invite`, бот `newlink`/`newlinkok`),
  старый код уходит в `movienight_revoked_invite_codes` (404 навсегда). Исключение (`RemoveAsync`) только удаляет
  членство — записи об исключении нет; 004 AC-14 прямо разрешает вернуться по той же ссылке. Отсюда замечание 1.
- **Журнал (замечание 2).** `TelegramInitData` — схема по умолчанию (`PlatformHostExtensions.cs:72`),
  `UseAuthentication` аутентифицирует каждый запрос. Без заголовка `Authorization` обработчик возвращает
  `AuthenticateResult.Fail("Missing")` (`TelegramInitDataHandler.cs:31,80`); базовый `AuthenticationHandler` пишет
  неуспех с причиной на уровне `Information` (EventId 7). Свой лог для `Missing` подавлен, а базовый — нет. Источник
  частых записей — анонимные запросы: `/health` (проверки updater 008, `multibot-update.sh`), webhook `/bot/webhook`,
  статика. Для `NoResult` базовый класс пишет только `Debug` (EventId 9), а challenge от `RequireAuthorization`
  вызывается так же, и `HandleChallengeAsync` без `ErrorKey` уже отвечает `auth_missing`.

## Цель
1. Ссылка-приглашение действует ограниченное время (по умолчанию 10 минут). На экране группы её не видно: при каждом
   «Скопировать»/«Поделиться» создаётся новая ссылка. Исключённый не может вернуться без согласия владельца.
2. Анонимные запросы не пишут в журнал; поведение `/api` без заголовка (401 `auth_missing`) прежнее.

## Сценарии
1. Петя открывает группу → «Скопировать ссылку» → «Ссылка скопирована. Действует до 21:40.» → вставляет её Ване.
2. Ваня переходит по ссылке через 15 минут → «Срок действия ссылки истёк…». Пете приходит сообщение бота, что Ваня
   пытался вступить по истёкшей ссылке.
3. Аня (владелец) исключает Ваню. Ваня получает от Пети свежую ссылку → «Вас исключили из этой группы…». Аня сама
   отправляет Ване новую ссылку → Ваня вступает.
4. В боте «Пригласить» → сообщение со ссылками, кнопками «Поделиться»/«Скопировать ссылку» и строкой «Ссылка действует
   10 минут.»

## Критерии приёмки

### A. Платформа — анонимные запросы без записи в журнал
- **AC-1** Given запрос без заголовка `Authorization` или с пустым значением When `GET /health`, `POST /bot/webhook`
  (корректный секрет), `GET /` (index.html), `GET /assets/<существующий файл>` Then ответ как раньше и в журнале **нет
  ни одной** записи уровня ≥ `Information` категории `Bot.Platform.Auth.TelegramInitDataHandler`. Инвариант: отсутствие
  заголовка — это «аутентификация не выполнялась», а не отказ.
- **AC-2** Регрессия: `/api/*` без заголовка → 401 `auth_missing` (тело как в 001); невалидный → `auth_invalid`,
  просроченный → `auth_expired`; запись `initData rejected: {Reason}` для `Invalid`/`Expired` сохраняется. Тесты
  001/003/004 по 401 зелёные без изменений.

### B. Модель приглашений (сервер)
- **AC-3** Given участник группы (любой, не только владелец) и `Bot:Username` задан When
  `POST /api/movienight/groups/{id}/invites` Then 200 `InviteLinkDto`: `code` — новый, 10 символов `[A-Za-z0-9]`
  (`IInviteCodeGenerator`), не совпадает ни с одним кодом из `movienight_invites` и `movienight_revoked_invite_codes`;
  `miniAppLink`/`botLink` — `IDeepLinks` для `join_<code>`; `expiresAt = IClock.UtcNow + InviteLifetime`. Каждый вызов
  создаёт новый код; ранее созданные коды (свои и чужие) продолжают действовать до своего срока. Уведомлений нет.
  Коллизии — как 004 AC-6: занятый код → следующий код генератора, всего до 5 попыток; все 5 заняты → 500
  `internal_error`, строка в `movienight_invites` не создаётся.
- **AC-4** Порядок ошибок `POST …/invites`: не участник / группы нет / 0 участников → 404 `movienight_group_not_found`;
  затем ссылки не строятся (`Bot:Username` не задан) → 503 `movienight_invites_disabled`. При любой ошибке код не
  сохраняется.
- **AC-5** Срок: код действителен, если `UtcNow < ExpiresAt` (строго; время — `IClock`, в тестах `FakeClock`).
  Given код с `ExpiresAt = T` When `UtcNow = T − 1 тик` Then `GET /invites/{code}` 200 и `POST …/join` 200;
  When `UtcNow = T` Then оба → 410 `movienight_invite_expired`, участник не добавлен.
- **AC-6** Порядок проверок `GET /invites/{code}` и `POST /invites/{code}/join` (первое сработавшее):
  1. формат не `^[A-Za-z0-9]{10}$`, код неизвестен или в `revoked` → 404 `movienight_invite_not_found`;
  2. в группе 0 участников → 404 `movienight_invite_not_found`;
  3. пользователь уже участник → `GET`: 200 `alreadyMember = true`; `POST`: 200 `joined = false` (даже если код истёк
     или пользователь в бан-листе — регрессия 004);
  4. запрет повторного входа (AC-9) → 403 `movienight_banned`;
  5. срок истёк → 410 `movienight_invite_expired` (+ AC-7);
  6. только `POST`: лимит групп → 409 `movienight_group_limit`;
  7. успех. Проверки 3–6 и вставка членства — в одной транзакции записи (момент проверки = момент записи).
- **AC-7** Given истёкший код, созданный участником C, и пользователь X (не
  участник, не забанен) When X первый раз получает 410 по этому коду (через `GET`, `POST join`, бот `/start` или
  кнопку «Вступить») Then C получает от бота **одно** сообщение `ExpiredNotice` (раздел «Тексты»). Инварианты: по
  одному коду отправляется не больше одного такого сообщения за всё время — при повторных и одновременных попытках
  (разных X) тоже; отметка «уведомление отправлено» фиксируется в БД до отправки; сообщение не отправляется, если C
  больше не участник группы, `CanReceiveMessages = false` или C не известен (легаси-код, AC-10); ошибка отправки не
  меняет ответ 410.
- **AC-8** Given владелец исключает участника P (`DELETE …/members/{userId}` или бот `kickok`)
  Then в той же транзакции, что удаление членства, P заносится в бан-лист группы (`BannedAt = UtcNow`; повторное
  исключение обновляет `BannedAt`), P получает уведомление `Removed` с новым текстом. Выход (`leave`) бан не создаёт.
- **AC-9** Given P в бан-листе группы G с `BannedAt = B`. Код **снимает запрет**, только если
  его создатель — текущий владелец G **и** код создан после бана (`CreatedAt > B`). Иначе `GET`/`POST join` → 403
  `movienight_banned` (код при этом не проверяется на срок, уведомления AC-7 нет). По снимающему коду: превью — 200, а
  успешное вступление в той же транзакции удаляет запись бан-листа. Смена владельца (выход владельца) бан не снимает.
- **AC-10** Миграция данных. Given БД с группами, у которых есть `InviteCode`, и записями `revoked` When применяются
  миграции Then каждый прежний `Group.InviteCode` — строка `movienight_invites` с `GroupId`, `CreatedBy = null`,
  `CreatedAt = ExpiresAt = Group.CreatedAt` (то есть истёкшая): старые ссылки → 410, уведомлений AC-7 нет; коды
  `revoked` по-прежнему → 404; столбца `movienight_groups.InviteCode` нет; новые коды не совпадают с перенесёнными.
  Маршрут `POST /groups/{id}/invite` удалён → 404 `not_found` (fallback API 001).
- **AC-11** Конфигурация `MovieNight:InviteLifetime` (`TimeSpan`, по умолчанию `00:10:00`): целое число минут от
  `00:01:00` до `1.00:00:00` включительно, проверка при старте (`ValidateOnStart`); иначе Host не стартует с сообщением
  `Configuration key 'MovieNight:InviteLifetime' must be whole minutes between 00:01:00 and 1.00:00:00.`
- **AC-12** `GroupDto` больше не содержит кода и ссылок: поле `invite` заменено на
  `invites: { enabled, lifetimeMinutes }` (`enabled = false`, если `IDeepLinks` не строит ссылки). Остальные поля — 004.

### C. Mini App
- **AC-13** Экран группы, `invites.enabled = true`, любой участник: после «Участники» блок «Пригласить в группу» с
  текстом «Ссылка создаётся при нажатии и действует {N} {минуту|минуты|минут}.» (`N = lifetimeMinutes`, `plural.ts`) и
  кнопками «Скопировать ссылку», «Поделиться». Текста ссылки на экране нет (кроме запасного случая AC-14). MainButton
  «Пригласить». Кнопки «Новая ссылка-приглашение» нет ни у кого. `enabled = false` → текст «Ссылка-приглашение
  недоступна», блока, кнопок и MainButton нет.
- **AC-14** «Скопировать ссылку»: в обработчике нажатия **до первого `await`** запускается
  `createInvite(id)` и вызывается `copyText(промис miniAppLink)` (AC-17). Затем:
  - API успешен и `copyText` → `true`: «Ссылка скопирована. Действует до {HH:MM}.», haptic `success`;
  - API успешен, `copyText` → `false`: «Не удалось скопировать — выделите ссылку и скопируйте вручную. Действует до
    {HH:MM}.» и под ним текст ссылки (стиль 010 AC-3: `user-select: all`, моноширинный) с кнопкой «Скопировать ещё
    раз» → `copyText(строка)` синхронно в нажатии, результат — тексты этого AC; запасной блок исчезает при следующем
    действии «Скопировать ссылку»/«Поделиться»;
  - API с ошибкой → AC-16 (результат копирования игнорируется, haptic нет).
  `{HH:MM}` — `expiresAt` в локальном времени устройства, 24-часовой формат с ведущими нулями.
- **AC-15** «Поделиться» и MainButton «Пригласить»: `createInvite(id)` → успех →
  `telegram.shareUrl(miniAppLink, "Присоединяйся к группе «{name}» в Киновечере")` и текст «Ссылка действует до
  {HH:MM}.». Пока любой запрос `createInvite` выполняется: «Скопировать ссылку», «Поделиться», «Скопировать ещё раз»
  `disabled`, MainButton — `loading` и повторное нажатие не создаёт второй запрос (закрывает MINOR 1 спеки 010).
- **AC-16** Ошибки `createInvite`: 404 `movienight_group_not_found` → экран «Группа не найдена» (как 004); 503
  `movienight_invites_disabled` → «Ссылка-приглашение недоступна» (сообщение, экран обновляется `getGroup`); иначе
  `ACTION_FAILED`.
- **AC-17** `copyText(text: string | Promise<string>): Promise<boolean>` (`webapp/src/platform/clipboard.ts`),
  инварианты:
  1. для строки — поведение 010 AC-8 без изменений;
  2. для промиса: если есть `ClipboardItem` и `navigator.clipboard.write`, вызов `write([new ClipboardItem({
     'text/plain': <промис Blob> })])` происходит **синхронно** в момент вызова `copyText` (до любого `await`), чтобы
     не потерять активацию пользователя (Safari/iOS WebView); выполнен → `true`;
  3. иначе или при отказе — дождаться текста и пройти цепочку 010 AC-8 (`writeText` → `execCommand`);
  4. промис текста отклонён → `false`, ни один способ записи с текстом не вызывается; функция никогда не отклоняет
     промис; инвариант 010 AC-8.3 (временный элемент удалён, фокус возвращён) сохраняется.
- **AC-18** Экран вступления: 410 (при загрузке и при «Вступить») → экран-заглушка с заголовком `InviteExpired`;
  403 `movienight_banned` → заголовок `Banned` (оба — `BackToGroupsScreen`, как 404). Тексты — из раздела «Тексты»
  (берутся константами на клиенте, не из `title`).

### D. Бот
- **AC-19** `invite:{id}` (любой участник) → создаётся код (как AC-3, создатель — нажавший) → ответное сообщение:
  текст `GroupBotTexts.Invite` (раздел «Тексты», строится через `ShareText` — закрывает MINOR 3 спеки 010) и
  клавиатура 010 AC-9 с новой ссылкой. `movienight_invites_disabled` → alert «Ссылка-приглашение недоступна», кода
  нет. Карточка группы: кнопки «Новая ссылка» у владельца больше нет, остальное — 005.
- **AC-20** Колбэки `newlink:{id}` и `newlinkok:{id}` (из старых сообщений) остаются зарегистрированными: для участника
  — alert `NewLinkObsolete` и карточка группы (edit); не участник — как 005 (`NotMember`). Код не создаётся, ничего не
  отзывается. Набор маршрутов бота (005 AC-18) не меняется.
- **AC-21** `/start movienight_join_<code>` и кнопка «Вступить» (`join:{code}`): истёк → `InviteExpired` (для `/start`
  — ответ, для кнопки — edit) + AC-7; бан → `Banned`; остальное — 005.
- **AC-22** Регрессия: все тесты 001–010 зелёные, кроме ожиданий, которые спека меняет явно (список — TEST-6).

## Контракт API
| Метод | Маршрут | Request | Response | Ошибки |
|---|---|---|---|---|
| POST | `/api/movienight/groups/{id:guid}/invites` | — | 200 `InviteLinkDto` | 401, 404 `movienight_group_not_found`, 503 `movienight_invites_disabled` |
| GET | `/api/movienight/invites/{code}` | — | 200 `InvitePreviewDto` (004, без изменений) | 401, 404 `movienight_invite_not_found`, 403 `movienight_banned`, 410 `movienight_invite_expired` |
| POST | `/api/movienight/invites/{code}/join` | — | 200 `JoinResultDto` | 401, 404, 403, 410, 409 `movienight_group_limit` |
| ~~POST~~ | ~~`/groups/{id}/invite`~~ | удалён | 404 `not_found` | |
| GET/POST/PUT | остальные `/groups…` | 004 | `GroupDto` с `invites` вместо `invite` | 004 |

```csharp
public sealed record InviteLinkDto(string Code, string MiniAppLink, string BotLink, DateTimeOffset ExpiresAt);
public sealed record GroupInvitesDto(bool Enabled, int LifetimeMinutes);
public sealed record GroupDto(Guid Id, string Name, DateTimeOffset CreatedAt, long OwnerId, bool IsOwner,
    IReadOnlyList<MemberDto> Members, GroupInvitesDto Invites);   // InviteDto удалён
```
```ts
export type InviteLinkDto = { code: string; miniAppLink: string; botLink: string; expiresAt: string };
export type GroupInvitesDto = { enabled: boolean; lifetimeMinutes: number };
export type GroupDto = { id: string; name: string; createdAt: string; ownerId: number; isOwner: boolean;
  members: MemberDto[]; invites: GroupInvitesDto };
// movieNightApi: regenerateInvite удалён; createInvite(id: string): Promise<InviteLinkDto> → POST groups/{id}/invites
```

| code | HTTP | title |
|---|---|---|
| `movienight_invite_expired` | 410 | `Срок действия ссылки истёк. Попросите участника группы прислать новую.` |
| `movienight_banned` | 403 | `Вас исключили из этой группы. Вернуться можно только по ссылке от владельца группы.` |
| `movienight_invites_disabled` | 503 | `Ссылка-приглашение недоступна.` |

## Контракт приложения и данных
```csharp
// Application
public enum GroupError { /* 004 */ …, InviteExpired, Banned, InvitesDisabled }
public sealed record InviteLink(string Code, string MiniAppLink, string BotLink, DateTimeOffset ExpiresAt);
public sealed record GroupDetails(Guid Id, string Name, DateTimeOffset CreatedAt, long OwnerId,
    IReadOnlyList<MemberInfo> Members, bool InvitesEnabled, TimeSpan InviteLifetime);   // код и ссылки убраны
// IGroupService: RegenerateInviteAsync удалён;
Task<InviteLink> CreateInviteAsync(long userId, Guid groupId, CancellationToken ct);   // любой участник; AC-3, AC-4
public sealed class MovieNightOptions { public const string SectionName = "MovieNight"; public TimeSpan InviteLifetime { get; set; } = TimeSpan.FromMinutes(10); }
// Domain
public sealed class Invite { string Code; Guid GroupId; long? CreatedBy; DateTimeOffset CreatedAt; DateTimeOffset ExpiresAt; DateTimeOffset? ExpiredNoticeAt; }
public sealed class GroupBan { Guid GroupId; long UserId; DateTimeOffset BannedAt; long BannedBy; }
// GroupRules: static bool IsInviteActive(DateTimeOffset expiresAt, DateTimeOffset now) => now < expiresAt;
```
Таблицы: `movienight_invites` (PK `Code`, индекс `GroupId`), `movienight_group_bans` (PK `GroupId`+`UserId`);
`movienight_groups.InviteCode` и его уникальный индекс удаляются; `movienight_revoked_invite_codes` остаётся (404 и
неповторяемость). Одна миграция EF с переносом данных (AC-10). Все изменения — в транзакции записи `WriteAsync`
(BEGIN IMMEDIATE, как сейчас); уведомления — после commit.

## Контракт бота
- Команды и callback data — без изменений (005). Убрана только кнопка «Новая ссылка» с карточки.
- Сообщение-приглашение: текст `Invite` + клавиатура 010 AC-9.

### Тексты (точные; `{N минут}` — число и форма «минуту/минуты/минут» по правилу русского языка)
| Ключ | Текст |
|---|---|
| `Invite` (бот) | `{ShareText(name)}!\nОткрыть приложение: {miniAppLink}\nЧерез бота: {botLink}\nСсылка действует {N минут}.` |
| `InviteExpired` (бот, Mini App, title 410) | `Срок действия ссылки истёк. Попросите участника группы прислать новую.` |
| `Banned` (бот, Mini App, title 403) | `Вас исключили из этой группы. Вернуться можно только по ссылке от владельца группы.` |
| `Removed` (уведомление исключённому) | `Вас исключили из группы «{name}». Вернуться можно только по ссылке-приглашению от владельца группы.` |
| `ExpiredNotice` (создателю ссылки) | `{displayName} пытается вступить в группу «{name}» по вашей ссылке-приглашению, но срок её действия истёк. Отправьте новую ссылку.` |
| `NewLinkObsolete` (alert) | `Ссылки-приглашения теперь временные. Нажмите «Пригласить», чтобы получить новую.` |
| Mini App | «Пригласить в группу»; «Ссылка создаётся при нажатии и действует {N минут}.»; «Ссылка скопирована. Действует до {HH:MM}.»; «Не удалось скопировать — выделите ссылку и скопируйте вручную. Действует до {HH:MM}.»; «Скопировать ещё раз»; «Ссылка действует до {HH:MM}.» |

## Экраны Mini App
| Экран | Содержимое (изменения) | MainButton | BackButton |
|---|---|---|---|
| Группа `/movienight/groups/:id` | Блок «Пригласить в группу» без текста ссылки (AC-13), запасной блок со ссылкой только при неудачном копировании (AC-14); нет «Новая ссылка-приглашение» | «Пригласить» → `createInvite` → `shareUrl`; `loading` во время запроса (AC-15); скрыта при `enabled = false` | оболочка |
| Вступление `/movienight/join/:code` | + заглушки 410/403 (AC-18) | 004 | 004 |

## Задачи
### Backend
- **BE-1** `TelegramInitDataHandler`: нет/пустой заголовок → «аутентификация не выполнялась» без записи в журнал;
  challenge → `auth_missing` (AC-1, AC-2). Сверить с Context7 (`/dotnet/aspnetcore.docs`): `NoResult` vs `Fail`,
  уровни журнала `AuthenticationHandler`, вызов challenge политикой.
- **BE-2** Domain/Application: `Invite`, `GroupBan`, `GroupRules.IsInviteActive`, `GroupError`, `InviteLink`,
  `GroupDetails`, `MovieNightOptions` + валидация (AC-3, AC-5, AC-11, AC-12).
- **BE-3** Persistence: DbContext, миграция с переносом данных (AC-10); `EfGroupService.CreateInviteAsync`,
  `GetInviteAsync`/`JoinAsync` по порядку AC-6, бан при исключении (AC-8, AC-9), уведомление AC-7. Генерация кодов и
  проверка срока — только на сервере, время — `IClock`.
- **BE-4** API: маршрут `POST …/invites`, удаление `…/invite`, DTO, новые коды ошибок (AC-3, AC-4, AC-6, AC-12).
- **BE-5** Бот: `invite`, `newlink`/`newlinkok`, `/start`, `join`, карточка, тексты (AC-19..AC-21).
- **BE-6** README (абзац модуля MovieNight, строка `MovieNight:InviteLifetime` в таблице «Сервер: нет», описание
  ключа рядом с `Bot:ReplyTimeout`).
### Frontend
- **FE-1** `clipboard.ts`: `copyText(string | Promise<string>)` (AC-17). Сверить MDN/WebKit: `ClipboardItem` с
  промисом, требование user activation для `clipboard.write`/`writeText`.
- **FE-2** `api.ts`: типы и `createInvite`, удалить `regenerateInvite` (AC-12).
- **FE-3** `GroupScreen.tsx`: AC-13..AC-16; форматирование `HH:MM`; `plural` для минут.
- **FE-4** `JoinScreen.tsx`: AC-18.
### Tester
- **TEST-1** Платформа AC-1, AC-2 через `LogCapture` (фильтр по категории и уровню); пустой `Authorization`.
- **TEST-2** Сервер AC-3..AC-6, AC-11, AC-12: границы срока `FakeClock` (T−1 тик / T), порядок проверок (каждая пара
  соседних условий), коды не повторяются (генератор с заданной последовательностью, включая коды из `revoked` и
  перенесённые), не-участник 404, 503 без `Bot:Username` без записи кода, конфигурация (`00:00:30`, `00:01:30`,
  `1.00:01:00` → старт падает; `1.00:00:00` → ок).
- **TEST-3** AC-7 (одно сообщение при повторных и параллельных попытках двух пользователей; создатель вышел; легаси)
  и AC-8/AC-9 (бан через API и бот `kickok`; ссылка не-владельца → 403; ссылка владельца до бана → 403, после → вступил
  и бан снят; выход не банит; передача владения — ссылка бывшего владельца не снимает бан).
- **TEST-4** Миграция AC-10: БД на предыдущей миграции с группой и `revoked` → применить все → 410 / 404, столбца нет.
- **TEST-5** Frontend AC-13..AC-18: `copyText` с промисом (синхронный вызов `clipboard.write` до разрешения промиса;
  отказ → `writeText`/`execCommand`; отклонённый промис текста → `false` без записи), экран: ни одного текста ссылки
  до нажатия, запасной блок, тексты с `HH:MM` (фиксированный часовой пояс в тесте), haptic, `disabled`/`loading`,
  отсутствие второго запроса, 503/404/прочие, экран вступления 410/403.
- **TEST-6** Бот AC-19..AC-21 и обновление ожиданий, которые спека меняет явно: 004 AC-9/AC-11 (перевыпуск, 403 не
  владельцу на `POST invite`), 004 AC-14 (повторный вход исключённого), 004/010 тесты `GroupDto.invite`, 005 AC-12
  (`newlinkok`), 010 AC-3/AC-6/AC-7 (ссылка на экране, перевыпуск), 005 карточка владельца (кнопка «Новая ссылка»),
  текст `Removed`. Закрыть MINOR 2 спеки 010 (точное равенство `CopyText.Text`).

## Вне скоупа
- Список исключённых и «разрешить вернуться» без ссылки — отдельная спека при необходимости.
- Сообщение создателю, когда ссылка истекла неиспользованной (нужен планировщик).
- Правка уже отправленных ботом сообщений-приглашений после истечения.
- Рефактор 009.

## Открытые вопросы
Нет (вопросы 1–4 закрыты ответами пользователя, см. «Принятые решения»).

## Принятые решения (ответы пользователя)
- **Вопрос 1 — A.** Ссылка многоразовая в пределах срока; отметки «использована» нет.
- **Вопрос 2 — A.** Бан-лист группы при исключении; вернуться можно только по ссылке, созданной текущим владельцем
  после исключения (AC-8, AC-9). Вариант C (список «Исключённые») — вне скоупа.
- **Вопрос 3 — A.** Срок показывается создателю, «срок истёк» — перешедшему, сообщение бота создателю при попытке
  входа по истёкшей ссылке, не больше одного на ссылку (AC-7). Уведомление о неиспользованной ссылке — вне скоупа.
- **Вопрос 4 — A.** Копирование в одно нажатие: `ClipboardItem` с промисом вызывается синхронно в обработчике;
  запасной путь — ссылка, срок и «Скопировать ещё раз» (AC-14, AC-17).
- **Одна спека, ветка `feat/011-movienight-invite-ttl`** — принято.

## Принятые допущения
- Одна спека, а не 011 (сервер) + 012 (UI): сервер автоматически разворачивается из `main` (008), а смена контракта
  `GroupDto.invite` без нового экрана сломала бы Mini App в промежутке. Backend и frontend идут параллельно по
  контракту. Часть A (журнал) независима и маленькая. Оценка — 1–1,5 дня, это верхняя граница.
- Приглашать (создавать ссылку) может любой участник, как в 004/010. Каждое нажатие создаёт новый код, коды независимы,
  лимита на создание нет (только участники, ≤ 20 групп).
- Перевыпуск владельцем («Новая ссылка-приглашение», бот «Новая ссылка») убран: при сроке ≤ суток отзывать ссылку не
  нужно, а исключённого не пускает бан. Старые колбэки бота обрабатываются (AC-20).
- Срок настраивается (`MovieNight:InviteLifetime`, по умолчанию 10 минут, целые минуты от 1 до 1440) — чтобы текст
  «действует N минут» всегда был точным.
- В боте срок указывается как длительность («действует 10 минут»), а не как время: часовой пояс пользователя серверу
  неизвестен, а время отправки видно у сообщения. Кнопки `copy_text`/«Поделиться» после истечения продолжают работать —
  это ограничение Telegram, о сроке говорит текст. В Mini App — локальное время устройства.
- Старые бессрочные коды после миграции считаются истёкшими (410, понятный текст), уведомления создателю нет — он
  неизвестен. Отозванные коды остаются 404.
- Уже участник, перешедший по истёкшей или чужой ссылке, видит «Вы уже в группе» (порядок AC-6).
- Время — `IClock` (принято в проекте с 001), а не `TimeProvider`.
- `POST /groups` (создание группы) код приглашения не выделяет: у новой группы кодов нет, первый появляется по
  `POST /groups/{id}/invites` (или бот «Пригласить»). Генератор кодов при создании группы не вызывается.
- 503 для `invites_disabled`: это ошибка конфигурации сервера, а не запроса; клиент заранее знает об этом по
  `invites.enabled`.
- MINOR спеки 010: 1 → AC-15; 2 → TEST-6; 3 → AC-19.

## Сверка документации
У архитектора в этой сессии Context7 недоступен — сверку делают разработчики (раздел `DOCS` отчёта):
- ASP.NET Core 10 (`/dotnet/aspnetcore.docs`): `AuthenticateResult.NoResult()` против `Fail()`, журнал
  `AuthenticationHandler` (EventId 7 — `Information` при `Fail`; `NoResult` — `Debug`), challenge через
  `RequireAuthorization` для схемы по умолчанию.
- EF Core 10 (SQLite): удаление столбца (перестройка таблицы), `migrationBuilder.Sql` для переноса данных,
  `IMigrator` с целевой миграцией (для TEST-4).
- MDN/WebKit: `ClipboardItem` с `Promise<Blob>`, `Clipboard.write`, transient user activation; Telegram Mini Apps
  (`openTelegramLink` после `await` — если в документации есть ограничение «только по действию пользователя», отметить
  в `ISSUES`, architect решит).
- Telegram.Bot 22.10.4 — без новых API (кнопки как в 010).

## Реестр принятых отклонений
1. AC-6.7 (проверки 3–6 и вставка членства — в одной транзакции записи) автотестом не покрывается: для этого нужен
   хук в production-коде. Проверяет critic чтением кода: в `JoinAsync`/`GetInviteAsync` чтение `UtcNow`, проверки срока
   и бана, вставка членства, удаление бана и отметка `ExpiredNoticeAt` выполняются внутри одного `WriteAsync`.
2. Миграция `InviteTtlAndBans` сгенерирована глобальным `dotnet-ef` 9.0.5. Это допустимо при условии, что
   `ProductVersion` в Designer и Snapshot — `10.0.x`. Проверено architect: в `20261130120337_InviteTtlAndBans.Designer.cs` и
   `MovieNightDbContextModelSnapshot.cs` стоит `10.0.15`, как и в `InitialMovieNight`. Critic перепроверяет, что значение
   и модель Snapshot согласованы (`dotnet ef migrations has-pending-model-changes` или тест на отсутствие изменений модели).
3. AC-14 (critic, круг 1): после успешного «Скопировать ещё раз» запасной блок со ссылкой скрывается сразу, а не при
   следующем «Скопировать ссылку»/«Поделиться». Принято: ссылка уже в буфере, держать её на экране незачем — это
   ближе к цели «ссылку на экране не показывать». После неудачного «Скопировать ещё раз» блок остаётся.
4. AC-15 (critic, круг 1): пока выполняется `createInvite`, кроме кнопок приглашения `disabled` также «Исключить»,
   «Переименовать», «Выйти из группы». Принято: это общий признак `busy` экрана (как в 004/010), одновременных действий
   с группой на экране нет.

## Остаточные замечания (MINOR, не блокируют)
critic вынес APPROVED на круге 2 (круг 1 — CHANGES_REQUESTED: часовой пояс в frontend-тестах, порядок 503 до выделения
кода; исправлено). Не исправлено:
1. Нет отдельного теста «все 5 кодов заняты и `Bot:Username` не задан → 503» (порядок проверен чтением,
   `EfGroupService.cs:116-121`).
2. Вызов «Поделиться» (`openTelegramLink`) после `await createInvite` проверен только в JS-обёртке; в нативных клиентах
   Telegram (iOS/Android/Desktop) — ручная проверка. Если окно не откроется — запасной вариант: кнопка «Открыть
   «Поделиться»» со ссылкой, уже полученной от сервера (решение architect).
3. Формат `HH:MM` в реальном часовом поясе устройства — ручная проверка (тесты фиксируют `Asia/Vladivostok`).
