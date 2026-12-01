using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Modules.MovieNight.Application;
using Modules.MovieNight.Domain;
using Modules.MovieNight.Tests.Helpers;

namespace Modules.MovieNight.Tests;

// TEST-2 (012): AC-2 (запросы), AC-3 (маппинг), AC-4 (ошибки). Реальный TmdbMetadataProvider, HTTP — фейковые handlers.
public class TmdbProviderTests
{
    private const string Token = "tok1234.secretpart.zzz9876";

    private static MovieNightFactory NewFactory() => new() { RealTmdbProvider = true, TmdbAccessToken = Token };

    private static ITitleMetadataProvider Provider(MovieNightFactory f) => f.Services.GetRequiredService<ITitleMetadataProvider>();

    private static string Esc(string? s) => s is null ? "null" : JsonSerializer.Serialize(s);

    private static void Respond(MovieNightFactory f, string body) =>
        f.Tmdb.Responder = _ => FakeHttpHandler.Json(HttpStatusCode.OK, body);

    private static string MovieJson(string? title = "Матрица", string? original = "The Matrix", string? date = "1999-03-30",
        string genres = "[]", string? runtime = "136", string? overview = "\"Описание\"", string? poster = "\"/abc123.jpg\"",
        string? imdb = "\"tt0133093\"") =>
        $"{{\"id\":603,\"title\":{Esc(title)},\"original_title\":{Esc(original)},\"release_date\":{Esc(date)},\"genres\":{genres}," +
        $"\"runtime\":{runtime ?? "null"},\"overview\":{overview ?? "null"},\"poster_path\":{poster ?? "null"},\"imdb_id\":{imdb ?? "null"}," +
        "\"external_ids\":{\"imdb_id\":\"tt9999999\"}}";

    private static string TvJson(string? name = "Во все тяжкие", string? original = "Breaking Bad", string? date = "2008-01-20",
        string episodeRuntime = "[47]", string? last = null, string? seasons = "5", string? imdb = "\"tt0903747\"") =>
        $"{{\"id\":1396,\"name\":{Esc(name)},\"original_name\":{Esc(original)},\"first_air_date\":{Esc(date)},\"genres\":[]," +
        $"\"episode_run_time\":{episodeRuntime},\"last_episode_to_air\":{last ?? "null"},\"number_of_seasons\":{seasons ?? "null"}," +
        $"\"overview\":\"o\",\"poster_path\":\"/bb1.png\",\"external_ids\":{{\"imdb_id\":{imdb ?? "null"}}}}}";

    private static async Task<TitleMetadata> GetMovieAsync(string json)
    {
        await using var f = NewFactory();
        Respond(f, json);
        return (await Provider(f).GetAsync(TitleKind.Movie, "603", CancellationToken.None))!;
    }

    private static async Task<TitleMetadata> GetSeriesAsync(string json)
    {
        await using var f = NewFactory();
        Respond(f, json);
        return (await Provider(f).GetAsync(TitleKind.Series, "1396", CancellationToken.None))!;
    }

    private static string SearchJson(params string[] results) => "{\"page\":1,\"results\":[" + string.Join(",", results) + "]}";

    private static string SearchMovie(int id, string title, string? original = "O", string date = "2000-01-01", string poster = "/p.jpg") =>
        $"{{\"media_type\":\"movie\",\"id\":{id},\"title\":{Esc(title)},\"original_title\":{Esc(original)},\"release_date\":\"{date}\",\"poster_path\":\"{poster}\"}}";

    // ---------------- AC-2: запросы ----------------

    [Fact]
    public async Task AC2_Clients_HaveBaseAddressesAndTimeouts()
    {
        await using var f = NewFactory();
        var factory = f.Services.GetRequiredService<IHttpClientFactory>();

        var tmdb = factory.CreateClient("tmdb");
        var images = factory.CreateClient("tmdb-images");

        Assert.Equal("https://api.themoviedb.org/3/", tmdb.BaseAddress!.AbsoluteUri);
        Assert.Equal(TimeSpan.FromSeconds(10), tmdb.Timeout);
        Assert.Equal("https://image.tmdb.org/t/p/", images.BaseAddress!.AbsoluteUri);
        Assert.Equal(TimeSpan.FromSeconds(10), images.Timeout);
        Assert.Null(images.DefaultRequestHeaders.Authorization);
    }

