using System.Globalization;
using System.Net;
using Bot.Platform.Tests.Helpers;
using Modules.MovieNight.Tests.Helpers;
using static Modules.MovieNight.Tests.Helpers.BotDriver;

namespace Modules.MovieNight.Tests;

// TEST-3 (011): AC-8 (бан при исключении), AC-9 (кто снимает запрет)
public class BanAndReturnTests
{
    private const string GroupName = "Мы с Петей";
    private static readonly DateTimeOffset T0 = TestInitData.DefaultNow;

    /// <summary>1 Аня (владелец), 2 Петя, 3 Вася — участники; 4 Гоша, 5 Дима — посторонние.</summary>
    private static async Task<(MovieNightFactory F, string Id)> Setup()
    {
        var f = new MovieNightFactory();
        await f.SeedDefaultsAsync(5);
        var (id, _) = await f.GroupWithAsync(GroupName, 1, 2, 3);
        f.Sender.Clear();
        return (f, id);
    }

    private static long Bans(MovieNightFactory f, long userId) =>
        f.Scalar($"SELECT COUNT(*) FROM movienight_group_bans WHERE UserId = {userId}");

    private static DateTimeOffset BannedAt(MovieNightFactory f, long userId) =>
        DateTimeOffset.Parse(
            f.ScalarString($"SELECT BannedAt FROM movienight_group_bans WHERE UserId = {userId}")!, CultureInfo.InvariantCulture);

    private static Task<HttpResponseMessage> Kick(MovieNightFactory f, string id, long target) =>
        f.DeleteAsync(1, $"/api/movienight/groups/{id}/members/{target}");

    // ---------------- AC-8 ----------------

    [Fact]
    public async Task AC8_OwnerKicksViaApi_BanRecordedWithTimeAndExecutorAndRemovedNoticeSent()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        f.Clock.UtcNow = T0.AddMinutes(5);

