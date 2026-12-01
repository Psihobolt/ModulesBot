using System.Globalization;
using System.Net;
using System.Text.Json;
using Bot.Platform.Tests.Helpers;
using Modules.MovieNight.Application;
using Modules.MovieNight.Domain;
using Modules.MovieNight.Tests.Helpers;

namespace Modules.MovieNight.Tests;

// TEST-3 (012): AC-5..AC-11 — поиск, ссылки, кэш, inCollection
public class CatalogSearchTests
{
    private const string QueryMessage = "Введите название или ссылку — до 200 символов.";
    private const string LinkTitle = "Поддерживаются ссылки TMDB и IMDb. Или введите название.";
    private const string NotFoundTitle = "Фильм или сериал не найден.";
    private const string UnavailableTitle = "TMDB сейчас недоступен. Попробуйте позже.";
    private const string DisabledTitle = "Поиск фильмов не настроен.";
    private static readonly DateTimeOffset T0 = TestInitData.DefaultNow;

    private static MovieNightFactory WithMatrixSearch()
    {
        var f = new MovieNightFactory();
        f.Provider.OnSearch = _ => [Samples.Hit(Samples.Matrix())];
        return f;
    }

    private static JsonElement ItemsOf(JsonElement body) => body.GetProperty("items");

    private static async Task AssertValidationAsync(HttpResponseMessage response)
    {
        var body = await ApiCall.AssertProblemAsync(response, 400, "validation_failed");
        Assert.Equal("Validation failed", body.GetProperty("title").GetString());
        var errors = body.GetProperty("errors").GetProperty("query").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal([QueryMessage], errors);
    }

    // ---------------- AC-5 ----------------

    [Fact]
    public async Task AC5_ParameterMissing_Returns400WithExactErrorAndProviderNotCalled()
    {
        await using var f = new MovieNightFactory();

        var response = await f.GetAsync(1, "/api/movienight/catalog/search");

        await AssertValidationAsync(response);
        Assert.Equal(0, f.Provider.TotalCalls);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("     ")]
    [InlineData("\n")]
    [InlineData("\t \r\n")]
    [InlineData(" ")]
    public async Task AC5_EmptyAfterNormalization_Returns400AndProviderNotCalled(string query)
    {
        await using var f = new MovieNightFactory();

        var response = await f.SearchAsync(1, query);

        await AssertValidationAsync(response);
        Assert.Equal(0, f.Provider.TotalCalls);
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_search_cache"));
    }

    [Fact]
    public async Task AC5_Length200_Ok_Length201_Returns400()
    {
        await using var f = new MovieNightFactory();

        var ok = await f.SearchAsync(1, new string('я', 200));
        var tooLong = await f.SearchAsync(1, new string('я', 201));

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(1, f.Provider.SearchCalls);
        await AssertValidationAsync(tooLong);
        Assert.Equal(1, f.Provider.SearchCalls);
    }

    [Fact]
    public async Task AC5_LengthIsUtf16Units_SurrogatePairsCountTwice()
    {
        await using var f = new MovieNightFactory();

        var ok = await f.SearchAsync(1, string.Concat(Enumerable.Repeat("😀", 100)));
        var tooLong = await f.SearchAsync(1, string.Concat(Enumerable.Repeat("😀", 101)));

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        await AssertValidationAsync(tooLong);
    }

