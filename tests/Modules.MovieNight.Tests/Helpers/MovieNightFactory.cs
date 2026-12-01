using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Bot.Platform.Messaging;
using Bot.Platform.Tests.Helpers;
using Bot.Platform.Time;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Modules.MovieNight.Application;
using Modules.MovieNight.Domain;

namespace Modules.MovieNight.Tests.Helpers;

/// <summary>
/// Реальный Program (с модулем MovieNight): токен тестового бота, временный SQLite, FakeClock,
/// подменены IMessageSender (RecordingSender) и IInviteCodeGenerator (ScriptedCodes). IDeepLinks — реальный.
/// </summary>
public sealed class MovieNightFactory : WebApplicationFactory<Program>
{
    private readonly string _dir = TempDir.Create();

    /// <summary>Bot:Username; null = не задан (ссылки null).</summary>
    public string? Username { get; init; } = "MovieNightBot";

    /// <summary>Bot:MiniAppShortName; null = не задан.</summary>
    public string? MiniAppShortName { get; init; } = "app";

    /// <summary>Bot:PublicUrl; null = не задан (нет WebAppUrl, BotSetupService ничего не делает).</summary>
    public string? PublicUrl { get; init; }

    /// <summary>MovieNight:InviteLifetime (011 AC-11); null = не задан (по умолчанию 00:10:00).</summary>
    public string? InviteLifetime { get; init; }

    /// <summary>
    /// MovieNight:Tmdb:AccessToken (012 AC-1). По умолчанию корректный фиктивный токен; null = не задан.
    /// </summary>
    public string? TmdbAccessToken { get; init; } = "aaa.bbb.ccc";

    /// <summary>true — реальный TmdbMetadataProvider (HTTP через фейковые handlers); false — FakeTitleProvider.</summary>
    public bool RealTmdbProvider { get; init; }

    /// <summary>Подмена ITitleMetadataProvider (если RealTmdbProvider = false).</summary>
    public FakeTitleProvider Provider { get; } = new();

    /// <summary>Primary handler HttpClient "tmdb"; по умолчанию падает на любой запрос (тесты не ходят в TMDB).</summary>
    public FakeHttpHandler Tmdb { get; } = new("tmdb");

    /// <summary>Primary handler HttpClient "tmdb-images"; по умолчанию падает на любой запрос.</summary>
    public FakeHttpHandler TmdbImages { get; } = new("tmdb-images");

    /// <summary>Хуки ICatalogStore (шлюзы для детерминированных гонок).</summary>
    public StoreHooks Store { get; } = new();

    public FakeClock Clock { get; } = new();

    /// <summary>Подмена primary handler именованного HttpClient "telegram": запись и фейковые ответы Bot API.</summary>
    public FakeTelegramHandler BotApi { get; } = new();

    public LogCapture Logs { get; } = new();

    public RecordingSender Sender { get; } = new();

    public ScriptedCodes Codes { get; } = new();

    public string ConnectionString => $"Data Source={Path.Combine(_dir, "test.db")};Pooling=False";

    public long Scalar(string sql)
    {
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    public void Exec(string sql)
    {
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public string? ScalarString(string sql)
    {
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Bot:Token", TestInitData.BotToken);
        builder.UseSetting("Bot:WebhookSecret", "test-webhook-secret");
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        builder.UseSetting("WebApp:DistPath", Path.Combine(_dir, "no-dist"));
        if (Username is not null) builder.UseSetting("Bot:Username", Username);
        if (MiniAppShortName is not null) builder.UseSetting("Bot:MiniAppShortName", MiniAppShortName);
        if (PublicUrl is not null) builder.UseSetting("Bot:PublicUrl", PublicUrl);
        if (InviteLifetime is not null) builder.UseSetting("MovieNight:InviteLifetime", InviteLifetime);
        if (TmdbAccessToken is not null) builder.UseSetting("MovieNight:Tmdb:AccessToken", TmdbAccessToken);
        builder.ConfigureLogging(logging =>
        {
            logging.ClearProviders();
            logging.SetMinimumLevel(LogLevel.Trace);
            logging.AddProvider(Logs);
        });
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);
            services.RemoveAll<IMessageSender>();
            services.AddSingleton<IMessageSender>(Sender);
            services.RemoveAll<IInviteCodeGenerator>();
            services.AddSingleton<IInviteCodeGenerator>(Codes);
            // Поздняя регистрация поверх платформенной подменяет primary handler (проверено тестом AC1 setMyCommands).
            services.AddHttpClient("telegram").ConfigurePrimaryHttpMessageHandler(() => BotApi);
            services.AddHttpClient("tmdb").ConfigurePrimaryHttpMessageHandler(() => Tmdb);
            services.AddHttpClient("tmdb-images").ConfigurePrimaryHttpMessageHandler(() => TmdbImages);
            if (!RealTmdbProvider)
            {
                services.RemoveAll<ITitleMetadataProvider>();
                services.AddSingleton<ITitleMetadataProvider>(Provider);
            }

            // Хранилище каталога оборачивается прокси с хуками (поведение не меняется; шлюзы — только по запросу теста).
            var storeDescriptor = services.LastOrDefault(d => d.ServiceType == typeof(ICatalogStore));
            if (storeDescriptor is not null)
            {
                services.Remove(storeDescriptor);
                services.AddScoped<ICatalogStore>(sp =>
                {
                    var inner = storeDescriptor.ImplementationFactory is { } factory
                        ? (ICatalogStore)factory(sp)
                        : (ICatalogStore)ActivatorUtilities.CreateInstance(sp, storeDescriptor.ImplementationType!);
                    return HookedStoreProxy.Wrap(inner, Store);
                });
            }
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        TempDir.TryDelete(_dir);
    }

    /// <summary>POST /bot/webhook с секретом; после ответа все эффекты обновления уже случились.</summary>
    public async Task<HttpResponseMessage> PostUpdateAsync(global::Telegram.Bot.Types.Update update)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/bot/webhook");
        request.Headers.TryAddWithoutValidation("X-Telegram-Bot-Api-Secret-Token", "test-webhook-secret");
        request.Content = new StringContent(TestUpdates.ToJson(update), Encoding.UTF8, "application/json");
        return await CreateClient().SendAsync(request);
    }

