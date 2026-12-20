---
name: bot-module
description: "Проектирует, реализует и проверяет новый IBotModule, регистрацию Host, данные, Telegram-маршруты и подключение WebModule в ModulesBot."
---

# Новый модуль без зависимости от MovieNight

Проверь текущее состояние контрактов в src/Bot.Platform/Modules/. MovieNight служит примером интеграции. Не импортируй его сервисы или данные.

- Зафиксируй отдельно C# имя, техническое Name и каталог UI. В MovieNight это MovieNight, movienight, movie-night. Проверь ModuleRegistry.cs и отсутствие коллизий. Name соответствует ^[a-z][a-z0-9]{1,31}$, зарезервированы platform, bot, health, assets. Проверь команды и маршруты других модулей.
- Создай src/Modules/<Name>/Modules.<Name>.csproj по соглашениям solution. Host ссылается на проект, обратная ссылка запрещена. Добавь нужный ProjectReference в src/Bot.Host/Bot.Host.csproj, импорт и builder.AddModule<...>() в Program.cs до Build. В MultiBot.slnx зарегистрируй модуль и созданный tester проект. Новую бизнес-логику в Host не добавляй.
- Реализуй IBotModule.Name, AddServices и MapApi. При наличии сценариев бота переопредели MapBot. Смотри PlatformHostExtensions.cs. Группа MapApi уже под /api/{Name} и RequireAuthorization(). Не повторяй префикс. Текущий пользователь приходит через авторизованный контекст, затем проверяй доступ к ресурсу.
- Api и Telegram обращаются к Application. Domain не зависит от EF, ASP.NET или Telegram. Логику, общую для бота и Mini App, реализуй один раз. Вынеси переменные время и случайность в тестируемые зависимости. Укажи поведение при повторной доставке и конкурентном изменении.
- Для сохраняемых данных изолируй DbContext, таблицы и миграции. Проверь AddModuleDbContext<TContext>(config, Name) и __ef_migrations_{moduleName} в src/Bot.Platform/Persistence/ModuleDbContextExtensions.cs. Платформа применяет миграции при старте. Испытай чистую и обновляемую временную БД с сохранением данных MovieNight. Не обращайся к рабочей БД.
- Для команд смотри IBotRouteBuilder и текущую реализацию GroupBotRoutes. Команды проверяй на глобальные конфликты. Для callback используй CallbackData.Create и лимит 64 байта UTF-8. Для ссылок используй IDeepLinks. Если Username отсутствует, согласуй поведение без ссылки.
- Для UI создай webapp/src/modules/<slug>/, экспорт WebModule и регистрацию в webapp/src/modules/index.ts. Сверь name, basePath, routes, resolveStartParam с router.tsx, а wire-форматы с C# DTO. Учитывай $telegram-mini-app.
- Верни таблицу «точка подключения | путь | проверка | статус». Проверь совместную загрузку обоих модулей, маршруты, изоляцию и отсутствие ссылок на чужой модуль. Если слой не требуется, обоснуй это спецификацией.
