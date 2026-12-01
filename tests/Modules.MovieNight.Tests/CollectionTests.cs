using System.Net;
using System.Text.Json;
using Bot.Platform.Tests.Helpers;
using Modules.MovieNight.Application;
using Modules.MovieNight.Domain;
using Modules.MovieNight.Tests.Helpers;

namespace Modules.MovieNight.Tests;

// TEST-5 (012): AC-15..AC-18 — коллекция
public class CollectionTests
{
    private const string TitleNotFound = "Фильм или сериал не найден.";
    private const string EntryNotFound = "Этого тайтла нет в вашей коллекции.";
    private const string LimitTitle = "В коллекции может быть не больше 1000 фильмов и сериалов.";
    private static readonly DateTimeOffset T0 = TestInitData.DefaultNow;

    private static async Task<string> TitleIdAsync(MovieNightFactory f, TitleMetadata m) =>
        (await f.OpenTmdbAsync(99, m)).GetProperty("id").GetString()!;

    // ---------------- AC-15 ----------------

    [Fact]
    public async Task AC15_AddNewTitle_Returns200AddedTrueWithItemAndClockTime()
    {
        await using var f = new MovieNightFactory();
        var id = await TitleIdAsync(f, Samples.Matrix());
        f.Clock.UtcNow = T0.AddMinutes(7);

        var response = await f.AddToCollectionRawAsync(1, id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiCall.JsonAsync(response);
        Assert.True(body.GetProperty("added").GetBoolean());
        var item = body.GetProperty("item");
        Assert.Equal(id, item.GetProperty("titleId").GetString());
        Assert.Equal("movie", item.GetProperty("kind").GetString());
        Assert.Equal("Матрица", item.GetProperty("title").GetString());
        Assert.Equal(1999, item.GetProperty("year").GetInt32());
        Assert.Equal("abc123.jpg", item.GetProperty("posterFile").GetString());
        Assert.Equal(T0.AddMinutes(7), item.GetProperty("addedAt").GetDateTimeOffset());
        Assert.Equal(1, f.CollectionCount(1));
    }

    [Fact]
    public async Task AC15_TitleNotInCatalog_Returns404TitleNotFound()
    {
        await using var f = new MovieNightFactory();

        var response = await f.AddToCollectionRawAsync(1, Guid.NewGuid().ToString());

        await MovieNightFactory.AssertGroupProblemAsync(response, 404, "movienight_title_not_found", TitleNotFound);
        Assert.Equal(0, f.CollectionCount(1));
        Assert.Equal(0, f.Provider.TotalCalls); // добавление в коллекцию не ходит в TMDB
    }

    [Fact]
    public async Task AC15_AlreadyInCollection_Returns200AddedFalseWithOriginalAddedAt()
    {
        await using var f = new MovieNightFactory();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());
        f.Clock.Advance(TimeSpan.FromHours(5));

        var response = await f.AddToCollectionRawAsync(1, id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiCall.JsonAsync(response);
        Assert.False(body.GetProperty("added").GetBoolean());
        Assert.Equal(id, body.GetProperty("item").GetProperty("titleId").GetString());
        Assert.Equal(T0, body.GetProperty("item").GetProperty("addedAt").GetDateTimeOffset());
        Assert.Equal(1, f.CollectionCount(1));
    }

    [Fact]
    public async Task AC15_OtherUsersHaveIndependentEntriesForSameTitle()
    {
        await using var f = new MovieNightFactory();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());

        var second = await ApiCall.JsonAsync(await f.AddToCollectionRawAsync(2, id));

        Assert.True(second.GetProperty("added").GetBoolean());
        Assert.Equal(1, f.CollectionCount(1));
        Assert.Equal(1, f.CollectionCount(2));
    }

