# 012 — MovieNight: каталог (TMDB) и моя коллекция — поиск, добавление по ссылке, удаление (API + Mini App)

**Статус:** DONE (critic: APPROVED, круг 1)
**Модуль:** movienight (existing)   **Бриф:** docs/product/movie-night.md (Этап 2, часть 1)
**Зависит от:** 004, 005, 010, 011 (DONE). Номер 009 зарезервирован под рефактор «сценарии групп в Application» и не
занимается. Ветка: `feat/012-movienight-catalog-collection`.

## Исходное описание
«/feature Этап 2 из docs/product/movie-night.md». Этап 2 из брифа: «Каталог и коллекция (TMDB): поиск по названию,
добавление по ссылке TMDB/IMDb, категории, защита от дубликатов, теги (предустановленные и свои), отметка «Я уже
видел», удаление из коллекции, просмотр своей и чужих коллекций.» Плюс «Дополнения после проверки Этапа», п. 0:
функции Mini App дублируются в боте.

## Разбиение этапа 2 (решение пользователя — вариант A)
Этап целиком — 3–4 дня работы, поэтому делится. Каждая спека пишется после `DONE` предыдущей.
1. **012 (эта)** — каталог и моя коллекция в API и Mini App: провайдер TMDB, поиск, добавление по ссылке TMDB/IMDb,
   категории, защита от дубликатов, кэш в БД, список своей коллекции, карточка тайтла, удаление.
2. **013** — то же в боте (паритет для функций 012): поиск/ссылка через ввод текста, карточка, добавить, удалить,
   «Моя коллекция».
3. **014** — теги (предустановленные и свои), отметка «Я уже видел», просмотр коллекций других участников групп
   (API + Mini App).
4. **015** — паритет 014 в боте.

## Цель
Пользователь находит фильм или сериал по названию или по ссылке TMDB/IMDb, видит карточку с данными из TMDB и
добавляет тайтл в свою коллекцию; смотрит свою коллекцию и удаляет из неё. Тайтл в каталоге один, сколько бы людей
его ни добавили; данные TMDB хранятся у нас. Провайдер данных — за интерфейсом `ITitleMetadataProvider`, чтобы
этап 5 добавил Кинопоиск вторым провайдером.

## Сценарии
1. Аня на главной жмёт «Моя коллекция» → пусто → MainButton «Добавить» → вводит «матрица» → через полсекунды список:
   постер, «Матрица», «Фильм · 1999» → нажимает → карточка (жанры, «2 ч 16 мин», описание) → «Добавить в коллекцию»
   → «Добавлено в коллекцию».
2. Аня вставляет `https://www.imdb.com/title/tt0903747/` → в списке один результат «Во все тяжкие», «Сериал · 2008».
3. Петя добавляет ту же «Матрицу» → в каталоге по-прежнему одна запись; сервер не ходит в TMDB повторно.
4. Аня ещё раз открывает «Матрицу» из поиска → «В вашей коллекции с 30.11.2026», кнопка «Удалить из коллекции».
5. Аня вставляет ссылку Кинопоиска → «Поддерживаются ссылки TMDB и IMDb. Или введите название.»

## Критерии приёмки

### A. Конфигурация и провайдер TMDB
- **AC-1** Конфигурация `MovieNight:Tmdb:AccessToken` (секрет, TMDB «API Read Access Token», v4). Не задан, пустой или
  из пробелов → Host стартует, в журнале **ровно одна** запись `Warning` с текстом
  `MovieNight:Tmdb:AccessToken is not set: title search is disabled.`; поиск и загрузка новых тайтлов отвечают 503
  (AC-6, AC-9). Задан, но не по `^[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+$` (в т.ч. незаменённая заглушка
  `<…>` из шаблона) → Host не стартует, сообщение
  `Configuration key 'MovieNight:Tmdb:AccessToken' must be a TMDB API Read Access Token.` (значение в сообщении и в
  журнале не появляется). Задан корректно → записи-предупреждения нет.
- **AC-2** `TmdbMetadataProvider` (реализация `ITitleMetadataProvider`, `Source = "tmdb"`) ходит только через
  именованный `HttpClient` `"tmdb"` (база `https://api.themoviedb.org/3/`, таймаут 10 с), заголовок
  `Authorization: Bearer <AccessToken>`, параметр `language=ru-RU` во всех запросах:
  | Метод провайдера | Запрос TMDB |
  |---|---|
  | `SearchAsync(q)` | `GET search/multi?query={q}&include_adult=false&language=ru-RU&page=1` |
  | `GetAsync(Movie, id)` | `GET movie/{id}?language=ru-RU&append_to_response=external_ids` |
  | `GetAsync(Series, id)` | `GET tv/{id}?language=ru-RU&append_to_response=external_ids` |
  | `FindByImdbIdAsync(tt)` | `GET find/{tt}?external_source=imdb_id&language=ru-RU` |
  Постеры (решение 1) — через отдельный `HttpClient` `"tmdb-images"` (база `https://image.tmdb.org/t/p/`,
  таймаут 10 с) **без** заголовка `Authorization`: `GET {size}/{file}`.
  Токен не попадает в журнал, URL запроса и тексты исключений.
- **AC-3** Разбор ответов TMDB (инварианты маппинга):
  - категория — по типу TMDB: `movie` → `Movie` («Фильм»), `tv` → `Series` («Сериал»); `media_type` поиска, отличный
    от `movie`/`tv` (например `person`), отбрасывается; в поиске — не больше 20 результатов, порядок TMDB;
  - название: `title` (movie) / `name` (tv); пустое или из пробелов → оригинальное (`original_title`/`original_name`);
    оба пустые → `Без названия`; оригинальное название пустое → `null`;
  - год — первые 4 цифры `release_date` (movie) / `first_air_date` (tv), если дата в формате `YYYY-MM-DD`; иначе `null`;
  - жанры — `genres[].name` в порядке TMDB (пустые имена пропускаются);
  - фильм: `RuntimeMinutes = runtime`, если > 0, иначе `null`; сериал: `EpisodeRuntimeMinutes` = первый положительный
    элемент `episode_run_time`, иначе `last_episode_to_air.runtime`, если > 0, иначе `null`; `SeasonCount =
    number_of_seasons`, если > 0, иначе `null`;
  - описание — `overview` после trim; пустое → `null` (английский текст не подставляется);
  - IMDb ID — `imdb_id` (movie) или `external_ids.imdb_id`; только если совпадает с `^tt[0-9]{7,10}$`, иначе `null`;
  - постер — `poster_path`, если совпадает с `^/[A-Za-z0-9]{1,64}\.(jpg|png)$`; в модели хранится имя файла без `/`
    (`PosterFile`), иначе `null`.
