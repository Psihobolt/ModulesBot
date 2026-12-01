using System.Globalization;
using System.Net;
using System.Text.Json;
using Bot.Platform.Tests.Helpers;
using Modules.MovieNight.Application;
using Modules.MovieNight.Domain;
using Modules.MovieNight.Tests.Helpers;

namespace Modules.MovieNight.Tests;

// TEST-4 (012): AC-12..AC-14 — каталог, дубликаты, карточка тайтла
public class CatalogTitleTests
{
    private const string NotFoundTitle = "Фильм или сериал не найден.";
    private static readonly DateTimeOffset T0 = TestInitData.DefaultNow;

    // ---------------- AC-13 ----------------

    [Fact]
    public async Task AC13_NewTitle_FetchedSavedAndReturnedAsTitleDto()
    {
        await using var f = new MovieNightFactory();
        f.Provider.Add(Samples.Matrix());

        var response = await f.OpenTmdbRawAsync(1, TitleKind.Movie, 603);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var t = await ApiCall.JsonAsync(response);
        Assert.True(Guid.TryParse(t.GetProperty("id").GetString(), out var id));
        Assert.NotEqual(Guid.Empty, id);
        Assert.Equal("movie", t.GetProperty("kind").GetString());
        Assert.Equal("Матрица", t.GetProperty("title").GetString());
        Assert.Equal("The Matrix", t.GetProperty("originalTitle").GetString());
        Assert.Equal(1999, t.GetProperty("year").GetInt32());
        Assert.Equal(["Боевик", "Фантастика"], t.GetProperty("genres").EnumerateArray().Select(g => g.GetString()));
        Assert.Equal(136, t.GetProperty("runtimeMinutes").GetInt32());
        Assert.Equal(JsonValueKind.Null, t.GetProperty("episodeRuntimeMinutes").ValueKind);
        Assert.Equal(JsonValueKind.Null, t.GetProperty("seasonCount").ValueKind);
        Assert.Equal("Программист Нео узнаёт правду о мире.", t.GetProperty("overview").GetString());
        Assert.Equal("abc123.jpg", t.GetProperty("posterFile").GetString());
        Assert.False(t.GetProperty("inCollection").GetBoolean());
        Assert.Equal(JsonValueKind.Null, t.GetProperty("addedAt").ValueKind);
        Assert.Equal(1, f.Provider.GetCalls);
        Assert.Equal(1, f.TitleCount());
        Assert.Equal(2, f.Scalar("SELECT COUNT(*) FROM movienight_title_genres")); // два жанра
    }

    [Fact]
    public async Task AC13_Series_ReturnsSeriesFields()
    {
        await using var f = new MovieNightFactory();
        f.Provider.Add(Samples.Breaking());

        var t = await ApiCall.JsonAsync(await f.OpenTmdbRawAsync(1, TitleKind.Series, 1396));

        Assert.Equal("series", t.GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, t.GetProperty("runtimeMinutes").ValueKind);
        Assert.Equal(47, t.GetProperty("episodeRuntimeMinutes").GetInt32());
        Assert.Equal(5, t.GetProperty("seasonCount").GetInt32());
        Assert.Equal("bb1.png", t.GetProperty("posterFile").GetString());
    }

    [Fact]
    public async Task AC13_NullableFieldsAndEmptyGenres_SerializedAsNullAndEmptyArray()
    {
        await using var f = new MovieNightFactory();
        f.Provider.Add(Samples.Bare(TitleKind.Movie, 7, "Голый"));

        var t = await ApiCall.JsonAsync(await f.OpenTmdbRawAsync(1, TitleKind.Movie, 7));

        Assert.Equal("Голый", t.GetProperty("title").GetString());
        foreach (var name in new[] { "originalTitle", "year", "runtimeMinutes", "episodeRuntimeMinutes", "seasonCount", "overview", "posterFile" })
        {
            Assert.Equal(JsonValueKind.Null, t.GetProperty(name).ValueKind);
        }

        Assert.Equal(0, t.GetProperty("genres").GetArrayLength());
    }

