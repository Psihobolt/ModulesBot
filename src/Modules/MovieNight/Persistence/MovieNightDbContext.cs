using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Modules.MovieNight.Domain;

namespace Modules.MovieNight.Persistence;

internal sealed class MovieNightDbContext(DbContextOptions<MovieNightDbContext> options) : DbContext(options)
{
    public DbSet<Group> Groups => Set<Group>();

    public DbSet<GroupMember> Members => Set<GroupMember>();

    public DbSet<Invite> Invites => Set<Invite>();

    public DbSet<GroupBan> Bans => Set<GroupBan>();

    public DbSet<RevokedInviteCode> RevokedInviteCodes => Set<RevokedInviteCode>();

    public DbSet<Title> Titles => Set<Title>();

    public DbSet<TitleGenre> TitleGenres => Set<TitleGenre>();

    public DbSet<CollectionEntry> CollectionEntries => Set<CollectionEntry>();

    public DbSet<SearchCacheEntry> SearchCache => Set<SearchCacheEntry>();

    public DbSet<PosterImage> Posters => Set<PosterImage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Group>(entity =>
        {
            entity.ToTable("movienight_groups");
            entity.HasKey(g => g.Id);
            entity.Property(g => g.Id).ValueGeneratedNever();
            entity.Property(g => g.Name).IsRequired();
        });

        modelBuilder.Entity<Invite>(entity =>
        {
            entity.ToTable("movienight_invites");
            entity.HasKey(i => i.Code);
            entity.Property(i => i.Code).ValueGeneratedNever();
            entity.HasIndex(i => i.GroupId);
        });

        modelBuilder.Entity<GroupBan>(entity =>
        {
            entity.ToTable("movienight_group_bans");
            entity.HasKey(b => new { b.GroupId, b.UserId });
        });

        modelBuilder.Entity<GroupMember>(entity =>
        {
            entity.ToTable("movienight_group_members");
            entity.HasKey(m => m.JoinSeq);
            // long-ключ + ValueGeneratedOnAdd => INTEGER PRIMARY KEY AUTOINCREMENT (значения не переиспользуются).
            entity.Property(m => m.JoinSeq).ValueGeneratedOnAdd();
            entity.HasIndex(m => new { m.GroupId, m.UserId }).IsUnique();
            entity.HasIndex(m => m.UserId);
        });

        modelBuilder.Entity<RevokedInviteCode>(entity =>
        {
            entity.ToTable("movienight_revoked_invite_codes");
            entity.HasKey(r => r.Code);
            entity.Property(r => r.Code).ValueGeneratedNever();
        });

        modelBuilder.Entity<Title>(entity =>
        {
            entity.ToTable("movienight_titles");
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Id).ValueGeneratedNever();
            entity.Property(t => t.Name).IsRequired();
            entity.HasIndex(t => new { t.Kind, t.TmdbId }).IsUnique().HasFilter("\"TmdbId\" IS NOT NULL");
            entity.HasIndex(t => t.ImdbId).IsUnique().HasFilter("\"ImdbId\" IS NOT NULL");
        });

        modelBuilder.Entity<TitleGenre>(entity =>
        {
            entity.ToTable("movienight_title_genres");
            entity.HasKey(g => new { g.TitleId, g.Position });
            entity.Property(g => g.Name).IsRequired();
        });

        modelBuilder.Entity<CollectionEntry>(entity =>
        {
            entity.ToTable("movienight_collection_entries");
            entity.HasKey(e => e.Seq);
            // long-ключ + ValueGeneratedOnAdd => INTEGER PRIMARY KEY AUTOINCREMENT: порядок «новые сверху» без сортировки по времени.
            entity.Property(e => e.Seq).ValueGeneratedOnAdd();
            entity.HasIndex(e => new { e.UserId, e.TitleId }).IsUnique();
            entity.HasIndex(e => e.UserId);
        });

        modelBuilder.Entity<SearchCacheEntry>(entity =>
        {
            entity.ToTable("movienight_search_cache");
            entity.HasKey(c => new { c.Source, c.Query });
            entity.Property(c => c.ResultJson).IsRequired();
        });

        modelBuilder.Entity<PosterImage>(entity =>
        {
            entity.ToTable("movienight_posters");
            entity.HasKey(p => new { p.Size, p.File });
            entity.Property(p => p.ContentType).IsRequired();
            entity.Property(p => p.Data).IsRequired();
        });
    }
}

// Только для dotnet ef (design-time).
internal sealed class MovieNightDbContextFactory : IDesignTimeDbContextFactory<MovieNightDbContext>
{
    public MovieNightDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<MovieNightDbContext>()
            .UseSqlite("Data Source=design-time.db", sqlite => sqlite.MigrationsHistoryTable("__ef_migrations_movienight"))
            .Options;
        return new MovieNightDbContext(options);
    }
}
