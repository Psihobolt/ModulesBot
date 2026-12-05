using Modules.MovieNight.Application;
using Modules.MovieNight.Domain;
using Modules.MovieNight.Tests.Helpers;
using static Modules.MovieNight.Tests.Helpers.BotDriver;
using static Modules.MovieNight.Tests.Helpers.CatalogBot;

namespace Modules.MovieNight.Tests;

// TEST-2, TEST-3 (013): AC-2..AC-7 — поиск и карточка тайтла в боте
public class BotCatalogTests
{
    private static readonly string Long201 = new('я', 201);
    private const string KinopoiskLink = "https://www.kinopoisk.ru/film/301/";
    private const string UnknownTmdbLink = "https://www.themoviedb.org/movie/999999";

    private const string MatrixInCollectionCard =
        "Матрица\nThe Matrix\nФильм · 1999\nБоевик, Фантастика\n2 ч 16 мин\n\nПрограммист Нео узнаёт правду о мире.\n\n✓ В вашей коллекции\nДанные: TMDB";

    private static async Task<MovieNightFactory> NewF()
    {
        var f = await NewAsync();
        f.Provider.OnSearch = _ => [Samples.Hit(Samples.Matrix())];
        return f;
    }

    private static string Guid36() => Guid.NewGuid().ToString("D");

    // ---------------- AC-2 ----------------

    [Fact]
    public async Task AC2_FindWithoutArguments_SendsAskQueryWithCancelAndWaitsForSearchReply()
    {
        await using var f = await NewF();

        var r = await f.Cmd(1, "find");

        Assert.Empty(r.Edits);
        var msg = r.SendTo(1).Message;
        Assert.Equal(AskQuery, msg.Text);
        Assert.False(msg.Html);
        Assert.Equal([[Cancel]], Rows(msg));
        Assert.Equal(0, f.Provider.TotalCalls);

        var results = await f.Text(1, "матрица");

        Assert.Equal(["матрица"], f.Provider.SearchQueries.ToArray());
        Assert.Equal(Results(1), results.SendTo(1).Message.Text);
    }

    [Fact]
    public async Task AC2_FindCallback_SendsNewMessageDoesNotEditSourceAndWaits()
    {
        await using var f = await NewF();

        var r = await f.Click(1, "movienight:find", messageId: 321);

        Assert.Empty(r.Edits);
        var msg = r.SendTo(1).Message;
        Assert.Equal(AskQuery, msg.Text);
        Assert.Equal([[Cancel]], Rows(msg));
        Assert.Null(r.AnswerText);
        Assert.Equal(Results(1), (await f.Text(1, "матрица")).SendTo(1).Message.Text);
    }

    [Fact]
    public async Task AC2_Cancel_EditsMessageAndNextTextIsNotACommandWithoutSearch()
    {
        await using var f = await NewF();
        await f.Cmd(1, "find");

        var r = await f.Click(1, "movienight:cancel", messageId: 777);

        Assert.Empty(r.Sends);
        Assert.Equal("Хорошо, отменили.", r.Edit.Message.Text);
        AssertNoKeyboard(r.Edit.Message);
        Assert.Equal(NotACommand, (await f.Text(1, "матрица")).SendTo(1).Message.Text);
        Assert.Equal(0, f.Provider.TotalCalls);
    }

    [Fact]
    public async Task AC2_AnyCommandResetsWaiting()
    {
        await using var f = await NewF();
        await f.Cmd(1, "find");
        await f.Cmd(1, "groups");

        var r = await f.Text(1, "матрица");

        Assert.Equal(NotACommand, r.SendTo(1).Message.Text);
        Assert.Equal(0, f.Provider.TotalCalls);
    }

    [Fact]
    public async Task AC2_WaitingOfOneUser_DoesNotAffectAnotherUser()
    {
        await using var f = await NewF();
        await f.Cmd(1, "find");

        var other = await f.Text(2, "матрица");

        Assert.Equal(NotACommand, other.SendTo(2).Message.Text);
        Assert.Equal(0, f.Provider.TotalCalls);
    }

    // ---------------- AC-3 ----------------