    [Fact]
    public async Task AC13_GenresKeepTmdbOrder()
    {
        await using var f = new MovieNightFactory();
        var m = Samples.Matrix() with { Genres = ["Я", "А", "Б", "В"] };
        f.Provider.Add(m);

        var t = await ApiCall.JsonAsync(await f.OpenTmdbRawAsync(1, TitleKind.Movie, 603));
        var again = await ApiCall.JsonAsync(await f.OpenTmdbRawAsync(2, TitleKind.Movie, 603));

        Assert.Equal(["Я", "А", "Б", "В"], t.GetProperty("genres").EnumerateArray().Select(g => g.GetString()));
        Assert.Equal(["Я", "А", "Б", "В"], again.GetProperty("genres").EnumerateArray().Select(g => g.GetString()));
    }

    [Fact]
    public async Task AC13_SecondOpen_NoProviderCallSameId_AndDataNotRefreshed()
    {
        await using var f = new MovieNightFactory();
        var first = await f.OpenTmdbAsync(1, Samples.Matrix());
        f.Provider.Add(Samples.Matrix() with { Name = "Новое название", Overview = "Другое" });

        var second = await ApiCall.JsonAsync(await f.OpenTmdbRawAsync(2, TitleKind.Movie, 603));

        Assert.Equal(1, f.Provider.GetCalls);
        Assert.Equal(first.GetProperty("id").GetString(), second.GetProperty("id").GetString());
        Assert.Equal("Матрица", second.GetProperty("title").GetString());
        Assert.Equal("Программист Нео узнаёт правду о мире.", second.GetProperty("overview").GetString());
        Assert.Equal(1, f.TitleCount());
    }

    [Fact]
    public async Task AC13_ProviderReturnsNull_Returns404TitleNotFoundAndNothingSaved()
    {
        await using var f = new MovieNightFactory();

        var response = await f.OpenTmdbRawAsync(1, TitleKind.Movie, 999999);

        await MovieNightFactory.AssertGroupProblemAsync(response, 404, "movienight_title_not_found", NotFoundTitle);
        Assert.Equal(0, f.TitleCount());
    }

    [Fact]
    public async Task AC13_CatalogDisabled_NewTitle503_ButTitleAlreadyInCatalogIs200WithoutProvider()
    {
        await using var f = new MovieNightFactory();
        await f.OpenTmdbAsync(1, Samples.Matrix());
        f.Provider.IsEnabled = false;
        var calls = f.Provider.TotalCalls;
        f.Provider.Add(Samples.Breaking());

        var cached = await f.OpenTmdbRawAsync(1, TitleKind.Movie, 603);
        var fresh = await f.OpenTmdbRawAsync(1, TitleKind.Series, 1396);

        Assert.Equal(HttpStatusCode.OK, cached.StatusCode);
        await MovieNightFactory.AssertGroupProblemAsync(fresh, 503, "movienight_catalog_disabled", "Поиск фильмов не настроен.");
        Assert.Equal(calls, f.Provider.TotalCalls);
        Assert.Equal(1, f.TitleCount());
    }

    [Fact]
    public async Task AC13_ProviderFails_Returns502AndNothingSaved_RetryWorks()
    {
        await using var f = new MovieNightFactory();
        f.Provider.Add(Samples.Matrix());
        f.Provider.GetFailure = new TitleProviderException("boom");

        var failed = await f.OpenTmdbRawAsync(1, TitleKind.Movie, 603);
        f.Provider.GetFailure = null;
        var retried = await f.OpenTmdbRawAsync(1, TitleKind.Movie, 603);

        await MovieNightFactory.AssertGroupProblemAsync(failed, 502, "movienight_provider_unavailable", "TMDB сейчас недоступен. Попробуйте позже.");
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        Assert.Equal(1, f.TitleCount());
    }