- **AC-4** Ошибки провайдера: HTTP 404 на `movie/{id}`/`tv/{id}` → `GetAsync` возвращает `null`; `find` без результатов
  в `movie_results` и `tv_results` → `FindByImdbIdAsync` возвращает `null` (если есть оба — берётся первый из
  `movie_results`); любой другой статус ≠ 2xx, таймаут, сетевая ошибка, некорректный JSON →
  `TitleProviderException`; запись в журнал `Warning` `TMDB request failed: {Operation} {Reason}` (`Operation` —
  `search`/`movie`/`tv`/`find`/`poster`, `Reason` — код статуса или имя типа исключения; без текста запроса и токена).
  Для постеров: 404 → `null`; ответ больше 2 МБ или `Content-Type` не `image/jpeg`/`image/png` →
  `TitleProviderException`.

### B. Поиск и ссылки
- **AC-5** `GET /api/movienight/catalog/search?query=…`. Нормализация запроса: каждая последовательность символов с
  `char.IsWhiteSpace` (включая `\n`, `\t`) заменяется одним пробелом, затем trim. Параметр отсутствует, после
  нормализации пустой или длиннее 200 символов (`string.Length`; 200 — ок, 201 — ошибка) → 400 `validation_failed`,
  `errors.query = ["Введите название или ссылку — до 200 символов."]`, провайдер не вызывается.
- **AC-6** Порядок проверок поиска (первое сработавшее): 1) валидация (AC-5) → 400; 2) запрос — ссылка
  неподдерживаемого вида (AC-7) → 400 `movienight_link_unsupported`; 3) каталог выключен (AC-1) → 503
  `movienight_catalog_disabled`; 4) ссылка TMDB/IMDb (AC-8) или поиск по названию (AC-10).
- **AC-7** Разбор ссылок (`TitleLinkParser`, Domain, без сети). Ссылкой считается запрос, начинающийся с `http://` или
  `https://` (без учёта регистра), либо целиком совпадающий с `^tt[0-9]{7,10}$`. Поддерживаются:
  - TMDB: хост `themoviedb.org` или `www.themoviedb.org`, путь `/movie/{id}` или `/tv/{id}`, где `{id}` — цифры
    (`1..2147483647`), за ними допускаются `-слаг` и любые дальнейшие сегменты; query и fragment игнорируются
    (`https://www.themoviedb.org/movie/603-the-matrix?language=ru` → `Movie`, 603; `…/tv/1399-…/season/1` → `Series`, 1399);
  - IMDb: хост `imdb.com`, `www.imdb.com` или `m.imdb.com`, путь `/title/tt…/…` или `/{ll}/title/tt…/…` (`{ll}` —
    две латинские буквы), ID по `^tt[0-9]{7,10}$`; либо голый ID `tt0133093`.
  Хост сравнивается без учёта регистра. Любая другая ссылка (Кинопоиск, YouTube, TMDB `/person/…`, IMDb `/name/…`,
  неразбираемый URL) → 400 `movienight_link_unsupported`. Текст, не являющийся ссылкой, — поиск по названию.
- **AC-8** Ссылка TMDB (`kind`, `id`): если в каталоге есть тайтл с этими `(Kind, TmdbId)` — он, без вызова провайдера;
  иначе `GetAsync` → `null` → 404 `movienight_title_not_found`; иначе тайтл сохраняется в каталог (AC-12) и
  возвращается. Ссылка IMDb: тайтл каталога с этим `ImdbId` — без вызова провайдера; иначе `FindByImdbIdAsync` →
  `null` → 404 `movienight_title_not_found`; иначе — найденный результат (в каталог не сохраняется, как результат
  поиска). Ответ в обоих случаях — `CatalogSearchDto` ровно с одним элементом.
- **AC-9** Ошибки провайдера (`TitleProviderException`) при поиске, ссылке, загрузке тайтла → 502
  `movienight_provider_unavailable`; в БД ничего не записывается.
- **AC-10** Поиск по названию. Кэш в БД: ключ — `("tmdb", нормализованный запрос в ToLowerInvariant)`; запись свежая,
  если `IClock.UtcNow < CachedAt + 1 сутки` (граница: ровно `CachedAt + 1.00:00:00` — уже не свежая). Свежая запись →
  результаты из БД, провайдер не вызывается («Матрица» и «  матрица » — один ключ). Нет записи или устарела →
  `SearchAsync`, результат (в т.ч. пустой) записывается в кэш с `CachedAt = UtcNow` (перезапись). Инвариант: на ключ —
  не больше одной строки кэша, в том числе при одновременных одинаковых запросах.
- **AC-11** Каждый элемент результата содержит `inCollection` — есть ли тайтл с этим `(kind, externalId)` в коллекции
  текущего пользователя (вычисляется при каждом запросе, кэш на это не влияет). Пустой результат → 200 `{ items: [] }`.

### C. Каталог и защита от дубликатов
- **AC-12** Инварианты каталога: в `movienight_titles` нет двух строк с одинаковыми `(Kind, TmdbId)` и нет двух строк с
  одинаковым непустым `ImdbId`. При сохранении метаданных: если тайтл с тем же `(Kind, TmdbId)` или с тем же `ImdbId`
  уже есть — возвращается существующий, без изменений его полей; иначе создаётся новый (`Id` — новый GUID,
  `CreatedAt = IClock.UtcNow`). Одновременное сохранение одного и того же нового тайтла двумя пользователями →
  ровно одна строка, оба получают её `Id`. Сетевой вызов TMDB не выполняется внутри транзакции записи.
- **AC-13** `GET /api/movienight/catalog/tmdb/{kind}/{tmdbId}` (`kind` ∈ `movie`, `series`; `tmdbId` — целое ≥ 1):
  1) тайтл есть в каталоге → 200 `TitleDto` без вызова провайдера (даже если каталог выключен);
  2) каталог выключен → 503 `movienight_catalog_disabled`; 3) `GetAsync` → `null` → 404 `movienight_title_not_found`;
  4) сохранить (AC-12) → 200 `TitleDto`. Другой `kind`, нечисловой или `0` `tmdbId` → 404 `not_found` (роутинг, fallback
  платформы). Данные тайтла после первого сохранения не обновляются (повторные открытия не ходят в TMDB).
- **AC-14** `GET /api/movienight/catalog/titles/{id:guid}` → 200 `TitleDto` из каталога, провайдер не вызывается;
  нет тайтла → 404 `movienight_title_not_found`. Каталог общий: тайтл виден любому авторизованному пользователю.
  `TitleDto.inCollection`/`addedAt` — по коллекции текущего пользователя.

