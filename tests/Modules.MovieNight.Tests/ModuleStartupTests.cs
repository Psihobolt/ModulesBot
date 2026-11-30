using System.Net;
using System.Reflection;
using Bot.Platform.Modules;
using Bot.Platform.Tests.Helpers;
using Modules.MovieNight.Tests.Helpers;

namespace Modules.MovieNight.Tests;

// TEST-2 (004): AC-1, AC-1a; TEST-1 (005): замена AC1a_MapBot_IsNotOverriddenByModule
public class ModuleStartupTests
{
    [Fact]
    public async Task AC1_StartOnEmptyDb_MigrationAppliedTablesCreatedNoDefaultHistoryTable()
    {
        await using var factory = new MovieNightFactory();
        factory.CreateClient();

        foreach (var table in new[]
                 {
                     "movienight_groups", "movienight_group_members", "movienight_revoked_invite_codes",
                     "movienight_invites", "movienight_group_bans", "__ef_migrations_movienight",
                 })
        {
            Assert.Equal(1, factory.Scalar($"SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '{table}'"));
        }

        Assert.True(factory.Scalar("SELECT COUNT(*) FROM __ef_migrations_movienight") >= 1);
        Assert.Equal(0, factory.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory'"));
    }

    [Fact]
    public async Task AC1_StartOnEmptyDb_MembersTableUsesAutoincrementAndUniqueIndexes()
    {
        await using var factory = new MovieNightFactory();
        factory.CreateClient();

        var ddl = factory.ScalarString("SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'movienight_group_members'");
        Assert.Contains("AUTOINCREMENT", ddl, StringComparison.OrdinalIgnoreCase);
        // 011: у группы больше нет кода; ссылки — в movienight_invites (PK Code, индекс GroupId), баны — PK (GroupId, UserId).
        Assert.Equal(0, factory.Scalar("SELECT COUNT(*) FROM pragma_table_info('movienight_groups') WHERE name = 'InviteCode'"));
        Assert.Equal(0, factory.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND sql LIKE '%InviteCode%'"));
        var invitesDdl = factory.ScalarString("SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'movienight_invites'");
        Assert.Contains("PRIMARY KEY", invitesDdl, StringComparison.OrdinalIgnoreCase);
        Assert.True(factory.Scalar(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND tbl_name = 'movienight_invites' AND sql LIKE '%GroupId%'") >= 1);
        var bansDdl = factory.ScalarString("SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'movienight_group_bans'");
        Assert.Contains("PRIMARY KEY", bansDdl, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, factory.Scalar("SELECT COUNT(*) FROM pragma_table_info('movienight_group_bans') WHERE pk > 0"));
        Assert.True(factory.Scalar(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND tbl_name = 'movienight_group_members' AND sql LIKE '%UNIQUE%' AND sql LIKE '%GroupId%' AND sql LIKE '%UserId%'") >= 1);
    }

    [Fact]
    public async Task AC1_GroupsWithoutAuthorization_Returns401AuthMissing()
    {
        await using var factory = new MovieNightFactory();

        var response = await factory.GetAsync(null, "/api/movienight/groups");

        await ApiCall.AssertProblemAsync(response, 401, "auth_missing");
    }

    [Fact]
    public void AC1_ModuleAssembly_DoesNotReferenceHostOrOtherModules()
    {
        var self = typeof(MovieNightModule).Assembly.GetName().Name;
        var references = typeof(MovieNightModule).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToArray();

        Assert.DoesNotContain("Bot.Host", references);
        Assert.DoesNotContain(references, r => r.StartsWith("Modules.", StringComparison.Ordinal) && r != self);
    }

    [Fact]
    public void AC1a_ModuleName_IsMovienight()
    {
        Assert.Equal("movienight", new MovieNightModule().Name);
    }

    // Спека 005, AC-1: часть 004 AC-1a «MapBot не переопределяется» отменена; MovieNightModule переопределяет MapBot.
    [Fact]
    public void AC1_MapBot_IsOverriddenByModule()
    {
        var map = typeof(MovieNightModule).GetInterfaceMap(typeof(IBotModule));
        var index = Array.FindIndex(map.InterfaceMethods, m => m.Name == nameof(IBotModule.MapBot));

        Assert.True(index >= 0);
        Assert.Equal(typeof(MovieNightModule), map.TargetMethods[index].DeclaringType);
    }
}
