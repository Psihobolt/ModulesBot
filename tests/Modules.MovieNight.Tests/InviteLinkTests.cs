using System.Net;
using System.Text.Json;
using Bot.Platform.Tests.Helpers;
using Modules.MovieNight.Tests.Helpers;
using static Modules.MovieNight.Tests.Helpers.BotDriver;

namespace Modules.MovieNight.Tests;

// TEST-2 (011): AC-3, AC-4, AC-5, AC-6, AC-12 и удалённый маршрут (AC-10)
public class InviteLinkTests
{
    private static readonly TimeSpan Ten = TimeSpan.FromMinutes(10);

    private static async Task<(MovieNightFactory F, string Id)> Setup(params long[] members)
    {
        var f = new MovieNightFactory();
        await f.SeedDefaultsAsync(5);
        var g = await f.CreateGroupAsync(1, "Мы с Петей");
        var id = g.GetProperty("id").GetString()!;
        // Вступление первых участников — по временной ссылке владельца (не затрагивает проверяемые коды).
        if (members.Length > 0)
        {
            var code = await f.InviteCodeAsync(1, id);
            foreach (var m in members) await f.JoinAsync(m, code);
        }

        f.Sender.Clear();
        return (f, id);
    }

    private static DateTimeOffset Expires(JsonElement invite) => invite.GetProperty("expiresAt").GetDateTimeOffset();

    // ---------------- AC-3 ----------------

    [Fact]
    public async Task AC3_NonOwnerMember_Gets200WithCodeLinksAndExpiryFromClockPlusLifetime()
    {
        var (f, id) = await Setup(2);
        await using var _ = f;
        f.Clock.UtcNow = TestInitData.DefaultNow.AddMinutes(3);

        var response = await f.PostAsync(2, $"/api/movienight/groups/{id}/invites");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var invite = await ApiCall.JsonAsync(response);
        var code = invite.GetProperty("code").GetString()!;
        Assert.Matches("^[A-Za-z0-9]{10}$", code);
        Assert.Equal(MiniLink(code), invite.GetProperty("miniAppLink").GetString());
        Assert.Equal(BotLink(code), invite.GetProperty("botLink").GetString());
        Assert.Equal(f.Clock.UtcNow + Ten, Expires(invite));
        Assert.Equal(2, f.Scalar($"SELECT CreatedBy FROM movienight_invites WHERE Code = '{code}'"));
        Assert.Equal(id, f.ScalarString($"SELECT GroupId FROM movienight_invites WHERE Code = '{code}'"), ignoreCase: true);
        Assert.Empty(f.Sender.Sent);   // уведомлений нет
    }

    [Fact]
    public async Task AC3_Owner_AlsoGets200()
    {
        var (f, id) = await Setup();
        await using var _ = f;

        var invite = await f.CreateInviteAsync(1, id);

        Assert.Equal(1, f.Scalar($"SELECT CreatedBy FROM movienight_invites WHERE Code = '{invite.GetProperty("code").GetString()}'"));
    }

    [Fact]
    public async Task AC3_EveryCallCreatesNewCodeAndEarlierCodesOfAnyoneKeepWorking()
    {
        var (f, id) = await Setup(2);
        await using var _ = f;
        f.Codes.Enqueue("FIRSTcod01", "SECONDcod2", "THIRDcod03");
        var first = await f.InviteCodeAsync(1, id);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await f.InviteCodeAsync(2, id);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var third = await f.InviteCodeAsync(2, id);

        Assert.Equal(["FIRSTcod01", "SECONDcod2", "THIRDcod03"], [first, second, third]);
        Assert.Equal(4, f.Scalar("SELECT COUNT(DISTINCT Code) FROM movienight_invites"));   // + код, по которому в Setup вступил участник 2
        foreach (var code in new[] { first, second, third })
            Assert.Equal(HttpStatusCode.OK, (await f.GetAsync(3, $"/api/movienight/invites/{code}")).StatusCode);
        // «Многоразовая в пределах срока» (решение 1-A): двое вступают по одному коду.
        await f.JoinAsync(3, first);
        await f.JoinAsync(4, first);
        var members = MovieNightFactory.MemberIds(await f.GetGroupAsync(1, id));
        Assert.Equal(new long[] { 1, 2, 3, 4 }, members);
    }