### D. Коллекция
- **AC-15** `PUT /api/movienight/collection/{titleId:guid}` (без тела) — добавить в свою коллекцию. Порядок: тайтла нет
  в каталоге → 404 `movienight_title_not_found`; уже в коллекции → 200 `{ added: false, item }` (существующая запись,
  `addedAt` прежний); в коллекции 1000 записей → 409 `movienight_collection_limit` (граница: при 999 — ок, станет
  1000); иначе 200 `{ added: true, item }`, `addedAt = IClock.UtcNow`. Инварианты: у пользователя не больше одной
  записи на тайтл; двойное/одновременное добавление → одна запись, ровно один ответ `added: true`; одновременные
  добавления разных тайтлов на границе лимита → итог не больше 1000. Уведомлений нет.
- **AC-16** `GET /api/movienight/collection` → 200 `CollectionItemDto[]` только текущего пользователя, новые сверху (по
  порядку добавления; при совпадающем `IClock` порядок всё равно определён — см. «Хранение»). Пусто → `[]`.
- **AC-17** `DELETE /api/movienight/collection/{titleId:guid}` → 204, запись пользователя удалена, тайтл остаётся в
  каталоге и в коллекциях других. Записи нет (никогда не было или уже удалена, в т.ч. повтор) → 404
  `movienight_entry_not_found`. Удаляется только запись текущего пользователя (чужие не затрагиваются ни при каком
  `titleId`). После удаления повторное добавление создаёт новую запись (новый `addedAt`, в начале списка).
- **AC-18** Изоляция: коллекции пользователей независимы; пользователь не может прочитать или изменить чужую коллекцию
  через эти маршруты (в маршрутах нет `userId`, пользователь — только из initData). Чужие коллекции — 014.

### E. Постеры (решение пользователя — вариант C)
- **AC-19** `GET /api/movienight/posters/{size}/{file}` — с авторизацией initData, как все `/api`. `size` ∈ `w154`,
  `w342`; `file` по `^[A-Za-z0-9]{1,64}\.(jpg|png)$`; иначе 404 `not_found` (роутинг). Кэш в БД по `(size, file)`:
  есть → байты из БД без вызова провайдера; нет → провайдер (AC-2/AC-4): `null` → 404 `movienight_poster_not_found`;
  исключение → 502 `movienight_provider_unavailable`; успех → запись в БД и ответ. Ответ: тело — байты, `Content-Type`
  `image/jpeg` (`.jpg`) или `image/png` (`.png`), заголовок `Cache-Control: private, max-age=604800`. Инвариант: на
  `(size, file)` не больше одной строки при одновременных запросах. Работает и при выключенном каталоге (токен TMDB для
  изображений не нужен).

### F. Mini App
- **AC-20** Главная `/movienight` («Мои группы», 004 AC-23): перед заголовком «Мои группы» — пункт списка «Моя
  коллекция» с подписью «Фильмы и сериалы, которые вы хотите посмотреть» → `navigate('/movienight/collection')`.
  Остальное поведение 004 AC-23 без изменений (MainButton «Создать группу»).
- **AC-21** «Моя коллекция» `/movienight/collection`: `GET collection`; заголовок «Моя коллекция»; элементы — постер
  `w154` (AC-26), название, подпись «{Фильм|Сериал} · {год}» (без « · {год}» при `year = null`); пусто — «В коллекции
  пока пусто. Добавьте фильмы и сериалы, которые хотите посмотреть.»; MainButton «Добавить» →
  `/movienight/collection/add`; нажатие на элемент → `/movienight/titles/{titleId}`. Загрузка/ошибка — 004 AC-30.
- **AC-22** «Добавить» `/movienight/collection/add`: поле (placeholder «Название или ссылка TMDB / IMDb», `maxLength`
  200, автофокус). Поиск запускается через 500 мс после последнего изменения поля или сразу по Enter (отправка формы),
  если после trim поле не пустое; пустое → подсказка «Введите название фильма или сериала либо вставьте ссылку TMDB или
  IMDb.», запроса нет. Значение поля хранится в URL (`?q=`, через `replace`); при открытии экрана с `q` поиск
  выполняется сразу (так «Назад» с карточки возвращает те же результаты). **Инвариант:** на экране всегда результат
  запроса для текущего значения поля; ответ на устаревший запрос не отображается. Состояния: идёт запрос — «Ищем…»;
  результаты — список (постер `w154`, название, «{Фильм|Сериал} · {год}» и « · в коллекции» при `inCollection`),
  нажатие → `/movienight/catalog/tmdb/{kind}/{externalId}`; пусто — «Ничего не найдено. Попробуйте другое название.»;
  ошибки — `title` ответа для `movienight_link_unsupported`, `movienight_title_not_found`,
  `movienight_provider_unavailable`, `movienight_catalog_disabled`; сеть и прочие — «Не удалось выполнить поиск.
  Попробуйте ещё раз.». MainButton скрыта. Внизу — строка атрибуции «Данные о фильмах — TMDB. This product uses the
  TMDB API but is not endorsed or certified by TMDB.»
- **AC-23** Карточка тайтла — два маршрута с общим видом: `/movienight/catalog/tmdb/:kind/:tmdbId` (`GET` AC-13) и
  `/movienight/titles/:id` (`GET` AC-14). Содержимое: постер `w342`; название (заголовок); оригинальное название, если
  не `null` и отличается от названия (сравнение посимвольное); «{Фильм|Сериал} · {год}»; жанры через «, » (строки нет
  при пустом списке); длительность: фильм — «{ч} ч {м} мин» (136 → «2 ч 16 мин», 120 → «2 ч», 45 → «45 мин»), сериал —
  «Серия ~{n} мин» и «{N} сезон|сезона|сезонов» (склонение как в 004); описание; «Данные: TMDB». Нет поля — нет строки.
  Ошибки загрузки: 404 `movienight_title_not_found` → «Тайтл не найден», MainButton «К коллекции» →
  `navigate('/movienight/collection', { replace: true })`; 502/503 — `title` ответа и MainButton «Повторить»;
  сеть/прочие — 004 AC-30.
- **AC-24** Карточка, `inCollection = false`: MainButton «Добавить в коллекцию» → `PUT` (MainButton `loading`,
  повторное нажатие во время запроса второй запрос не шлёт) → `added: true` — текст «Добавлено в коллекцию» и
  `haptic.notification('success')`; `added: false` — «Уже в вашей коллекции»; в обоих случаях карточка переходит в
  состояние AC-25 с `addedAt` из ответа. 409 / 404 — `title` ответа; сеть/5xx/прочие — «Не удалось выполнить действие.
  Попробуйте ещё раз.».
- **AC-25** Карточка, `inCollection = true`: строка «В вашей коллекции с {ДД.ММ.ГГГГ}» (`addedAt` в локальном времени
  устройства) и кнопка «Удалить из коллекции» → `telegram.showConfirm("Удалить «{title}» из коллекции?")` → `true`:
  `DELETE` → 204 или 404 `movienight_entry_not_found` → `navigate(-1)`; `false` — запроса нет. Во время запроса кнопка
  `disabled`. Ошибка — «Не удалось выполнить действие. Попробуйте ещё раз.». MainButton скрыта.
