using Modules.MovieNight.Domain;
using Modules.MovieNight.Tests.Helpers;
using static Modules.MovieNight.Tests.Helpers.BotDriver;
using static Modules.MovieNight.Tests.Helpers.CatalogBot;

namespace Modules.MovieNight.Tests;

// TEST-4 (013): AC-8..AC-11 — коллекция, карточка из неё, добавление и удаление в боте
public class BotCollectionTests
{
    private static string Guid36() => Guid.NewGuid().ToString("D");

    private static int PagesOf(int n) => Math.Max(1, (n + 9) / 10);

    /// <summary>Ожидаемые кнопки списка коллекции из посева SeedOrderedAsync (новые сверху, по 10 на страницу).</summary>
    private static string[][] ExpectedRows(List<Guid> ids, int page, bool web = true)
    {
        var pages = PagesOf(ids.Count);
        var rows = new List<string[]>();
        foreach (var i in Enumerable.Range(0, ids.Count).Reverse().Skip((page - 1) * 10).Take(10))
            rows.Add([SeedRow(i, ids[i], page)]);
        if (pages > 1)
        {
            var nav = new List<string>();
            if (page > 1) nav.Add($"◀ Назад|movienight:col:{page - 1}");
            if (page < pages) nav.Add($"Вперёд ▶|movienight:col:{page + 1}");
            rows.Add([.. nav]);
        }

        rows.Add([FindBtn]);
        if (web) rows.Add([WebBtn]);
        return [.. rows];
    }

    // ---------------- AC-8 ----------------

    [Fact]
    public async Task AC8_CollectionCommandWhenEmpty_SendsNewMessageWithAddAndOpenAppButtons()
    {
        await using var f = await NewAsync();

        var r = await f.Cmd(1, "collection");

        Assert.Empty(r.Edits);
        var msg = r.SendTo(1).Message;
        Assert.Equal(EmptyCollection, msg.Text);
        Assert.False(msg.Html);
        Assert.Equal([[FindBtn], [WebBtn]], Rows(msg));
    }

    [Fact]
    public async Task AC8_EmptyWithoutPublicUrl_HasNoOpenAppButton()
    {
        await using var f = await NewAsync(publicUrl: null);

        var r = await f.Cmd(1, "collection");

        Assert.Equal([[FindBtn]], Rows(r.SendTo(1).Message));
    }

    [Fact]
    public async Task AC8_ListWithoutPublicUrl_HasNoOpenAppButtonOthersUnchanged()
    {
        await using var f = await NewAsync(publicUrl: null);
        var ids = await SeedOrderedAsync(f, 1, 3);
        f.Sender.Clear();

        var r = await f.Cmd(1, "collection");

        Assert.Equal(ExpectedRows(ids, 1, web: false), Rows(r.SendTo(1).Message));
    }

    [Fact]
    public async Task AC8_TenEntries_SinglePageWithoutNavigationAndNewestFirst()
    {
        await using var f = await NewAsync();
        var ids = await SeedOrderedAsync(f, 1, 10);
        f.Sender.Clear();

        var r = await f.Cmd(1, "collection");

        var msg = r.SendTo(1).Message;
        Assert.Equal("Моя коллекция (10)", msg.Text);
        Assert.Equal(ExpectedRows(ids, 1), Rows(msg));
        Assert.Equal("Сид 9 · Фильм|movienight:ti:" + ids[9].ToString("D") + ":1", Rows(msg)[0][0]);
        Assert.Equal(12, Rows(msg).Length);
    }

    [Fact]
    public async Task AC8_ElevenEntries_FirstPageHasOnlyForwardAndSecondPageIsEdited()
    {
        await using var f = await NewAsync();
        var ids = await SeedOrderedAsync(f, 1, 11);
        f.Sender.Clear();

        var first = await f.Cmd(1, "collection");

        var msg = first.SendTo(1).Message;
        Assert.Equal("Моя коллекция (11), страница 1 из 2", msg.Text);
        Assert.Equal(ExpectedRows(ids, 1), Rows(msg));
        Assert.Equal(["Вперёд ▶|movienight:col:2"], Rows(msg)[10]);

        var second = await f.Click(1, "movienight:col:2", messageId: 600);

        Assert.Empty(second.Sends);
        Assert.Equal((1L, 600), (second.Edit.ChatId, second.Edit.MessageId!.Value));
        Assert.Equal("Моя коллекция (11), страница 2 из 2", second.Edit.Message.Text);
        Assert.Equal(ExpectedRows(ids, 2), Rows(second.Edit.Message));
        Assert.Equal(["◀ Назад|movienight:col:1"], Rows(second.Edit.Message)[1]);
        Assert.Null(second.AnswerText);
    }