    [Fact]
    public async Task AC15_Limit_At999TheThousandthIsAdded_At1000Returns409()
    {
        await using var f = new MovieNightFactory();
        await f.SeedCollectionAsync(1, CatalogRules.MaxCollectionSize - 1);
        var thousandth = await TitleIdAsync(f, Samples.Matrix());
        var extra = await TitleIdAsync(f, Samples.Breaking());

        var ok = await f.AddToCollectionRawAsync(1, thousandth);
        var over = await f.AddToCollectionRawAsync(1, extra);

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.True((await ApiCall.JsonAsync(ok)).GetProperty("added").GetBoolean());
        await MovieNightFactory.AssertGroupProblemAsync(over, 409, "movienight_collection_limit", LimitTitle);
        Assert.Equal(1000, f.CollectionCount(1));
        // у другого пользователя лимит свой
        Assert.Equal(HttpStatusCode.OK, (await f.AddToCollectionRawAsync(2, extra)).StatusCode);
    }

    [Fact]
    public async Task AC15_AtLimit_OrderOfChecks_UnknownTitle404_AlreadyInCollection200_NewTitle409()
    {
        await using var f = new MovieNightFactory();
        var seeded = await f.SeedCollectionAsync(1, CatalogRules.MaxCollectionSize);
        var fresh = await TitleIdAsync(f, Samples.Matrix());

        var unknown = await f.AddToCollectionRawAsync(1, Guid.NewGuid().ToString());
        var existing = await f.AddToCollectionRawAsync(1, seeded[0].ToString());
        var over = await f.AddToCollectionRawAsync(1, fresh);

        await ApiCall.AssertProblemAsync(unknown, 404, "movienight_title_not_found");
        Assert.Equal(HttpStatusCode.OK, existing.StatusCode);
        Assert.False((await ApiCall.JsonAsync(existing)).GetProperty("added").GetBoolean());
        await ApiCall.AssertProblemAsync(over, 409, "movienight_collection_limit");
        Assert.Equal(1000, f.CollectionCount(1));
    }

    [Fact]
    public async Task AC15_DoubleAddSameTitleSameUserAtSameTime_OneEntryExactlyOneAddedTrue()
    {
        await using var f = new MovieNightFactory();
        var id = await TitleIdAsync(f, Samples.Matrix());
        var both = new Rendezvous(2);
        f.Store.Before = m => m == "AddEntryAsync" ? both.ArriveAsync() : Task.CompletedTask;

        var responses = await Task.WhenAll(f.AddToCollectionRawAsync(1, id), f.AddToCollectionRawAsync(1, id));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.True(both.Complete, "оба запроса должны были войти в AddEntryAsync одновременно");
        var added = new List<bool>();
        foreach (var r in responses) added.Add((await ApiCall.JsonAsync(r)).GetProperty("added").GetBoolean());
        Assert.Equal(1, added.Count(a => a));
        Assert.Equal(1, f.CollectionCount(1));
    }

    [Fact]
    public async Task AC15_CheckThenActRace_BothPassedPreCheckBeforeAnyWrite_StillOneEntry()
    {
        await using var f = new MovieNightFactory();
        var id = await TitleIdAsync(f, Samples.Matrix());
        // Любые чтения хранилища (проверки перед записью) завершаются у обоих запросов до первой записи.
        var reads = new Rendezvous(2);
        f.Store.Before = m => m is "FindEntryAsync" or "FindAsync" ? reads.ArriveAsync() : Task.CompletedTask;

        var responses = await Task.WhenAll(f.AddToCollectionRawAsync(1, id), f.AddToCollectionRawAsync(1, id));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var added = new List<bool>();
        foreach (var r in responses) added.Add((await ApiCall.JsonAsync(r)).GetProperty("added").GetBoolean());
        Assert.Equal(1, added.Count(a => a));
        Assert.Equal(1, f.CollectionCount(1));
    }

    [Fact]
    public async Task AC15_ConcurrentAddOfSameTitleByTwoUsers_BothAdded()
    {
        await using var f = new MovieNightFactory();
        var id = await TitleIdAsync(f, Samples.Matrix());
        var both = new Rendezvous(2);
        f.Store.Before = m => m == "AddEntryAsync" ? both.ArriveAsync() : Task.CompletedTask;

        var responses = await Task.WhenAll(f.AddToCollectionRawAsync(1, id), f.AddToCollectionRawAsync(2, id));

        Assert.True(both.Complete);
        foreach (var r in responses) Assert.True((await ApiCall.JsonAsync(r)).GetProperty("added").GetBoolean());
        Assert.Equal(1, f.CollectionCount(1));
        Assert.Equal(1, f.CollectionCount(2));
    }

