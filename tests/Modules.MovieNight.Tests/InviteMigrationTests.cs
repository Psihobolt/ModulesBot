using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Modules.MovieNight.Tests.Helpers;
using static Modules.MovieNight.Tests.Helpers.BotDriver;

namespace Modules.MovieNight.Tests;

// TEST-4 (011): AC-10 — миграция с переносом данных. БД приводится к предыдущей миграции (InitialMovieNight),
// наполняется «старыми» данными, затем хост при старте применяет все остальные миграции.
public class InviteMigrationTests
{
    private const string PreviousMigration = "20261115152656_InitialMovieNight";
    private const string G1 = "11111111-1111-1111-1111-111111111111";
    private const string G2 = "22222222-2222-2222-2222-222222222222";
    private const string G3 = "33333333-3333-3333-3333-333333333333";
    private const string Created1 = "2026-01-10 08:00:00+00:00";
    private const string Created2 = "2026-01-11 09:30:00+00:00";

    /// <summary>Миграция БД модуля до заданной миграции (контекст internal — через рефлексию).</summary>
    private static void MigrateModuleDbTo(string connectionString, string target)
    {
        var contextType = typeof(MovieNightModule).Assembly.GetType("Modules.MovieNight.Persistence.MovieNightDbContext", throwOnError: true)!;
        var builderType = typeof(DbContextOptionsBuilder<>).MakeGenericType(contextType);
        var builder = (DbContextOptionsBuilder)Activator.CreateInstance(builderType)!;
        builder.UseSqlite(connectionString, sqlite => sqlite.MigrationsHistoryTable("__ef_migrations_movienight"));
        using var context = (DbContext)Activator.CreateInstance(contextType, builder.Options)!;
        context.GetService<IMigrator>().Migrate(target);
    }

    private static MovieNightFactory LegacyFactory(Action<MovieNightFactory>? extra = null)
    {
        var f = new MovieNightFactory();
        MigrateModuleDbTo(f.ConnectionString, PreviousMigration);
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM pragma_table_info('movienight_groups') WHERE name = 'InviteCode'"));
        f.Exec($"INSERT INTO movienight_groups (Id, Name, InviteCode, OwnerId, CreatedBy, CreatedAt) VALUES ('{G1}', 'Старая 1', 'LEGACYcod1', 1, 1, '{Created1}')");
        f.Exec($"INSERT INTO movienight_groups (Id, Name, InviteCode, OwnerId, CreatedBy, CreatedAt) VALUES ('{G2}', 'Старая 2', 'LEGACYcod2', 2, 2, '{Created2}')");
        f.Exec($"INSERT INTO movienight_groups (Id, Name, InviteCode, OwnerId, CreatedBy, CreatedAt) VALUES ('{G3}', 'Пустая', 'LEGACYcod3', NULL, 2, '{Created2}')");
        f.Exec($"INSERT INTO movienight_group_members (GroupId, UserId, JoinedAt) VALUES ('{G1}', 1, '{Created1}')");
        f.Exec($"INSERT INTO movienight_group_members (GroupId, UserId, JoinedAt) VALUES ('{G2}', 2, '{Created2}')");
        f.Exec($"INSERT INTO movienight_revoked_invite_codes (Code, GroupId, RevokedAt) VALUES ('REVOKEDcod', '{G1}', '2026-01-10 10:00:00+00:00')");
        extra?.Invoke(f);
        return f;
    }

    private static async Task<MovieNightFactory> StartedAsync()
    {
        var f = LegacyFactory();
        f.CreateClient();   // старт хоста применяет оставшиеся миграции
        await f.SeedDefaultsAsync(4);
        f.Sender.Clear();
        return f;
    }

    [Fact]
    public async Task AC10_AfterMigration_EveryLegacyGroupCodeIsInviteRowWithoutCreatorExpiredAtGroupCreation()
    {
        await using var f = await StartedAsync();

        Assert.Equal(3, f.Scalar("SELECT COUNT(*) FROM movienight_invites"));
        foreach (var (code, group) in new[] { ("LEGACYcod1", G1), ("LEGACYcod2", G2), ("LEGACYcod3", G3) })
        {
            Assert.Equal(1, f.Scalar(
                "SELECT COUNT(*) FROM movienight_invites i JOIN movienight_groups g ON g.Id = i.GroupId " +
                $"WHERE i.Code = '{code}' AND i.GroupId = '{group}' AND i.CreatedBy IS NULL AND i.ExpiredNoticeAt IS NULL " +
                "AND i.CreatedAt = g.CreatedAt AND i.ExpiresAt = g.CreatedAt"));
        }
    }