    [Fact]
    public async Task AC8_MiddlePage_HasBackAndForwardInOneRow()
    {
        await using var f = await NewAsync();
        var ids = await SeedOrderedAsync(f, 1, 21);
        f.Sender.Clear();

        var r = await f.Click(1, "movienight:col:2");

        Assert.Equal("Моя коллекция (21), страница 2 из 3", r.Edit.Message.Text);
        Assert.Equal(ExpectedRows(ids, 2), Rows(r.Edit.Message));
        Assert.Equal(["◀ Назад|movienight:col:1", "Вперёд ▶|movienight:col:3"], Rows(r.Edit.Message)[10]);
    }

    [Theory]
    [InlineData("col:99", 2)]
    [InlineData("col:2147483647", 2)]
    [InlineData("col:99999999999", 1)]
    [InlineData("col:abc", 1)]
    [InlineData("col:0", 1)]
    [InlineData("col:-1", 1)]
    [InlineData("col:+2", 1)]
    [InlineData("col: 2", 1)]
    [InlineData("col:", 1)]
    [InlineData("col", 1)]
    [InlineData("col:1:extra", 1)]
    public async Task AC8_PageOutOfRangeOrBroken_IsClampedNotAnError(string data, int expectedPage)
    {
        await using var f = await NewAsync();
        var ids = await SeedOrderedAsync(f, 1, 11);
        f.Sender.Clear();

        var r = await f.Click(1, "movienight:" + data);

        Assert.Null(r.AnswerText);
        Assert.Equal(CollectionTitle(11, expectedPage, 2), r.Edit.Message.Text);
        Assert.Equal(ExpectedRows(ids, expectedPage), Rows(r.Edit.Message));
    }

    [Fact]
    public async Task AC8_CommandWithArguments_AlwaysShowsFirstPage()
    {
        await using var f = await NewAsync();
        await SeedOrderedAsync(f, 1, 11);
        f.Sender.Clear();

        var r = await f.Cmd(1, "collection", "2");

        Assert.Equal("Моя коллекция (11), страница 1 из 2", r.SendTo(1).Message.Text);
    }

    [Fact]
    public async Task AC8_RealItems_ShowKindAndYearAndLinkToCard()
    {
        await using var f = await NewAsync();
        var (matrix, _) = await f.CollectAsync(1, Samples.Matrix());
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var (bb, _) = await f.CollectAsync(1, Samples.Breaking());
        f.Sender.Clear();

        var r = await f.Cmd(1, "collection");

        Assert.Equal("Моя коллекция (2)", r.SendTo(1).Message.Text);
        Assert.Equal(
            [
                [$"Во все тяжкие · Сериал · 2008|movienight:ti:{bb}:1"],
                [$"Матрица · Фильм · 1999|movienight:ti:{matrix}:1"],
                [FindBtn],
                [WebBtn],
            ],
            Rows(r.SendTo(1).Message));
    }

    [Fact]
    public async Task AC8_ListShowsOnlyOwnCollection()
    {
        await using var f = await NewAsync();
        await SeedOrderedAsync(f, 1, 3);
        f.Sender.Clear();

        var other = await f.Cmd(2, "collection");
        var mine = await f.Cmd(1, "collection");

        Assert.Equal(EmptyCollection, other.SendTo(2).Message.Text);
        Assert.Equal("Моя коллекция (3)", mine.SendTo(1).Message.Text);
    }

    [Fact]
    public async Task AC8_RepeatedClickWithoutChanges_EditsAgainWithSameContent()
    {
        await using var f = await NewAsync();
        await SeedOrderedAsync(f, 1, 11);
        f.Sender.Clear();

        var first = await f.Click(1, "movienight:col:2", messageId: 3);
        var second = await f.Click(1, "movienight:col:2", messageId: 3);

        Assert.Equal(first.Edit.Message.Text, second.Edit.Message.Text);
        Assert.Equal(Rows(first.Edit.Message), Rows(second.Edit.Message));
    }

    // ---------------- AC-9: добавить ----------------

    private static async Task<(MovieNightFactory F, string Id)> MatrixInCatalogAsync()
    {
        var f = await NewAsync();
        f.Provider.OnSearch = _ => [Samples.Hit(Samples.Matrix())];
        var id = await CatalogIdAsync(f, 2, Samples.Matrix());   // тайтл в каталоге, не в коллекции пользователя 1
        f.Sender.Clear();
        return (f, id);
    }

