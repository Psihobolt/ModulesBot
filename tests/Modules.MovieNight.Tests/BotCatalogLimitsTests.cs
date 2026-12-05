using System.Text;
using Bot.Platform.Tests.Helpers;
using Microsoft.Extensions.Logging;
using Modules.MovieNight.Domain;
using Modules.MovieNight.Tests.Helpers;
using static Modules.MovieNight.Tests.Helpers.BotDriver;
using static Modules.MovieNight.Tests.Helpers.CatalogBot;

namespace Modules.MovieNight.Tests;

// TEST-5 (013): AC-12, AC-14, групповой чат
public class BotCatalogLimitsTests
{
    private static readonly string Guid36 = Guid.NewGuid().ToString("D");

    // ---------------- AC-12 ----------------

    [Fact]
    public void AC12_CallbackDataBoundaries_FitInto64Bytes()
    {
        var rmok = Bot.Platform.Messaging.CallbackData.Create("movienight", "rmok", $"{Guid36}:{int.MaxValue}");
        var tt = Bot.Platform.Messaging.CallbackData.Create("movienight", "tt", $"series:{int.MaxValue}");

        Assert.Equal(63, Encoding.UTF8.GetByteCount(rmok));
        Assert.Equal(31, Encoding.UTF8.GetByteCount(tt));
    }

