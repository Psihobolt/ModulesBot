using System.Net;
using Bot.Platform.Messaging;
using Bot.Platform.Tests.Helpers;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Bot.Platform.Tests;

// TEST-1 (011): AC-1, AC-2 — анонимные запросы не пишут в журнал; /api без заголовка по-прежнему 401.
public sealed class AnonymousRequestLoggingTests : IDisposable
{
    private const string Category = "Bot.Platform.Auth.TelegramInitDataHandler";
    private const string ValidUpdate = "{\"update_id\":1,\"message\":{\"message_id\":1,\"date\":1700000000,\"chat\":{\"id\":1001,\"type\":\"private\"},\"from\":{\"id\":1001,\"is_bot\":false,\"first_name\":\"A\"},\"text\":\"/start\"}}";
    private readonly string _dist = Path.Combine(TempDir.Create(), "dist");

    public AnonymousRequestLoggingTests()
    {
        Directory.CreateDirectory(Path.Combine(_dist, "assets"));
        File.WriteAllText(Path.Combine(_dist, "index.html"), "<!doctype html><html><body>INDEX</body></html>");
        File.WriteAllText(Path.Combine(_dist, "assets", "app-abc123.js"), "console.log('app');");
    }

    public void Dispose() => TempDir.TryDelete(Path.GetDirectoryName(_dist)!);

    private PlatformFactory NewFactory()
    {
        var dispatcher = Substitute.For<IUpdateDispatcher>();
        dispatcher.DispatchAsync(default!, default).ReturnsForAnyArgs(Task.CompletedTask);
        return new PlatformFactory { DistPath = _dist, ConfigureServices = s => s.AddSingleton(dispatcher) };
    }

    private static async Task<HttpResponseMessage> SendAsync(
        PlatformFactory factory, HttpMethod method, string path, string? authorization, string? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        if (path == "/bot/webhook")
        {
            request.Headers.TryAddWithoutValidation("X-Telegram-Bot-Api-Secret-Token", TestBot.WebhookSecret);
        }

        if (body is not null)
        {
            request.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        }

        return await factory.CreateClient().SendAsync(request);
    }

    private static IReadOnlyList<LogEntry> AuthLogs(PlatformFactory factory) =>
        factory.Logs.Entries.Where(e => e.Category == Category && e.Level >= LogLevel.Information).ToArray();

    [Theory]
    [InlineData("GET", "/health", null)]
    [InlineData("GET", "/health", "")]
    [InlineData("POST", "/bot/webhook", null)]
    [InlineData("POST", "/bot/webhook", "")]
    [InlineData("GET", "/", null)]
    [InlineData("GET", "/", "")]
    [InlineData("GET", "/assets/app-abc123.js", null)]
    [InlineData("GET", "/assets/app-abc123.js", "")]
    public async Task AC1_AnonymousRequest_ResponseAsBeforeAndNoAuthLogAtInformationOrAbove(string method, string path, string? authorization)
    {
        await using var factory = NewFactory();

        var response = await SendAsync(factory, new HttpMethod(method), path, authorization, method == "POST" ? ValidUpdate : null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(AuthLogs(factory));
    }

    [Fact]
    public async Task AC1_AnonymousRequests_AuthLoggerIsLiveSoEmptyAssertionIsMeaningful()
    {
        // Страховка от «зелёного по неверной причине»: невалидный заголовок на /health по-прежнему логируется,
        // значит перехват журнала по категории работает и пустота выше что-то доказывает.
        await using var factory = NewFactory();

        await SendAsync(factory, HttpMethod.Get, "/health", "tma garbage");

        var entry = Assert.Single(AuthLogs(factory), e => e.Message.StartsWith("initData rejected", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Information, entry.Level);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task AC2_ApiWithoutHeader_Returns401AuthMissingAndNoAuthLog(string? authorization)
    {
        await using var factory = NewFactory();

        var response = await SendAsync(factory, HttpMethod.Get, "/api/platform/me", authorization);

        await ApiCall.AssertProblemAsync(response, 401, "auth_missing");
        // Отдельной записи «initData rejected» для отсутствующего заголовка нет (запись о challenge базового класса не проверяется).
        Assert.DoesNotContain(AuthLogs(factory), e => e.Message.StartsWith("initData rejected", StringComparison.Ordinal));
        Assert.DoesNotContain(AuthLogs(factory), e => e.Message.Contains("was not authenticated", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AC2_ApiWithInvalidInitData_Returns401AuthInvalidAndLogsReason()
    {
        await using var factory = NewFactory();
        var tampered = TestInitData.FlipHash(TestInitData.For(1));

        var response = await SendAsync(factory, HttpMethod.Get, "/api/platform/me", ApiCall.Tma(tampered));

        await ApiCall.AssertProblemAsync(response, 401, "auth_invalid");
        var entry = Assert.Single(AuthLogs(factory), e => e.Message.StartsWith("initData rejected", StringComparison.Ordinal));
        Assert.Contains("Invalid", entry.Message);
    }

    [Fact]
    public async Task AC2_ApiWithExpiredInitData_Returns401AuthExpiredAndLogsReason()
    {
        await using var factory = NewFactory();
        var expired = TestInitData.For(1, authDate: factory.Clock.UtcNow.AddDays(-2));

        var response = await SendAsync(factory, HttpMethod.Get, "/api/platform/me", ApiCall.Tma(expired));

        await ApiCall.AssertProblemAsync(response, 401, "auth_expired");
        var entry = Assert.Single(AuthLogs(factory), e => e.Message.StartsWith("initData rejected", StringComparison.Ordinal));
        Assert.Contains("Expired", entry.Message);
    }
}