    [Fact]
    public async Task AC3_ExpiresAtUsesConfiguredLifetime()
    {
        await using var f = new MovieNightFactory { InviteLifetime = "00:45:00" };
        var g = await f.CreateGroupAsync(1);

        var invite = await f.CreateInviteAsync(1, g.GetProperty("id").GetString()!);

        Assert.Equal(f.Clock.UtcNow + TimeSpan.FromMinutes(45), Expires(invite));
    }

    // ---------------- AC-4 ----------------

    [Fact]
    public async Task AC4_NonMember_Returns404GroupNotFoundAndNothingSaved()
    {
        var (f, id) = await Setup(2);
        await using var _ = f;
        var before = f.Scalar("SELECT COUNT(*) FROM movienight_invites");

        var response = await f.PostAsync(4, $"/api/movienight/groups/{id}/invites");

        await MovieNightFactory.AssertGroupProblemAsync(response, 404, "movienight_group_not_found", "Группа не найдена.");
        Assert.Equal(before, f.Scalar("SELECT COUNT(*) FROM movienight_invites"));
    }

    [Fact]
    public async Task AC4_NonexistentGroup_Returns404GroupNotFound()
    {
        var (f, _) = await Setup();
        await using var _ = f;

        var response = await f.PostAsync(1, $"/api/movienight/groups/{Guid.NewGuid()}/invites");

        await MovieNightFactory.AssertGroupProblemAsync(response, 404, "movienight_group_not_found", "Группа не найдена.");
    }

    [Fact]
    public async Task AC4_GroupWithZeroMembers_Returns404GroupNotFound()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        Assert.Equal(HttpStatusCode.NoContent, (await f.PostAsync(1, $"/api/movienight/groups/{id}/leave")).StatusCode);

        var response = await f.PostAsync(1, $"/api/movienight/groups/{id}/invites");

