using Modules.MovieNight.Tests.Helpers;

namespace Modules.MovieNight.Tests;

// TEST-4/5 (012): «Хранение» — миграция CatalogAndCollection (таблицы, ключи, уникальные индексы), AC-12, AC-15, AC-10, AC-19
public class CatalogSchemaTests
{
    private static MovieNightFactory Started()
    {
        var f = new MovieNightFactory();
        f.CreateClient();
        return f;
    }

    [Fact]
    public async Task AC12_Migration_CreatesCatalogTablesAndKeepsExistingOnes()
    {
        await using var f = Started();

        foreach (var table in new[]
                 {
                     "movienight_titles", "movienight_title_genres", "movienight_collection_entries", "movienight_search_cache",
                     "movienight_posters", "movienight_groups", "movienight_group_members", "movienight_invites",
                     "movienight_group_bans", "movienight_revoked_invite_codes",
                 })
        {
            Assert.Equal(1, f.Scalar($"SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '{table}'"));
        }

        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM __ef_migrations_movienight WHERE MigrationId LIKE '%CatalogAndCollection'"));
        Assert.Equal(0, f.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory'"));
    }

    [Fact]
    public async Task AC12_Titles_HaveFilteredUniqueIndexesOnTmdbKeyAndImdbId()
    {
        await using var f = Started();

        Assert.Equal(1, f.Scalar(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND tbl_name = 'movienight_titles' AND sql LIKE 'CREATE UNIQUE INDEX%' " +
            "AND sql LIKE '%Kind%' AND sql LIKE '%TmdbId%' AND sql LIKE '%WHERE%TmdbId%IS NOT NULL%'"));
        Assert.Equal(1, f.Scalar(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND tbl_name = 'movienight_titles' AND sql LIKE 'CREATE UNIQUE INDEX%' " +
            "AND sql LIKE '%ImdbId%' AND sql NOT LIKE '%TmdbId%' AND sql LIKE '%WHERE%ImdbId%IS NOT NULL%'"));
    }

    [Fact]
    public async Task AC12_Database_RejectsDuplicateTmdbKeyAndDuplicateImdbIdButAllowsManyNulls()
    {
        await using var f = Started();
        var id1 = await f.OpenTmdbAsync(1, Samples.Matrix());
        var existing = id1.GetProperty("id").GetString()!.ToUpperInvariant();

        // Контроль «тест умеет краснеть»: вставка с другим TmdbId и без ImdbId проходит (набор колонок достаточен),
        // значит ниже отказ вызван именно уникальным индексом, а не NOT NULL. Вторая такая вставка — NULL ImdbId не конфликтует.
        f.Exec($"INSERT INTO movienight_titles (Id, Kind, Name, TmdbId, CreatedAt) SELECT '{Guid.NewGuid().ToString().ToUpperInvariant()}', Kind, 'Контроль 1', 888, CreatedAt FROM movienight_titles WHERE Id = '{existing}'");
        f.Exec($"INSERT INTO movienight_titles (Id, Kind, Name, TmdbId, CreatedAt) SELECT '{Guid.NewGuid().ToString().ToUpperInvariant()}', Kind, 'Контроль 2', 889, CreatedAt FROM movienight_titles WHERE Id = '{existing}'");
        Assert.Equal(3, f.TitleCount());

        // Прямой INSERT дубликата (Kind, TmdbId) обязан быть отвергнут самой БД.
        var duplicateKey = Record.Exception(() => f.Exec(
            $"INSERT INTO movienight_titles (Id, Kind, Name, TmdbId, CreatedAt) SELECT '{Guid.NewGuid().ToString().ToUpperInvariant()}', Kind, 'Дубль', TmdbId, CreatedAt FROM movienight_titles WHERE Id = '{existing}'"));
        var duplicateImdb = Record.Exception(() => f.Exec(
            $"INSERT INTO movienight_titles (Id, Kind, Name, TmdbId, ImdbId, CreatedAt) SELECT '{Guid.NewGuid().ToString().ToUpperInvariant()}', Kind, 'Дубль', 777, ImdbId, CreatedAt FROM movienight_titles WHERE Id = '{existing}'"));

        Assert.NotNull(duplicateKey);
        Assert.NotNull(duplicateImdb);
        Assert.Equal(3, f.TitleCount());
    }

    [Fact]
    public async Task AC15_CollectionEntries_SeqAutoincrementUniqueUserTitleAndUserIndex()
    {
        await using var f = Started();

        var ddl = f.ScalarString("SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'movienight_collection_entries'");
        Assert.Contains("AUTOINCREMENT", ddl, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM pragma_table_info('movienight_collection_entries') WHERE name = 'Seq' AND pk = 1"));
        Assert.Equal(1, f.Scalar(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND tbl_name = 'movienight_collection_entries' AND sql LIKE 'CREATE UNIQUE INDEX%' " +
            "AND sql LIKE '%UserId%' AND sql LIKE '%TitleId%'"));
        Assert.True(f.Scalar(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND tbl_name = 'movienight_collection_entries' AND sql LIKE '%UserId%'") >= 2);
    }

    [Fact]
    public async Task AC15_Database_RejectsSecondEntryForSameUserAndTitle()
    {
        await using var f = Started();
        var (id, _) = await f.CollectAsync(1, Samples.Matrix());

        // Контроль: такая же вставка для другого пользователя проходит, значит набор колонок достаточен.
        f.Exec($"INSERT INTO movienight_collection_entries (UserId, TitleId, AddedAt) SELECT 5, TitleId, AddedAt FROM movienight_collection_entries WHERE TitleId = '{id.ToUpperInvariant()}'");
        Assert.Equal(1, f.CollectionCount(5));

        var duplicate = Record.Exception(() => f.Exec(
            $"INSERT INTO movienight_collection_entries (UserId, TitleId, AddedAt) SELECT UserId, TitleId, AddedAt FROM movienight_collection_entries WHERE TitleId = '{id.ToUpperInvariant()}' AND UserId = 1"));

        Assert.NotNull(duplicate);
        Assert.Equal(1, f.CollectionCount(1));
    }

    [Fact]
    public async Task AC10_AC19_CompositeKeys_ForGenresCachePosters()
    {
        await using var f = Started();

        Assert.Equal(2, f.Scalar("SELECT COUNT(*) FROM pragma_table_info('movienight_title_genres') WHERE pk > 0"));
        Assert.Equal(2, f.Scalar("SELECT COUNT(*) FROM pragma_table_info('movienight_search_cache') WHERE pk > 0"));
        Assert.Equal(2, f.Scalar("SELECT COUNT(*) FROM pragma_table_info('movienight_posters') WHERE pk > 0"));
        Assert.Equal(1, f.Scalar("SELECT COUNT(*) FROM pragma_table_info('movienight_posters') WHERE name = 'Data' AND type = 'BLOB'"));
    }
}
