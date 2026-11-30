using System.Globalization;
using System.Net;
using Bot.Platform.Messaging;
using Modules.MovieNight.Tests.Helpers;
using static Modules.MovieNight.Tests.Helpers.BotDriver;

namespace Modules.MovieNight.Tests;

// TEST-3 (011): AC-7 — уведомление создателю истёкшей ссылки: ровно одно на код.
public class InviteExpiredNoticeTests
{
    private const string GroupName = "Мы с Петей";

    /// <summary>Группа: 1 Аня (владелец), 2 Петя (создатель ссылки), 3 Вася, 4 Гоша, 5 Дима. Ссылка Пети истекла.</summary>
    private static async Task<(MovieNightFactory F, string Id, string Code)> SetupExpired()
    {
        var f = new MovieNightFactory();
        await f.SeedDefaultsAsync(5);
        var (id, _) = await f.GroupWithAsync(GroupName, 1, 2);
        var code = await f.InviteCodeAsync(2, id);
        f.Clock.Advance(TimeSpan.FromMinutes(11));
        f.Sender.Clear();
        return (f, id, code);
    }

    private static string Notice(string who) => ExpiredNoticeText(who, GroupName);

    private static long Marked(MovieNightFactory f, string code) =>
        f.Scalar($"SELECT COUNT(*) FROM movienight_invites WHERE Code = '{code}' AND ExpiredNoticeAt IS NOT NULL");

    [Fact]
    public async Task AC7_FirstPreviewGets410_CreatorGetsOneNoticeWithJoinerNameAndMarkIsStored()
    {
        var (f, _, code) = await SetupExpired();
        await using var _ = f;

        var response = await f.GetAsync(3, $"/api/movienight/invites/{code}");

        await MovieNightFactory.AssertGroupProblemAsync(response, 410, "movienight_invite_expired", InviteExpiredText);
        Assert.Equal([Notice("Вася")], f.Sender.TextsTo(2));
        Assert.Single(f.Sender.Sent);
        Assert.Equal(1, Marked(f, code));
    }

    [Fact]
    public async Task AC7_FirstAttemptIsJoin_CreatorGetsOneNotice()
    {
        var (f, _, code) = await SetupExpired();
        await using var _ = f;

        var response = await f.PostAsync(3, $"/api/movienight/invites/{code}/join");

        await MovieNightFactory.AssertGroupProblemAsync(response, 410, "movienight_invite_expired", InviteExpiredText);
        Assert.Equal([Notice("Вася")], f.Sender.TextsTo(2));
        Assert.Single(f.Sender.Sent);
    }

    [Fact]
    public async Task AC7_RepeatedAndOtherUsersAttempts_StillOneNoticePerCodeForever()
    {
        var (f, _, code) = await SetupExpired();
        await using var _ = f;

        await f.GetAsync(3, $"/api/movienight/invites/{code}");
        await f.GetAsync(3, $"/api/movienight/invites/{code}");
        await f.PostAsync(3, $"/api/movienight/invites/{code}/join");
        await f.GetAsync(4, $"/api/movienight/invites/{code}");
        await f.PostAsync(5, $"/api/movienight/invites/{code}/join");
        f.Clock.Advance(TimeSpan.FromHours(20));
        await f.GetAsync(4, $"/api/movienight/invites/{code}");

        Assert.Equal([Notice("Вася")], f.Sender.TextsTo(2));
        Assert.Single(f.Sender.Sent);
    }

    [Fact]
    public async Task AC7_TwoExpiredCodesOfSameCreator_EachGetsItsOwnNotice()
    {
        var (f, id, first) = await SetupExpired();
        await using var _ = f;
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await f.InviteCodeAsync(2, id);
        f.Clock.Advance(TimeSpan.FromMinutes(20));
        f.Sender.Clear();

        await f.GetAsync(3, $"/api/movienight/invites/{first}");
        await f.GetAsync(4, $"/api/movienight/invites/{second}");

        Assert.Equal([Notice("Вася"), Notice("Гоша")], f.Sender.TextsTo(2));
    }

    [Fact]
    public async Task AC7_CodeCreatedByOwner_OwnerGetsNotice()
    {
        var (f, id, _) = await SetupExpired();
        await using var _ = f;
        f.Clock.UtcNow = f.Clock.UtcNow.AddHours(1);
        var ownerCode = await f.InviteCodeAsync(1, id);
        f.Clock.Advance(TimeSpan.FromMinutes(30));
        f.Sender.Clear();

        await f.GetAsync(3, $"/api/movienight/invites/{ownerCode}");

        Assert.Equal([Notice("Вася")], f.Sender.TextsTo(1));
        Assert.Empty(f.Sender.TextsTo(2));
    }

    [Fact]
    public async Task AC7_ActiveCode_NoNotice()
    {
        var (f, id, _) = await SetupExpired();
        await using var _ = f;
        var code = await f.InviteCodeAsync(2, id);

        await f.GetAsync(3, $"/api/movienight/invites/{code}");

        Assert.Empty(f.Sender.Sent);
        Assert.Equal(0, Marked(f, code));
    }

    [Fact]
    public async Task AC7_CreatorLeftGroup_NoNoticeButStill410()
    {
        var (f, id, code) = await SetupExpired();
        await using var _ = f;
        await f.PostAsync(2, $"/api/movienight/groups/{id}/leave");
        f.Sender.Clear();

        var response = await f.GetAsync(3, $"/api/movienight/invites/{code}");

        await MovieNightFactory.AssertGroupProblemAsync(response, 410, "movienight_invite_expired", InviteExpiredText);
        Assert.Empty(f.Sender.Sent);
    }