    [Fact]
    public async Task AC3_FindWithArguments_SearchesOnceAndSendsNewMessageWithResultRows()
    {
        await using var f = await NewF();
        f.Provider.OnSearch = _ => [Samples.Hit(Samples.Matrix()), Samples.Hit(Samples.Breaking())];

        var r = await f.Cmd(1, "find", "матрица");

        Assert.Empty(r.Edits);
        Assert.Equal(["матрица"], f.Provider.SearchQueries.ToArray());
        var msg = r.SendTo(1).Message;
        Assert.Equal(Results(2), msg.Text);
        Assert.False(msg.Html);
        Assert.Equal(
            [
                ["Матрица · Фильм · 1999|movienight:tt:movie:603"],
                ["Во все тяжкие · Сериал · 2008|movienight:tt:series:1396"],
                [AgainBtn],
            ],
            Rows(msg));
    }

    [Fact]
    public async Task AC3_Success_DoesNotSetWaiting()
    {
        await using var f = await NewF();
        await f.Cmd(1, "find", "матрица");

        var next = await f.Text(1, "матрица");

        Assert.Equal(NotACommand, next.SendTo(1).Message.Text);
        Assert.Equal(1, f.Provider.SearchCalls);
    }

    [Fact]
    public async Task AC3_ReplyOnSearch_PassesNormalizedTextToServiceAndKeepsProviderOrder()
    {
        await using var f = await NewF();
        await f.Cmd(1, "find");

        var r = await f.Text(1, "  Мат   Рица ");

        Assert.Equal(["Мат Рица"], f.Provider.SearchQueries.ToArray());
        Assert.Empty(r.Edits);
        Assert.Equal(Results(1), r.SendTo(1).Message.Text);
    }

    [Fact]
    public async Task AC3_ResultWithoutYear_HasNoYearSuffix()
    {
        await using var f = await NewF();
        f.Provider.OnSearch = _ => [Samples.Hit(Samples.Bare(TitleKind.Series, 77, "Безымянный"))];

        var r = await f.Cmd(1, "find", "x");

        Assert.Equal([["Безымянный · Сериал|movienight:tt:series:77"], [AgainBtn]], Rows(r.SendTo(1).Message));
    }

    [Fact]
    public async Task AC3_InCollection_AddsSuffixOnlyForCurrentUser()
    {
        await using var f = await NewF();
        await f.CollectAsync(1, Samples.Matrix());
        f.Sender.Clear();

        var mine = await f.Cmd(1, "find", "матрица");
        var other = await f.Cmd(2, "find", "матрица");

        Assert.Equal("Матрица · Фильм · 1999 · в коллекции|movienight:tt:movie:603", Rows(mine.SendTo(1).Message)[0][0]);
        Assert.Equal("Матрица · Фильм · 1999|movienight:tt:movie:603", Rows(other.SendTo(2).Message)[0][0]);
    }

    [Fact]
    public async Task AC3_InCollectionWithoutYear_SuffixFollowsKind()
    {
        await using var f = await NewF();
        var bare = Samples.Bare(TitleKind.Movie, 88, "Безымянный");
        await f.CollectAsync(1, bare);
        f.Provider.OnSearch = _ => [Samples.Hit(bare)];

        var r = await f.Cmd(1, "find", "x");

        Assert.Equal("Безымянный · Фильм · в коллекции|movienight:tt:movie:88", Rows(r.SendTo(1).Message)[0][0]);
    }

    [Fact]
    public async Task AC3_TwentyResults_AllShownInOneMessageInServiceOrderPlusAgainRow()
    {
        await using var f = await NewF();
        f.Provider.OnSearch = _ => Enumerable.Range(1, 20)
            .Select(i => Samples.Hit(Samples.Bare(TitleKind.Movie, 300 + i, "Фильм " + i))).ToArray();

        var r = await f.Cmd(1, "find", "фильм");

        var rows = Rows(r.SendTo(1).Message);
        Assert.Equal(21, rows.Length);
        Assert.All(rows, row => Assert.Single(row));
        Assert.Equal("Фильм 1 · Фильм|movienight:tt:movie:301", rows[0][0]);
        Assert.Equal("Фильм 20 · Фильм|movienight:tt:movie:320", rows[19][0]);
        Assert.Equal(AgainBtn, rows[20][0]);
    }

