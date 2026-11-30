using Modules.MovieNight.Tests.Helpers;
using static Modules.MovieNight.Tests.Helpers.BotDriver;

namespace Modules.MovieNight.Tests;

// TEST-6 (011): бот — AC-19 («Пригласить» создаёт временную ссылку), AC-21 (/start и «Вступить»: истёк / бан).
// AC-20 (устаревшие newlink/newlinkok) — BotOwnerActionsTests.AC12_Obsolete_*.
public class BotInviteTtlTests
{
    private const string Name = "Мы с Петей";

    /// <summary>1 Аня (владелец), 2 Петя, 3 Вася, 4 Гоша; ссылка Пети создана.</summary>
    private static async Task<(MovieNightFactory F, string Id)> Setup(string? lifetime = null, string? username = "MovieNightBot")
    {
        var f = new MovieNightFactory { PublicUrl = "https://example.test/", Username = username, InviteLifetime = lifetime };
        await f.SeedDefaultsAsync(4);
        var (id, _) = await f.GroupWithAsync(Name, 1, 2);
        f.Sender.Clear();
        return (f, id);
    }

    // ---------------- AC-19 ----------------

    [Fact]
    public async Task AC19_MemberPressesInvite_CodeCreatedByPresserMessageHasTextWithLifetimeAndKeyboard()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        f.Codes.Enqueue("BOTcode001");
        var before = f.Scalar("SELECT COUNT(*) FROM movienight_invites");

        var r = await f.Click(2, $"movienight:invite:{id}");