- **AC-26** Постер (решение 1): загружается через `api` с заголовком initData как `Blob` (`movieNightApi.poster(size,
  file)`), показывается через object URL, который освобождается (`URL.revokeObjectURL`) при размонтировании или смене
  файла. `posterFile = null`, ошибка загрузки или ещё не загружен — плашка того же размера с текстом «Нет постера» /
  пустая (без цветовых литералов, только `var(--tg-theme-*)`).
- **AC-27** Регрессия: все тесты 001–011 зелёные; тест гигиены `EnvTemplateTests` обновлён на новый ключ шаблона
  (TEST-6); `colors.test.ts` зелёный.

## Таблица паритета Mini App ↔ бот
| Функция | Mini App (012) | Бот | Кто |
|---|---|---|---|
| Поиск по названию | «Добавить» (AC-22) | 013 | все |
| Добавление по ссылке TMDB/IMDb | «Добавить» (AC-22) | 013 | все |
| Карточка тайтла | AC-23 | 013 | все |
| Добавить в коллекцию | AC-24 | 013 | все |
| Моя коллекция | AC-21 | 013 | все |
| Удалить из коллекции | AC-25 | 013 | владелец записи |

## Контракт API
Префикс `/api/movienight`, авторизация initData (платформа). Ошибки — `ApiErrors`. JSON — camelCase.

| Метод | Маршрут | Request | Response | Ошибки |
|---|---|---|---|---|
| GET | `/catalog/search?query={q}` | — | `CatalogSearchDto` | 400 `validation_failed` / `movienight_link_unsupported`, 401, 404 `movienight_title_not_found` (ссылка), 502, 503 |
| GET | `/catalog/tmdb/{kind:regex(^(movie\|series)$)}/{tmdbId:int:min(1)}` | — | `TitleDto` | 401, 404 `movienight_title_not_found` / `not_found`, 502, 503 |
| GET | `/catalog/titles/{id:guid}` | — | `TitleDto` | 401, 404 `movienight_title_not_found` |
| GET | `/collection` | — | `CollectionItemDto[]` | 401 |
| PUT | `/collection/{titleId:guid}` | — | `AddToCollectionResultDto` (всегда 200) | 401, 404 `movienight_title_not_found`, 409 `movienight_collection_limit` |
| DELETE | `/collection/{titleId:guid}` | — | 204 | 401, 404 `movienight_entry_not_found` |
| GET | `/posters/{size:regex(^w(154\|342)$)}/{file:regex(^[A-Za-z0-9]{{1,64}}\.(jpg\|png)$)}` | — | байты изображения | 401, 404 `movienight_poster_not_found` / `not_found`, 502 |

```csharp
// src/Modules/MovieNight/Api/CatalogDtos.cs
public sealed record SearchItemDto(string Source, string Kind, string ExternalId, string Title, string? OriginalTitle,
    int? Year, string? PosterFile, bool InCollection);          // Source = "tmdb"; Kind = "movie" | "series"; ExternalId — TMDB id строкой
public sealed record CatalogSearchDto(IReadOnlyList<SearchItemDto> Items);
public sealed record TitleDto(Guid Id, string Kind, string Title, string? OriginalTitle, int? Year,
    IReadOnlyList<string> Genres, int? RuntimeMinutes, int? EpisodeRuntimeMinutes, int? SeasonCount, string? Overview,
    string? PosterFile, bool InCollection, DateTimeOffset? AddedAt);
public sealed record CollectionItemDto(Guid TitleId, string Kind, string Title, int? Year, string? PosterFile,
    DateTimeOffset AddedAt);
public sealed record AddToCollectionResultDto(bool Added, CollectionItemDto Item);
```
```ts
// webapp/src/modules/movie-night/api.ts
export type TitleKind = 'movie' | 'series';
export type SearchItemDto = { source: 'tmdb'; kind: TitleKind; externalId: string; title: string;
  originalTitle: string | null; year: number | null; posterFile: string | null; inCollection: boolean };
export type CatalogSearchDto = { items: SearchItemDto[] };
export type TitleDto = { id: string; kind: TitleKind; title: string; originalTitle: string | null; year: number | null;
  genres: string[]; runtimeMinutes: number | null; episodeRuntimeMinutes: number | null; seasonCount: number | null;
  overview: string | null; posterFile: string | null; inCollection: boolean; addedAt: string | null };
export type CollectionItemDto = { titleId: string; kind: TitleKind; title: string; year: number | null;
  posterFile: string | null; addedAt: string };
export type AddToCollectionResultDto = { added: boolean; item: CollectionItemDto };
export type PosterSize = 'w154' | 'w342';
// movieNightApi += {
//   search(query): Promise<CatalogSearchDto>                 → GET /movienight/catalog/search?query=<encodeURIComponent>
//   getTmdbTitle(kind, tmdbId): Promise<TitleDto>            → GET /movienight/catalog/tmdb/{kind}/{tmdbId}
//   getTitle(id): Promise<TitleDto>                          → GET /movienight/catalog/titles/{id}
//   listCollection(): Promise<CollectionItemDto[]>
//   addToCollection(titleId): Promise<AddToCollectionResultDto>   → PUT
//   removeFromCollection(titleId): Promise<void>                  → DELETE
//   poster(size, file): Promise<Blob>                             → GET /movienight/posters/{size}/{file} (api.getBlob)
// }
// platform/api.ts += getBlob(path): Promise<Blob> — тот же заголовок Authorization и разбор ошибок, что у request
// (ProblemDetails → ApiError, сеть → status 0 network_error), Accept: image/*.
```

| Код | HTTP | `title` |
|---|---|---|
| `validation_failed` | 400 | `Validation failed`; `errors.query = ["Введите название или ссылку — до 200 символов."]` |
| `movienight_link_unsupported` | 400 | `Поддерживаются ссылки TMDB и IMDb. Или введите название.` |
| `movienight_title_not_found` | 404 | `Фильм или сериал не найден.` |
| `movienight_entry_not_found` | 404 | `Этого тайтла нет в вашей коллекции.` |
| `movienight_poster_not_found` | 404 | `Постер не найден.` |
| `movienight_collection_limit` | 409 | `В коллекции может быть не больше 1000 фильмов и сериалов.` |
| `movienight_provider_unavailable` | 502 | `TMDB сейчас недоступен. Попробуйте позже.` |
| `movienight_catalog_disabled` | 503 | `Поиск фильмов не настроен.` |