    [Fact]
    public async Task AC2_Search_RequestUsesSearchMultiWithParametersAndBearer()
    {
        await using var f = NewFactory();
        Respond(f, SearchJson());

        await Provider(f).SearchAsync("матрица", CancellationToken.None);

        var r = Assert.Single(f.Tmdb.Requests);
        Assert.Equal(HttpMethod.Get, r.Method);
        Assert.Equal("api.themoviedb.org", r.Uri.Host);
        Assert.Equal("/3/search/multi", r.Uri.AbsolutePath);
        var query = System.Web.HttpUtility.ParseQueryString(r.Uri.Query);
        Assert.Equal("матрица", query["query"]);
        Assert.Equal("false", query["include_adult"]);
        Assert.Equal("ru-RU", query["language"]);
        Assert.Equal("1", query["page"]);
        Assert.Equal(4, query.Count);
        Assert.Equal("Bearer " + Token, r.Authorization);
        Assert.DoesNotContain("secretpart", r.Uri.AbsoluteUri, StringComparison.Ordinal);
        Assert.Empty(f.TmdbImages.Requests);
    }

    [Fact]
    public async Task AC2_Search_SpecialCharactersInQueryAreEscapedAndRoundTrip()
    {
        await using var f = NewFactory();
        Respond(f, SearchJson());
        const string q = "a&b=c#d?e/f+g%20 h";

        await Provider(f).SearchAsync(q, CancellationToken.None);

        var r = Assert.Single(f.Tmdb.Requests);
        Assert.Equal("/3/search/multi", r.Uri.AbsolutePath);
        Assert.Equal(string.Empty, r.Uri.Fragment);
        var query = System.Web.HttpUtility.ParseQueryString(r.Uri.Query);
        Assert.Equal(q, query["query"]);
        Assert.Equal("ru-RU", query["language"]);
    }

    [Theory]
    [InlineData(TitleKind.Movie, "603", "/3/movie/603")]
    [InlineData(TitleKind.Series, "1396", "/3/tv/1396")]
    public async Task AC2_Get_RequestUsesMovieOrTvWithExternalIds(TitleKind kind, string id, string path)
    {
        await using var f = NewFactory();
        Respond(f, kind == TitleKind.Movie ? MovieJson() : TvJson());

        await Provider(f).GetAsync(kind, id, CancellationToken.None);

        var r = Assert.Single(f.Tmdb.Requests);
        Assert.Equal(HttpMethod.Get, r.Method);
        Assert.Equal(path, r.Uri.AbsolutePath);
        var query = System.Web.HttpUtility.ParseQueryString(r.Uri.Query);
        Assert.Equal("ru-RU", query["language"]);
        Assert.Equal("external_ids", query["append_to_response"]);
        Assert.Equal(2, query.Count);
        Assert.Equal("Bearer " + Token, r.Authorization);
    }

    [Fact]
    public async Task AC2_FindByImdbId_RequestUsesFindWithExternalSource()
    {
        await using var f = NewFactory();
        Respond(f, "{\"movie_results\":[],\"tv_results\":[]}");

        await Provider(f).FindByImdbIdAsync("tt0133093", CancellationToken.None);

        var r = Assert.Single(f.Tmdb.Requests);
        Assert.Equal("/3/find/tt0133093", r.Uri.AbsolutePath);
        var query = System.Web.HttpUtility.ParseQueryString(r.Uri.Query);
        Assert.Equal("imdb_id", query["external_source"]);
        Assert.Equal("ru-RU", query["language"]);
        Assert.Equal(2, query.Count);
        Assert.Equal("Bearer " + Token, r.Authorization);
    }

    [Theory]
    [InlineData("w154", "abc123.jpg", "image/jpeg")]
    [InlineData("w342", "Zz9.png", "image/png")]
    public async Task AC2_Poster_UsesImagesClientWithoutAuthorization(string size, string file, string contentType)
    {
        await using var f = NewFactory();
        var data = Samples.Png(100);
        f.TmdbImages.Responder = _ => FakeHttpHandler.Bytes(HttpStatusCode.OK, data, contentType);

        var poster = await Provider(f).GetPosterAsync(size, file, CancellationToken.None);

        var r = Assert.Single(f.TmdbImages.Requests);
        Assert.Equal(HttpMethod.Get, r.Method);
        Assert.Equal("image.tmdb.org", r.Uri.Host);
        Assert.Equal($"/t/p/{size}/{file}", r.Uri.AbsolutePath);
        Assert.Null(r.Authorization);
        Assert.Empty(f.Tmdb.Requests);
        Assert.NotNull(poster);
        Assert.Equal(contentType, poster.ContentType);
        Assert.Equal(data, poster.Data);
    }