    [Fact]
    public async Task AC9_Add_AddsEntryAnswersToastAndEditsCardIntoInCollectionState()
    {
        var (f, id) = await MatrixInCatalogAsync();
        await using var _ = f;

        var r = await f.Click(1, $"movienight:add:{id}:1", messageId: 40);

        Assert.Equal(1, f.CollectionCount(1));
        Assert.Equal(Added, r.AnswerText);
        Assert.False(r.AnswerAlert);
        Assert.Empty(r.Sends);
        Assert.Equal((1L, 40), (r.Edit.ChatId, r.Edit.MessageId!.Value));
        Assert.Equal(
            "Матрица\nThe Matrix\nФильм · 1999\nБоевик, Фантастика\n2 ч 16 мин\n\nПрограммист Нео узнаёт правду о мире.\n\n✓ В вашей коллекции\nДанные: TMDB",
            r.Edit.Message.Text);
        Assert.Equal([[$"Удалить из коллекции|movienight:rm:{id}:1"], ["« Моя коллекция|movienight:col:1"]], Rows(r.Edit.Message));
    }

    [Fact]
    public async Task AC9_AddKeepsPageInCardButtons()
    {
        var (f, id) = await MatrixInCatalogAsync();
        await using var _ = f;

        var r = await f.Click(1, $"movienight:add:{id}:3");

        Assert.Equal([[$"Удалить из коллекции|movienight:rm:{id}:3"], ["« Моя коллекция|movienight:col:3"]], Rows(r.Edit.Message));
    }

    [Fact]
    public async Task AC9_DoubleClick_OneEntryFirstAddedThenAlready()
    {
        var (f, id) = await MatrixInCatalogAsync();
        await using var _ = f;

        var first = await f.Click(1, $"movienight:add:{id}:1");
        var second = await f.Click(1, $"movienight:add:{id}:1");

        Assert.Equal(Added, first.AnswerText);
        Assert.Equal(AlreadyAdded, second.AnswerText);
        Assert.False(second.AnswerAlert);
        Assert.Equal(1, f.CollectionCount(1));
        Assert.Equal(first.Edit.Message.Text, second.Edit.Message.Text);
        Assert.Equal(Rows(first.Edit.Message), Rows(second.Edit.Message));
    }

    [Fact]
    public async Task AC9_TwoUsersAddSameTitle_EachGetsOwnEntryAndAddedToast()
    {
        var (f, id) = await MatrixInCatalogAsync();
        await using var _ = f;

        var a = await f.Click(1, $"movienight:add:{id}:1");
        var b = await f.Click(3, $"movienight:add:{id}:1");

        Assert.Equal(Added, a.AnswerText);
        Assert.Equal(Added, b.AnswerText);
        Assert.Equal(1, f.CollectionCount(1));
        Assert.Equal(1, f.CollectionCount(3));
        Assert.Equal(1, f.TitleCount());
    }

    [Fact]
    public async Task AC9_AtLimit_AlertAndMessageNotChanged()
    {
        await using var f = await NewAsync();
        await f.SeedCollectionAsync(1, CatalogRules.MaxCollectionSize);
        var id = await CatalogIdAsync(f, 2, Samples.Matrix());
        f.Sender.Clear();

        var r = await f.Click(1, $"movienight:add:{id}:1");

        Assert.Equal(CollectionLimit, r.AnswerText);
        Assert.True(r.AnswerAlert);
        Assert.Empty(r.Journal);
        Assert.Equal(1000, f.CollectionCount(1));
    }

    [Fact]
    public async Task AC9_At999_TheThousandthIsAdded()
    {
        await using var f = await NewAsync();
        await f.SeedCollectionAsync(1, CatalogRules.MaxCollectionSize - 1);
        var id = await CatalogIdAsync(f, 2, Samples.Matrix());
        f.Sender.Clear();

        var r = await f.Click(1, $"movienight:add:{id}:1");

        Assert.Equal(Added, r.AnswerText);
        Assert.Equal(1000, f.CollectionCount(1));
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("malformed")]
    [InlineData("n")]
    public async Task AC9_UnknownOrMalformedId_AlertAndEditsIntoCollectionList(string kind)
    {
        await using var f = await NewAsync();
        var id = kind switch { "unknown" => Guid36(), "n" => Guid.NewGuid().ToString("N"), _ => "abc" };

        var r = await f.Click(1, $"movienight:add:{id}:1", messageId: 8);

        Assert.Equal(TitleNotFound, r.AnswerText);
        Assert.True(r.AnswerAlert);
        Assert.Empty(r.Sends);
        Assert.Equal(EmptyCollection, r.Edit.Message.Text);
        Assert.Equal(0, f.CollectionCount(1));
    }