    [Fact]
    public async Task AC7_CreatorCannotReceiveMessages_NoNotice()
    {
        await using var f = new MovieNightFactory();
        await f.SeedAsync(1, "Аня");
        await f.SeedAsync(2, "Петя", allowsWriteToPm: null);   // CanReceiveMessages = false
        await f.SeedAsync(3, "Вася");
        var (id, _) = await f.GroupWithAsync(GroupName, 1, 2);
        var code = await f.InviteCodeAsync(2, id);
        f.Clock.Advance(TimeSpan.FromMinutes(11));
        f.Sender.Clear();

        var response = await f.GetAsync(3, $"/api/movienight/invites/{code}");

        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        Assert.Empty(f.Sender.Sent);
    }

    [Fact]
    public async Task AC7_CreatorNotInRegistry_NoNotice()
    {
        await using var f = new MovieNightFactory();
        await f.SeedAsync(1, "Аня");
        await f.SeedAsync(3, "Вася");
        var (id, _) = await f.GroupWithAsync(GroupName, 1, 2);   // 2 нет в реестре
        var code = await f.InviteCodeAsync(2, id);
        f.Clock.Advance(TimeSpan.FromMinutes(11));
        f.Sender.Clear();

        var response = await f.GetAsync(3, $"/api/movienight/invites/{code}");

        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        Assert.Empty(f.Sender.Sent);
    }

    [Fact]
    public async Task AC7_LegacyCodeWithoutCreator_410AndNoNotice()
    {
        var (f, id, _) = await SetupExpired();
        await using var _ = f;
        var created = f.Clock.UtcNow.AddYears(-1).ToString("O", CultureInfo.InvariantCulture);
        f.Exec($"INSERT INTO movienight_invites (Code, GroupId, CreatedBy, CreatedAt, ExpiresAt, ExpiredNoticeAt) VALUES ('LEGACYcod1', '{id.ToUpperInvariant()}', NULL, '{created}', '{created}', NULL)");

        var response = await f.GetAsync(3, "/api/movienight/invites/LEGACYcod1");

        await MovieNightFactory.AssertGroupProblemAsync(response, 410, "movienight_invite_expired", InviteExpiredText);
        Assert.Empty(f.Sender.Sent);
    }

    [Theory]
    [InlineData("blocked")]
    [InlineData("failed")]
    [InlineData("throws")]
    public async Task AC7_SendFails_ResponseStays410AndNoticeIsNotRetried(string failure)
    {
        var (f, _, code) = await SetupExpired();
        await using var _ = f;
        f.Sender.Behavior = chat => failure switch
        {
            "blocked" => new SendResult(SendStatus.Blocked, null),
            "failed" => new SendResult(SendStatus.Failed, null),
            _ => throw new InvalidOperationException("boom"),
        };

        var first = await f.GetAsync(3, $"/api/movienight/invites/{code}");
        var second = await f.GetAsync(4, $"/api/movienight/invites/{code}");

        await MovieNightFactory.AssertGroupProblemAsync(first, 410, "movienight_invite_expired", InviteExpiredText);
        await MovieNightFactory.AssertGroupProblemAsync(second, 410, "movienight_invite_expired", InviteExpiredText);
        Assert.Single(f.Sender.Sent);   // отметка уже стоит, повторной попытки нет
        Assert.Equal(1, Marked(f, code));
    }

    // Детерминированная гонка: первая попытка заблокирована внутри отправки (отметка уже в БД),
    // вторая (другой пользователь) проходит целиком и сообщения не шлёт.
    [Fact]
    public async Task AC7_SecondUserAttemptsWhileFirstNoticeIsInFlight_MarkIsAlreadyStoredAndOnlyOneNoticeSent()
    {
        var (f, _, code) = await SetupExpired();
        await using var _ = f;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateCalls = 0;
        long markedWhenSending = -1;
        f.Sender.BeforeSend = async chat =>
        {
            Interlocked.Increment(ref gateCalls);
            markedWhenSending = Marked(f, code);
            entered.TrySetResult();
            await release.Task;
        };

        var firstRequest = f.GetAsync(3, $"/api/movienight/invites/{code}");
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(60));
        var second = await f.PostAsync(4, $"/api/movienight/invites/{code}/join").WaitAsync(TimeSpan.FromSeconds(60));
        release.SetResult();
        var first = await firstRequest;

        Assert.Equal(1, markedWhenSending);                 // «отметка фиксируется в БД до отправки»
        await MovieNightFactory.AssertGroupProblemAsync(second, 410, "movienight_invite_expired", InviteExpiredText);
        await MovieNightFactory.AssertGroupProblemAsync(first, 410, "movienight_invite_expired", InviteExpiredText);
        Assert.Equal(1, Volatile.Read(ref gateCalls));
        Assert.Equal([Notice("Вася")], f.Sender.TextsTo(2));
        Assert.Single(f.Sender.Sent);
    }

    // Та же гонка, но обе попытки стартуют «одновременно» без шлюза: итог обязан быть тем же (страховка интеграции).
    [Fact]
    public async Task AC7_TwoUsersAtOnce_ExactlyOneNoticeEvenWithoutGate()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var (f, _, code) = await SetupExpired();
            await using var _ = f;

            var responses = await Task.WhenAll(
                f.GetAsync(3, $"/api/movienight/invites/{code}"),
                f.GetAsync(4, $"/api/movienight/invites/{code}"));

            Assert.All(responses, r => Assert.Equal(HttpStatusCode.Gone, r.StatusCode));
            Assert.Single(f.Sender.TextsTo(2));
            Assert.Single(f.Sender.Sent);
        }
    }
}