## Контракты модуля (C#)
Слои: Domain ← Application ← (Api, Persistence, `Providers/Tmdb`). Сценарии каталога и коллекции (порядок проверок,
кэш, выбор «каталог или провайдер», лимит) — в `Application/CatalogService`, а не в Persistence (не повторяем MINOR №1
спеки 004). Persistence даёт узкое хранилище, каждая изменяющая операция которого атомарна.

```csharp
// Domain (без EF/ASP.NET/HTTP)
public enum TitleKind { Movie = 1, Series = 2 }
public sealed class Title { Guid Id; TitleKind Kind; string Name; string? OriginalName; int? Year; int? RuntimeMinutes;
    int? EpisodeRuntimeMinutes; int? SeasonCount; string? Overview; string? PosterFile; int? TmdbId; string? ImdbId;
    DateTimeOffset CreatedAt; }
public sealed class TitleGenre { Guid TitleId; int Position; string Name; }
public sealed class CollectionEntry { long Seq; long UserId; Guid TitleId; DateTimeOffset AddedAt; }
public sealed class SearchCacheEntry { string Source; string Query; string ResultJson; DateTimeOffset CachedAt; }
public sealed class PosterImage { string Size; string File; string ContentType; byte[] Data; DateTimeOffset FetchedAt; }
public static class CatalogRules
{
    public const int QueryMaxLength = 200;
    public const int MaxSearchResults = 20;
    public const int MaxCollectionSize = 1000;
    public static readonly TimeSpan SearchCacheLifetime = TimeSpan.FromDays(1);
    public static bool TryNormalizeQuery(string? raw, out string query);       // AC-5
    public static string CacheKey(string normalizedQuery);                      // ToLowerInvariant
}
public abstract record TitleLink { /* NotALink | Tmdb(TitleKind Kind, int Id) | Imdb(string ImdbId) | Unsupported */ }
public static class TitleLinkParser { public static TitleLink Parse(string normalizedQuery); }   // AC-7

// Application
public sealed record ExternalTitleRef(string Source, TitleKind Kind, string ExternalId);
public sealed record TitleSearchHit(ExternalTitleRef Ref, string Name, string? OriginalName, int? Year, string? PosterFile);
public sealed record TitleMetadata(ExternalTitleRef Ref, string Name, string? OriginalName, int? Year,
    IReadOnlyList<string> Genres, int? RuntimeMinutes, int? EpisodeRuntimeMinutes, int? SeasonCount, string? Overview,
    string? PosterFile, string? ImdbId);
public sealed record PosterBytes(string ContentType, byte[] Data);
public sealed class TitleProviderException(string message, Exception? inner = null) : Exception(message, inner);

public interface ITitleMetadataProvider        // этап 5 добавит вторую реализацию (Source = "kinopoisk")
{
    string Source { get; }                     // "tmdb"
    bool IsEnabled { get; }                    // AC-1
    Task<IReadOnlyList<TitleSearchHit>> SearchAsync(string query, CancellationToken ct);
    Task<TitleMetadata?> GetAsync(TitleKind kind, string externalId, CancellationToken ct);
    Task<TitleSearchHit?> FindByImdbIdAsync(string imdbId, CancellationToken ct);
    Task<PosterBytes?> GetPosterAsync(string size, string file, CancellationToken ct);
}

public enum CatalogError { InvalidQuery, LinkUnsupported, CatalogDisabled, ProviderUnavailable, TitleNotFound,
    EntryNotFound, PosterNotFound, CollectionLimit }
public sealed class CatalogException(CatalogError error) : Exception($"Catalog error: {error}") { public CatalogError Error { get; } }

public sealed record SearchItem(ExternalTitleRef Ref, string Name, string? OriginalName, int? Year, string? PosterFile, bool InCollection);
public sealed record TitleDetails(Guid Id, TitleKind Kind, string Name, string? OriginalName, int? Year,
    IReadOnlyList<string> Genres, int? RuntimeMinutes, int? EpisodeRuntimeMinutes, int? SeasonCount, string? Overview,
    string? PosterFile, DateTimeOffset? AddedAt);                 // AddedAt != null ⇔ в коллекции пользователя
public sealed record CollectionItem(Guid TitleId, TitleKind Kind, string Name, int? Year, string? PosterFile, DateTimeOffset AddedAt);
public sealed record AddToCollectionResult(bool Added, CollectionItem Item);

public interface ICatalogService               // scoped; ошибки — CatalogException; используют Api (012) и бот (013)
{
    Task<IReadOnlyList<SearchItem>> SearchAsync(long userId, string? query, CancellationToken ct);        // AC-5..AC-11
    Task<TitleDetails> GetExternalAsync(long userId, TitleKind kind, int tmdbId, CancellationToken ct);   // AC-13
    Task<TitleDetails> GetAsync(long userId, Guid titleId, CancellationToken ct);                         // AC-14
    Task<IReadOnlyList<CollectionItem>> ListCollectionAsync(long userId, CancellationToken ct);           // AC-16
    Task<AddToCollectionResult> AddAsync(long userId, Guid titleId, CancellationToken ct);                // AC-15
    Task RemoveAsync(long userId, Guid titleId, CancellationToken ct);                                    // AC-17
    Task<PosterBytes> GetPosterAsync(string size, string file, CancellationToken ct);                     // AC-19
}

// Application — порт хранилища (реализация EfCatalogStore в Persistence, internal)
public interface ICatalogStore
{
    // Каждый метод — одна атомарная операция; изменяющие — в транзакции записи (BEGIN IMMEDIATE, как в группах)
    // с повтором при SQLITE_BUSY/LOCKED/CONSTRAINT (до 3 попыток). Инварианты — AC-12, AC-15, AC-17, AC-10, AC-19.
    Task<Title?> FindByTmdbAsync(TitleKind kind, int tmdbId, CancellationToken ct);
    Task<Title?> FindByImdbAsync(string imdbId, CancellationToken ct);
    Task<Title?> FindAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<string>> GenresAsync(Guid titleId, CancellationToken ct);
    Task<Title> SaveTitleAsync(TitleMetadata metadata, CancellationToken ct);          // AC-12: существующий или новый
    Task<IReadOnlyList<TitleSearchHit>?> GetSearchCacheAsync(string source, string key, DateTimeOffset freshAfter, CancellationToken ct);
    Task PutSearchCacheAsync(string source, string key, IReadOnlyList<TitleSearchHit> hits, CancellationToken ct);
    Task<IReadOnlySet<(TitleKind Kind, int TmdbId)>> CollectedTmdbKeysAsync(long userId, IEnumerable<(TitleKind, int)> keys, CancellationToken ct);
    Task<CollectionEntry?> FindEntryAsync(long userId, Guid titleId, CancellationToken ct);
    Task<IReadOnlyList<(CollectionEntry Entry, Title Title)>> ListEntriesAsync(long userId, CancellationToken ct);
    Task<AddEntryOutcome> AddEntryAsync(long userId, Guid titleId, int maxEntries, CancellationToken ct);
    Task<bool> RemoveEntryAsync(long userId, Guid titleId, CancellationToken ct);      // true — удалена ровно запись этого пользователя
    Task<PosterBytes?> GetPosterAsync(string size, string file, CancellationToken ct);
    Task PutPosterAsync(string size, string file, PosterBytes poster, CancellationToken ct);   // существующая строка не дублируется
}
public enum AddEntryStatus { Added, AlreadyExists, TitleNotFound, LimitReached }
public sealed record AddEntryOutcome(AddEntryStatus Status, CollectionEntry? Entry);

// Providers/Tmdb (internal)
public sealed class TmdbOptions { public const string SectionName = "MovieNight:Tmdb"; public string? AccessToken { get; set; } }
internal sealed class TmdbMetadataProvider(IHttpClientFactory http, IOptions<TmdbOptions> options, ILogger<TmdbMetadataProvider> logger) : ITitleMetadataProvider;

// MovieNightModule.AddServices += TmdbOptions + валидация (AC-1, ValidateOnStart), предупреждение AC-1 при старте,
// AddHttpClient("tmdb"), AddHttpClient("tmdb-images"), ITitleMetadataProvider → TmdbMetadataProvider (singleton),
// ICatalogStore → EfCatalogStore (scoped), ICatalogService → CatalogService (scoped); MapApi += CatalogEndpoints.Map(api).
```