    // ---------------- AC-3: маппинг ----------------

    [Fact]
    public async Task AC3_Search_MapsMovieAndTvDropsPersonKeepsOrder()
    {
        await using var f = NewFactory();
        Respond(f, SearchJson(
            SearchMovie(603, "Матрица", "The Matrix", "1999-03-30", "/abc123.jpg"),
            "{\"media_type\":\"person\",\"id\":287,\"name\":\"Brad Pitt\",\"profile_path\":\"/x.jpg\"}",
            "{\"media_type\":\"tv\",\"id\":1396,\"name\":\"Во все тяжкие\",\"original_name\":\"Breaking Bad\",\"first_air_date\":\"2008-01-20\",\"poster_path\":\"/bb1.png\"}",
            "{\"media_type\":\"collection\",\"id\":5,\"name\":\"Сборник\"}"));

        var hits = await Provider(f).SearchAsync("q", CancellationToken.None);

        Assert.Equal(2, hits.Count);
        Assert.Equal(new ExternalTitleRef("tmdb", TitleKind.Movie, "603"), hits[0].Ref);
        Assert.Equal("Матрица", hits[0].Name);
        Assert.Equal("The Matrix", hits[0].OriginalName);
        Assert.Equal(1999, hits[0].Year);
        Assert.Equal("abc123.jpg", hits[0].PosterFile);
        Assert.Equal(new ExternalTitleRef("tmdb", TitleKind.Series, "1396"), hits[1].Ref);
        Assert.Equal("Во все тяжкие", hits[1].Name);
        Assert.Equal("Breaking Bad", hits[1].OriginalName);
        Assert.Equal(2008, hits[1].Year);
        Assert.Equal("bb1.png", hits[1].PosterFile);
    }

    [Fact]
    public async Task AC3_Search_MoreThan20Results_ReturnsFirst20InTmdbOrder()
    {
        await using var f = NewFactory();
        Respond(f, SearchJson(Enumerable.Range(1, 25).Select(i => SearchMovie(i, "Фильм " + i)).ToArray()));

        var hits = await Provider(f).SearchAsync("q", CancellationToken.None);

        Assert.Equal(20, hits.Count);
        Assert.Equal(Enumerable.Range(1, 20).Select(i => i.ToString()), hits.Select(h => h.Ref.ExternalId));
    }

    [Fact]
    public async Task AC3_Search_Exactly20Results_AllReturned_And_EmptyResultsGiveEmptyList()
    {
        await using var f = NewFactory();
        Respond(f, SearchJson(Enumerable.Range(1, 20).Select(i => SearchMovie(i, "Фильм " + i)).ToArray()));
        Assert.Equal(20, (await Provider(f).SearchAsync("q", CancellationToken.None)).Count);

        Respond(f, SearchJson());
        Assert.Empty(await Provider(f).SearchAsync("q", CancellationToken.None));
    }

    [Fact]
    public async Task AC3_Search_PersonsDoNotCountTowardTheLimit()
    {
        await using var f = NewFactory();
        var persons = Enumerable.Range(1, 5).Select(i => $"{{\"media_type\":\"person\",\"id\":{i},\"name\":\"P{i}\"}}");
        var movies = Enumerable.Range(1, 22).Select(i => SearchMovie(i, "Фильм " + i));
        Respond(f, SearchJson(persons.Concat(movies).ToArray()));

        var hits = await Provider(f).SearchAsync("q", CancellationToken.None);

        Assert.Equal(20, hits.Count);
        Assert.All(hits, h => Assert.Equal(TitleKind.Movie, h.Ref.Kind));
        Assert.Equal("1", hits[0].Ref.ExternalId);
    }