    [Fact]
    public async Task AC3_SameQueryTwice_SecondGoesThroughServiceCacheWithoutProviderCall()
    {
        await using var f = await NewF();

        var first = await f.Cmd(1, "find", "матрица");
        var second = await f.Cmd(1, "find", "матрица");

        Assert.Equal(1, f.Provider.SearchCalls);
        Assert.Equal(first.SendTo(1).Message.Text, second.SendTo(1).Message.Text);
        Assert.Equal(Rows(first.SendTo(1).Message), Rows(second.SendTo(1).Message));
    }

    [Fact]
    public async Task AC3_ImdbLinkReply_GivesSingleResultWithoutOpeningCard()
    {
        await using var f = await NewF();
        f.Provider.ImdbHits["tt0903747"] = Samples.Hit(Samples.Breaking());
        await f.Cmd(1, "find");

        var r = await f.Text(1, "https://www.imdb.com/title/tt0903747/");

        var msg = r.SendTo(1).Message;
        Assert.Equal(Results(1), msg.Text);
        Assert.Equal([["Во все тяжкие · Сериал · 2008|movienight:tt:series:1396"], [AgainBtn]], Rows(msg));
        Assert.Equal(0, f.Provider.SearchCalls);
    }

    // ---------------- AC-4 ----------------

    private static async Task<BotOutcome> RunQuery(MovieNightFactory f, bool viaReply, string query)
    {
        if (!viaReply) return await f.Cmd(1, "find", query);
        await f.Cmd(1, "find");
        return await f.Text(1, query);
    }