    // ---------------- HTTP helpers ----------------

    /// <summary>Запрос от имени пользователя (null = без Authorization). json = сырое тело (Content-Type application/json).</summary>
    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, long? userId, string? json = null,
        string? authorization = null, string contentType = "application/json")
    {
        using var request = new HttpRequestMessage(method, path);
        // auth_date следует за FakeClock: сдвиг часов на сутки и более не должен «протухать» initData (InitDataMaxAge = 24 ч).
        var auth = authorization ?? (userId is { } id ? ApiCall.Tma(TestInitData.For(id, authDate: Clock.UtcNow)) : null);
        if (auth is not null) request.Headers.TryAddWithoutValidation("Authorization", auth);
        if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, contentType);
        return await CreateClient().SendAsync(request);
    }

    public Task<HttpResponseMessage> GetAsync(long? user, string path) => SendAsync(HttpMethod.Get, path, user);

    public Task<HttpResponseMessage> PostAsync(long? user, string path, string? json = null) =>
        SendAsync(HttpMethod.Post, path, user, json);

    public Task<HttpResponseMessage> PutAsync(long? user, string path, string json) =>
        SendAsync(HttpMethod.Put, path, user, json);

    public Task<HttpResponseMessage> DeleteAsync(long? user, string path) => SendAsync(HttpMethod.Delete, path, user);

    public static string NameBody(string? name) => JsonSerializer.Serialize(new { name });

    /// <summary>Регистрирует пользователя в реестре платформы через GET /api/platform/me.</summary>
    public async Task SeedAsync(long id, string firstName, string? lastName = null, string? username = null,
        bool? allowsWriteToPm = true)
    {
        var raw = TestInitData.For(id, firstName: firstName, lastName: lastName, username: username, allowsWriteToPm: allowsWriteToPm);
        var response = await SendAsync(HttpMethod.Get, "/api/platform/me", null, authorization: ApiCall.Tma(raw));
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Создаёт пользователей 1..n: Аня, Петя, Вася, Гоша, Дима, ... (все с CanReceiveMessages).</summary>
    public async Task SeedDefaultsAsync(int count = 4)
    {
        string[] names = ["Аня", "Петя", "Вася", "Гоша", "Дима", "Егор", "Женя"];
        for (var i = 1; i <= count; i++) await SeedAsync(i, names[(i - 1) % names.Length]);
    }

    public async Task<JsonElement> CreateGroupAsync(long owner, string name = "Группа")
    {
        var response = await PostAsync(owner, "/api/movienight/groups", NameBody(name));
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        return await ApiCall.JsonAsync(response);
    }

    public async Task<JsonElement> JoinAsync(long user, string code)
    {
        var response = await PostAsync(user, $"/api/movienight/invites/{code}/join");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await ApiCall.JsonAsync(response);
    }

    public async Task<JsonElement> GetGroupAsync(long user, string id)
    {
        var response = await GetAsync(user, $"/api/movienight/groups/{id}");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await ApiCall.JsonAsync(response);
    }

    /// <summary>011 AC-3: POST /groups/{id}/invites от имени участника; ожидает 200, возвращает InviteLinkDto.</summary>
    public async Task<JsonElement> CreateInviteAsync(long user, string groupId)
    {
        var response = await PostAsync(user, $"/api/movienight/groups/{groupId}/invites");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await ApiCall.JsonAsync(response);
    }

    public async Task<string> InviteCodeAsync(long user, string groupId) =>
        (await CreateInviteAsync(user, groupId)).GetProperty("code").GetString()!;

    /// <summary>
    /// Группа создаётся, владелец создаёт ссылку, остальные вступают по порядку. Возвращает (id, code).
    /// Если ссылки отключены (нет Bot:Username, 503) — code = "", участники добавляются прямой вставкой в БД.
    /// </summary>
    public async Task<(string Id, string Code)> GroupWithAsync(string name, long owner, params long[] members)
    {
        var g = await CreateGroupAsync(owner, name);
        var id = g.GetProperty("id").GetString()!;
        var response = await PostAsync(owner, $"/api/movienight/groups/{id}/invites");
        if (response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable)
        {
            var joinedAt = Clock.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFFzzz", System.Globalization.CultureInfo.InvariantCulture);
            foreach (var m in members)
                Exec($"INSERT INTO movienight_group_members (GroupId, UserId, JoinedAt) VALUES ('{id.ToUpperInvariant()}', {m}, '{joinedAt}')");
            return (id, string.Empty);
        }

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var code = (await ApiCall.JsonAsync(response)).GetProperty("code").GetString()!;
        foreach (var m in members) await JoinAsync(m, code);
        return (id, code);
    }

    /// <summary>Новая группа владельца + её ссылка (для тестов вступления). Возвращает (id, code).</summary>
    public async Task<(string Id, string Code)> NewGroupWithCodeAsync(long owner, string name = "Группа")
    {
        var g = await CreateGroupAsync(owner, name);
        var id = g.GetProperty("id").GetString()!;
        return (id, await InviteCodeAsync(owner, id));
    }

    public static long[] MemberIds(JsonElement group) =>
        group.GetProperty("members").EnumerateArray().Select(m => m.GetProperty("userId").GetInt64()).ToArray();

    public static async Task AssertGroupProblemAsync(HttpResponseMessage response, int status, string code, string title)
    {
        var body = await ApiCall.AssertProblemAsync(response, status, code);
        Assert.Equal(title, body.GetProperty("title").GetString());
    }

    // ---------------- 012: каталог и коллекция ----------------

    public static string Q(string value) => Uri.EscapeDataString(value);

    public Task<HttpResponseMessage> SearchAsync(long? user, string query) =>
        GetAsync(user, "/api/movienight/catalog/search?query=" + Q(query));

    public Task<HttpResponseMessage> OpenTmdbRawAsync(long? user, TitleKind kind, int tmdbId) =>
        GetAsync(user, $"/api/movienight/catalog/tmdb/{Samples.KindText(kind)}/{tmdbId}");

    public Task<HttpResponseMessage> AddToCollectionRawAsync(long? user, string titleId) =>
        SendAsync(HttpMethod.Put, $"/api/movienight/collection/{titleId}", user);

    public Task<HttpResponseMessage> RemoveFromCollectionRawAsync(long? user, string titleId) =>
        DeleteAsync(user, $"/api/movienight/collection/{titleId}");

    /// <summary>Регистрирует метаданные в фейке и открывает карточку (сохраняет тайтл в каталог). Возвращает TitleDto.</summary>
    public async Task<JsonElement> OpenTmdbAsync(long user, TitleMetadata metadata)
    {
        Provider.Add(metadata);
        var response = await OpenTmdbRawAsync(user, metadata.Ref.Kind, int.Parse(metadata.Ref.ExternalId, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await ApiCall.JsonAsync(response);
    }

    /// <summary>Сохраняет тайтл в каталог и добавляет в коллекцию пользователя; возвращает (titleId, ответ PUT).</summary>
    public async Task<(string TitleId, JsonElement Result)> CollectAsync(long user, TitleMetadata metadata)
    {
        var title = await OpenTmdbAsync(user, metadata);
        var id = title.GetProperty("id").GetString()!;
        var response = await AddToCollectionRawAsync(user, id);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return (id, await ApiCall.JsonAsync(response));
    }

    public async Task<JsonElement> CollectionAsync(long user)
    {
        var response = await GetAsync(user, "/api/movienight/collection");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await ApiCall.JsonAsync(response);
    }

    public static string[] Names(JsonElement array, string property = "title") =>
        array.EnumerateArray().Select(e => e.GetProperty(property).GetString()!).ToArray();

    /// <summary>Быстрое наполнение: count новых тайтлов (TmdbId от firstTmdbId) и записей коллекции пользователя через ICatalogStore.</summary>
    public async Task<List<Guid>> SeedCollectionAsync(long user, int count, int firstTmdbId = 100000)
    {
        using var scope = Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<ICatalogStore>();
        var ids = new List<Guid>(count);
        for (var i = 0; i < count; i++)
        {
            var title = await store.SaveTitleAsync(Samples.Bare(TitleKind.Movie, firstTmdbId + i, "Сид " + i), CancellationToken.None);
            var outcome = await store.AddEntryAsync(user, title.Id, CatalogRules.MaxCollectionSize, CancellationToken.None);
            Assert.Equal(AddEntryStatus.Added, outcome.Status);
            ids.Add(title.Id);
        }

        return ids;
    }

    public long CollectionCount(long user) => Scalar($"SELECT COUNT(*) FROM movienight_collection_entries WHERE UserId = {user}");

    public long TitleCount() => Scalar("SELECT COUNT(*) FROM movienight_titles");

    public IEnumerable<LogEntry> TmdbWarnings() =>
        Logs.Entries.Where(e => e.Level == LogLevel.Warning && e.Message.Contains("MovieNight:Tmdb:AccessToken", StringComparison.Ordinal));
}