    [Fact]
    public async Task AC15_ConcurrentAddsOfDifferentTitlesAtLimitBoundary_TotalNeverExceeds1000()
    {
        await using var f = new MovieNightFactory();
        await f.SeedCollectionAsync(1, CatalogRules.MaxCollectionSize - 1);
        var a = await TitleIdAsync(f, Samples.Matrix());
        var b = await TitleIdAsync(f, Samples.Breaking());
        var both = new Rendezvous(2);
        f.Store.Before = m => m == "AddEntryAsync" ? both.ArriveAsync() : Task.CompletedTask;

        var responses = await Task.WhenAll(f.AddToCollectionRawAsync(1, a), f.AddToCollectionRawAsync(1, b));

        Assert.True(both.Complete);
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        var rejected = Assert.Single(responses, r => r.StatusCode != HttpStatusCode.OK);
        await ApiCall.AssertProblemAsync(rejected, 409, "movienight_collection_limit");
        Assert.Equal(1000, f.CollectionCount(1));
    }

    [Fact]
    public async Task AC15_BadRouteAndAuth_InvalidGuid404NotFound_NoAuth401()
    {
        await using var f = new MovieNightFactory();

        await ApiCall.AssertProblemAsync(await f.AddToCollectionRawAsync(1, "not-a-guid"), 404, "not_found");
        await ApiCall.AssertProblemAsync(await f.AddToCollectionRawAsync(null, Guid.NewGuid().ToString()), 401, "auth_missing");
    }

    // ---------------- AC-16 ----------------

    [Fact]
    public async Task AC16_EmptyCollection_ReturnsEmptyArray()
    {
        await using var f = new MovieNightFactory();

        var response = await f.GetAsync(1, "/api/movienight/collection");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiCall.JsonAsync(response);
        Assert.Equal(JsonValueKind.Array, body.ValueKind);
        Assert.Equal(0, body.GetArrayLength());
    }

    [Fact]
    public async Task AC16_NewestFirst_ByAdditionOrder()
    {
        await using var f = new MovieNightFactory();
        await f.CollectAsync(1, Samples.Bare(TitleKind.Movie, 1, "Первый"));
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        await f.CollectAsync(1, Samples.Bare(TitleKind.Series, 2, "Второй"));
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        await f.CollectAsync(1, Samples.Bare(TitleKind.Movie, 3, "Третий"));

        var list = await f.CollectionAsync(1);

        Assert.Equal(["Третий", "Второй", "Первый"], MovieNightFactory.Names(list));
    }

    [Fact]
    public async Task AC16_SameClockTime_OrderStillDefinedBySequence()
    {
        await using var f = new MovieNightFactory(); // FakeClock не двигается: у всех записей одинаковый AddedAt
        foreach (var (id, name) in new[] { (1, "А"), (2, "Б"), (3, "В"), (4, "Г") })
        {
            await f.CollectAsync(1, Samples.Bare(TitleKind.Movie, id, name));
        }

        var list = await f.CollectionAsync(1);

        Assert.Equal(["Г", "В", "Б", "А"], MovieNightFactory.Names(list));
        Assert.Single(list.EnumerateArray().Select(e => e.GetProperty("addedAt").GetDateTimeOffset()).Distinct());
    }

    [Fact]
    public async Task AC16_ReturnsOnlyCurrentUsersItemsWithAllFields()
    {
        await using var f = new MovieNightFactory();
        f.Clock.UtcNow = T0.AddDays(1);
        await f.CollectAsync(1, Samples.Matrix());
        await f.CollectAsync(2, Samples.Breaking());

        var mine = await f.CollectionAsync(1);
        var theirs = await f.CollectionAsync(2);
        var nobody = await f.CollectionAsync(3);

        var item = Assert.Single(mine.EnumerateArray());
        Assert.Equal("Матрица", item.GetProperty("title").GetString());
        Assert.Equal("movie", item.GetProperty("kind").GetString());
        Assert.Equal(1999, item.GetProperty("year").GetInt32());
        Assert.Equal("abc123.jpg", item.GetProperty("posterFile").GetString());
        Assert.Equal(T0.AddDays(1), item.GetProperty("addedAt").GetDateTimeOffset());
        Assert.True(Guid.TryParse(item.GetProperty("titleId").GetString(), out _));
        Assert.Equal(["Во все тяжкие"], MovieNightFactory.Names(theirs));
        Assert.Equal(0, nobody.GetArrayLength());
    }