    private static async Task AssertSearchError(MovieNightFactory f, bool viaReply, string query, string text, bool keepsWaiting)
    {
        var r = await RunQuery(f, viaReply, query);

        Assert.Empty(r.Edits);
        var msg = r.SendTo(1).Message;
        Assert.Equal(text, msg.Text);
        Assert.False(msg.Html);
        if (keepsWaiting) Assert.Equal([[Cancel]], Rows(msg));
        else AssertNoKeyboard(msg);

        f.Provider.SearchFailure = null;
        f.Provider.IsEnabled = true;
        f.Provider.OnSearch = _ => [Samples.Hit(Samples.Matrix())];
        var next = await f.Text(1, "матрица");
        Assert.Equal(keepsWaiting ? Results(1) : NotACommand, next.SendTo(1).Message.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AC4_EmptyResult_NothingFoundWithCancelAndWaitsAgain(bool viaReply)
    {
        await using var f = await NewAsync();
        f.Provider.OnSearch = _ => [];
        await AssertSearchError(f, viaReply, "ничегонет", NothingFound, keepsWaiting: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AC4_QueryOf201Chars_InvalidQueryWithCancelAndWaitsAgain(bool viaReply)
    {
        await using var f = await NewF();
        await AssertSearchError(f, viaReply, Long201, InvalidQuery, keepsWaiting: true);
        Assert.Equal(["матрица"], f.Provider.SearchQueries.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AC4_KinopoiskLink_LinkUnsupportedWithCancelAndWaitsAgain(bool viaReply)
    {
        await using var f = await NewF();
        await AssertSearchError(f, viaReply, KinopoiskLink, LinkUnsupported, keepsWaiting: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AC4_UnknownTmdbLink_TitleNotFoundWithCancelAndWaitsAgain(bool viaReply)
    {
        await using var f = await NewF();
        await AssertSearchError(f, viaReply, UnknownTmdbLink, TitleNotFound, keepsWaiting: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AC4_CatalogDisabled_TextWithoutKeyboardAndNoWaiting(bool viaReply)
    {
        await using var f = await NewF();
        f.Provider.IsEnabled = false;
        await AssertSearchError(f, viaReply, "матрица", CatalogDisabled, keepsWaiting: false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AC4_ProviderFails_TextWithoutKeyboardAndNoWaiting(bool viaReply)
    {
        await using var f = await NewF();
        f.Provider.SearchFailure = new TitleProviderException("boom");
        await AssertSearchError(f, viaReply, "матрица", ProviderUnavailable, keepsWaiting: false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AC4_KinopoiskLinkWithDisabledCatalog_LinkUnsupportedNotCatalogDisabled(bool viaReply)
    {
        await using var f = await NewF();
        f.Provider.IsEnabled = false;

        var r = await RunQuery(f, viaReply, KinopoiskLink);

        Assert.Equal(LinkUnsupported, r.SendTo(1).Message.Text);
        Assert.Equal([[Cancel]], Rows(r.SendTo(1).Message));
        Assert.Equal(0, f.Provider.TotalCalls);
    }

    [Fact]
    public async Task AC4_QueryOf200Chars_IsSearchedNotRejected()
    {
        await using var f = await NewF();

        var r = await f.Cmd(1, "find", new string('я', 200));

        Assert.Equal(Results(1), r.SendTo(1).Message.Text);
    }

    [Fact]
    public async Task AC4_ErrorsRepeatedManyTimes_KeepWaitingUntilCancel()
    {
        await using var f = await NewAsync();
        await f.Cmd(1, "find");

        for (var i = 0; i < 3; i++)
            Assert.Equal(NothingFound, (await f.Text(1, "нет" + i)).SendTo(1).Message.Text);
        await f.Click(1, "movienight:cancel");

        Assert.Equal(NotACommand, (await f.Text(1, "нет")).SendTo(1).Message.Text);
        Assert.Equal(3, f.Provider.SearchCalls);
    }

    // ---------------- AC-5 ----------------

    [Fact]
    public async Task AC5_ResultButton_SendsNewCardAndLeavesResultListUntouched()
    {
        await using var f = await NewF();
        f.Provider.Add(Samples.Matrix());
        var list = await f.Cmd(1, "find", "матрица");
        Assert.Equal("Матрица · Фильм · 1999|movienight:tt:movie:603", Rows(list.SendTo(1).Message)[0][0]);

        var r = await f.Click(1, "movienight:tt:movie:603", messageId: 55);

        Assert.Empty(r.Edits);
        var card = r.SendTo(1).Message;
        Assert.False(card.Html);
        Assert.Equal(1, f.Provider.GetCalls);
        Assert.Contains("Матрица", card.Text);
        Assert.Null(r.AnswerText);
        // тот же список можно использовать для другого результата
        f.Provider.Add(Samples.Breaking());
        var second = await f.Click(1, "movienight:tt:series:1396", messageId: 55);
        Assert.Empty(second.Edits);
        Assert.StartsWith("Во все тяжкие", second.SendTo(1).Message.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AC5_SecondOpen_DoesNotCallProviderAgain()
    {
        await using var f = await NewF();
        f.Provider.Add(Samples.Matrix());

        var first = await f.Click(1, "movienight:tt:movie:603");
        var second = await f.Click(1, "movienight:tt:movie:603");

        Assert.Equal(1, f.Provider.GetCalls);
        Assert.Equal(first.SendTo(1).Message.Text, second.SendTo(1).Message.Text);
        Assert.Equal(Rows(first.SendTo(1).Message), Rows(second.SendTo(1).Message));
    }

    [Fact]
    public async Task AC5_TitleUnknownToProvider_OnlyAlertNoMessages()
    {
        await using var f = await NewF();

        var r = await f.Click(1, "movienight:tt:movie:999999");

        Assert.Equal(TitleNotFound, r.AnswerText);
        Assert.True(r.AnswerAlert);
        Assert.Empty(r.Journal);
        Assert.Equal(0, f.TitleCount());
    }

    [Fact]
    public async Task AC5_CatalogDisabled_OnlyAlertForNewTitle()
    {
        await using var f = await NewF();
        f.Provider.IsEnabled = false;
        f.Provider.Add(Samples.Matrix());

        var r = await f.Click(1, "movienight:tt:movie:603");

        Assert.Equal(CatalogDisabled, r.AnswerText);
        Assert.True(r.AnswerAlert);
        Assert.Empty(r.Journal);
    }

    [Fact]
    public async Task AC5_ProviderFails_OnlyAlertAndRetryWorks()
    {
        await using var f = await NewF();
        f.Provider.Add(Samples.Matrix());
        f.Provider.GetFailure = new TitleProviderException("boom");

        var r = await f.Click(1, "movienight:tt:movie:603");

        Assert.Equal(ProviderUnavailable, r.AnswerText);
        Assert.True(r.AnswerAlert);
        Assert.Empty(r.Journal);
        Assert.Equal(0, f.TitleCount());

        f.Provider.GetFailure = null;
        Assert.Contains("Матрица", (await f.Click(1, "movienight:tt:movie:603")).SendTo(1).Message.Text);
    }

    [Theory]
    [InlineData("tt:film:603")]
    [InlineData("tt:Movie:603")]
    [InlineData("tt:movie:abc")]
    [InlineData("tt:movie:0")]
    [InlineData("tt:movie:-5")]
    [InlineData("tt:movie:+5")]
    [InlineData("tt:movie:99999999999")]
    [InlineData("tt:movie:")]
    [InlineData("tt:movie")]
    [InlineData("tt:")]
    [InlineData("tt")]
    public async Task AC5_BadKindOrTmdbId_AlertTitleNotFoundWithoutProviderCall(string data)
    {
        await using var f = await NewF();
        f.Provider.Add(Samples.Matrix());

        var r = await f.Click(1, "movienight:" + data);

        Assert.Equal(TitleNotFound, r.AnswerText);
        Assert.True(r.AnswerAlert);
        Assert.Empty(r.Journal);
        Assert.Equal(0, f.Provider.TotalCalls);
    }

    [Fact]
    public async Task AC5_TitleAlreadyInCatalog_OpensWithCatalogDisabledAndWithoutProvider()
    {
        await using var f = await NewF();
        await f.OpenTmdbAsync(1, Samples.Matrix());
        f.Provider.IsEnabled = false;
        var calls = f.Provider.TotalCalls;

        var r = await f.Click(1, "movienight:tt:movie:603");

        Assert.Contains("Матрица", r.SendTo(1).Message.Text);
        Assert.Null(r.AnswerText);
        Assert.Equal(calls, f.Provider.TotalCalls);
    }

    [Fact]
    public async Task AC5_MaxIntTmdbId_IsAccepted()
    {
        await using var f = await NewF();
        f.Provider.Add(Samples.Bare(TitleKind.Movie, int.MaxValue, "Огромный"));

        var r = await f.Click(1, $"movienight:tt:movie:{int.MaxValue}");

        Assert.StartsWith("Огромный", r.SendTo(1).Message.Text, StringComparison.Ordinal);
    }

    // ---------------- AC-6: текст карточки ----------------

    private static async Task<string> CardTextAsync(MovieNightFactory f, TitleMetadata m, long user = 1)
    {
        f.Provider.Add(m);
        var r = await f.Click(user, $"movienight:tt:{Samples.KindText(m.Ref.Kind)}:{m.Ref.ExternalId}");
        return r.SendTo(user).Message.Text;
    }

    [Fact]
    public async Task AC6_MovieInCollection_ExactTextFromSpecExample()
    {
        await using var f = await NewF();
        await f.CollectAsync(1, Samples.Matrix());

        var text = await CardTextAsync(f, Samples.Matrix());

        Assert.Equal(MatrixInCollectionCard, text);
    }

    [Fact]
    public async Task AC6_MovieNotInCollection_ExactTextWithOverviewWithoutMark()
    {
        await using var f = await NewF();

        var text = await CardTextAsync(f, Samples.Matrix());

        Assert.Equal(
            "Матрица\nThe Matrix\nФильм · 1999\nБоевик, Фантастика\n2 ч 16 мин\n\nПрограммист Нео узнаёт правду о мире.\nДанные: TMDB",
            text);
    }

    [Fact]
    public async Task AC6_InCollectionWithoutOverview_ExactText()
    {
        await using var f = await NewF();
        var meta = Samples.Matrix() with { Overview = null };
        await f.CollectAsync(1, meta);

        var text = await CardTextAsync(f, meta);

        Assert.Equal("Матрица\nThe Matrix\nФильм · 1999\nБоевик, Фантастика\n2 ч 16 мин\n\n✓ В вашей коллекции\nДанные: TMDB", text);
    }

    [Fact]
    public async Task AC6_NotInCollectionWithoutOverview_ExactText()
    {
        await using var f = await NewF();

        var text = await CardTextAsync(f, Samples.Matrix() with { Overview = null });

        Assert.Equal("Матрица\nThe Matrix\nФильм · 1999\nБоевик, Фантастика\n2 ч 16 мин\nДанные: TMDB", text);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task AC6_MovieRuntimeZeroOrNegative_NoDurationLine(int minutes)
    {
        await using var f = await NewF();

        var text = await CardTextAsync(f, Samples.Bare(TitleKind.Movie, 1100 - minutes, "Фильм") with { RuntimeMinutes = minutes });

        Assert.Equal("Фильм\nФильм\nДанные: TMDB", text);
    }

    [Theory]
    [InlineData(0, 3, "3 сезона")]
    [InlineData(-1, 3, "3 сезона")]
    [InlineData(45, 0, "Серия ~45 мин")]
    [InlineData(45, -2, "Серия ~45 мин")]
    [InlineData(0, 0, null)]
    [InlineData(-1, -1, null)]
    public async Task AC6_SeriesNonPositiveValues_TreatedAsMissing(int episode, int seasons, string? line)
    {
        await using var f = await NewF();
        var meta = Samples.Bare(TitleKind.Series, 1200 + episode + 10 * seasons + 100, "С") with
        {
            EpisodeRuntimeMinutes = episode,
            SeasonCount = seasons,
        };

        var text = await CardTextAsync(f, meta);

        Assert.Equal(line is null ? "С\nСериал\nДанные: TMDB" : $"С\nСериал\n{line}\nДанные: TMDB", text);
    }

    [Fact]
    public async Task AC6_Series_ShowsEpisodeRuntimeAndSeasonsJoinedWithDot()
    {
        await using var f = await NewF();

        var text = await CardTextAsync(f, Samples.Breaking());

        Assert.Equal(
            ["Во все тяжкие", "Breaking Bad", "Сериал · 2008", "Драма, Криминал", "Серия ~47 мин · 5 сезонов", "Учитель химии становится наркобароном.", "Данные: TMDB"],
            NonEmptyLines(text));
    }

    [Fact]
    public async Task AC6_BareTitle_HasOnlyNameKindAndSource()
    {
        await using var f = await NewF();

        var text = await CardTextAsync(f, Samples.Bare(TitleKind.Movie, 501, "Безымянный"));

        Assert.Equal("Безымянный\nФильм\nДанные: TMDB", text);
    }

    [Fact]
    public async Task AC6_BareSeries_KindIsSeriesWithoutYear()
    {
        await using var f = await NewF();

        var text = await CardTextAsync(f, Samples.Bare(TitleKind.Series, 502, "Безымянный"));

        Assert.Equal("Безымянный\nСериал\nДанные: TMDB", text);
    }

    [Fact]
    public async Task AC6_OriginalNameEqualsName_LineIsOmitted()
    {
        await using var f = await NewF();

        var text = await CardTextAsync(f, Samples.Bare(TitleKind.Movie, 503, "Amelie") with { OriginalName = "Amelie", Year = 2001 });

        Assert.Equal("Amelie\nФильм · 2001\nДанные: TMDB", text);
    }

    [Fact]
    public async Task AC6_OriginalNameDiffersOnlyByCase_LineIsShown()
    {
        await using var f = await NewF();

        var text = await CardTextAsync(f, Samples.Bare(TitleKind.Movie, 504, "Матрица") with { OriginalName = "матрица" });

        Assert.Equal("Матрица\nматрица\nФильм\nДанные: TMDB", text);
    }

    [Theory]
    [InlineData(45, "45 мин")]
    [InlineData(59, "59 мин")]
    [InlineData(60, "1 ч")]
    [InlineData(61, "1 ч 1 мин")]
    [InlineData(120, "2 ч")]
    [InlineData(136, "2 ч 16 мин")]
    public async Task AC6_MovieRuntime_FormattedAsHoursAndMinutes(int minutes, string expected)
    {
        await using var f = await NewF();

        var text = await CardTextAsync(f, Samples.Bare(TitleKind.Movie, 510 + minutes, "Фильм") with { RuntimeMinutes = minutes });

        Assert.Equal($"Фильм\nФильм\n{expected}\nДанные: TMDB", text);
    }

    [Theory]
    [InlineData(1, "1 сезон")]
    [InlineData(2, "2 сезона")]
    [InlineData(4, "4 сезона")]
    [InlineData(5, "5 сезонов")]
    [InlineData(11, "11 сезонов")]
    [InlineData(12, "12 сезонов")]
    [InlineData(14, "14 сезонов")]
    [InlineData(21, "21 сезон")]
    [InlineData(22, "22 сезона")]
    [InlineData(25, "25 сезонов")]
    [InlineData(101, "101 сезон")]
    [InlineData(111, "111 сезонов")]
    public async Task AC6_SeasonCount_UsesRussianPlural(int seasons, string expected)
    {
        await using var f = await NewF();

        var text = await CardTextAsync(f, Samples.Bare(TitleKind.Series, 600 + seasons, "Сериал") with { SeasonCount = seasons });

        Assert.Equal($"Сериал\nСериал\n{expected}\nДанные: TMDB", text);
    }

    [Fact]
    public async Task AC6_SeriesOnlyEpisodeRuntime_ShowsOnlyThatPart()
    {
        await using var f = await NewF();

        var text = await CardTextAsync(f, Samples.Bare(TitleKind.Series, 701, "С") with { EpisodeRuntimeMinutes = 30 });

        Assert.Equal("С\nСериал\nСерия ~30 мин\nДанные: TMDB", text);
    }

    [Fact]
    public async Task AC6_Overview1000Chars_IsKeptWhole()
    {
        await using var f = await NewF();
        var overview = new string('а', 1000);

        var text = await CardTextAsync(f, Samples.Bare(TitleKind.Movie, 801, "Фильм") with { Overview = overview });

        Assert.Contains(overview, NonEmptyLines(text));
        Assert.DoesNotContain("…", text);
        Assert.Contains("\n\n" + overview, text);
    }

    [Fact]
    public async Task AC6_Overview1001Chars_IsCutTo999PlusEllipsis()
    {
        await using var f = await NewF();
        var overview = new string('б', 1001);

        var text = await CardTextAsync(f, Samples.Bare(TitleKind.Movie, 802, "Фильм") with { Overview = overview });

        var cut = new string('б', 999) + "…";
        Assert.Equal(1000, cut.Length);
        Assert.Contains(cut, NonEmptyLines(text));
        Assert.DoesNotContain(new string('б', 1000), text);
    }

    [Fact]
    public async Task AC6_LongNamesAndOverview_TextFitsTelegramLimit()
    {
        await using var f = await NewF();
        var meta = Samples.Bare(TitleKind.Series, 803, new string('Н', 500)) with
        {
            OriginalName = new string('O', 500),
            Year = 2020,
            Genres = ["Драма", "Комедия", "Фантастика", "Боевик"],
            EpisodeRuntimeMinutes = 45,
            SeasonCount = 12,
            Overview = new string('в', 5000),
        };
        await f.CollectAsync(1, meta);
        f.Sender.Clear();

        var text = await CardTextAsync(f, meta);

        Assert.InRange(text.Length, 1000, 4096);
        Assert.Contains("✓ В вашей коллекции", text);
    }

    [Fact]
    public async Task AC6_NoPlaceholdersOrHtml_NamesAreNotEscaped()
    {
        await using var f = await NewF();

        var r = await f.Click(1, "movienight:tt:movie:" + (await Register(f, Samples.Bare(TitleKind.Movie, 901, "<b>Тег & «имя»</b>"))));

        var msg = r.SendTo(1).Message;
        Assert.False(msg.Html);
        Assert.StartsWith("<b>Тег & «имя»</b>\n", msg.Text, StringComparison.Ordinal);
    }

    private static Task<string> Register(MovieNightFactory f, TitleMetadata m)
    {
        f.Provider.Add(m);
        return Task.FromResult(m.Ref.ExternalId);
    }

    // ---------------- AC-7: клавиатура и ti ----------------

    [Fact]
    public async Task AC7_CardNotInCollection_HasAddAndBackToCollectionRows()
    {
        await using var f = await NewF();
        f.Provider.Add(Samples.Matrix());

        var r = await f.Click(1, "movienight:tt:movie:603");

        var card = r.SendTo(1).Message;
        var id = IdOfCard(card);
        Assert.True(Guid.TryParseExact(id, "D", out _));
        Assert.Equal(
            [[$"➕ Добавить в коллекцию|movienight:add:{id}:1"], ["« Моя коллекция|movienight:col:1"]],
            Rows(card));
    }

    [Fact]
    public async Task AC7_CardInCollection_HasRemoveAndBackToCollectionRows()
    {
        await using var f = await NewF();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());

        var r = await f.Click(1, "movienight:tt:movie:603");

        Assert.Equal(
            [[$"Удалить из коллекции|movienight:rm:{id}:1"], ["« Моя коллекция|movienight:col:1"]],
            Rows(r.SendTo(1).Message));
    }

    [Fact]
    public async Task AC7_Ti_EditsSameMessageIntoCardKeepingPage()
    {
        await using var f = await NewF();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());
        f.Sender.Clear();

        var r = await f.Click(1, $"movienight:ti:{id}:3", messageId: 909);

        Assert.Empty(r.Sends);
        var edit = r.Edit;
        Assert.Equal((1L, 909), (edit.ChatId, edit.MessageId!.Value));
        Assert.Equal(MatrixInCollectionCard, edit.Message.Text);
        Assert.Equal([[$"Удалить из коллекции|movienight:rm:{id}:3"], ["« Моя коллекция|movienight:col:3"]], Rows(edit.Message));
        Assert.Null(r.AnswerText);
    }

    [Fact]
    public async Task AC7_Ti_TitleFromSharedCatalogNotInMyCollection_ShowsAddButton()
    {
        await using var f = await NewF();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());
        f.Sender.Clear();

        var r = await f.Click(2, $"movienight:ti:{id}:1");

        var edit = r.Edit.Message;
        Assert.DoesNotContain("✓", edit.Text);
        Assert.Equal([[$"➕ Добавить в коллекцию|movienight:add:{id}:1"], ["« Моя коллекция|movienight:col:1"]], Rows(edit));
        Assert.Equal(1, f.CollectionCount(1));
        Assert.Equal(0, f.CollectionCount(2));
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData(":0", 1)]
    [InlineData(":abc", 1)]
    [InlineData(":-3", 1)]
    [InlineData(":+2", 1)]
    [InlineData(": 2", 1)]
    [InlineData(":99999999999", 1)]
    [InlineData(":2", 2)]
    [InlineData(":2147483647", int.MaxValue)]
    public async Task AC7_Ti_PageIsParsedWithFallbackToFirst(string suffix, int expectedPage)
    {
        await using var f = await NewF();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());
        f.Sender.Clear();

        var r = await f.Click(1, $"movienight:ti:{id}{suffix}");

        Assert.Equal(
            [[$"Удалить из коллекции|movienight:rm:{id}:{expectedPage}"], [$"« Моя коллекция|movienight:col:{expectedPage}"]],
            Rows(r.Edit.Message));
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("notaguid")]
    [InlineData("noHyphens")]
    [InlineData("")]
    public async Task AC7_Ti_UnknownOrMalformedId_AlertAndEditsIntoCollectionList(string kind)
    {
        await using var f = await NewF();
        var id = kind switch
        {
            "unknown" => Guid36(),
            "noHyphens" => Guid.NewGuid().ToString("N"),
            "" => "",
            _ => "abc",
        };

        var r = await f.Click(1, $"movienight:ti:{id}:1", messageId: 12);

        Assert.Equal(TitleNotFound, r.AnswerText);
        Assert.True(r.AnswerAlert);
        Assert.Empty(r.Sends);
        Assert.Equal(EmptyCollection, r.Edit.Message.Text);
        Assert.Equal(12, r.Edit.MessageId);
    }

    [Fact]
    public async Task AC7_Ti_UnknownIdWithNonEmptyCollection_EditsIntoListOfRequestedPage()
    {
        await using var f = await NewF();
        var ids = await SeedOrderedAsync(f, 1, 11);
        f.Sender.Clear();

        var r = await f.Click(1, $"movienight:ti:{Guid36()}:2");

        Assert.Equal(TitleNotFound, r.AnswerText);
        Assert.True(r.AnswerAlert);
        Assert.Equal(CollectionTitle(11, 2, 2), r.Edit.Message.Text);
        Assert.Equal(SeedRow(0, ids[0], 2), Rows(r.Edit.Message)[0][0]);
    }

    [Fact]
    public async Task Scenario1_FindOpenAddFlow_CardChangesToInCollectionWithRemoveButton()
    {
        await using var f = await NewF();
        f.Provider.Add(Samples.Matrix());
        await f.Cmd(1, "find", "матрица");

        var opened = await f.Click(1, "movienight:tt:movie:603", messageId: 10);
        var id = IdOfCard(opened.SendTo(1).Message);
        var added = await f.Click(1, $"movienight:add:{id}:1", messageId: 11);

        Assert.Equal(Added, added.AnswerText);
        Assert.Equal(MatrixInCollectionCard, added.Edit.Message.Text);
        Assert.Equal(11, added.Edit.MessageId);
        Assert.Equal(
            [[$"Удалить из коллекции|movienight:rm:{id}:1"], ["« Моя коллекция|movienight:col:1"]],
            Rows(added.Edit.Message));
    }
}