        Assert.Equal(before + 1, f.Scalar("SELECT COUNT(*) FROM movienight_invites"));
        Assert.Equal(2, f.Scalar("SELECT CreatedBy FROM movienight_invites WHERE Code = 'BOTcode001'"));
        var msg = r.SendTo(2).Message;
        Assert.Equal($"{ShareText(Name)}!\nОткрыть приложение: {MiniLink("BOTcode001")}\nЧерез бота: {BotLink("BOTcode001")}\nСсылка действует 10 минут.", msg.Text);
        AssertInviteKeyboard(msg, Name, "BOTcode001");
    }

    [Fact]
    public async Task AC19_EachPressCreatesNewCode_OwnerToo()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        f.Codes.Enqueue("BOTcode001", "BOTcode002");

        var first = await f.Click(1, $"movienight:invite:{id}");
        var second = await f.Click(1, $"movienight:invite:{id}");

        Assert.Contains("BOTcode001", first.SendTo(1).Message.Text);
        Assert.Contains("BOTcode002", second.SendTo(1).Message.Text);
        Assert.Equal(2, f.Scalar("SELECT COUNT(*) FROM movienight_invites WHERE Code IN ('BOTcode001', 'BOTcode002') AND CreatedBy = 1"));
    }

    [Theory]
    [InlineData("00:01:00", "1 минуту")]
    [InlineData("00:02:00", "2 минуты")]
    [InlineData("00:05:00", "5 минут")]
    [InlineData("00:11:00", "11 минут")]
    [InlineData("00:21:00", "21 минуту")]
    [InlineData("00:22:00", "22 минуты")]
    [InlineData("00:25:00", "25 минут")]
    [InlineData("01:00:00", "60 минут")]
    public async Task AC19_LifetimeLineUsesRussianPluralOfConfiguredMinutes(string lifetime, string expected)
    {
        var (f, id) = await Setup(lifetime);
        await using var _ = f;

        var r = await f.Click(2, $"movienight:invite:{id}");

        Assert.EndsWith($"\nСсылка действует {expected}.", r.SendTo(2).Message.Text);
    }

    [Fact]
    public async Task AC19_InvitesDisabled_AlertAndNoCodeCreated()
    {
        var (f, id) = await Setup(username: null);
        await using var _ = f;

        var r = await f.Click(2, $"movienight:invite:{id}");

        Assert.Equal("Ссылка-приглашение недоступна", r.AnswerText);
        Assert.True(r.AnswerAlert);
        Assert.Empty(r.Sends);
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_invites"));
    }

    [Fact]
    public async Task AC19_NonMemberPressesInvite_NotInGroupAndNoCodeCreated()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        var before = f.Scalar("SELECT COUNT(*) FROM movienight_invites");

        var r = await f.Click(4, $"movienight:invite:{id}");

        Assert.Equal(NotInGroup, r.AnswerText);
        Assert.Empty(r.Sends);
        Assert.Equal(before, f.Scalar("SELECT COUNT(*) FROM movienight_invites"));
    }

    [Fact]
    public async Task AC19_OwnerCard_HasNoNewLinkButtonAndMemberCardNeither()
    {
        var (f, id) = await Setup();
        await using var _ = f;

        var owner = await f.Click(1, $"movienight:g:{id}");
        var member = await f.Click(2, $"movienight:g:{id}");

        Assert.DoesNotContain(Buttons(owner.Edit.Message), b => b.Contains("newlink", StringComparison.Ordinal));
        Assert.DoesNotContain(Buttons(member.Edit.Message), b => b.Contains("newlink", StringComparison.Ordinal));
        Assert.Contains($"Пригласить|movienight:invite:{id}", Buttons(owner.Edit.Message));
    }

    // ---------------- AC-21 ----------------

    /// <summary>Вася (3) вступает по ссылке владельца и тут же исключается владельцем (бан с текущим временем).</summary>
    private static async Task BanVasya(MovieNightFactory f, string id)
    {
        await f.JoinAsync(3, await f.InviteCodeAsync(1, id));
        Assert.Equal(System.Net.HttpStatusCode.NoContent, (await f.DeleteAsync(1, $"/api/movienight/groups/{id}/members/3")).StatusCode);
    }

    private static async Task<(string Code, string Id)> ExpiredCodeOfPetya(MovieNightFactory f, string id)
    {
        var code = await f.InviteCodeAsync(2, id);
        f.Clock.Advance(TimeSpan.FromMinutes(11));
        f.Sender.Clear();
        return (code, id);
    }

    [Fact]
    public async Task AC21_StartWithExpiredCode_RepliesInviteExpiredWithoutKeyboardAndCreatorGetsNotice()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        var (code, _) = await ExpiredCodeOfPetya(f, id);

        var r = await f.Start(3, "movienight_join_" + code);

        var msg = r.SendTo(3).Message;
        Assert.Equal(InviteExpiredText, msg.Text);
        AssertNoKeyboard(msg);
        Assert.Empty(r.Edits);
        Assert.Equal([ExpiredNoticeText("Вася", Name)], f.Sender.TextsTo(2));
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_group_members WHERE UserId = 3"));
    }

    [Fact]
    public async Task AC21_JoinButtonWithExpiredCode_EditsIntoInviteExpiredAndCreatorGetsNotice()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        var (code, _) = await ExpiredCodeOfPetya(f, id);

        var r = await f.Click(3, $"movienight:join:{code}", messageId: 77);

        Assert.Equal(77, r.Edit.MessageId);
        Assert.Equal(InviteExpiredText, r.Edit.Message.Text);
        AssertNoKeyboard(r.Edit.Message);
        Assert.DoesNotContain(r.Sends, s => s.ChatId == 3);
        Assert.Equal([ExpiredNoticeText("Вася", Name)], f.Sender.TextsTo(2));
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_group_members WHERE UserId = 3"));
    }

    [Fact]
    public async Task AC21_PreviewStartedWhileActiveThenButtonPressedAfterExpiry_ExpiredAndOneNotice()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        var code = await f.InviteCodeAsync(2, id);
        var preview = await f.Start(3, "movienight_join_" + code);
        Assert.Contains("Вступить|movienight:join:" + code, Buttons(preview.SendTo(3).Message));
        f.Clock.Advance(TimeSpan.FromMinutes(10));
        f.Sender.Clear();

        var press = await f.Click(3, $"movienight:join:{code}");
        await f.Click(3, $"movienight:join:{code}");
        await f.Start(4, "movienight_join_" + code);

        Assert.Equal(InviteExpiredText, press.Edit.Message.Text);
        Assert.Equal([ExpiredNoticeText("Вася", Name)], f.Sender.TextsTo(2));   // одно на код, всем попыткам
    }

    [Fact]
    public async Task AC21_ExistingMemberWithExpiredCode_GetsAlreadyInGroupNoNotice()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        var (code, _) = await ExpiredCodeOfPetya(f, id);

        var r = await f.Start(2, "movienight_join_" + code);

        Assert.Equal($"Вы уже в группе «{Name}».", r.SendTo(2).Message.Text);
        Assert.Empty(f.Sender.TextsTo(1));
    }

    [Fact]
    public async Task AC21_StartBanned_RepliesBannedWithoutKeyboardAndNoExpiredNotice()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        await BanVasya(f, id);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var code = await f.InviteCodeAsync(2, id);
        f.Clock.Advance(TimeSpan.FromHours(1));   // и код уже истёк: бан главнее
        f.Sender.Clear();

        var r = await f.Start(3, "movienight_join_" + code);

        var msg = r.SendTo(3).Message;
        Assert.Equal(BannedText, msg.Text);
        AssertNoKeyboard(msg);
        Assert.Empty(f.Sender.TextsTo(2));
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_group_members WHERE UserId = 3"));
    }

    [Fact]
    public async Task AC21_JoinButtonBanned_EditsIntoBanned()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        await BanVasya(f, id);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var code = await f.InviteCodeAsync(2, id);
        f.Sender.Clear();

        var r = await f.Click(3, $"movienight:join:{code}", messageId: 9);

        Assert.Equal(9, r.Edit.MessageId);
        Assert.Equal(BannedText, r.Edit.Message.Text);
        AssertNoKeyboard(r.Edit.Message);
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_group_members WHERE UserId = 3"));
    }

    [Fact]
    public async Task AC21_BannedWithOwnerLinkCreatedAfterBan_PreviewThenJoinReturnsHimIn()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        await BanVasya(f, id);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        f.Codes.Enqueue("OWNERcode1");
        var link = await f.Click(1, $"movienight:invite:{id}");
        Assert.Contains("OWNERcode1", link.SendTo(1).Message.Text);
        f.Sender.Clear();

        var preview = await f.Start(3, "movienight_join_OWNERcode1");
        var join = await f.Click(3, "movienight:join:OWNERcode1");

        Assert.StartsWith($"Приглашение в группу «{Name}»", preview.SendTo(3).Message.Text);
        Assert.StartsWith($"Группа «{Name}»", join.Edit.Message.Text);
        Assert.Equal(1, f.Scalar($"SELECT COUNT(*) FROM movienight_group_members WHERE UserId = 3 AND GroupId = '{id.ToUpperInvariant()}'"));
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_group_bans"));
    }
}