        var response = await Kick(f, id, 2);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(1, Bans(f, 2));
        Assert.Equal(f.Clock.UtcNow, BannedAt(f, 2));
        Assert.Equal(1, f.Scalar("SELECT BannedBy FROM movienight_group_bans WHERE UserId = 2"));
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_group_members WHERE UserId = 2"));
        Assert.Equal([RemovedText(GroupName)], f.Sender.TextsTo(2));
        Assert.Equal(0, Bans(f, 3));
    }

    [Fact]
    public async Task AC8_OwnerKicksViaBotKickOk_SameBanAsViaApi()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        var seq = f.Scalar("SELECT JoinSeq FROM movienight_group_members WHERE UserId = 2");

        await f.Click(1, $"movienight:kickok:{id}:{seq}");

        Assert.Equal(1, Bans(f, 2));
        Assert.Equal(1, f.Scalar("SELECT BannedBy FROM movienight_group_bans WHERE UserId = 2"));
        Assert.Equal([RemovedText(GroupName)], f.Sender.TextsTo(2));
    }

    [Fact]
    public async Task AC8_SecondKickAfterReturn_UpdatesBannedAtInsteadOfDuplicating()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        // Запись бана уже есть (давнишняя), участник при этом состоит в группе — повторное исключение обновляет время.
        f.Exec($"INSERT INTO movienight_group_bans (GroupId, UserId, BannedAt, BannedBy) VALUES ('{id.ToUpperInvariant()}', 2, '2026-01-01T00:00:00+00:00', 1)");
        f.Clock.UtcNow = T0.AddHours(2);

        await Kick(f, id, 2);

        Assert.Equal(1, Bans(f, 2));
        Assert.Equal(f.Clock.UtcNow, BannedAt(f, 2));
    }

    [Fact]
    public async Task AC8_Leave_DoesNotCreateBanAndOldLinkStillWorks()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        var code = await f.InviteCodeAsync(1, id);

        await f.PostAsync(2, $"/api/movienight/groups/{id}/leave");
        var rejoin = await f.JoinAsync(2, code);

        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_group_bans"));
        Assert.True(rejoin.GetProperty("joined").GetBoolean());
    }

    [Theory]
    [InlineData("self")]
    [InlineData("stranger")]
    public async Task AC8_RejectedKick_CreatesNoBan(string kind)
    {
        var (f, id) = await Setup();
        await using var _ = f;

        var response = kind == "self" ? await Kick(f, id, 1) : await Kick(f, id, 5);

        Assert.Equal(kind == "self" ? HttpStatusCode.BadRequest : HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_group_bans"));
    }

    [Fact]
    public async Task AC8_NonOwnerKick_Returns403AndCreatesNoBan()
    {
        var (f, id) = await Setup();
        await using var _ = f;

        var response = await f.DeleteAsync(2, $"/api/movienight/groups/{id}/members/3");

        await MovieNightFactory.AssertGroupProblemAsync(response, 403, "movienight_not_owner", "Это может сделать только владелец группы.");
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_group_bans"));
    }

    // ---------------- AC-9 ----------------

    [Theory]
    [InlineData("preview")]
    [InlineData("join")]
    public async Task AC9_BannedWithNonOwnerCodeCreatedAfterBan_Returns403BannedAndStaysOut(string action)
    {
        var (f, id) = await Setup();
        await using var _ = f;
        await Kick(f, id, 2);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var code = await f.InviteCodeAsync(3, id);   // Вася — не владелец

        var response = action == "preview"
            ? await f.GetAsync(2, $"/api/movienight/invites/{code}")
            : await f.PostAsync(2, $"/api/movienight/invites/{code}/join");

        await MovieNightFactory.AssertGroupProblemAsync(response, 403, "movienight_banned", BannedText);
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_group_members WHERE UserId = 2"));
        Assert.Equal(1, Bans(f, 2));
    }

    [Theory]
    [InlineData("preview")]
    [InlineData("join")]
    public async Task AC9_BannedWithOwnerCodeCreatedBeforeBan_Returns403(string action)
    {
        var (f, id) = await Setup();
        await using var _ = f;
        var code = await f.InviteCodeAsync(1, id);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        await Kick(f, id, 2);

        var response = action == "preview"
            ? await f.GetAsync(2, $"/api/movienight/invites/{code}")
            : await f.PostAsync(2, $"/api/movienight/invites/{code}/join");

        await MovieNightFactory.AssertGroupProblemAsync(response, 403, "movienight_banned", BannedText);
        Assert.Equal(1, Bans(f, 2));
    }

    [Fact]
    public async Task AC9_OwnerCodeCreatedAtSameInstantAsBan_StillForbiddenBecauseStrictlyAfterIsRequired()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        await Kick(f, id, 2);   // часы фиксированы: ссылка создаётся в тот же момент
        var code = await f.InviteCodeAsync(1, id);

        var response = await f.PostAsync(2, $"/api/movienight/invites/{code}/join");

        await MovieNightFactory.AssertGroupProblemAsync(response, 403, "movienight_banned", BannedText);
    }

    [Fact]
    public async Task AC9_OwnerCodeCreatedOneTickAfterBan_PreviewOkAndBanKeptUntilJoin()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        await Kick(f, id, 2);
        f.Clock.Advance(TimeSpan.FromTicks(1));
        var code = await f.InviteCodeAsync(1, id);

        var preview = await f.GetAsync(2, $"/api/movienight/invites/{code}");

        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Equal(1, Bans(f, 2));   // превью бан не снимает
    }

    [Fact]
    public async Task AC9_OwnerCodeAfterBan_JoinSucceedsAndBanRemovedInSameStep()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        await Kick(f, id, 2);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var code = await f.InviteCodeAsync(1, id);

        var join = await f.JoinAsync(2, code);

        Assert.True(join.GetProperty("joined").GetBoolean());
        Assert.Equal(0, Bans(f, 2));
        var members = MovieNightFactory.MemberIds(await f.GetGroupAsync(1, id));
        Assert.Equal(new long[] { 1, 3, 2 }, members);
        // После возврата ссылка не-владельца (создана позже) его больше не блокирует: он участник.
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var other = await f.InviteCodeAsync(3, id);
        Assert.False((await ApiCall.JsonAsync(await f.PostAsync(2, $"/api/movienight/invites/{other}/join"))).GetProperty("joined").GetBoolean());
    }

    [Fact]
    public async Task AC9_BanLiftingCodeButGroupLimitReached_Returns409AndBanKept()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        await Kick(f, id, 2);
        for (var i = 0; i < 20; i++) await f.CreateGroupAsync(2, $"G{i}");
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var code = await f.InviteCodeAsync(1, id);

        var response = await f.PostAsync(2, $"/api/movienight/invites/{code}/join");

        await ApiCall.AssertProblemAsync(response, 409, "movienight_group_limit");
        Assert.Equal(1, Bans(f, 2));
        Assert.Equal(0, f.Scalar($"SELECT COUNT(*) FROM movienight_group_members WHERE UserId = 2 AND GroupId = '{id.ToUpperInvariant()}'"));
    }

    [Fact]
    public async Task AC9_OtherUsersAreNotAffectedByBanOfOne()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        await Kick(f, id, 2);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var code = await f.InviteCodeAsync(3, id);

        var join = await f.JoinAsync(4, code);

        Assert.True(join.GetProperty("joined").GetBoolean());
    }

    [Fact]
    public async Task AC9_OwnerLeavesAndGroupGetsNewOwner_BanIsKeptAndFormerOwnerCodeDoesNotLiftIt()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        await Kick(f, id, 3);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var formerOwnerCode = await f.InviteCodeAsync(1, id);
        await f.PostAsync(1, $"/api/movienight/groups/{id}/leave");   // владелец теперь 2
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var newOwnerCode = await f.InviteCodeAsync(2, id);

        var viaFormer = await f.PostAsync(3, $"/api/movienight/invites/{formerOwnerCode}/join");
        var viaNewOwner = await f.PostAsync(3, $"/api/movienight/invites/{newOwnerCode}/join");

        Assert.Equal(2, f.Scalar("SELECT OwnerId FROM movienight_groups"));
        await MovieNightFactory.AssertGroupProblemAsync(viaFormer, 403, "movienight_banned", BannedText);
        Assert.Equal(HttpStatusCode.OK, viaNewOwner.StatusCode);   // текущий владелец и ссылка создана после бана
        Assert.Equal(0, Bans(f, 3));
    }

    [Fact]
    public async Task AC9_OwnershipChangeKeepsBan_NonOwnerCodeStillForbidden()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        await Kick(f, id, 3);
        await f.PostAsync(1, $"/api/movienight/groups/{id}/leave");   // владелец теперь 2; Аня вышла
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var code = await f.InviteCodeAsync(2, id);
        await f.JoinAsync(1, code);                                    // Аня возвращается, но не владелец
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var anyaCode = await f.InviteCodeAsync(1, id);

        var response = await f.PostAsync(3, $"/api/movienight/invites/{anyaCode}/join");

        await MovieNightFactory.AssertGroupProblemAsync(response, 403, "movienight_banned", BannedText);
        Assert.Equal(1, Bans(f, 3));
    }

    [Fact]
    public async Task AC9_Scenario3_KickedFriendCannotReturnByMembersLinkButOwnerLinkLetsHimIn()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        await Kick(f, id, 3);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var petyaLink = await f.InviteCodeAsync(2, id);

        var denied = await f.PostAsync(3, $"/api/movienight/invites/{petyaLink}/join");
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var anyaLink = await f.InviteCodeAsync(1, id);
        var allowed = await f.JoinAsync(3, anyaLink);

        await MovieNightFactory.AssertGroupProblemAsync(denied, 403, "movienight_banned", BannedText);
        Assert.True(allowed.GetProperty("joined").GetBoolean());
    }

    [Fact]
    public async Task AC9_BannedCodeIsNotCheckedForExpiry_Returns403AndNoExpiredNotice()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        await Kick(f, id, 3);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var code = await f.InviteCodeAsync(2, id);
        f.Clock.Advance(TimeSpan.FromHours(2));
        f.Sender.Clear();

        var response = await f.GetAsync(3, $"/api/movienight/invites/{code}");

        await MovieNightFactory.AssertGroupProblemAsync(response, 403, "movienight_banned", BannedText);
        Assert.Empty(f.Sender.Sent);
    }
}