    [Theory]
    [InlineData("/api/movienight/catalog/tmdb/tv/603")]
    [InlineData("/api/movienight/catalog/tmdb/film/603")]
    [InlineData("/api/movienight/catalog/tmdb/movie/0")]
    [InlineData("/api/movienight/catalog/tmdb/movie/-1")]
    [InlineData("/api/movienight/catalog/tmdb/movie/abc")]
    [InlineData("/api/movienight/catalog/tmdb/movie/6.5")]
    [InlineData("/api/movienight/catalog/tmdb/movie/2147483648")]
    [InlineData("/api/movienight/catalog/tmdb/series/0")]
    [InlineData("/api/movienight/catalog/tmdb/movie")]
    public async Task AC13_BadKindOrId_Returns404NotFoundFromRouting_ProviderNotCalled(string path)
    {
        await using var f = new MovieNightFactory();

        var response = await f.GetAsync(1, path);

        await ApiCall.AssertProblemAsync(response, 404, "not_found");
        Assert.Equal(0, f.Provider.TotalCalls);
    }

    [Fact]
    public async Task AC13_MaxIntTmdbId_IsRoutedAsValid()
    {
        await using var f = new MovieNightFactory();
        f.Provider.Add(Samples.Bare(TitleKind.Movie, int.MaxValue, "Макс"));

        var response = await f.GetAsync(1, "/api/movienight/catalog/tmdb/movie/2147483647");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AC13_WithoutAuthorization_Returns401()
    {
        await using var f = new MovieNightFactory();

        await ApiCall.AssertProblemAsync(await f.OpenTmdbRawAsync(null, TitleKind.Movie, 603), 401, "auth_missing");
        Assert.Equal(0, f.Provider.TotalCalls);
    }

    // ---------------- AC-12: инварианты каталога ----------------

    [Fact]
    public async Task AC12_NewTitle_HasNewGuidAndCreatedAtFromClock()
    {
        await using var f = new MovieNightFactory();
        f.Clock.UtcNow = T0.AddHours(3);

        var t = await f.OpenTmdbAsync(1, Samples.Matrix());

        var id = t.GetProperty("id").GetString()!;
        Assert.Equal(1, f.Scalar($"SELECT COUNT(*) FROM movienight_titles WHERE Id = '{id.ToUpperInvariant()}'"));
        Assert.Equal(T0.AddHours(3), DateTimeOffset.Parse(f.ScalarString("SELECT CreatedAt FROM movienight_titles")!, CultureInfo.InvariantCulture));
        Assert.Equal(1, f.Scalar("SELECT Kind FROM movienight_titles"));
        Assert.Equal(603, f.Scalar("SELECT TmdbId FROM movienight_titles"));
        Assert.Equal("tt0133093", f.ScalarString("SELECT ImdbId FROM movienight_titles"));
    }

    [Fact]
    public async Task AC12_SameImdbIdDifferentTmdbId_ReturnsExistingTitleUnchanged()
    {
        await using var f = new MovieNightFactory();
        var first = await f.OpenTmdbAsync(1, Samples.Matrix());
        f.Provider.Add(Samples.Matrix(id: 999) with { Name = "Дубль под другим TMDB id" });

        var second = await ApiCall.JsonAsync(await f.OpenTmdbRawAsync(2, TitleKind.Movie, 999));

        Assert.Equal(first.GetProperty("id").GetString(), second.GetProperty("id").GetString());
        Assert.Equal("Матрица", second.GetProperty("title").GetString());
        Assert.Equal(1, f.TitleCount());
        Assert.Equal(603, f.Scalar("SELECT TmdbId FROM movienight_titles"));
    }

    [Fact]
    public async Task AC12_SameImdbIdOtherKind_StillDuplicate()
    {
        await using var f = new MovieNightFactory();
        var first = await f.OpenTmdbAsync(1, Samples.Matrix(imdb: "tt0000777"));
        f.Provider.Add(Samples.Breaking(imdb: "tt0000777"));

        var second = await ApiCall.JsonAsync(await f.OpenTmdbRawAsync(1, TitleKind.Series, 1396));

        Assert.Equal(first.GetProperty("id").GetString(), second.GetProperty("id").GetString());
        Assert.Equal(1, f.TitleCount());
    }

    [Fact]
    public async Task AC12_SameTmdbIdDifferentKinds_AreTwoTitles()
    {
        await using var f = new MovieNightFactory();

        var movie = await f.OpenTmdbAsync(1, Samples.Bare(TitleKind.Movie, 1396, "Фильм"));
        var series = await f.OpenTmdbAsync(1, Samples.Bare(TitleKind.Series, 1396, "Сериал"));

        Assert.NotEqual(movie.GetProperty("id").GetString(), series.GetProperty("id").GetString());
        Assert.Equal(2, f.TitleCount());
    }

    [Fact]
    public async Task AC12_TitlesWithoutImdbId_DoNotCollideOnNull()
    {
        await using var f = new MovieNightFactory();

        await f.OpenTmdbAsync(1, Samples.Bare(TitleKind.Movie, 1, "Один"));
        await f.OpenTmdbAsync(1, Samples.Bare(TitleKind.Movie, 2, "Два"));
        await f.OpenTmdbAsync(1, Samples.Bare(TitleKind.Series, 3, "Три"));

        Assert.Equal(3, f.TitleCount());
        Assert.Equal(3, f.Scalar("SELECT COUNT(*) FROM movienight_titles WHERE ImdbId IS NULL"));
    }

    [Fact]
    public async Task AC12_ConcurrentSaveOfSameNewTitleByTwoUsers_OneRowSameId()
    {
        await using var f = new MovieNightFactory();
        f.Provider.Add(Samples.Matrix());
        var fetched = new Rendezvous(2);
        f.Provider.BeforeGet = fetched.ArriveAsync; // оба запроса уже получили данные от провайдера
        var saving = new Rendezvous(2);
        f.Store.Before = m => m == "SaveTitleAsync" ? saving.ArriveAsync() : Task.CompletedTask; // и одновременно входят в запись

        var responses = await Task.WhenAll(
            f.OpenTmdbRawAsync(1, TitleKind.Movie, 603), f.OpenTmdbRawAsync(2, TitleKind.Movie, 603));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.True(fetched.Complete, "оба запроса должны были дойти до провайдера");
        Assert.True(saving.Complete, "оба запроса должны были войти в SaveTitleAsync одновременно");
        var ids = new List<string>();
        foreach (var r in responses) ids.Add((await ApiCall.JsonAsync(r)).GetProperty("id").GetString()!);
        Assert.Equal(ids[0], ids[1]);
        Assert.Equal(1, f.TitleCount());
        Assert.Equal(2, f.Scalar("SELECT COUNT(*) FROM movienight_title_genres"));
    }

    [Fact]
    public async Task AC12_ConcurrentSaveOfSameTitleViaDifferentTmdbIdsSameImdb_OneRow()
    {
        await using var f = new MovieNightFactory();
        f.Provider.Add(Samples.Matrix(id: 603));
        f.Provider.Add(Samples.Matrix(id: 604));
        var fetched = new Rendezvous(2);
        f.Provider.BeforeGet = fetched.ArriveAsync;
        var saving = new Rendezvous(2);
        f.Store.Before = m => m == "SaveTitleAsync" ? saving.ArriveAsync() : Task.CompletedTask;

        var responses = await Task.WhenAll(
            f.OpenTmdbRawAsync(1, TitleKind.Movie, 603), f.OpenTmdbRawAsync(2, TitleKind.Movie, 604));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.True(saving.Complete);
        Assert.Equal(1, f.TitleCount());
        var ids = new HashSet<string>();
        foreach (var r in responses) ids.Add((await ApiCall.JsonAsync(r)).GetProperty("id").GetString()!);
        Assert.Single(ids);
    }

    [Fact]
    public async Task AC12_NetworkCallIsMadeOutsideWriteTransaction()
    {
        await using var f = new MovieNightFactory();
        f.Provider.Add(Samples.Matrix());
        // Пока фейковый провайдер «висит» в сети, другая запись в БД обязана проходить (нет блокировки БД из-за вызова TMDB).
        var enteredProvider = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Provider.BeforeGet = async () =>
        {
            enteredProvider.TrySetResult();
            await release.Task;
        };
        var slow = f.OpenTmdbRawAsync(1, TitleKind.Movie, 603);
        await enteredProvider.Task;

        await f.CreateGroupAsync(2, "Пока висит TMDB");

        Assert.False(slow.IsCompleted);
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM movienight_groups"));
        release.SetResult();
        Assert.Equal(HttpStatusCode.OK, (await slow).StatusCode);
    }

    // ---------------- AC-14 ----------------

    [Fact]
    public async Task AC14_GetByIdFromCatalog_NoProviderCall_SameDataAsOpen()
    {
        await using var f = new MovieNightFactory();
        var opened = await f.OpenTmdbAsync(1, Samples.Breaking());
        var id = opened.GetProperty("id").GetString()!;
        var calls = f.Provider.TotalCalls;

        var response = await f.GetAsync(2, $"/api/movienight/catalog/titles/{id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var t = await ApiCall.JsonAsync(response);
        Assert.Equal(id, t.GetProperty("id").GetString());
        Assert.Equal("Во все тяжкие", t.GetProperty("title").GetString());
        Assert.Equal("series", t.GetProperty("kind").GetString());
        Assert.Equal(47, t.GetProperty("episodeRuntimeMinutes").GetInt32());
        Assert.Equal(["Драма", "Криминал"], t.GetProperty("genres").EnumerateArray().Select(g => g.GetString()));
        Assert.Equal(calls, f.Provider.TotalCalls);
    }

    [Fact]
    public async Task AC14_UnknownTitle_Returns404TitleNotFound()
    {
        await using var f = new MovieNightFactory();

        var response = await f.GetAsync(1, $"/api/movienight/catalog/titles/{Guid.NewGuid()}");

        await MovieNightFactory.AssertGroupProblemAsync(response, 404, "movienight_title_not_found", NotFoundTitle);
        Assert.Equal(0, f.Provider.TotalCalls);
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("123")]
    public async Task AC14_NotAGuid_Returns404NotFoundFromRouting(string id)
    {
        await using var f = new MovieNightFactory();

        var response = await f.GetAsync(1, $"/api/movienight/catalog/titles/{id}");

        await ApiCall.AssertProblemAsync(response, 404, "not_found");
    }

    [Fact]
    public async Task AC14_WithoutAuthorization_Returns401()
    {
        await using var f = new MovieNightFactory();

        await ApiCall.AssertProblemAsync(await f.GetAsync(null, $"/api/movienight/catalog/titles/{Guid.NewGuid()}"), 401, "auth_missing");
    }

    [Fact]
    public async Task AC14_InCollectionAndAddedAt_ArePerCurrentUser()
    {
        await using var f = new MovieNightFactory();
        f.Clock.UtcNow = T0.AddMinutes(30);
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());

        var mine = await ApiCall.JsonAsync(await f.GetAsync(1, $"/api/movienight/catalog/titles/{id}"));
        var other = await ApiCall.JsonAsync(await f.GetAsync(2, $"/api/movienight/catalog/titles/{id}"));
        var mineByTmdb = await ApiCall.JsonAsync(await f.OpenTmdbRawAsync(1, TitleKind.Movie, 603));
        var otherByTmdb = await ApiCall.JsonAsync(await f.OpenTmdbRawAsync(2, TitleKind.Movie, 603));

        Assert.True(mine.GetProperty("inCollection").GetBoolean());
        Assert.Equal(T0.AddMinutes(30), mine.GetProperty("addedAt").GetDateTimeOffset());
        Assert.False(other.GetProperty("inCollection").GetBoolean());
        Assert.Equal(JsonValueKind.Null, other.GetProperty("addedAt").ValueKind);
        Assert.True(mineByTmdb.GetProperty("inCollection").GetBoolean());
        Assert.Equal(T0.AddMinutes(30), mineByTmdb.GetProperty("addedAt").GetDateTimeOffset());
        Assert.False(otherByTmdb.GetProperty("inCollection").GetBoolean());
    }
}
