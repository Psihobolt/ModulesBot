using System.Net;
using Bot.Platform.Tests.Helpers;
using Modules.MovieNight.Application;
using Modules.MovieNight.Tests.Helpers;

namespace Modules.MovieNight.Tests;

// TEST-5 (012): AC-19 — постеры
public class PosterTests
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5];
    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 9, 8, 7];

    /// <summary>Cache-Control: private, max-age=604800 — набор директив, порядок в заголовке не значим.</summary>
    private static void AssertCacheControl(HttpResponseMessage response)
    {
        var directives = string.Join(",", response.Headers.GetValues("Cache-Control")).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["max-age=604800", "private"], directives.Order(StringComparer.Ordinal));
    }

    private static Task<HttpResponseMessage> Poster(MovieNightFactory f, long? user, string size, string file) =>
        f.GetAsync(user, $"/api/movienight/posters/{size}/{file}");

    [Fact]
    public async Task AC19_NotCached_FetchedFromProviderStoredAndReturnedWithHeaders()
    {
        await using var f = new MovieNightFactory();
        f.Provider.Posters[("w154", "abc123.jpg")] = new PosterBytes("image/jpeg", Jpeg);

        var response = await Poster(f, 1, "w154", "abc123.jpg");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Jpeg, await response.Content.ReadAsByteArrayAsync());
        Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
        AssertCacheControl(response);
        Assert.True(response.Headers.CacheControl?.Private);
        Assert.Equal(TimeSpan.FromSeconds(604800), response.Headers.CacheControl?.MaxAge);
        Assert.Equal(1, f.Provider.PosterCalls);
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM movienight_posters WHERE Size = 'w154' AND File = 'abc123.jpg'"));
    }

    [Fact]
    public async Task AC19_Cached_ServedFromDbWithoutProviderCall_ForAnyUser()
    {
        await using var f = new MovieNightFactory();
        f.Provider.Posters[("w154", "abc123.jpg")] = new PosterBytes("image/jpeg", Jpeg);
        await Poster(f, 1, "w154", "abc123.jpg");
        f.Provider.Posters.Clear();

        var response = await Poster(f, 2, "w154", "abc123.jpg");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Jpeg, await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(1, f.Provider.PosterCalls);
        AssertCacheControl(response);
    }

    [Fact]
    public async Task AC19_PngFile_ReturnsImagePng()
    {
        await using var f = new MovieNightFactory();
        f.Provider.Posters[("w342", "bb1.png")] = new PosterBytes("image/png", PngBytes);

        var response = await Poster(f, 1, "w342", "bb1.png");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(PngBytes, await response.Content.ReadAsByteArrayAsync());
        // и из кэша тоже png
        var cached = await Poster(f, 1, "w342", "bb1.png");
        Assert.Equal("image/png", cached.Content.Headers.ContentType?.MediaType);
        Assert.Equal(PngBytes, await cached.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task AC19_SizesAreCachedSeparately()
    {
        await using var f = new MovieNightFactory();
        f.Provider.Posters[("w154", "abc.jpg")] = new PosterBytes("image/jpeg", Jpeg);
        f.Provider.Posters[("w342", "abc.jpg")] = new PosterBytes("image/jpeg", Samples.Png(200));

        var small = await (await Poster(f, 1, "w154", "abc.jpg")).Content.ReadAsByteArrayAsync();
        var big = await (await Poster(f, 1, "w342", "abc.jpg")).Content.ReadAsByteArrayAsync();

        Assert.Equal(Jpeg, small);
        Assert.Equal(200, big.Length);
        Assert.Equal(2, f.Scalar("SELECT COUNT(*) FROM movienight_posters"));
        Assert.Equal(2, f.Provider.PosterCalls);
    }

    [Fact]
    public async Task AC19_ProviderReturnsNull_Returns404PosterNotFound()
    {
        await using var f = new MovieNightFactory();

        var response = await Poster(f, 1, "w154", "missing.jpg");

        await MovieNightFactory.AssertGroupProblemAsync(response, 404, "movienight_poster_not_found", "Постер не найден.");
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_posters"));
    }

    [Fact]
    public async Task AC19_ProviderFails_Returns502AndNothingStored()
    {
        await using var f = new MovieNightFactory();
        f.Provider.PosterFailure = new TitleProviderException("boom");

        var response = await Poster(f, 1, "w154", "abc.jpg");

        await MovieNightFactory.AssertGroupProblemAsync(response, 502, "movienight_provider_unavailable", "TMDB сейчас недоступен. Попробуйте позже.");
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_posters"));
    }

    [Theory]
    [InlineData("w500", "abc.jpg")]
    [InlineData("original", "abc.jpg")]
    [InlineData("w15", "abc.jpg")]
    [InlineData("w154", "abc.gif")]
    [InlineData("w154", "abc.jpeg")]
    [InlineData("w154", "abc")]
    [InlineData("w154", "a-b.jpg")]
    [InlineData("w154", "a_b.png")]
    [InlineData("w154", ".jpg")]
    public async Task AC19_BadSizeOrFile_Returns404NotFoundFromRouting_ProviderNotCalled(string size, string file)
    {
        await using var f = new MovieNightFactory();

        var response = await Poster(f, 1, size, file);

        await ApiCall.AssertProblemAsync(response, 404, "not_found");
        Assert.Equal(0, f.Provider.PosterCalls);
    }

    [Fact]
    public async Task AC19_FileNameLength64Ok_65NotFound()
    {
        await using var f = new MovieNightFactory();
        var ok = new string('a', 64) + ".jpg";
        f.Provider.Posters[("w154", ok)] = new PosterBytes("image/jpeg", Jpeg);

        var good = await Poster(f, 1, "w154", ok);
        var bad = await Poster(f, 1, "w154", new string('a', 65) + ".jpg");

        Assert.Equal(HttpStatusCode.OK, good.StatusCode);
        await ApiCall.AssertProblemAsync(bad, 404, "not_found");
    }

    [Fact]
    public async Task AC19_PathTraversalAttempts_Return404WithoutProviderCall()
    {
        await using var f = new MovieNightFactory();

        foreach (var path in new[] { "/api/movienight/posters/w154/..%2Fabc.jpg", "/api/movienight/posters/w154/%2e%2e/abc.jpg", "/api/movienight/posters/..%2Fw154/abc.jpg" })
        {
            var response = await f.GetAsync(1, path);
            Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest, $"{path}: {response.StatusCode}");
        }

        Assert.Equal(0, f.Provider.PosterCalls);
    }

    [Fact]
    public async Task AC19_ConcurrentLoadsOfSamePoster_OneRowBothOk()
    {
        await using var f = new MovieNightFactory();
        f.Provider.Posters[("w154", "abc.jpg")] = new PosterBytes("image/jpeg", Jpeg);
        var fetched = new Rendezvous(2);
        f.Provider.BeforePoster = fetched.ArriveAsync;
        var writing = new Rendezvous(2);
        f.Store.Before = m => m == "PutPosterAsync" ? writing.ArriveAsync() : Task.CompletedTask;

        var responses = await Task.WhenAll(Poster(f, 1, "w154", "abc.jpg"), Poster(f, 2, "w154", "abc.jpg"));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.True(fetched.Complete, "оба запроса должны были дойти до провайдера");
        Assert.True(writing.Complete, "оба запроса должны были войти в PutPosterAsync");
        foreach (var r in responses) Assert.Equal(Jpeg, await r.Content.ReadAsByteArrayAsync());
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM movienight_posters"));
    }

    [Fact]
    public async Task AC19_CatalogDisabled_PostersStillWork_WithoutToken_AndWithoutAuthorizationToTmdbImages()
    {
        await using var f = new MovieNightFactory { TmdbAccessToken = null, RealTmdbProvider = true };
        f.TmdbImages.Responder = _ => FakeHttpHandler.Bytes(HttpStatusCode.OK, PngBytes, "image/png");

        var response = await Poster(f, 1, "w342", "bb1.png");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(PngBytes, await response.Content.ReadAsByteArrayAsync());
        var request = Assert.Single(f.TmdbImages.Requests);
        Assert.Equal("/t/p/w342/bb1.png", request.Uri.AbsolutePath);
        Assert.Null(request.Authorization);
        Assert.Empty(f.Tmdb.Requests);
        // а поиск при том же состоянии — 503
        await ApiCall.AssertProblemAsync(await f.SearchAsync(1, "матрица"), 503, "movienight_catalog_disabled");
    }

    [Fact]
    public async Task AC19_FakeProviderDisabled_PostersStillWork()
    {
        await using var f = new MovieNightFactory();
        f.Provider.IsEnabled = false;
        f.Provider.Posters[("w154", "abc.jpg")] = new PosterBytes("image/jpeg", Jpeg);

        var response = await Poster(f, 1, "w154", "abc.jpg");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AC19_RealProvider_PosterUpstream404_Returns404PosterNotFound_Upstream500_Returns502()
    {
        await using var f = new MovieNightFactory { RealTmdbProvider = true };
        f.TmdbImages.Responder = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
        var notFound = await Poster(f, 1, "w154", "gone.jpg");
        f.TmdbImages.Responder = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        var failed = await Poster(f, 1, "w154", "err.jpg");

        await ApiCall.AssertProblemAsync(notFound, 404, "movienight_poster_not_found");
        await ApiCall.AssertProblemAsync(failed, 502, "movienight_provider_unavailable");
    }
}