    [Fact]
    public async Task AC3_Search_TitleFallbacksYearAndPosterNullable()
    {
        await using var f = NewFactory();
        Respond(f, SearchJson(
            "{\"media_type\":\"movie\",\"id\":1,\"title\":\"\",\"original_title\":\"Orig\"}",
            "{\"media_type\":\"movie\",\"id\":2,\"title\":\"  \",\"original_title\":\"\"}",
            "{\"media_type\":\"tv\",\"id\":3,\"name\":\"\",\"original_name\":\"Оригинал\",\"first_air_date\":\"\",\"poster_path\":null}"));

        var hits = await Provider(f).SearchAsync("q", CancellationToken.None);

        Assert.Equal(3, hits.Count);
        Assert.Equal("Orig", hits[0].Name);
        Assert.Null(hits[0].Year);
        Assert.Null(hits[0].PosterFile);
        Assert.Equal("Без названия", hits[1].Name);
        Assert.Null(hits[1].OriginalName);
        Assert.Equal("Оригинал", hits[2].Name);
        Assert.Null(hits[2].Year);
        Assert.Null(hits[2].PosterFile);
    }

    [Fact]
    public async Task AC3_GetMovie_MapsAllFields()
    {
        var m = await GetMovieAsync(MovieJson(genres: "[{\"id\":1,\"name\":\"Боевик\"},{\"id\":2,\"name\":\"\"},{\"id\":3,\"name\":\"Фантастика\"}]",
            overview: "\"  Программист Нео.  \""));

        Assert.Equal(new ExternalTitleRef("tmdb", TitleKind.Movie, "603"), m.Ref);
        Assert.Equal("Матрица", m.Name);
        Assert.Equal("The Matrix", m.OriginalName);
        Assert.Equal(1999, m.Year);
        Assert.Equal(["Боевик", "Фантастика"], m.Genres);
        Assert.Equal(136, m.RuntimeMinutes);
        Assert.Null(m.EpisodeRuntimeMinutes);
        Assert.Null(m.SeasonCount);
        Assert.Equal("Программист Нео.", m.Overview);
        Assert.Equal("abc123.jpg", m.PosterFile);
        Assert.Equal("tt0133093", m.ImdbId);
    }

    [Fact]
    public async Task AC3_GetSeries_MapsAllFieldsAndUsesExternalIdsImdb()
    {
        var m = await GetSeriesAsync(TvJson());

        Assert.Equal(new ExternalTitleRef("tmdb", TitleKind.Series, "1396"), m.Ref);
        Assert.Equal("Во все тяжкие", m.Name);
        Assert.Equal("Breaking Bad", m.OriginalName);
        Assert.Equal(2008, m.Year);
        Assert.Null(m.RuntimeMinutes);
        Assert.Equal(47, m.EpisodeRuntimeMinutes);
        Assert.Equal(5, m.SeasonCount);
        Assert.Equal("tt0903747", m.ImdbId);
        Assert.Equal("bb1.png", m.PosterFile);
    }

    [Fact]
    public async Task AC3_GetMovie_ImdbComesFromImdbIdNotFromExternalIds()
    {
        var m = await GetMovieAsync(MovieJson(imdb: "\"tt0133093\""));

        Assert.Equal("tt0133093", m.ImdbId); // external_ids в фикстуре содержит другой id: tt9999999
    }

    [Theory]
    [InlineData("\"1999-03-30\"", 1999)]
    [InlineData("\"2008-12-31\"", 2008)]
    [InlineData("\"\"", null)]
    [InlineData("null", null)]
    [InlineData("\"1999\"", null)]
    [InlineData("\"1999-3-30\"", null)]
    [InlineData("\"19990330\"", null)]
    [InlineData("\"abcd-01-01\"", null)]
    [InlineData("\"30-03-1999\"", null)]
    public async Task AC3_Year_OnlyFromYyyyMmDdDate(string dateJson, int? expected)
    {
        var date = dateJson == "null" ? null : JsonSerializer.Deserialize<string>(dateJson);
        var movie = await GetMovieAsync(MovieJson(date: date));
        var series = await GetSeriesAsync(TvJson(date: date));

        Assert.Equal(expected, movie.Year);
        Assert.Equal(expected, series.Year);
    }

    [Theory]
    [InlineData("136", 136)]
    [InlineData("1", 1)]
    [InlineData("0", null)]
    [InlineData("-5", null)]
    [InlineData("null", null)]
    public async Task AC3_MovieRuntime_PositiveOrNull(string runtime, int? expected)
    {
        var m = await GetMovieAsync(MovieJson(runtime: runtime));

        Assert.Equal(expected, m.RuntimeMinutes);
    }