    [Fact]
    public async Task AC5_ProviderReceivesNormalizedQuery()
    {
        await using var f = new MovieNightFactory();

        var response = await f.SearchAsync(1, "  Мат\n\t  Рица  ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Мат Рица"], f.Provider.SearchQueries.ToArray());
    }

    [Fact]
    public async Task AC5_WithoutAuthorization_Returns401AndInvalidInitData401()
    {
        await using var f = new MovieNightFactory();

        await ApiCall.AssertProblemAsync(await f.SearchAsync(null, "матрица"), 401, "auth_missing");
        var tampered = TestInitData.FlipHash(TestInitData.For(1));
        var response = await f.SendAsync(HttpMethod.Get, "/api/movienight/catalog/search?query=x", null, authorization: ApiCall.Tma(tampered));
        await ApiCall.AssertProblemAsync(response, 401, "auth_invalid");
        Assert.Equal(0, f.Provider.TotalCalls);
    }

    // ---------------- AC-6: порядок проверок ----------------

    [Fact]
    public async Task AC6_ValidationBeforeLinkUnsupported_TooLongKinopoiskLinkIs400ValidationFailed()
    {
        await using var f = new MovieNightFactory();
        var longLink = "https://www.kinopoisk.ru/film/" + new string('1', 200);

        var response = await f.SearchAsync(1, longLink);

        await AssertValidationAsync(response);
    }

    [Fact]
    public async Task AC6_LinkUnsupportedBeforeCatalogDisabled_Returns400NotServiceUnavailable()
    {
        await using var f = new MovieNightFactory();
        f.Provider.IsEnabled = false;

        var response = await f.SearchAsync(1, "https://www.kinopoisk.ru/film/301/");

        await MovieNightFactory.AssertGroupProblemAsync(response, 400, "movienight_link_unsupported", LinkTitle);
        Assert.Equal(0, f.Provider.TotalCalls);
    }

    [Theory]
    [InlineData("матрица")]
    [InlineData("https://www.themoviedb.org/movie/603")]
    [InlineData("https://www.imdb.com/title/tt0133093/")]
    [InlineData("tt0133093")]
    public async Task AC6_CatalogDisabled_Returns503ForNameAndSupportedLinks_ProviderNotCalled(string query)
    {
        await using var f = new MovieNightFactory();
        f.Provider.IsEnabled = false;

        var response = await f.SearchAsync(1, query);

        await MovieNightFactory.AssertGroupProblemAsync(response, 503, "movienight_catalog_disabled", DisabledTitle);
        Assert.Equal(0, f.Provider.TotalCalls);
    }

    [Fact]
    public async Task AC6_CatalogDisabled_WinsOverTitleAlreadyInCatalog()
    {
        await using var f = new MovieNightFactory();
        await f.OpenTmdbAsync(1, Samples.Matrix());
        f.Provider.IsEnabled = false;

        var response = await f.SearchAsync(1, "https://www.themoviedb.org/movie/603");

        await ApiCall.AssertProblemAsync(response, 503, "movienight_catalog_disabled");
    }

    [Fact]
    public async Task AC6_CatalogDisabled_CachedSearchIsNotServed()
    {
        await using var f = WithMatrixSearch();
        Assert.Equal(HttpStatusCode.OK, (await f.SearchAsync(1, "матрица")).StatusCode);
        f.Provider.IsEnabled = false;

        var response = await f.SearchAsync(1, "матрица");

        await ApiCall.AssertProblemAsync(response, 503, "movienight_catalog_disabled");
    }

    // ---------------- AC-8: ссылки ----------------

    [Fact]
    public async Task AC8_TmdbLink_NotInCatalog_FetchesSavesAndReturnsSingleItem()
    {
        await using var f = new MovieNightFactory();
        f.Provider.Add(Samples.Matrix());

        var response = await f.SearchAsync(1, "https://www.themoviedb.org/movie/603-the-matrix?language=ru");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var item = Assert.Single(ItemsOf(await ApiCall.JsonAsync(response)).EnumerateArray());
        Assert.Equal("tmdb", item.GetProperty("source").GetString());
        Assert.Equal("movie", item.GetProperty("kind").GetString());
        Assert.Equal("603", item.GetProperty("externalId").GetString());
        Assert.Equal("Матрица", item.GetProperty("title").GetString());
        Assert.Equal("The Matrix", item.GetProperty("originalTitle").GetString());
        Assert.Equal(1999, item.GetProperty("year").GetInt32());
        Assert.Equal("abc123.jpg", item.GetProperty("posterFile").GetString());
        Assert.False(item.GetProperty("inCollection").GetBoolean());
        Assert.Equal(1, f.Provider.GetCalls);
        Assert.Equal(0, f.Provider.SearchCalls);
        Assert.Equal(1, f.TitleCount());
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_search_cache"));
    }

    [Fact]
    public async Task AC8_TmdbLink_SeriesPath_UsesSeriesKind()
    {
        await using var f = new MovieNightFactory();
        f.Provider.Add(Samples.Breaking());

        var response = await f.SearchAsync(1, "https://www.themoviedb.org/tv/1396-breaking-bad/season/1");

        var item = Assert.Single(ItemsOf(await ApiCall.JsonAsync(response)).EnumerateArray());
        Assert.Equal("series", item.GetProperty("kind").GetString());
        Assert.Equal("1396", item.GetProperty("externalId").GetString());
        Assert.Equal("Во все тяжкие", item.GetProperty("title").GetString());
    }

    [Fact]
    public async Task AC8_TmdbLink_AlreadyInCatalog_NoProviderCall()
    {
        await using var f = new MovieNightFactory();
        await f.OpenTmdbAsync(1, Samples.Matrix());
        var before = f.Provider.TotalCalls;

        var response = await f.SearchAsync(2, "https://www.themoviedb.org/movie/603");

        var item = Assert.Single(ItemsOf(await ApiCall.JsonAsync(response)).EnumerateArray());
        Assert.Equal("Матрица", item.GetProperty("title").GetString());
        Assert.Equal(before, f.Provider.TotalCalls);
        Assert.Equal(1, f.TitleCount());
    }

    [Fact]
    public async Task AC8_TmdbLink_SameIdOtherKind_IsDifferentTitle()
    {
        await using var f = new MovieNightFactory();
        await f.OpenTmdbAsync(1, Samples.Bare(TitleKind.Movie, 1396, "Фильм 1396"));
        f.Provider.Add(Samples.Bare(TitleKind.Series, 1396, "Сериал 1396"));

        var response = await f.SearchAsync(1, "https://www.themoviedb.org/tv/1396");

        var item = Assert.Single(ItemsOf(await ApiCall.JsonAsync(response)).EnumerateArray());
        Assert.Equal("Сериал 1396", item.GetProperty("title").GetString());
        Assert.Equal(2, f.TitleCount());
    }

    [Fact]
    public async Task AC8_TmdbLink_ProviderReturnsNull_Returns404TitleNotFound()
    {
        await using var f = new MovieNightFactory();

        var response = await f.SearchAsync(1, "https://www.themoviedb.org/movie/999999");

        await MovieNightFactory.AssertGroupProblemAsync(response, 404, "movienight_title_not_found", NotFoundTitle);
        Assert.Equal(1, f.Provider.GetCalls);
        Assert.Equal(0, f.TitleCount());
    }

    [Theory]
    [InlineData("https://www.imdb.com/title/tt0133093/")]
    [InlineData("tt0133093")]
    public async Task AC8_ImdbLink_InCatalogByImdbId_NoProviderCall(string link)
    {
        await using var f = new MovieNightFactory();
        await f.OpenTmdbAsync(1, Samples.Matrix());
        var before = f.Provider.TotalCalls;

        var response = await f.SearchAsync(1, link);

        var item = Assert.Single(ItemsOf(await ApiCall.JsonAsync(response)).EnumerateArray());
        Assert.Equal("603", item.GetProperty("externalId").GetString());
        Assert.Equal("Матрица", item.GetProperty("title").GetString());
        Assert.Equal(before, f.Provider.TotalCalls);
    }

    [Fact]
    public async Task AC8_ImdbLink_NotInCatalog_FindsViaProviderAndDoesNotSave()
    {
        await using var f = new MovieNightFactory();
        f.Provider.ImdbHits["tt0903747"] = Samples.Hit(Samples.Breaking());

        var response = await f.SearchAsync(1, "https://www.imdb.com/title/tt0903747/");

        var item = Assert.Single(ItemsOf(await ApiCall.JsonAsync(response)).EnumerateArray());
        Assert.Equal("series", item.GetProperty("kind").GetString());
        Assert.Equal("1396", item.GetProperty("externalId").GetString());
        Assert.Equal("Во все тяжкие", item.GetProperty("title").GetString());
        Assert.Equal(2008, item.GetProperty("year").GetInt32());
        Assert.Equal(1, f.Provider.FindCalls);
        Assert.Equal(0, f.Provider.SearchCalls);
        Assert.Equal(0, f.Provider.GetCalls);
        Assert.Equal(0, f.TitleCount());
    }

    [Fact]
    public async Task AC8_ImdbLink_ProviderReturnsNull_Returns404TitleNotFound()
    {
        await using var f = new MovieNightFactory();

        var response = await f.SearchAsync(1, "tt0000001");

        await MovieNightFactory.AssertGroupProblemAsync(response, 404, "movienight_title_not_found", NotFoundTitle);
        Assert.Equal(1, f.Provider.FindCalls);
        Assert.Equal(0, f.TitleCount());
    }

    [Fact]
    public async Task AC8_Link_InCollectionFlagReflectsCurrentUser()
    {
        await using var f = new MovieNightFactory();
        await f.CollectAsync(1, Samples.Matrix());

        var mine = await ApiCall.JsonAsync(await f.SearchAsync(1, "https://www.themoviedb.org/movie/603"));
        var other = await ApiCall.JsonAsync(await f.SearchAsync(2, "https://www.themoviedb.org/movie/603"));
        var imdbMine = await ApiCall.JsonAsync(await f.SearchAsync(1, "tt0133093"));

        Assert.True(ItemsOf(mine)[0].GetProperty("inCollection").GetBoolean());
        Assert.False(ItemsOf(other)[0].GetProperty("inCollection").GetBoolean());
        Assert.True(ItemsOf(imdbMine)[0].GetProperty("inCollection").GetBoolean());
    }

    // ---------------- AC-9: ошибки провайдера ----------------

    [Fact]
    public async Task AC9_SearchProviderFails_Returns502AndNothingWritten()
    {
        await using var f = new MovieNightFactory();
        f.Provider.SearchFailure = new TitleProviderException("boom");

        var response = await f.SearchAsync(1, "матрица");

        await MovieNightFactory.AssertGroupProblemAsync(response, 502, "movienight_provider_unavailable", UnavailableTitle);
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_search_cache"));
        Assert.Equal(0, f.TitleCount());
    }

    [Fact]
    public async Task AC9_TmdbLinkProviderFails_Returns502AndNothingWritten()
    {
        await using var f = new MovieNightFactory();
        f.Provider.GetFailure = new TitleProviderException("boom");

        var response = await f.SearchAsync(1, "https://www.themoviedb.org/movie/603");

        await MovieNightFactory.AssertGroupProblemAsync(response, 502, "movienight_provider_unavailable", UnavailableTitle);
        Assert.Equal(0, f.TitleCount());
    }

    [Fact]
    public async Task AC9_ImdbLinkProviderFails_Returns502AndNothingWritten()
    {
        await using var f = new MovieNightFactory();
        f.Provider.FindFailure = new TitleProviderException("boom");

        var response = await f.SearchAsync(1, "tt0133093");

        await MovieNightFactory.AssertGroupProblemAsync(response, 502, "movienight_provider_unavailable", UnavailableTitle);
        Assert.Equal(0, f.TitleCount());
    }

    [Fact]
    public async Task AC9_FailedSearchIsNotCached_NextRequestAsksProviderAgain()
    {
        await using var f = WithMatrixSearch();
        f.Provider.SearchFailure = new TitleProviderException("boom");
        await f.SearchAsync(1, "матрица");
        f.Provider.SearchFailure = null;

        var response = await f.SearchAsync(1, "матрица");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, f.Provider.SearchCalls);
        Assert.Single(ItemsOf(await ApiCall.JsonAsync(response)).EnumerateArray());
    }

    // ---------------- AC-10: кэш ----------------

    [Fact]
    public async Task AC10_FirstSearch_CallsProviderAndStoresCacheRowWithKeyAndTime()
    {
        await using var f = WithMatrixSearch();

        var response = await f.SearchAsync(1, "  Матрица ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var item = Assert.Single(ItemsOf(await ApiCall.JsonAsync(response)).EnumerateArray());
        Assert.Equal("Матрица", item.GetProperty("title").GetString());
        Assert.Equal(1, f.Provider.SearchCalls);
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM movienight_search_cache"));
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM movienight_search_cache WHERE Source = 'tmdb' AND Query = 'матрица'"));
        Assert.Equal(T0, DateTimeOffset.Parse(f.ScalarString("SELECT CachedAt FROM movienight_search_cache")!, CultureInfo.InvariantCulture));
        Assert.Equal(0, f.TitleCount()); // результаты поиска в каталог не сохраняются
    }

    [Theory]
    [InlineData("матрица")]
    [InlineData("  матрица ")]
    [InlineData("МАТРИЦА")]
    [InlineData("Матрица")]
    public async Task AC10_FreshCache_SameKeyDifferentCaseAndSpaces_NoSecondProviderCall(string second)
    {
        await using var f = WithMatrixSearch();
        await f.SearchAsync(1, "Матрица");

        var response = await f.SearchAsync(2, second);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, f.Provider.SearchCalls);
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM movienight_search_cache"));
        Assert.Equal("Матрица", ItemsOf(await ApiCall.JsonAsync(response))[0].GetProperty("title").GetString());
    }

    [Fact]
    public async Task AC10_InnerWhitespaceDifferenceIsNormalizedToSameKey()
    {
        await using var f = WithMatrixSearch();
        await f.SearchAsync(1, "the   matrix");

        await f.SearchAsync(1, "The\nMatrix");

        Assert.Equal(1, f.Provider.SearchCalls);
    }

    [Fact]
    public async Task AC10_FreshCache_ServedFromDbEvenIfProviderWouldAnswerDifferently()
    {
        await using var f = WithMatrixSearch();
        await f.SearchAsync(1, "матрица");
        f.Provider.OnSearch = _ => [Samples.Hit(Samples.Breaking())];

        var response = await f.SearchAsync(1, "матрица");

        Assert.Equal("Матрица", ItemsOf(await ApiCall.JsonAsync(response))[0].GetProperty("title").GetString());
        Assert.Equal(1, f.Provider.SearchCalls);
    }

    [Fact]
    public async Task AC10_CacheBoundary_JustBeforeOneDay_StillFresh()
    {
        await using var f = WithMatrixSearch();
        await f.SearchAsync(1, "матрица");
        f.Clock.UtcNow = T0 + TimeSpan.FromDays(1) - TimeSpan.FromTicks(1);

        var response = await f.SearchAsync(1, "матрица");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, f.Provider.SearchCalls);
    }

    [Fact]
    public async Task AC10_CacheBoundary_ExactlyOneDay_IsStaleAndRefreshedWithOverwrite()
    {
        await using var f = WithMatrixSearch();
        await f.SearchAsync(1, "матрица");
        f.Clock.UtcNow = T0 + TimeSpan.FromDays(1);
        f.Provider.OnSearch = _ => [Samples.Hit(Samples.Breaking())];

        var response = await f.SearchAsync(1, "матрица");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, f.Provider.SearchCalls);
        Assert.Equal("Во все тяжкие", ItemsOf(await ApiCall.JsonAsync(response))[0].GetProperty("title").GetString());
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM movienight_search_cache"));
        Assert.Equal(T0 + TimeSpan.FromDays(1),
            DateTimeOffset.Parse(f.ScalarString("SELECT CachedAt FROM movienight_search_cache")!, CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task AC10_StaleCache_PastOneDay_Refreshes()
    {
        await using var f = WithMatrixSearch();
        await f.SearchAsync(1, "матрица");
        f.Clock.Advance(TimeSpan.FromDays(3));

        var response = await f.SearchAsync(1, "матрица");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, f.Provider.SearchCalls);
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM movienight_search_cache"));
    }

    [Fact]
    public async Task AC10_EmptyResult_IsCachedToo()
    {
        await using var f = new MovieNightFactory();

        var first = await f.SearchAsync(1, "ничегонет");
        var second = await f.SearchAsync(1, "ничегонет");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(1, f.Provider.SearchCalls);
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM movienight_search_cache"));
    }

    [Fact]
    public async Task AC10_DifferentQueries_SeparateCacheRows()
    {
        await using var f = WithMatrixSearch();

        await f.SearchAsync(1, "матрица");
        await f.SearchAsync(1, "матрица перезагрузка");

        Assert.Equal(2, f.Provider.SearchCalls);
        Assert.Equal(2, f.Scalar("SELECT COUNT(*) FROM movienight_search_cache"));
    }

    [Fact]
    public async Task AC10_ConcurrentIdenticalQueriesBothMissing_ExactlyOneCacheRow()
    {
        await using var f = WithMatrixSearch();
        var both = new Rendezvous(2);
        f.Provider.BeforeSearch = both.ArriveAsync; // оба запроса промахнулись по кэшу до записи любого из них
        var write = new Rendezvous(2);
        f.Store.Before = method => method == "PutSearchCacheAsync" ? write.ArriveAsync() : Task.CompletedTask;

        var responses = await Task.WhenAll(f.SearchAsync(1, "матрица"), f.SearchAsync(2, "Матрица"));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.True(both.Complete, "оба запроса должны были дойти до провайдера");
        Assert.True(write.Complete, "оба запроса должны были дойти до записи кэша");
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM movienight_search_cache"));
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM movienight_search_cache WHERE Query = 'матрица'"));
    }

    // ---------------- AC-11: inCollection ----------------

    [Fact]
    public async Task AC11_EmptyResult_Returns200WithEmptyItems()
    {
        await using var f = new MovieNightFactory();

        var response = await f.SearchAsync(1, "ничегонет");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiCall.JsonAsync(response);
        Assert.Equal(JsonValueKind.Array, ItemsOf(body).ValueKind);
        Assert.Equal(0, ItemsOf(body).GetArrayLength());
    }

    [Fact]
    public async Task AC11_InCollectionComputedPerRequestPerUser_EvenWithFreshCache()
    {
        await using var f = WithMatrixSearch();
        var before = await ApiCall.JsonAsync(await f.SearchAsync(1, "матрица"));
        await f.CollectAsync(1, Samples.Matrix());

        var mineAfter = await ApiCall.JsonAsync(await f.SearchAsync(1, "матрица"));
        var otherAfter = await ApiCall.JsonAsync(await f.SearchAsync(2, "матрица"));

        Assert.False(ItemsOf(before)[0].GetProperty("inCollection").GetBoolean());
        Assert.True(ItemsOf(mineAfter)[0].GetProperty("inCollection").GetBoolean());
        Assert.False(ItemsOf(otherAfter)[0].GetProperty("inCollection").GetBoolean());
        Assert.Equal(1, f.Provider.SearchCalls); // кэш был свежим все три раза
    }

    [Fact]
    public async Task AC11_InCollectionTurnsBackToFalseAfterRemoval()
    {
        await using var f = WithMatrixSearch();
        var (titleId, _) = await f.CollectAsync(1, Samples.Matrix());
        await f.SearchAsync(1, "матрица");
        Assert.Equal(HttpStatusCode.NoContent, (await f.RemoveFromCollectionRawAsync(1, titleId)).StatusCode);

        var body = await ApiCall.JsonAsync(await f.SearchAsync(1, "матрица"));

        Assert.False(ItemsOf(body)[0].GetProperty("inCollection").GetBoolean());
    }

    [Fact]
    public async Task AC11_InCollectionMatchesByKindAndExternalId_NotByName()
    {
        await using var f = new MovieNightFactory();
        f.Provider.OnSearch = _ =>
        [
            Samples.Hit(Samples.Bare(TitleKind.Movie, 1396, "Одинаковое имя")),
            Samples.Hit(Samples.Bare(TitleKind.Series, 1396, "Одинаковое имя")),
        ];
        await f.CollectAsync(1, Samples.Bare(TitleKind.Series, 1396, "Одинаковое имя"));

        var body = await ApiCall.JsonAsync(await f.SearchAsync(1, "одинаковое"));

        var items = ItemsOf(body).EnumerateArray().ToArray();
        Assert.Equal(2, items.Length);
        Assert.False(items.Single(i => i.GetProperty("kind").GetString() == "movie").GetProperty("inCollection").GetBoolean());
        Assert.True(items.Single(i => i.GetProperty("kind").GetString() == "series").GetProperty("inCollection").GetBoolean());
    }

    [Fact]
    public async Task AC11_ItemFieldsAreMappedFromHits_AndOrderIsPreserved()
    {
        await using var f = new MovieNightFactory();
        f.Provider.OnSearch = _ => [Samples.Hit(Samples.Breaking()), Samples.Hit(Samples.Matrix()), Samples.Hit(Samples.Bare(TitleKind.Movie, 5, "Голый"))];

        var body = await ApiCall.JsonAsync(await f.SearchAsync(1, "что-то"));

        var items = ItemsOf(body).EnumerateArray().ToArray();
        Assert.Equal(["Во все тяжкие", "Матрица", "Голый"], items.Select(i => i.GetProperty("title").GetString()));
        Assert.Equal("tmdb", items[0].GetProperty("source").GetString());
        Assert.Equal("series", items[0].GetProperty("kind").GetString());
        Assert.Equal("1396", items[0].GetProperty("externalId").GetString());
        Assert.Equal("bb1.png", items[0].GetProperty("posterFile").GetString());
        Assert.Equal(JsonValueKind.Null, items[2].GetProperty("originalTitle").ValueKind);
        Assert.Equal(JsonValueKind.Null, items[2].GetProperty("year").ValueKind);
        Assert.Equal(JsonValueKind.Null, items[2].GetProperty("posterFile").ValueKind);
    }
}