    [Fact]
    public async Task AC16_NullableFieldsAreNull()
    {
        await using var f = new MovieNightFactory();
        await f.CollectAsync(1, Samples.Bare(TitleKind.Series, 9, "Без данных"));

        var item = (await f.CollectionAsync(1))[0];

        Assert.Equal(JsonValueKind.Null, item.GetProperty("year").ValueKind);
        Assert.Equal(JsonValueKind.Null, item.GetProperty("posterFile").ValueKind);
    }

    [Fact]
    public async Task AC16_WithoutAuthorization_Returns401()
    {
        await using var f = new MovieNightFactory();

        await ApiCall.AssertProblemAsync(await f.GetAsync(null, "/api/movienight/collection"), 401, "auth_missing");
    }

    // ---------------- AC-17 ----------------

    [Fact]
    public async Task AC17_Delete_Returns204_TitleStaysInCatalog_RepeatReturns404EntryNotFound()
    {
        await using var f = new MovieNightFactory();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());

        var first = await f.RemoveFromCollectionRawAsync(1, id);
        var second = await f.RemoveFromCollectionRawAsync(1, id);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(0, f.CollectionCount(1));
        Assert.Equal(1, f.TitleCount());
        await MovieNightFactory.AssertGroupProblemAsync(second, 404, "movienight_entry_not_found", EntryNotFound);
        Assert.Equal(HttpStatusCode.OK, (await f.GetAsync(1, $"/api/movienight/catalog/titles/{id}")).StatusCode);
    }

    [Fact]
    public async Task AC17_NeverAdded_Returns404EntryNotFound_EvenForUnknownTitle()
    {
        await using var f = new MovieNightFactory();
        var id = await TitleIdAsync(f, Samples.Matrix());

        var known = await f.RemoveFromCollectionRawAsync(1, id);
        var unknown = await f.RemoveFromCollectionRawAsync(1, Guid.NewGuid().ToString());

        await MovieNightFactory.AssertGroupProblemAsync(known, 404, "movienight_entry_not_found", EntryNotFound);
        await MovieNightFactory.AssertGroupProblemAsync(unknown, 404, "movienight_entry_not_found", EntryNotFound);
    }

    [Fact]
    public async Task AC17_DeleteRemovesOnlyCurrentUsersEntry_OthersKeepTheirs()
    {
        await using var f = new MovieNightFactory();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());
        await f.AddToCollectionRawAsync(2, id);
        await f.AddToCollectionRawAsync(3, id);

        var response = await f.RemoveFromCollectionRawAsync(2, id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(1, f.CollectionCount(1));
        Assert.Equal(0, f.CollectionCount(2));
        Assert.Equal(1, f.CollectionCount(3));
        Assert.Equal(1, f.TitleCount());
    }

    [Fact]
    public async Task AC17_UserWithoutEntryCannotDeleteSomeoneElsesEntry()
    {
        await using var f = new MovieNightFactory();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());

        var response = await f.RemoveFromCollectionRawAsync(2, id);

        await ApiCall.AssertProblemAsync(response, 404, "movienight_entry_not_found");
        Assert.Equal(1, f.CollectionCount(1));
        Assert.Equal(1, (await f.CollectionAsync(1)).GetArrayLength());
    }

    [Fact]
    public async Task AC17_ReAddAfterDelete_NewEntryWithNewAddedAtOnTop()
    {
        await using var f = new MovieNightFactory();
        var (matrix, _) = await f.CollectAsync(1, Samples.Matrix());
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        await f.CollectAsync(1, Samples.Breaking());
        await f.RemoveFromCollectionRawAsync(1, matrix);
        f.Clock.Advance(TimeSpan.FromMinutes(1));

        var response = await f.AddToCollectionRawAsync(1, matrix);

        var body = await ApiCall.JsonAsync(response);
        Assert.True(body.GetProperty("added").GetBoolean());
        Assert.Equal(T0.AddMinutes(2), body.GetProperty("item").GetProperty("addedAt").GetDateTimeOffset());
        Assert.Equal(["Матрица", "Во все тяжкие"], MovieNightFactory.Names(await f.CollectionAsync(1)));
        Assert.Equal(2, f.CollectionCount(1));
    }

    [Fact]
    public async Task AC17_ConcurrentDeleteOfSameEntry_ExactlyOne204OneEntryNotFound()
    {
        await using var f = new MovieNightFactory();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());
        var both = new Rendezvous(2);
        f.Store.Before = m => m == "RemoveEntryAsync" ? both.ArriveAsync() : Task.CompletedTask;

        var responses = await Task.WhenAll(f.RemoveFromCollectionRawAsync(1, id), f.RemoveFromCollectionRawAsync(1, id));

        Assert.True(both.Complete);
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.NoContent));
        await ApiCall.AssertProblemAsync(Assert.Single(responses, r => r.StatusCode != HttpStatusCode.NoContent), 404, "movienight_entry_not_found");
        Assert.Equal(0, f.CollectionCount(1));
    }

    [Fact]
    public async Task AC17_BadRouteAndAuth()
    {
        await using var f = new MovieNightFactory();

        await ApiCall.AssertProblemAsync(await f.RemoveFromCollectionRawAsync(1, "not-a-guid"), 404, "not_found");
        await ApiCall.AssertProblemAsync(await f.RemoveFromCollectionRawAsync(null, Guid.NewGuid().ToString()), 401, "auth_missing");
    }

    // ---------------- AC-18 ----------------

    [Fact]
    public async Task AC18_CollectionsAreIndependent_NoRouteTakesUserId()
    {
        await using var f = new MovieNightFactory();
        await f.CollectAsync(1, Samples.Matrix());
        await f.CollectAsync(2, Samples.Breaking());
        await f.CollectAsync(2, Samples.Bare(TitleKind.Movie, 5, "Только у Пети"));

        Assert.Equal(["Матрица"], MovieNightFactory.Names(await f.CollectionAsync(1)));
        Assert.Equal(["Только у Пети", "Во все тяжкие"], MovieNightFactory.Names(await f.CollectionAsync(2)));
        // Параметры пользователя в строке запроса и в путях игнорируются: пользователь — только из initData.
        var spoof = await f.GetAsync(1, "/api/movienight/collection?userId=2");
        Assert.Equal(["Матрица"], MovieNightFactory.Names(await ApiCall.JsonAsync(spoof)));
        await ApiCall.AssertProblemAsync(await f.GetAsync(1, "/api/movienight/collection/2"), 404, "not_found");
    }

    [Fact]
    public async Task AC18_AllCollectionRoutes_RequireValidInitData()
    {
        await using var f = new MovieNightFactory();
        var id = Guid.NewGuid();
        var tampered = ApiCall.Tma(TestInitData.FlipHash(TestInitData.For(1)));

        foreach (var (method, path) in new[]
                 {
                     (HttpMethod.Get, "/api/movienight/collection"),
                     (HttpMethod.Put, $"/api/movienight/collection/{id}"),
                     (HttpMethod.Delete, $"/api/movienight/collection/{id}"),
                     (HttpMethod.Get, "/api/movienight/catalog/search?query=x"),
                     (HttpMethod.Get, "/api/movienight/catalog/tmdb/movie/603"),
                     (HttpMethod.Get, $"/api/movienight/catalog/titles/{id}"),
                     (HttpMethod.Get, "/api/movienight/posters/w154/abc.jpg"),
                 })
        {
            await ApiCall.AssertProblemAsync(await f.SendAsync(method, path, null), 401, "auth_missing");
            await ApiCall.AssertProblemAsync(await f.SendAsync(method, path, null, authorization: tampered), 401, "auth_invalid");
        }

        Assert.Equal(0, f.Provider.TotalCalls);
    }
}