    [Theory]
    [InlineData("[47]", null, 47)]
    [InlineData("[0,45,50]", null, 45)]
    [InlineData("[-3,0,30]", "{\"runtime\":99}", 30)]
    [InlineData("[]", "{\"runtime\":42}", 42)]
    [InlineData("[0]", "{\"runtime\":42}", 42)]
    [InlineData("[45]", "{\"runtime\":42}", 45)]
    [InlineData("[]", "{\"runtime\":0}", null)]
    [InlineData("[]", "{\"runtime\":null}", null)]
    [InlineData("[]", "{}", null)]
    [InlineData("[]", null, null)]
    [InlineData("[0]", null, null)]
    public async Task AC3_SeriesEpisodeRuntime_FirstPositiveThenLastEpisodeThenNull(string episodeRuntime, string? last, int? expected)
    {
        var m = await GetSeriesAsync(TvJson(episodeRuntime: episodeRuntime, last: last));

        Assert.Equal(expected, m.EpisodeRuntimeMinutes);
    }

    [Theory]
    [InlineData("5", 5)]
    [InlineData("1", 1)]
    [InlineData("0", null)]
    [InlineData("null", null)]
    public async Task AC3_SeasonCount_PositiveOrNull(string seasons, int? expected)
    {
        var m = await GetSeriesAsync(TvJson(seasons: seasons));

        Assert.Equal(expected, m.SeasonCount);
    }

    [Fact]
    public async Task AC3_Series_TitleFromNameFallbackToOriginalNameThenPlaceholder()
    {
        var fallback = await GetSeriesAsync(TvJson(name: "", original: "Orig Name"));
        var none = await GetSeriesAsync(TvJson(name: "   ", original: ""));

        Assert.Equal("Orig Name", fallback.Name);
        Assert.Equal("Без названия", none.Name);
        Assert.Null(none.OriginalName);
    }