### Хранение (миграция `CatalogAndCollection`, одна)
- `movienight_titles`: PK `Id`; уникальный индекс `(Kind, TmdbId)` с фильтром `TmdbId IS NOT NULL`; уникальный индекс
  `ImdbId` с фильтром `ImdbId IS NOT NULL`.
- `movienight_title_genres`: PK `(TitleId, Position)`.
- `movienight_collection_entries`: PK `Seq` — `INTEGER PRIMARY KEY AUTOINCREMENT` (как `JoinSeq` в 004: порядок «новые
  сверху» = `Seq` по убыванию, без `ORDER BY DateTimeOffset`); уникальный индекс `(UserId, TitleId)`; индекс `UserId`.
- `movienight_search_cache`: PK `(Source, Query)`.
- `movienight_posters`: PK `(Size, File)`, `Data` — BLOB.
- Транзакцию записи `BEGIN IMMEDIATE` с повтором вынести во внутренний хелпер Persistence, общий для `EfCatalogStore`;
  перевод `EfGroupService` на него не требуется (это 009), поведение групп не меняется.
- Существующие таблицы 004/011 не меняются.

## Контракт бота
В этой спеке команд и колбэков нет (паритет — 013). Сообщений бот не шлёт.

## Экраны Mini App
Маршруты модуля (относительные дочерние, как в 004): `collection`, `collection/add`, `titles/:id`,
`catalog/tmdb/:kind/:tmdbId`. Новых `start_param` нет. BackButton — оболочка.

| Экран | Маршрут | Содержимое | MainButton | BackButton |
|---|---|---|---|---|
| Главная | `/movienight` | + пункт «Моя коллекция» (AC-20) | «Создать группу» (004) | скрыта |
| Моя коллекция | `/movienight/collection` | AC-21 | «Добавить» | оболочка |
| Добавить | `/movienight/collection/add?q=` | поле, результаты, атрибуция TMDB (AC-22) | скрыта | оболочка |
| Карточка (из поиска) | `/movienight/catalog/tmdb/:kind/:tmdbId` | AC-23..AC-25 | «Добавить в коллекцию» / скрыта / «Повторить» / «К коллекции» | оболочка |
| Карточка (из коллекции) | `/movienight/titles/:id` | AC-23..AC-25 | то же | оболочка |

Тексты: «Фильм», «Сериал»; склонение сезонов: 1, 21 — «сезон»; 2–4, 22 — «сезона»; 5, 11–14 — «сезонов» (правило
`plural.ts`). Стили — только `var(--tg-theme-*)`.

## Задачи
### Backend
- **BE-1** Domain: `Title`, `TitleGenre`, `CollectionEntry`, `SearchCacheEntry`, `PosterImage`, `CatalogRules`,
  `TitleLink`/`TitleLinkParser`. (AC-5, AC-7)
- **BE-2** Persistence: сущности в `MovieNightDbContext`, миграция `CatalogAndCollection` (`ProductVersion` 10.0.x —
  `dotnet-ef` той же мажорной версии, что EF Core), `EfCatalogStore` с атомарными операциями и общим хелпером
  транзакции записи. (AC-10, AC-12, AC-15..AC-17, AC-19)
- **BE-3** `Providers/Tmdb/TmdbMetadataProvider`, `TmdbOptions` + валидация и предупреждение при старте, именованные
  клиенты. (AC-1..AC-4)
- **BE-4** `Application/CatalogService`: поиск (порядок AC-6, ссылки, кэш, `inCollection`), загрузка тайтла, коллекция,
  постеры; HTTP-вызовы — вне транзакций. (AC-5..AC-19)
- **BE-5** `Api/CatalogEndpoints` + DTO, маппинг `CatalogException` → ProblemDetails (таблица кодов), ответ постера.
  (AC-5..AC-19)
- **BE-6** Документы: README («Секреты и конфигурация» — строка `MovieNight:Tmdb:AccessToken`, секрет «да», «Сервер»
  `да (`MovieNight__Tmdb__AccessToken`)`; абзац модуля — этап 2 и атрибуция TMDB; где получить токен — настройки
  аккаунта TMDB → API → «API Read Access Token»); `deploy/server/multibot.env.example` — строка
  `MovieNight__Tmdb__AccessToken=<токен TMDB: API Read Access Token>`; `DEPLOY_CHECKLIST.md` — пункт для работающего
  сервера (добавить ключ в `/etc/multibot/multibot.env`, `sudo systemctl restart multibot`) и проверка после запуска
  (поиск «матрица» на экране «Добавить» возвращает результаты). (AC-1, AC-27)
### Frontend
- **FE-1** `platform/api.ts`: `getBlob` (AC-26); `api.ts` модуля: типы и методы. (AC-21..AC-26)
- **FE-2** Главная: пункт «Моя коллекция»; экран «Моя коллекция». (AC-20, AC-21)
- **FE-3** Экран «Добавить»: debounce 500 мс, Enter, `?q=`, отбрасывание устаревших ответов, состояния, атрибуция. (AC-22)
- **FE-4** Карточка тайтла (два маршрута, общий компонент), форматирование длительности/сезонов/даты, добавление,
  удаление. (AC-23..AC-25)