        await MovieNightFactory.AssertGroupProblemAsync(response, 404, "movienight_group_not_found", "Группа не найдена.");
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_invites"));
    }

    [Fact]
    public async Task AC4_NoBotUsername_Returns503InvitesDisabledAndNoCodeSaved()
    {
        await using var f = new MovieNightFactory { Username = null };
        var g = await f.CreateGroupAsync(1);

        var response = await f.PostAsync(1, $"/api/movienight/groups/{g.GetProperty("id").GetString()}/invites");

        await MovieNightFactory.AssertGroupProblemAsync(response, 503, "movienight_invites_disabled", InvitesDisabledText);
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_invites"));
    }

    [Fact]
    public async Task AC4_OrderNonMemberBeforeDisabled_NonMemberGets404NotServiceUnavailable()
    {
        await using var f = new MovieNightFactory { Username = null };
        var g = await f.CreateGroupAsync(1);

        var response = await f.PostAsync(2, $"/api/movienight/groups/{g.GetProperty("id").GetString()}/invites");

        await MovieNightFactory.AssertGroupProblemAsync(response, 404, "movienight_group_not_found", "Группа не найдена.");
    }

    // ---------------- AC-5 ----------------

    [Fact]
    public async Task AC5_OneTickBeforeExpiry_PreviewAndJoinSucceed()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        var invite = await f.CreateInviteAsync(1, id);
        var code = invite.GetProperty("code").GetString()!;
        f.Clock.UtcNow = Expires(invite) - TimeSpan.FromTicks(1);

        var preview = await f.GetAsync(3, $"/api/movienight/invites/{code}");
        var join = await f.PostAsync(3, $"/api/movienight/invites/{code}/join");

        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Equal(HttpStatusCode.OK, join.StatusCode);
        Assert.True((await ApiCall.JsonAsync(join)).GetProperty("joined").GetBoolean());
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM movienight_group_members WHERE UserId = 3"));
    }

    [Fact]
    public async Task AC5_ExactlyAtExpiry_BothReturn410InviteExpiredAndNobodyAdded()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        var invite = await f.CreateInviteAsync(1, id);
        var code = invite.GetProperty("code").GetString()!;
        f.Clock.UtcNow = Expires(invite);

        var preview = await f.GetAsync(3, $"/api/movienight/invites/{code}");
        var join = await f.PostAsync(3, $"/api/movienight/invites/{code}/join");

        await MovieNightFactory.AssertGroupProblemAsync(preview, 410, "movienight_invite_expired", InviteExpiredText);
        await MovieNightFactory.AssertGroupProblemAsync(join, 410, "movienight_invite_expired", InviteExpiredText);
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_group_members WHERE UserId = 3"));
    }

    [Fact]
    public async Task AC5_LongAfterExpiry_Returns410()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        var code = await f.InviteCodeAsync(1, id);
        f.Clock.Advance(TimeSpan.FromHours(20));   // initData живёт сутки: дольше нельзя

        await MovieNightFactory.AssertGroupProblemAsync(await f.GetAsync(3, $"/api/movienight/invites/{code}"),
            410, "movienight_invite_expired", InviteExpiredText);
    }

    // ---------------- AC-6: порядок проверок ----------------

    [Theory]
    [InlineData("short")]
    [InlineData("AB12cd34EFX")]
    [InlineData("AB12cd34E-")]
    [InlineData("ZZZZZZZZZZ")]   // формат верен, код неизвестен
    public async Task AC6_Step1_MalformedOrUnknownCode_Returns404InviteNotFoundForPreviewAndJoin(string code)
    {
        var (f, _) = await Setup();
        await using var _ = f;

        await MovieNightFactory.AssertGroupProblemAsync(await f.GetAsync(3, $"/api/movienight/invites/{code}"),
            404, "movienight_invite_not_found", InviteInvalid);
        await MovieNightFactory.AssertGroupProblemAsync(await f.PostAsync(3, $"/api/movienight/invites/{code}/join"),
            404, "movienight_invite_not_found", InviteInvalid);
    }

    [Fact]
    public async Task AC6_Step1_RevokedCode_Returns404EvenWhenSameCodeIsAlsoPresentAndExpired()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        f.Exec($"INSERT INTO movienight_revoked_invite_codes (Code, GroupId, RevokedAt) VALUES ('REVOKEDcod', '{id.ToUpperInvariant()}', '2026-01-01T00:00:00+00:00')");

        await MovieNightFactory.AssertGroupProblemAsync(await f.GetAsync(3, "/api/movienight/invites/REVOKEDcod"),
            404, "movienight_invite_not_found", InviteInvalid);
        await MovieNightFactory.AssertGroupProblemAsync(await f.PostAsync(3, "/api/movienight/invites/REVOKEDcod/join"),
            404, "movienight_invite_not_found", InviteInvalid);
    }

    [Fact]
    public async Task AC6_Step1Before2_Step2_GroupWithoutMembers_Returns404EvenIfCodeExpired()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        var code = await f.InviteCodeAsync(1, id);
        await f.PostAsync(1, $"/api/movienight/groups/{id}/leave");
        f.Clock.Advance(TimeSpan.FromHours(1));
        f.Sender.Clear();

        await MovieNightFactory.AssertGroupProblemAsync(await f.GetAsync(3, $"/api/movienight/invites/{code}"),
            404, "movienight_invite_not_found", InviteInvalid);
        await MovieNightFactory.AssertGroupProblemAsync(await f.PostAsync(3, $"/api/movienight/invites/{code}/join"),
            404, "movienight_invite_not_found", InviteInvalid);
        Assert.Empty(f.Sender.Sent);
    }

    [Fact]
    public async Task AC6_Step3Before5_AlreadyMemberWithExpiredCode_PreviewAlreadyMemberJoinFalse()
    {
        var (f, id) = await Setup(2);
        await using var _ = f;
        var code = await f.InviteCodeAsync(1, id);
        f.Clock.Advance(TimeSpan.FromHours(1));
        f.Sender.Clear();

        var preview = await f.GetAsync(2, $"/api/movienight/invites/{code}");
        var join = await f.PostAsync(2, $"/api/movienight/invites/{code}/join");

        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.True((await ApiCall.JsonAsync(preview)).GetProperty("alreadyMember").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, join.StatusCode);
        Assert.False((await ApiCall.JsonAsync(join)).GetProperty("joined").GetBoolean());
        Assert.Empty(f.Sender.Sent);   // участнику «истёкшая» — не повод для AC-7
    }

    [Fact]
    public async Task AC6_Step3Before4_MemberWhoIsAlsoInBanList_PreviewAndJoinStillOk()
    {
        var (f, id) = await Setup(2);
        await using var _ = f;
        var code = await f.InviteCodeAsync(1, id);
        f.Exec($"INSERT INTO movienight_group_bans (GroupId, UserId, BannedAt, BannedBy) VALUES ('{id.ToUpperInvariant()}', 2, '2026-01-01T00:00:00+00:00', 1)");

        var preview = await f.GetAsync(2, $"/api/movienight/invites/{code}");
        var join = await f.PostAsync(2, $"/api/movienight/invites/{code}/join");

        Assert.True((await ApiCall.JsonAsync(preview)).GetProperty("alreadyMember").GetBoolean());
        Assert.False((await ApiCall.JsonAsync(join)).GetProperty("joined").GetBoolean());
    }

    [Fact]
    public async Task AC6_Step4Before5_BannedWithExpiredCode_Returns403BannedNot410AndNoNotice()
    {
        var (f, id) = await Setup(2);
        await using var _ = f;
        var code = await f.InviteCodeAsync(2, id);   // создатель — не владелец, бан снять не может
        f.Exec($"INSERT INTO movienight_group_bans (GroupId, UserId, BannedAt, BannedBy) VALUES ('{id.ToUpperInvariant()}', 3, '2026-01-01T00:00:00+00:00', 1)");
        f.Clock.Advance(TimeSpan.FromHours(1));
        f.Sender.Clear();

        await MovieNightFactory.AssertGroupProblemAsync(await f.GetAsync(3, $"/api/movienight/invites/{code}"),
            403, "movienight_banned", BannedText);
        await MovieNightFactory.AssertGroupProblemAsync(await f.PostAsync(3, $"/api/movienight/invites/{code}/join"),
            403, "movienight_banned", BannedText);
        Assert.Empty(f.Sender.Sent);
        Assert.Equal(0, f.Scalar($"SELECT COUNT(*) FROM movienight_invites WHERE Code = '{code}' AND ExpiredNoticeAt IS NOT NULL"));
    }

    [Fact]
    public async Task AC6_Step5Before6_ExpiredCodeAndUserAtGroupLimit_Returns410Not409()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        var code = await f.InviteCodeAsync(1, id);
        for (var i = 0; i < 20; i++) await f.CreateGroupAsync(3, $"G{i}");
        f.Clock.Advance(TimeSpan.FromHours(1));

        var response = await f.PostAsync(3, $"/api/movienight/invites/{code}/join");

        await MovieNightFactory.AssertGroupProblemAsync(response, 410, "movienight_invite_expired", InviteExpiredText);
    }

    [Fact]
    public async Task AC6_Step6Before7_ActiveCodeAndUserAtGroupLimit_Returns409AndNotAdded()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        var code = await f.InviteCodeAsync(1, id);
        for (var i = 0; i < 20; i++) await f.CreateGroupAsync(3, $"G{i}");

        var response = await f.PostAsync(3, $"/api/movienight/invites/{code}/join");

        await MovieNightFactory.AssertGroupProblemAsync(response, 409, "movienight_group_limit", LimitText);
        Assert.Equal(20, f.Scalar("SELECT COUNT(*) FROM movienight_group_members WHERE UserId = 3"));
    }

    [Fact]
    public async Task AC6_Step7_Success_JoinAddsMember()
    {
        var (f, id) = await Setup(2);
        await using var _ = f;
        var code = await f.InviteCodeAsync(2, id);

        var join = await f.JoinAsync(3, code);

        Assert.True(join.GetProperty("joined").GetBoolean());
        Assert.Equal([1L, 2L, 3L], MovieNightFactory.MemberIds(join.GetProperty("group")));
    }

    // ---------------- AC-10 (часть): маршрут перевыпуска удалён ----------------

    [Fact]
    public async Task AC10_OldRegenerateRoute_Returns404NotFoundForOwnerAndNothingCreated()
    {
        var (f, id) = await Setup();
        await using var _ = f;

        var response = await f.PostAsync(1, $"/api/movienight/groups/{id}/invite");

        await ApiCall.AssertProblemAsync(response, 404, "not_found");
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_invites"));
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_revoked_invite_codes"));
    }

    // ---------------- AC-12 ----------------

    [Theory]
    [InlineData(null, 10)]
    [InlineData("00:01:00", 1)]
    [InlineData("00:45:00", 45)]
    [InlineData("1.00:00:00", 1440)]
    public async Task AC12_GroupDtoInvites_EnabledWithLifetimeMinutesAndNoCodeFields(string? lifetime, int minutes)
    {
        await using var f = new MovieNightFactory { InviteLifetime = lifetime };
        var created = await f.CreateGroupAsync(1);
        var id = created.GetProperty("id").GetString()!;

        var body = await f.GetGroupAsync(1, id);

        var invites = body.GetProperty("invites");
        Assert.True(invites.GetProperty("enabled").GetBoolean());
        Assert.Equal(minutes, invites.GetProperty("lifetimeMinutes").GetInt32());
        Assert.False(body.TryGetProperty("invite", out _));
        Assert.DoesNotContain("\"code\"", body.GetRawText());
        Assert.DoesNotContain("miniAppLink", body.GetRawText());
        Assert.DoesNotContain("botLink", body.GetRawText());
    }

    [Fact]
    public async Task AC12_NoBotUsername_InvitesEnabledFalse()
    {
        await using var f = new MovieNightFactory { Username = null };
        var created = await f.CreateGroupAsync(1);

        var body = await f.GetGroupAsync(1, created.GetProperty("id").GetString()!);

        Assert.False(body.GetProperty("invites").GetProperty("enabled").GetBoolean());
        Assert.Equal(10, body.GetProperty("invites").GetProperty("lifetimeMinutes").GetInt32());
    }

    [Fact]
    public async Task AC12_JoinResultAndRenameAlsoUseInvitesShape()
    {
        var (f, id) = await Setup();
        await using var _ = f;
        var code = await f.InviteCodeAsync(1, id);

        var join = await f.JoinAsync(2, code);
        var rename = await ApiCall.JsonAsync(await f.PutAsync(1, $"/api/movienight/groups/{id}/name", MovieNightFactory.NameBody("Новое")));

        Assert.True(join.GetProperty("group").GetProperty("invites").GetProperty("enabled").GetBoolean());
        Assert.True(rename.GetProperty("invites").GetProperty("enabled").GetBoolean());
        Assert.False(join.GetProperty("group").TryGetProperty("invite", out var joinInvite));
        Assert.False(rename.TryGetProperty("invite", out var renameInvite));
    }
}
