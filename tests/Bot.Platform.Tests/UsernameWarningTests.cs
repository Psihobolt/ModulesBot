using Bot.Platform.Messaging;
using Bot.Platform.Tests.Helpers;
using Microsoft.Extensions.Logging;

namespace Bot.Platform.Tests;

// Spec 010, TEST-1: AC-1 (предупреждение при старте без Bot:Username)
public class UsernameWarningTests
{
    private const string WarningText = "Bot:Username is not set: invite links are disabled.";

    // LogCapture дописывает структурные значения через " | "; текст сообщения — часть до разделителя.
    private static IEnumerable<LogEntry> Warnings(DemoHost host) =>
        host.Logs.Entries.Where(e => e.Level == LogLevel.Warning
            && e.Message.Contains("Bot:Username", StringComparison.Ordinal));

    private static async Task<DemoHost> StartAsync(Dictionary<string, string?> settings) =>
        await BotHarness.StartAsync(settings: settings);

    [Fact]
    public async Task AC1_UsernameNotSet_StartsAndLogsExactlyOneWarningWithExactText()
    {
        await using var host = await StartAsync(new());

        var warning = Assert.Single(Warnings(host));
        Assert.Equal(WarningText, warning.Message.Split(" | ")[0]);
        Assert.Null(warning.Exception);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("https://example.org", null)]
    [InlineData("https://example.org", "false")]
    [InlineData(null, "false")]
    [InlineData(null, "true")]
    public async Task AC1_UsernameNotSet_WarningDoesNotDependOnPublicUrlAndSetupOnStartup(string? publicUrl, string? setupOnStartup)
    {
        var settings = new Dictionary<string, string?>();
        if (publicUrl is not null) settings["Bot:PublicUrl"] = publicUrl;
        if (setupOnStartup is not null) settings["Bot:SetupOnStartup"] = setupOnStartup;

        await using var host = await StartAsync(settings);

        var warning = Assert.Single(Warnings(host));
        Assert.Equal(WarningText, warning.Message.Split(" | ")[0]);
    }

    [Theory]
    [InlineData("MovieNightBot")]
    [InlineData("abcde")]
    public async Task AC1_UsernameSet_NoWarning(string username)
    {
        await using var host = await StartAsync(new() { ["Bot:Username"] = username, ["Bot:PublicUrl"] = "https://example.org" });

        Assert.Empty(Warnings(host));
        Assert.DoesNotContain(host.Logs.Entries, e => e.Message.Contains("invite links are disabled", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AC1_Warning_DoesNotContainConfigurationValues()
    {
        await using var host = await StartAsync(new() { ["Bot:PublicUrl"] = "https://zz-secret-host.example", ["Bot:MiniAppShortName"] = "zzshort" });

        var warning = Assert.Single(Warnings(host));
        Assert.DoesNotContain("zz-secret-host", warning.FullText);
        Assert.DoesNotContain("zzshort", warning.FullText);
        Assert.DoesNotContain(TestBot.WebhookSecret, warning.FullText);
        Assert.DoesNotContain(TestInitData.BotToken, warning.FullText);
    }

    [Fact]
    public async Task AC1_UsernameNotSet_DeepLinksBehaviourUnchanged_BothNull()
    {
        await using var host = await StartAsync(new());

        var links = host.Services.GetRequiredService<IDeepLinks>();
        Assert.Null(links.MiniApp("movienight", "join_x"));
        Assert.Null(links.BotStart("movienight", "join_x"));
    }
}