- **FE-5** Компонент постера через `getBlob` + object URL, плашка. (AC-26)
### Tester
- **TEST-1** Инфраструктура: в `MovieNightFactory` — `ITitleMetadataProvider` → `FakeTitleProvider` (настраиваемые
  ответы, `null`, исключения, задержка, счётчики вызовов по методам), свойство `TmdbAccessToken` (по умолчанию
  корректный фиктивный `aaa.bbb.ccc`; `null` — не задан). Для тестов `TmdbMetadataProvider` — реальный провайдер с
  `ConfigurePrimaryHttpMessageHandler` для `"tmdb"` и `"tmdb-images"` (фейковый handler: запись запросов, ответы из
  JSON-фикстур в тестовом проекте); по умолчанию handler падает на любой запрос — тесты не ходят в реальный TMDB.
- **TEST-2** Провайдер: AC-2..AC-4 (URL и параметры каждого запроса, `Bearer`, отсутствие `Authorization` у
  `tmdb-images`; маппинг movie/tv/person/пустые поля/невалидные `imdb_id` и `poster_path`/`episode_run_time` пустой →
  `last_episode_to_air`; 404 → `null`; 500/429/таймаут/битый JSON → исключение; лог без токена и запроса; постер > 2 МБ
  и чужой `Content-Type`). Конфигурация AC-1 (нет/пусто/пробелы → одно предупреждение и 503; заглушка `<…>` и
  произвольная строка → старт падает с точным текстом без значения).
- **TEST-3** Поиск и ссылки: AC-5..AC-11 (граница 200/201, пробелы/переводы строк, порядок 400→400→503, таблица
  ссылок AC-7 — позитив и негатив по каждому правилу, регистр хоста, `tt` с 6 и 11 цифрами; кэш — ключ без учёта
  регистра и пробелов, граница `CachedAt + 1 сутки` через `FakeClock`, пустой результат кэшируется; 502 без записи в
  БД; `inCollection` после добавления при свежем кэше).
- **TEST-4** Каталог: AC-12..AC-14 (повторное открытие без вызова провайдера; дубликат по `ImdbId` с другим TmdbId →
  существующий; параллельное сохранение одного нового тайтла (задержка фейка) → одна строка, одинаковый `Id`;
  выключенный каталог: кэшированный тайтл 200, новый 503; роутинг `kind`/`tmdbId` → `not_found`).
- **TEST-5** Коллекция и постеры: AC-15..AC-19 (двойное и параллельное добавление; лимит 999/1000 и параллельно на
  границе; удаление чужого не затрагивает; повтор удаления 404; повторное добавление — новая дата и место в списке;
  порядок при одинаковом времени; постер из кэша без провайдера, 404/502, заголовки, параллельная загрузка — одна
  строка, работает без токена).
- **TEST-6** Регрессия AC-27: `EnvTemplateTests` — `MovieNight__Tmdb__AccessToken` в `SecretKeys` (значение-заглушка),
  набор ключей шаблона = README «Сервер»; все тесты 001–011.
- **TEST-7** Frontend (`webapp/src/modules/movie-night/__tests__/`): AC-20..AC-26 — debounce (fake timers: нет запроса
  до 500 мс, один запрос после серии нажатий), Enter сразу, `?q=` восстанавливает поиск, ответ на устаревший запрос не
  показывается (два запроса, первый отвечает позже), все состояния и тексты ошибок, атрибуция; карточка: строки при
  `null`-полях, длительность 45/120/136, сезоны 1/2/5/11/21/22, оригинальное название равно/не равно, добавление
  (`loading`, нет второго запроса, `added` true/false, haptic), удаление (`showConfirm` true/false, 204 и 404 →
  `navigate(-1)`), 404 загрузки → «К коллекции»; постер: `getBlob` с заголовком `Authorization`, `revokeObjectURL` при
  размонтировании, плашка при `null` и ошибке; `getBlob` в `platform/__tests__/api.test.ts`.

## Вне скоупа
- Бот (013), теги, «Я уже видел», чужие коллекции (014, 015), Кинопоиск (этап 5), фильтры/сортировка коллекции
  (этап 6), случайный выбор (этап 3).
- Обновление данных тайтла из TMDB после первого сохранения; английское описание при отсутствии русского; удаление
  тайтлов из каталога; очистка кэша поиска и постеров.
- Ссылки на страницы TMDB/IMDb в карточке; пагинация результатов поиска (только первая страница TMDB).

## Открытые вопросы
Нет (вопросы 1–2 закрыты ответами пользователя, см. «Принятые решения»). Формулировки вопросов сохранены ниже для
истории.

<details><summary>Вопросы (закрыты)</summary>

1. **Как Mini App получает постеры?** — варианты:
   A) напрямую с `image.tmdb.org` (в `<img src>`); сервер постеры не хранит — дешевле всего, но если у пользователя
   TMDB недоступен (бриф: «сервер размещается за рубежом, TMDB доступен» — значит, у пользователей может быть
   недоступен), постеров не будет;
   B) через наш сервер с кэшем в БД, эндпоинт **без** initData (`<img src>` не умеет слать заголовок) — нужно ваше
   разрешение на исключение из правила CLAUDE.md «каждый запрос Mini App к API авторизуется по initData» (отдаются
   только публичные постеры TMDB);
   C) через наш сервер с кэшем в БД и с initData: Mini App загружает картинку запросом с заголовком и показывает её
   (AC-19, AC-26).
   **Рекомендую C:** постеры работают независимо от доступности TMDB у пользователя, данные «сохраняются у нас» (бриф),
   правило безопасности не нарушается; стоимость — небольшой компонент на клиенте и таблица в БД. При A из спеки
   уходят AC-19, AC-26 (кроме плашки), таблица `movienight_posters`, `GetPosterAsync`, клиент `tmdb-images`.
2. **Разбиение этапа 2 и место бота** — варианты:
   A) 012 (каталог и коллекция, Mini App) → 013 (то же в боте) → 014 (теги, «Я уже видел», чужие коллекции, Mini App)
   → 015 (то же в боте);
   B) 012 → 014-аналог (теги, «видел», чужие коллекции, Mini App) → одна общая спека бота на весь этап 2;
   C) каждая спека сразу с ботом (012 = Mini App + бот).
   **Рекомендую A:** как 004 → 005; каждая спека ≤ 1 дня, паритет догоняет Mini App сразу после каждой части; при B
   спека бота выходит больше дня, при C — 012 больше двух дней.

</details>

## Принятые решения (ответы пользователя)
- **Вопрос 1 — C. Постеры:** через наш сервер с кэшем в БД (`movienight_posters`) и с авторизацией initData, как все
  `/api`; клиент загружает картинку как `Blob` через `api.getBlob` и показывает через object URL с освобождением
  (`revokeObjectURL`). Исключений из правила безопасности CLAUDE.md нет. (AC-2, AC-4, AC-19, AC-26)