    // ---------------- AC-10: подтверждение удаления ----------------

    [Fact]
    public async Task AC10_Rm_EditsIntoConfirmationAndRemovesNothing()
    {
        await using var f = await NewAsync();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());
        f.Sender.Clear();

        var r = await f.Click(1, $"movienight:rm:{id}:2", messageId: 70);

        Assert.Empty(r.Sends);
        Assert.Equal((1L, 70), (r.Edit.ChatId, r.Edit.MessageId!.Value));
        Assert.Equal("Удалить «Матрица» из коллекции?", r.Edit.Message.Text);
        Assert.False(r.Edit.Message.Html);
        Assert.Equal(
            [[$"Да, удалить|movienight:rmok:{id}:2"], [$"Отмена|movienight:ti:{id}:2"]],
            Rows(r.Edit.Message));
        Assert.Null(r.AnswerText);
        Assert.Equal(1, f.CollectionCount(1));
    }

    [Fact]
    public async Task AC10_Rm_EntryRemovedElsewhere_AlertAndEditsIntoActualCardWithAddButton()
    {
        await using var f = await NewAsync();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());
        Assert.Equal(System.Net.HttpStatusCode.NoContent, (await f.RemoveFromCollectionRawAsync(1, id)).StatusCode);
        f.Sender.Clear();

        var r = await f.Click(1, $"movienight:rm:{id}:1");

        Assert.Equal(EntryNotFound, r.AnswerText);
        Assert.True(r.AnswerAlert);
        Assert.Empty(r.Sends);
        Assert.DoesNotContain("✓", r.Edit.Message.Text);
        Assert.Equal([[$"➕ Добавить в коллекцию|movienight:add:{id}:1"], ["« Моя коллекция|movienight:col:1"]], Rows(r.Edit.Message));
    }

    [Fact]
    public async Task AC10_Rm_OtherUsersEntryDoesNotCount_NothingRemoved()
    {
        await using var f = await NewAsync();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());
        f.Sender.Clear();

        var r = await f.Click(2, $"movienight:rm:{id}:1");

        Assert.Equal(EntryNotFound, r.AnswerText);
        Assert.True(r.AnswerAlert);
        Assert.Equal(1, f.CollectionCount(1));
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("malformed")]
    public async Task AC10_Rm_UnknownOrMalformedId_AlertAndEditsIntoCollectionList(string kind)
    {
        await using var f = await NewAsync();
        var id = kind == "unknown" ? Guid36() : "abc";

        var r = await f.Click(1, $"movienight:rm:{id}:1");

        Assert.Equal(TitleNotFound, r.AnswerText);
        Assert.True(r.AnswerAlert);
        Assert.Equal(EmptyCollection, r.Edit.Message.Text);
    }

    [Fact]
    public async Task AC10_RemoveConfirmShownForNameWithSpecialCharsWithoutEscaping()
    {
        await using var f = await NewAsync();
        var (id, _) = await f.CollectAsync(1, Samples.Bare(TitleKind.Movie, 4001, "<i>A&B</i>"));
        f.Sender.Clear();

        var r = await f.Click(1, $"movienight:rm:{id}:1");

        Assert.Equal("Удалить «<i>A&B</i>» из коллекции?", r.Edit.Message.Text);
        Assert.False(r.Edit.Message.Html);
    }

    // ---------------- AC-11: удаление ----------------

    [Fact]
    public async Task AC11_RmOk_RemovesOwnEntryAnswersToastAndEditsIntoList()
    {
        await using var f = await NewAsync();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());
        f.Sender.Clear();

        var r = await f.Click(1, $"movienight:rmok:{id}:1", messageId: 90);

        Assert.Equal(0, f.CollectionCount(1));
        Assert.Equal(Removed, r.AnswerText);
        Assert.False(r.AnswerAlert);
        Assert.Empty(r.Sends);
        Assert.Equal(90, r.Edit.MessageId);
        Assert.Equal(EmptyCollection, r.Edit.Message.Text);
        Assert.Equal([[FindBtn], [WebBtn]], Rows(r.Edit.Message));
    }

    [Fact]
    public async Task AC11_RmOkRepeated_IsIdempotentSameToastAndList()
    {
        await using var f = await NewAsync();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());
        f.Sender.Clear();

        var first = await f.Click(1, $"movienight:rmok:{id}:1");
        var second = await f.Click(1, $"movienight:rmok:{id}:1");

        Assert.Equal(Removed, first.AnswerText);
        Assert.Equal(Removed, second.AnswerText);
        Assert.False(second.AnswerAlert);
        Assert.Equal(first.Edit.Message.Text, second.Edit.Message.Text);
        Assert.Equal(0, f.CollectionCount(1));
    }

    [Fact]
    public async Task AC11_RmOkForTitleNeverInMyCollection_StillToastRemovedAndListShown()
    {
        await using var f = await NewAsync();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());
        f.Sender.Clear();

        var r = await f.Click(2, $"movienight:rmok:{id}:1");

        Assert.Equal(Removed, r.AnswerText);
        Assert.Equal(EmptyCollection, r.Edit.Message.Text);
        Assert.Equal(1, f.CollectionCount(1));
    }

    [Fact]
    public async Task AC11_RemovesOnlyOwnEntry_TitleStaysInCatalogAndOtherCollection()
    {
        await using var f = await NewAsync();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());
        await f.AddToCollectionRawAsync(2, id);
        f.Sender.Clear();

        await f.Click(1, $"movienight:rmok:{id}:1");

        Assert.Equal(0, f.CollectionCount(1));
        Assert.Equal(1, f.CollectionCount(2));
        Assert.Equal(1, f.TitleCount());
    }

    [Fact]
    public async Task AC11_RemovingLastItemOfLastPage_ShowsPreviousPage()
    {
        await using var f = await NewAsync();
        var ids = await SeedOrderedAsync(f, 1, 11);
        f.Sender.Clear();

        var r = await f.Click(1, $"movienight:rmok:{ids[0]}:2");

        Assert.Equal(Removed, r.AnswerText);
        Assert.Equal("Моя коллекция (10)", r.Edit.Message.Text);
        Assert.Equal($"Сид 10 · Фильм|movienight:ti:{ids[10]}:1", Rows(r.Edit.Message)[0][0]);
        Assert.Equal(10, Rows(r.Edit.Message).Count(row => row[0].Contains("movienight:ti:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AC11_RemovingFromFirstPageOfTwo_StaysOnPageWithRefilledItems()
    {
        await using var f = await NewAsync();
        var ids = await SeedOrderedAsync(f, 1, 12);
        f.Sender.Clear();

        var r = await f.Click(1, $"movienight:rmok:{ids[11]}:2");

        Assert.Equal(CollectionTitle(11, 2, 2), r.Edit.Message.Text);
        Assert.Equal($"Сид 0 · Фильм|movienight:ti:{ids[0]}:2", Rows(r.Edit.Message)[0][0]);
    }

    [Fact]
    public async Task AC11_MalformedId_AlertAndListWithoutRemoving()
    {
        await using var f = await NewAsync();
        var (_, _) = await f.CollectAsync(1, Samples.Matrix());
        f.Sender.Clear();

        var r = await f.Click(1, "movienight:rmok:abc:1");

        Assert.Equal(TitleNotFound, r.AnswerText);
        Assert.True(r.AnswerAlert);
        Assert.Equal("Моя коллекция (1)", r.Edit.Message.Text);
        Assert.Equal(1, f.CollectionCount(1));
    }

    [Fact]
    public async Task Scenario5_CardToConfirmToRemove_ReturnsToListOnSamePage()
    {
        await using var f = await NewAsync();
        var ids = await SeedOrderedAsync(f, 1, 12);
        f.Sender.Clear();

        var card = await f.Click(1, $"movienight:ti:{ids[0]}:2", messageId: 5);
        var confirm = await f.Click(1, $"movienight:rm:{ids[0]}:2", messageId: 5);
        var done = await f.Click(1, $"movienight:rmok:{ids[0]}:2", messageId: 5);

        Assert.StartsWith("Сид 0\nФильм\n", card.Edit.Message.Text, StringComparison.Ordinal);
        Assert.Equal("Удалить «Сид 0» из коллекции?", confirm.Edit.Message.Text);
        Assert.Equal(Removed, done.AnswerText);
        Assert.Equal(CollectionTitle(11, 2, 2), done.Edit.Message.Text);
        Assert.Equal(11, f.CollectionCount(1));
    }
}