    [Fact]
    public async Task AC12_AllCatalogScreensWithMaxPage_EveryCallbackDataFitsAndIsNonEmpty()
    {
        await using var f = await NewAsync();
        f.Provider.OnSearch = _ => [Samples.Hit(Samples.Breaking(int.MaxValue, imdb: null))];
        f.Provider.Add(Samples.Breaking(int.MaxValue, imdb: null));
        var ids = await SeedOrderedAsync(f, 1, 25);
        var (movieId, _) = await f.CollectAsync(1, Samples.Matrix());
        var outsider = await CatalogIdAsync(f, 2, Samples.Breaking(1396));
        f.Sender.Clear();
        var max = int.MaxValue;

        var screens = new List<Bot.Platform.Messaging.OutgoingMessage>();
        screens.Add((await f.Cmd(1, "find", "x")).SendTo(1).Message);
        screens.Add((await f.Click(1, $"movienight:ti:{movieId}:{max}")).Edit.Message);            // карточка «в коллекции»
        screens.Add((await f.Click(2, $"movienight:ti:{movieId}:{max}")).Edit.Message);            // карточка «не в коллекции»
        screens.Add((await f.Click(1, $"movienight:rm:{movieId}:{max}")).Edit.Message);            // подтверждение
        screens.Add((await f.Click(1, "movienight:col:2")).Edit.Message);                          // список со средней страницей
        screens.Add((await f.Click(1, "movienight:col:1")).Edit.Message);
        screens.Add((await f.Click(1, $"movienight:col:{max}")).Edit.Message);
        screens.Add((await f.Click(1, $"movienight:ti:{outsider}:{max}")).Edit.Message);
        screens.Add((await f.Click(1, $"movienight:ti:{ids[0]}:{max}")).Edit.Message);
        screens.Add((await f.Click(1, "movienight:tt:series:" + max)).SendTo(1).Message);          // карточка из результата

        var callbacks = CallbackDatas([.. screens]);
        Assert.NotEmpty(callbacks);
        Assert.All(callbacks, d => Assert.InRange(Encoding.UTF8.GetByteCount(d), 1, 64));
        Assert.Contains(callbacks, d => d.StartsWith("movienight:rmok:", StringComparison.Ordinal)
            && Encoding.UTF8.GetByteCount(d) == 63);
        Assert.Contains(callbacks, d => d.StartsWith("movienight:add:", StringComparison.Ordinal));
        Assert.Contains(callbacks, d => d.StartsWith("movienight:tt:series:", StringComparison.Ordinal));
        Assert.Contains(callbacks, d => d.StartsWith("movienight:col:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AC12_ButtonsOfCollectionPageAndAddOnMaxPage_DoNotThrow()
    {
        await using var f = await NewAsync();
        var id = await CatalogIdAsync(f, 2, Samples.Matrix());
        f.Sender.Clear();

        var r = await f.Click(1, $"movienight:add:{id}:{int.MaxValue}");

        Assert.Equal(Added, r.AnswerText);
        Assert.Contains($"movienight:rm:{id}:{int.MaxValue}", CallbackDatas(r.Edit.Message));
    }

    // ---------------- AC-14 ----------------

    [Fact]
    public async Task AC14_TokenNotSet_SearchSaysNotConfiguredAndCollectionStillWorks()
    {
        await using var f = new MovieNightFactory { PublicUrl = "https://example.test/", TmdbAccessToken = null };
        await f.SeedDefaultsAsync(2);
        // тайтл уже в каталоге (был сохранён раньше) и в коллекции пользователя
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());
        f.Provider.IsEnabled = false;
        f.Sender.Clear();
        var warnings = f.Logs.Entries.Count(e => e.Level >= LogLevel.Warning);

        var search = await f.Cmd(1, "find", "матрица");
        var coll = await f.Cmd(1, "collection");
        var card = await f.Click(1, $"movienight:ti:{id}:1");
        var rm = await f.Click(1, $"movienight:rm:{id}:1");
        var rmok = await f.Click(1, $"movienight:rmok:{id}:1");
        var tt = await f.Click(1, "movienight:tt:series:1396");
        var add = await f.Click(2, $"movienight:add:{id}:1");

        Assert.Equal(CatalogDisabled, search.SendTo(1).Message.Text);
        Assert.Equal("Моя коллекция (1)", coll.SendTo(1).Message.Text);
        Assert.Contains("Матрица", card.Edit.Message.Text);
        Assert.Equal("Удалить «Матрица» из коллекции?", rm.Edit.Message.Text);
        Assert.Equal(Removed, rmok.AnswerText);
        Assert.Equal(CatalogDisabled, tt.AnswerText);
        Assert.True(tt.AnswerAlert);
        Assert.Equal(Added, add.AnswerText);
        Assert.Equal(warnings, f.Logs.Entries.Count(e => e.Level >= LogLevel.Warning));
    }

    [Fact]
    public async Task AC14_NoPublicUrl_CollectionHasNoOpenAppButtonOthersUnchanged()
    {
        await using var f = await NewAsync(publicUrl: null);
        var ids = await SeedOrderedAsync(f, 1, 11);
        f.Sender.Clear();

        var r = await f.Cmd(1, "collection");

        var rows = Rows(r.SendTo(1).Message);
        Assert.DoesNotContain(rows.SelectMany(x => x), b => b.Contains("web:", StringComparison.Ordinal));
        Assert.Equal(["Вперёд ▶|movienight:col:2"], rows[^2]);
        Assert.Equal([FindBtn], rows[^1]);
        Assert.Equal(12, rows.Length);
        Assert.Equal(11, ids.Count);
    }

    [Fact]
    public async Task AC14_NoBotUsername_CatalogFlowDoesNotNeedIt()
    {
        await using var f = await NewAsync(username: null);
        f.Provider.OnSearch = _ => [Samples.Hit(Samples.Matrix())];
        f.Provider.Add(Samples.Matrix());

        var results = await f.Cmd(1, "find", "матрица");
        var card = await f.Click(1, "movienight:tt:movie:603");
        var add = await f.Click(1, $"movienight:add:{IdOfCard(card.SendTo(1).Message)}:1");
        var list = await f.Cmd(1, "collection");

        Assert.Equal(Results(1), results.SendTo(1).Message.Text);
        Assert.Equal(Added, add.AnswerText);
        Assert.Equal("Моя коллекция (1)", list.SendTo(1).Message.Text);
    }

    // ---------------- групповой чат ----------------

    [Theory]
    [InlineData("/find матрица")]
    [InlineData("/find")]
    [InlineData("/collection")]
    public async Task AC12b_CommandFromGroupChat_NothingIsSentAndProviderNotCalled(string text)
    {
        await using var f = await NewAsync();
        f.Provider.OnSearch = _ => [Samples.Hit(Samples.Matrix())];

        var r = await f.Do(TestUpdates.Group(text, userId: 1));

        Assert.Empty(r.Journal);
        Assert.Equal(0, f.Provider.TotalCalls);
    }

    [Fact]
    public async Task AC12b_GroupChatMessage_DoesNotSatisfyPrivateSearchWaiting()
    {
        await using var f = await NewAsync();
        f.Provider.OnSearch = _ => [Samples.Hit(Samples.Matrix())];
        await f.Cmd(1, "find");

        var r = await f.Do(TestUpdates.Group("матрица", userId: 1));

        Assert.Empty(r.Journal);
        Assert.Equal(0, f.Provider.SearchCalls);
    }
}
