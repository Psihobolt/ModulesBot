using System.Net;
using Modules.MovieNight.Tests.Helpers;

namespace Modules.MovieNight.Tests;

// TEST-2 (011): AC-11 — MovieNight:InviteLifetime, проверка при старте
public class InviteLifetimeConfigTests
{
    private const string Message =
        "Configuration key 'MovieNight:InviteLifetime' must be whole minutes between 00:01:00 and 1.00:00:00.";

    private static string Flatten(Exception e)
    {
        var parts = new List<string>();
        for (Exception? x = e; x is not null; x = x.InnerException)
        {
            parts.Add(x.Message);
            if (x is Microsoft.Extensions.Options.OptionsValidationException v) parts.AddRange(v.Failures);
            if (x is AggregateException a) parts.AddRange(a.InnerExceptions.Select(Flatten));
        }

        return string.Join("\n", parts);
    }

    [Theory]
    [InlineData("00:00:30")]
    [InlineData("00:00:59")]
    [InlineData("00:01:30")]
    [InlineData("00:10:01")]
    [InlineData("1.00:01:00")]
    [InlineData("2.00:00:00")]
    [InlineData("00:00:00")]
    [InlineData("-00:10:00")]
    public async Task AC11_OutOfRangeOrNotWholeMinutes_HostDoesNotStartWithExactMessage(string value)
    {
        await using var f = new MovieNightFactory { InviteLifetime = value };

        var ex = Assert.ThrowsAny<Exception>(() => f.CreateClient());

        Assert.Contains(Message, Flatten(ex));
        await Task.CompletedTask;
    }

    [Theory]
    [InlineData("00:01:00", 1)]
    [InlineData("00:10:00", 10)]
    [InlineData("00:59:00", 59)]
    [InlineData("01:00:00", 60)]
    [InlineData("1.00:00:00", 1440)]
    public async Task AC11_ValidValue_StartsAndIsUsedForGroupDtoAndExpiry(string value, int minutes)
    {
        await using var f = new MovieNightFactory { InviteLifetime = value };
        var g = await f.CreateGroupAsync(1);
        var id = g.GetProperty("id").GetString()!;

        var invite = await f.CreateInviteAsync(1, id);

        Assert.Equal(minutes, (await f.GetGroupAsync(1, id)).GetProperty("invites").GetProperty("lifetimeMinutes").GetInt32());
        Assert.Equal(f.Clock.UtcNow + TimeSpan.FromMinutes(minutes), invite.GetProperty("expiresAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task AC11_NotSet_DefaultsToTenMinutes()
    {
        await using var f = new MovieNightFactory();
        var g = await f.CreateGroupAsync(1);

        var body = await f.GetGroupAsync(1, g.GetProperty("id").GetString()!);

        Assert.Equal(10, body.GetProperty("invites").GetProperty("lifetimeMinutes").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await f.GetAsync(1, "/api/movienight/groups")).StatusCode);
    }
}