    [Fact]
    public async Task AC10_AfterMigration_InviteCodeColumnAndItsIndexAreGoneNewTablesExistDataKept()
    {
        await using var f = await StartedAsync();

        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM pragma_table_info('movienight_groups') WHERE name = 'InviteCode'"));
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND sql LIKE '%InviteCode%'"));
        foreach (var table in new[] { "movienight_invites", "movienight_group_bans", "movienight_revoked_invite_codes" })
            Assert.Equal(1, f.Scalar($"SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '{table}'"));
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_group_bans"));
        Assert.Equal(3, f.Scalar("SELECT COUNT(*) FROM movienight_groups"));
        Assert.Equal(2, f.Scalar("SELECT COUNT(*) FROM movienight_group_members"));
        Assert.Equal("Старая 1", f.ScalarString($"SELECT Name FROM movienight_groups WHERE Id = '{G1}'"));
        Assert.Equal(1, f.Scalar($"SELECT OwnerId FROM movienight_groups WHERE Id = '{G1}'"));
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM movienight_revoked_invite_codes WHERE Code = 'REVOKEDcod'"));
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM __ef_migrations_movienight WHERE MigrationId = '" + PreviousMigration + "'"));
        Assert.True(f.Scalar("SELECT COUNT(*) FROM __ef_migrations_movienight") >= 2);
    }

    [Theory]
    [InlineData("LEGACYcod1")]
    [InlineData("LEGACYcod2")]
    public async Task AC10_LegacyLinkOfExistingGroup_PreviewAndJoinReturn410AndNobodyNotified(string code)
    {
        await using var f = await StartedAsync();

        var preview = await f.GetAsync(3, $"/api/movienight/invites/{code}");
        var join = await f.PostAsync(3, $"/api/movienight/invites/{code}/join");

        await MovieNightFactory.AssertGroupProblemAsync(preview, 410, "movienight_invite_expired", InviteExpiredText);
        await MovieNightFactory.AssertGroupProblemAsync(join, 410, "movienight_invite_expired", InviteExpiredText);
        Assert.Empty(f.Sender.Sent);   // создатель неизвестен — AC-7 не срабатывает
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM movienight_group_members WHERE UserId = 3"));
    }

    [Fact]
    public async Task AC10_LegacyLinkOfEmptyGroup_StillNotFound()
    {
        await using var f = await StartedAsync();

        var response = await f.GetAsync(3, "/api/movienight/invites/LEGACYcod3");

        await MovieNightFactory.AssertGroupProblemAsync(response, 404, "movienight_invite_not_found", InviteInvalid);
    }

    [Fact]
    public async Task AC10_LegacyLinkByExistingMember_StillAlreadyMember()
    {
        await using var f = await StartedAsync();

        var preview = await f.GetAsync(1, "/api/movienight/invites/LEGACYcod1");

        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.True((await Bot.Platform.Tests.Helpers.ApiCall.JsonAsync(preview)).GetProperty("alreadyMember").GetBoolean());
    }

    [Fact]
    public async Task AC10_RevokedCodeStaysNotFoundNotExpired()
    {
        await using var f = await StartedAsync();

        await MovieNightFactory.AssertGroupProblemAsync(await f.GetAsync(3, "/api/movienight/invites/REVOKEDcod"),
            404, "movienight_invite_not_found", InviteInvalid);
        await MovieNightFactory.AssertGroupProblemAsync(await f.PostAsync(3, "/api/movienight/invites/REVOKEDcod/join"),
            404, "movienight_invite_not_found", InviteInvalid);
    }

    [Fact]
    public async Task AC10_NewCodesNeverEqualMigratedOrRevokedCodes_AndNewLinkOfMigratedGroupWorks()
    {
        await using var f = await StartedAsync();
        f.Codes.Enqueue("LEGACYcod1", "LEGACYcod2", "REVOKEDcod", "FRESHcode1");

        var invite = await f.CreateInviteAsync(1, G1);
        var code = invite.GetProperty("code").GetString()!;
        var join = await f.JoinAsync(3, code);

        Assert.Equal("FRESHcode1", code);
        Assert.True(join.GetProperty("joined").GetBoolean());
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM movienight_invites WHERE Code = 'LEGACYcod1'"));
    }

    [Fact]
    public async Task AC10_OldRegenerateRouteIsGoneAfterMigrationToo()
    {
        await using var f = await StartedAsync();

        var response = await f.PostAsync(1, $"/api/movienight/groups/{G1}/invite");

        await Bot.Platform.Tests.Helpers.ApiCall.AssertProblemAsync(response, 404, "not_found");
    }

    [Fact]
    public async Task AC10_StartOnEmptyDb_ModelSnapshotMatchesMigrations_NoPendingModelChanges()
    {
        // Страховка от «миграция есть, снимок модели не обновлён»: чистая БД, полный набор миграций, затем сверка.
        await using var f = new MovieNightFactory();
        f.CreateClient();
        var contextType = typeof(MovieNightModule).Assembly.GetType("Modules.MovieNight.Persistence.MovieNightDbContext", throwOnError: true)!;
        var builderType = typeof(DbContextOptionsBuilder<>).MakeGenericType(contextType);
        var builder = (DbContextOptionsBuilder)Activator.CreateInstance(builderType)!;
        builder.UseSqlite(f.ConnectionString, sqlite => sqlite.MigrationsHistoryTable("__ef_migrations_movienight"));
        using var context = (DbContext)Activator.CreateInstance(contextType, builder.Options)!;

        Assert.Empty(context.Database.GetPendingMigrations());
        Assert.False(context.Database.HasPendingModelChanges());
    }
}