- **Вопрос 2 — A. Разбиение этапа 2:** 012 — каталог и моя коллекция (API + Mini App); 013 — то же в боте; 014 — теги,
  «Я уже видел», чужие коллекции (API + Mini App); 015 — то же в боте. Каждая спека пишется после `DONE` предыдущей.

## Принятые допущения
- Поиск — `search/multi` TMDB: фильмы и сериалы одним списком с пометкой категории, только первая страница (до 20),
  `include_adult=false`, язык `ru-RU`. Подсказки — по мере ввода (debounce 500 мс), а не по кнопке: так в брифе
  («вводит текст → список подсказок»); кэш поиска в БД на сутки сдерживает число запросов к TMDB (правило CLAUDE.md
  «ответы кэшируются в БД»).
- Одно поле для названия и ссылки: ссылку распознаёт сервер (`TitleLinkParser`), клиент её не разбирает — бот (013)
  использует тот же сценарий. Ссылка Кинопоиска до этапа 5 — понятная ошибка 400.
- Выбор результата открывает карточку (а не добавляет сразу): пользователь проверяет год/описание. Открытие карточки
  сохраняет тайтл в каталог (заполнение кэша), даже если его не добавили, — данные TMDB при этом всё равно получены.
  Результат по ссылке IMDb в каталог не сохраняется до открытия карточки — как обычный результат поиска.
- Ключ дубликатов этапа 2 — `(категория, TMDB id)` (id TMDB уникальны только внутри типа `movie`/`tv`) и IMDb ID.
  Совпадение по любому из них → существующий тайтл без изменений. Связывание с Кинопоиском — этап 5.
- Данные тайтла не обновляются (MVP). Нет русского описания — описания нет (без английского запроса).
- «Уже в коллекции» — 200 `added: false`, а не ошибка: повтор и двойное нажатие безопасны (как `joined: false` в 004).
  Добавление — `PUT /collection/{titleId}` без тела (идемпотентно), так не нужен ручной разбор JSON-тела.
- Лимит коллекции — 1000 записей на пользователя (защита БД; на практике недостижим).
- Удаление из коллекции подтверждается `showConfirm`; повторное удаление (404) клиент считает успехом.
- Главная остаётся «Мои группы» (тесты 004 не ломаются); «Моя коллекция» — пункт над списком групп.
- Атрибуция TMDB — обязательное условие использования API TMDB: строка на экране поиска и «Данные: TMDB» на карточке.
- Токен TMDB — «API Read Access Token» (Bearer), а не v3 `api_key` в query: ключ в query-строке легче попадает в логи
  прокси. Без токена Host стартует (как без `Bot:Username` в 010), поиск отвечает 503 — так обновление сервера без
  нового ключа не ломает этап 1.
- Время — `IClock`; порядок коллекции — автоинкрементный `Seq` (решение 004 для `JoinSeq`).

## Сверка документации
Разработчики сверяют через Context7 (раздел `DOCS` отчёта), версии — из `Directory.Packages.props` / `webapp/package.json`:
- TMDB API v3 (developer.themoviedb.org; в Context7 — поиск «themoviedb»/«tmdb api»): `search/multi` (`media_type`,
  `include_adult`), `movie/{id}` и `tv/{id}` с `append_to_response=external_ids`, поля `runtime`, `episode_run_time`,
  `last_episode_to_air`, `number_of_seasons`; `find/{external_id}?external_source=imdb_id`; авторизация Bearer
  (Read Access Token); размеры изображений `w154`/`w342`; требования атрибуции. Нет в Context7 — официальный сайт,
  с отметкой.
- Microsoft.Extensions.Http: `AddHttpClient(name, ...)`, `Timeout`, `ConfigurePrimaryHttpMessageHandler` (в тестах);
  ASP.NET Core 10 minimal API: ограничения маршрута `regex`/`int`/`min` (экранирование `{}` в regex),
  `Results.File`/`Results.Bytes` с `Content-Type`, заголовок `Cache-Control`; Options `Validate`/`ValidateOnStart`.
- EF Core 10 SQLite: фильтрованные уникальные индексы (`HasFilter`), составные ключи, `byte[]` → BLOB,
  `AUTOINCREMENT` для `long`-ключа.
- React Router (`useSearchParams` с `replace`), Vitest fake timers (`vi.useFakeTimers`, `advanceTimersByTime`),
  `URL.createObjectURL`/`revokeObjectURL` в jsdom (заглушки через `vi.stubGlobal`/`vi.spyOn`).

## Реестр принятых отклонений
1. (Закрывает MINOR №3 `[architect]`, решение при написании 013.) `regex`-ограничения маршрутов ASP.NET Core
   регистронезависимы: `/posters/W154/…`, `….JPG`, `/catalog/tmdb/MOVIE/603` проходят маршрут и получают ответ сервиса
   (`movienight_poster_not_found` / обычная обработка `kind` через `TitleKindNames.TryParse` → `not_found`), а не
   `not_found` маршрутизации. Принято: код ответа тот же (404), данные не раскрываются, клиент такие пути не строит.
   Точная проверка регистра не требуется.

## Остаточные замечания прошлых спек
- MINOR 011 №1–3 не относятся к 012 и остаются в реестре 011 (помеченных `[architect]` нет).
- MINOR №1 004 (сценарии групп в Persistence) — по-прежнему 009; новый код 012 этот долг не наращивает (сценарии —
  в `Application/CatalogService`).

## Остаточные замечания (MINOR, не блокируют)
Из отчёта critic, круг 1 (APPROVED):
1. [frontend] `TitleScreen.tsx` — при недопустимом `:kind` (ручной URL `/catalog/tmdb/person/5`) экран показывает
   «Тайтл не найден», но всё равно запрашивает `GET /catalog/tmdb/movie/5` (побочное сохранение в каталог).
2. [backend] `CatalogEndpoints.cs` — `regex`-ограничение маршрута регистронезависимо: `/posters/W154/…`, `….JPG`
   дают 404 `movienight_poster_not_found` из сервиса вместо `not_found` из маршрутизации.
3. [architect] Зафиксировать в спеке регистронезависимость `regex`-ограничений (принять отклонение или требовать
   точную проверку регистра).
4. [tester] `poster.test.tsx` — нет теста на освобождение object URL при смене файла (только при размонтировании).
5. [backend] `TmdbMetadataProvider.IsTransportFailure` ловит `InvalidOperationException` — программная ошибка
   превратится в 502 вместо 500; сузить или пояснить комментарием.
6. [frontend] `webapp/src/platform/api.ts` — разбор ProblemDetails продублирован в `request` и `throwProblem`.