    [Fact]
    public async Task AC3_Movie_TitleFallbackAndEmptyOriginalIsNull()
    {
        var fallback = await GetMovieAsync(MovieJson(title: "", original: "Orig"));
        var none = await GetMovieAsync(MovieJson(title: "", original: ""));
        var emptyOriginal = await GetMovieAsync(MovieJson(title: "Название", original: ""));

        Assert.Equal("Orig", fallback.Name);
        Assert.Equal("Без названия", none.Name);
        Assert.Null(none.OriginalName);
        Assert.Equal("Название", emptyOriginal.Name);
        Assert.Null(emptyOriginal.OriginalName);
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"   \"")]
    [InlineData("null")]
    public async Task AC3_EmptyOverview_IsNullAndNoEnglishFallback(string overview)
    {
        var m = await GetMovieAsync(MovieJson(overview: overview));

        Assert.Null(m.Overview);
    }

    [Fact]
    public async Task AC3_Genres_AbsentOrEmpty_GivesEmptyList()
    {
        var m = await GetMovieAsync("{\"id\":603,\"title\":\"T\",\"original_title\":\"T\"}");

        Assert.Empty(m.Genres);
        Assert.Null(m.RuntimeMinutes);
        Assert.Null(m.Overview);
        Assert.Null(m.PosterFile);
        Assert.Null(m.ImdbId);
        Assert.Null(m.Year);
    }

    [Theory]
    [InlineData("tt0133093", "tt0133093")]
    [InlineData("tt1234567", "tt1234567")]
    [InlineData("tt1234567890", "tt1234567890")]
    [InlineData("tt123456", null)]
    [InlineData("tt12345678901", null)]
    [InlineData("TT0133093", null)]
    [InlineData("0133093", null)]
    [InlineData("tt013309x", null)]
    [InlineData("", null)]
    [InlineData(" tt0133093", null)]
    public async Task AC3_ImdbId_OnlyWhenMatchesPattern(string imdb, string? expected)
    {
        var movie = await GetMovieAsync(MovieJson(imdb: JsonSerializer.Serialize(imdb)));
        var series = await GetSeriesAsync(TvJson(imdb: JsonSerializer.Serialize(imdb)));

        Assert.Equal(expected, movie.ImdbId);
        Assert.Equal(expected, series.ImdbId);
    }

    [Fact]
    public async Task AC3_ImdbId_NullJson_IsNull()
    {
        Assert.Null((await GetMovieAsync(MovieJson(imdb: null))).ImdbId);
        Assert.Null((await GetSeriesAsync(TvJson(imdb: null))).ImdbId);
    }

    [Theory]
    [InlineData("/abc123.jpg", "abc123.jpg")]
    [InlineData("/ABC.png", "ABC.png")]
    [InlineData("/a.jpg", "a.jpg")]
    [InlineData("/Zz09.png", "Zz09.png")]
    [InlineData("abc.jpg", null)]
    [InlineData("/abc.gif", null)]
    [InlineData("/abc.jpeg", null)]
    [InlineData("/a/b.jpg", null)]
    [InlineData("/ab c.jpg", null)]
    [InlineData("/ab-c.jpg", null)]
    [InlineData("/.jpg", null)]
    [InlineData("/", null)]
    [InlineData("", null)]
    [InlineData("//abc.jpg", null)]
    [InlineData("/../abc.jpg", null)]
    public async Task AC3_PosterPath_OnlyValidNamesWithoutSlash(string path, string? expected)
    {
        var m = await GetMovieAsync(MovieJson(poster: JsonSerializer.Serialize(path)));

        Assert.Equal(expected, m.PosterFile);
    }

    [Fact]
    public async Task AC3_PosterPath_Length64Ok_Length65Null_NullJsonNull()
    {
        var ok = "/" + new string('a', 64) + ".jpg";
        var tooLong = "/" + new string('a', 65) + ".jpg";

        Assert.Equal(new string('a', 64) + ".jpg", (await GetMovieAsync(MovieJson(poster: JsonSerializer.Serialize(ok)))).PosterFile);
        Assert.Null((await GetMovieAsync(MovieJson(poster: JsonSerializer.Serialize(tooLong)))).PosterFile);
        Assert.Null((await GetMovieAsync(MovieJson(poster: null))).PosterFile);
    }

    [Fact]
    public async Task AC3_Find_MapsMovieResultAndTvResultByArrayKind()
    {
        await using var f = NewFactory();
        Respond(f, "{\"movie_results\":[{\"id\":603,\"title\":\"Матрица\",\"original_title\":\"The Matrix\",\"release_date\":\"1999-03-30\",\"poster_path\":\"/abc123.jpg\"}],\"tv_results\":[]}");
        var movie = await Provider(f).FindByImdbIdAsync("tt0133093", CancellationToken.None);

        Respond(f, "{\"movie_results\":[],\"tv_results\":[{\"id\":1396,\"name\":\"Во все тяжкие\",\"original_name\":\"Breaking Bad\",\"first_air_date\":\"2008-01-20\",\"poster_path\":\"/bb1.png\"}]}");
        var tv = await Provider(f).FindByImdbIdAsync("tt0903747", CancellationToken.None);

        Assert.NotNull(movie);
        Assert.Equal(new ExternalTitleRef("tmdb", TitleKind.Movie, "603"), movie.Ref);
        Assert.Equal("Матрица", movie.Name);
        Assert.Equal(1999, movie.Year);
        Assert.Equal("abc123.jpg", movie.PosterFile);
        Assert.NotNull(tv);
        Assert.Equal(new ExternalTitleRef("tmdb", TitleKind.Series, "1396"), tv.Ref);
        Assert.Equal("Во все тяжкие", tv.Name);
        Assert.Equal(2008, tv.Year);
    }

    // ---------------- AC-4: ошибки ----------------

    [Fact]
    public async Task AC4_Find_BothMovieAndTvResults_FirstMovieResultWins()
    {
        await using var f = NewFactory();
        Respond(f, "{\"movie_results\":[{\"id\":10,\"title\":\"Первый\"},{\"id\":11,\"title\":\"Второй\"}],\"tv_results\":[{\"id\":20,\"name\":\"Сериал\"}]}");

        var hit = await Provider(f).FindByImdbIdAsync("tt0000001", CancellationToken.None);

        Assert.NotNull(hit);
        Assert.Equal(new ExternalTitleRef("tmdb", TitleKind.Movie, "10"), hit.Ref);
    }

    [Fact]
    public async Task AC4_Find_NoResults_ReturnsNullWithoutException()
    {
        await using var f = NewFactory();
        Respond(f, "{\"movie_results\":[],\"tv_results\":[],\"person_results\":[{\"id\":1}]}");

        Assert.Null(await Provider(f).FindByImdbIdAsync("tt0000001", CancellationToken.None));
    }

    [Theory]
    [InlineData(TitleKind.Movie)]
    [InlineData(TitleKind.Series)]
    public async Task AC4_Get_Http404_ReturnsNull(TitleKind kind)
    {
        await using var f = NewFactory();
        f.Tmdb.Responder = _ => FakeHttpHandler.Json(HttpStatusCode.NotFound, "{\"status_code\":34}");

        Assert.Null(await Provider(f).GetAsync(kind, "999999", CancellationToken.None));
    }

    [Theory]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(429)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(400)]
    public async Task AC4_AnyOtherNon2xxStatus_ThrowsProviderExceptionAndLogsWarningWithOperationAndStatus(int status)
    {
        foreach (var (operation, call) in Calls())
        {
            await using var f = NewFactory();
            f.Tmdb.Responder = _ => FakeHttpHandler.Json((HttpStatusCode)status, "{}");

            await Assert.ThrowsAsync<TitleProviderException>(() => call(Provider(f)));

            var warning = Assert.Single(f.Logs.Entries, e => e.Message.StartsWith("TMDB request failed", StringComparison.Ordinal));
            Assert.Equal(LogLevel.Warning, warning.Level);
            Assert.Equal($"TMDB request failed: {operation} {status}", warning.Message.Split(" | ")[0]);
            AssertNoSecrets(f);
        }
    }

    private static IEnumerable<(string Operation, Func<ITitleMetadataProvider, Task> Call)> Calls() =>
    [
        ("search", p => p.SearchAsync("матрица секретный запрос", CancellationToken.None)),
        ("movie", p => p.GetAsync(TitleKind.Movie, "603", CancellationToken.None)),
        ("tv", p => p.GetAsync(TitleKind.Series, "1396", CancellationToken.None)),
        ("find", p => p.FindByImdbIdAsync("tt0133093", CancellationToken.None)),
    ];

    private static void AssertNoSecrets(MovieNightFactory f)
    {
        Assert.DoesNotContain(f.Logs.Entries, e => e.FullText.Contains("secretpart", StringComparison.Ordinal));
        Assert.DoesNotContain(f.Logs.Entries, e => e.FullText.Contains("секретный запрос", StringComparison.Ordinal));
        Assert.DoesNotContain(f.Logs.Entries, e => e.FullText.Contains("tt0133093", StringComparison.Ordinal) && e.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task AC4_Search_And_Find_Http404_ThrowProviderException()
    {
        await using var f = NewFactory();
        f.Tmdb.Responder = _ => FakeHttpHandler.Json(HttpStatusCode.NotFound, "{}");

        await Assert.ThrowsAsync<TitleProviderException>(() => Provider(f).SearchAsync("q", CancellationToken.None));
        await Assert.ThrowsAsync<TitleProviderException>(() => Provider(f).FindByImdbIdAsync("tt0133093", CancellationToken.None));
    }

    [Fact]
    public async Task AC4_NetworkError_ThrowsProviderExceptionAndLogsExceptionTypeName()
    {
        foreach (var (operation, call) in Calls())
        {
            await using var f = NewFactory();
            f.Tmdb.Responder = _ => throw new HttpRequestException("connection refused: secretpart");

            var ex = await Assert.ThrowsAsync<TitleProviderException>(() => call(Provider(f)));

            Assert.DoesNotContain("secretpart", ex.Message, StringComparison.Ordinal);
            var warning = Assert.Single(f.Logs.Entries, e => e.Message.StartsWith("TMDB request failed", StringComparison.Ordinal));
            Assert.Equal($"TMDB request failed: {operation} HttpRequestException", warning.Message.Split(" | ")[0]);
            Assert.Equal(LogLevel.Warning, warning.Level);
            AssertNoSecrets(f);
        }
    }

    [Fact]
    public async Task AC4_Timeout_ThrowsProviderExceptionAndLogsExceptionTypeName()
    {
        await using var f = NewFactory();
        f.Tmdb.Responder = _ => throw new TaskCanceledException("timeout", new TimeoutException());

        await Assert.ThrowsAsync<TitleProviderException>(() => Provider(f).SearchAsync("q", CancellationToken.None));

        var warning = Assert.Single(f.Logs.Entries, e => e.Message.StartsWith("TMDB request failed", StringComparison.Ordinal));
        Assert.Equal("TMDB request failed: search TaskCanceledException", warning.Message.Split(" | ")[0]);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("")]
    [InlineData("{\"results\": [")]
    public async Task AC4_MalformedJson_ThrowsProviderExceptionAndLogsWarning(string body)
    {
        foreach (var (operation, call) in Calls())
        {
            await using var f = NewFactory();
            f.Tmdb.Responder = _ => FakeHttpHandler.Json(HttpStatusCode.OK, body);

            await Assert.ThrowsAsync<TitleProviderException>(() => call(Provider(f)));

            var warning = Assert.Single(f.Logs.Entries, e => e.Message.StartsWith("TMDB request failed", StringComparison.Ordinal));
            Assert.StartsWith($"TMDB request failed: {operation} ", warning.Message.Split(" | ")[0], StringComparison.Ordinal);
            AssertNoSecrets(f);
        }
    }

    [Fact]
    public async Task AC4_ProviderException_MessageDoesNotContainTokenQueryOrUrl()
    {
        await using var f = NewFactory();
        f.Tmdb.Responder = _ => FakeHttpHandler.Json(HttpStatusCode.InternalServerError, "{}");

        var ex = await Assert.ThrowsAsync<TitleProviderException>(() => Provider(f).SearchAsync("zzzquery", CancellationToken.None));

        Assert.DoesNotContain("secretpart", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("zzzquery", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("themoviedb", ex.Message, StringComparison.Ordinal);
    }

    // ---------------- AC-4: постеры ----------------

    [Fact]
    public async Task AC4_Poster_Http404_ReturnsNull()
    {
        await using var f = NewFactory();
        f.TmdbImages.Responder = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        Assert.Null(await Provider(f).GetPosterAsync("w154", "abc.jpg", CancellationToken.None));
    }

    [Theory]
    [InlineData(500)]
    [InlineData(403)]
    [InlineData(429)]
    public async Task AC4_Poster_OtherStatus_ThrowsAndLogsPosterOperation(int status)
    {
        await using var f = NewFactory();
        f.TmdbImages.Responder = _ => new HttpResponseMessage((HttpStatusCode)status);

        await Assert.ThrowsAsync<TitleProviderException>(() => Provider(f).GetPosterAsync("w154", "abc.jpg", CancellationToken.None));

        var warning = Assert.Single(f.Logs.Entries, e => e.Message.StartsWith("TMDB request failed", StringComparison.Ordinal));
        Assert.Equal($"TMDB request failed: poster {status}", warning.Message.Split(" | ")[0]);
    }

    [Fact]
    public async Task AC4_Poster_NetworkError_ThrowsProviderException()
    {
        await using var f = NewFactory();
        f.TmdbImages.Responder = _ => throw new HttpRequestException("down");

        await Assert.ThrowsAsync<TitleProviderException>(() => Provider(f).GetPosterAsync("w154", "abc.jpg", CancellationToken.None));

        var warning = Assert.Single(f.Logs.Entries, e => e.Message.StartsWith("TMDB request failed", StringComparison.Ordinal));
        Assert.Equal("TMDB request failed: poster HttpRequestException", warning.Message.Split(" | ")[0]);
    }

    [Fact]
    public async Task AC4_Poster_Over2MegabytesThrows_Exactly2MegabytesIsAccepted()
    {
        await using var f = NewFactory();
        const int limit = 2 * 1024 * 1024;
        f.TmdbImages.Responder = _ => FakeHttpHandler.Bytes(HttpStatusCode.OK, new byte[limit + 1], "image/jpeg");
        await Assert.ThrowsAsync<TitleProviderException>(() => Provider(f).GetPosterAsync("w342", "big.jpg", CancellationToken.None));

        f.TmdbImages.Responder = _ => FakeHttpHandler.Bytes(HttpStatusCode.OK, new byte[limit], "image/jpeg");
        var ok = await Provider(f).GetPosterAsync("w342", "big.jpg", CancellationToken.None);

        Assert.NotNull(ok);
        Assert.Equal(limit, ok.Data.Length);
    }

    [Theory]
    [InlineData("image/gif")]
    [InlineData("text/html")]
    [InlineData("application/octet-stream")]
    [InlineData("image/svg+xml")]
    public async Task AC4_Poster_ForeignContentType_Throws(string contentType)
    {
        await using var f = NewFactory();
        f.TmdbImages.Responder = _ => FakeHttpHandler.Bytes(HttpStatusCode.OK, Samples.Png(), contentType);

        await Assert.ThrowsAsync<TitleProviderException>(() => Provider(f).GetPosterAsync("w154", "abc.jpg", CancellationToken.None));
    }

    [Fact]
    public async Task AC4_Poster_MissingContentType_Throws()
    {
        await using var f = NewFactory();
        f.TmdbImages.Responder = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Samples.Png()) };

        await Assert.ThrowsAsync<TitleProviderException>(() => Provider(f).GetPosterAsync("w154", "abc.jpg", CancellationToken.None));
    }
}
