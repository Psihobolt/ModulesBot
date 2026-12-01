using System.Net;
using Bot.Platform.Tests.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Modules.MovieNight.Application;
using Modules.MovieNight.Tests.Helpers;

namespace Modules.MovieNight.Tests;

// TEST-2 (012): AC-1 — конфигурация MovieNight:Tmdb:AccessToken
public class TmdbConfigTests
{
    private const string WarningText = "MovieNight:Tmdb:AccessToken is not set: title search is disabled.";

    private const string InvalidMessage = "Configuration key 'MovieNight:Tmdb:AccessToken' must be a TMDB API Read Access Token.";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AC1_TokenMissingEmptyOrWhitespace_StartsWithExactlyOneWarningAndSearchReturns503(string? token)
    {
        await using var f = new MovieNightFactory { TmdbAccessToken = token, RealTmdbProvider = true };

        var response = await f.SearchAsync(1, "матрица");

        var warning = Assert.Single(f.TmdbWarnings());
        Assert.Equal(WarningText, warning.Message.Split(" | ")[0]);
        Assert.Null(warning.Exception);
        await MovieNightFactory.AssertGroupProblemAsync(response, 503, "movienight_catalog_disabled", "Поиск фильмов не настроен.");
        Assert.Empty(f.Tmdb.Requests);
    }

    [Fact]
    public async Task AC1_TokenMissing_ProviderIsDisabledAndNewTitleLoadReturns503()
    {
        await using var f = new MovieNightFactory { TmdbAccessToken = null, RealTmdbProvider = true };

        var provider = f.Services.GetRequiredService<ITitleMetadataProvider>();
        var response = await f.OpenTmdbRawAsync(1, Domain.TitleKind.Movie, 603);

        Assert.False(provider.IsEnabled);
        Assert.Equal("tmdb", provider.Source);
        await MovieNightFactory.AssertGroupProblemAsync(response, 503, "movienight_catalog_disabled", "Поиск фильмов не настроен.");
        Assert.Empty(f.Tmdb.Requests);
        Assert.Equal(0, f.TitleCount());
    }

    [Theory]
    [InlineData("aaa.bbb.ccc")]
    [InlineData("a-b_C1.d2.e-3")]
    [InlineData("a1B2-c3_D4.e5F6.g7H8")]
    public async Task AC1_TokenValid_StartsWithoutWarningAndProviderEnabled(string token)
    {
        await using var f = new MovieNightFactory { TmdbAccessToken = token, RealTmdbProvider = true };

        var provider = f.Services.GetRequiredService<ITitleMetadataProvider>();

        Assert.True(provider.IsEnabled);
        Assert.Empty(f.TmdbWarnings());
        Assert.DoesNotContain(f.Logs.Entries, e => e.Message.Contains("title search is disabled", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("<токен TMDB: API Read Access Token>")]
    [InlineData("<token>")]
    [InlineData("justonepart")]
    [InlineData("two.parts")]
    [InlineData("a.b.c.d")]
    [InlineData("a..c")]
    [InlineData(".b.c")]
    [InlineData("a b.c.d")]
    [InlineData("a.b.c!")]
    [InlineData("токен.из.букв")]
    public void AC1_TokenWrongFormat_HostDoesNotStartWithExactMessageAndNoValueLeak(string token)
    {
        var factories = new List<MovieNightFactory>();

        var ex = StartupFailure.Capture(() =>
        {
            var factory = new MovieNightFactory { TmdbAccessToken = token, RealTmdbProvider = true };
            factories.Add(factory);
            return factory;
        });

        var text = ExceptionText.Flatten(ex);
        Assert.True(text.Contains(InvalidMessage, StringComparison.Ordinal), ex.ToString());
        Assert.DoesNotContain(token, text.Replace(InvalidMessage, string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain(token, ex.ToString().Replace(InvalidMessage, string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.NotEmpty(factories);
        foreach (var factory in factories)
        {
            Assert.DoesNotContain(factory.Logs.Entries, e => e.FullText.Contains(token, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task AC1_TokenValid_DoesNotAppearInAnyLogEntryDuringStartupAndRequests()
    {
        const string token = "tok1234.secretpart.zzz9876";
        await using var f = new MovieNightFactory { TmdbAccessToken = token, RealTmdbProvider = true };
        f.Tmdb.Responder = _ => FakeHttpHandler.Json(HttpStatusCode.InternalServerError, "{}");

        await f.SearchAsync(1, "матрица");

        Assert.NotEmpty(f.Logs.Entries);
        Assert.DoesNotContain(f.Logs.Entries, e => e.FullText.Contains("secretpart", StringComparison.Ordinal));
        Assert.DoesNotContain(f.Logs.Entries, e => e.Level >= LogLevel.Warning && e.FullText.Contains("матрица", StringComparison.Ordinal));
    }
}
