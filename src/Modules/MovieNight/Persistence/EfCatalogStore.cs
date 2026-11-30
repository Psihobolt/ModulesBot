using System.Globalization;
using System.Text.Json;
using Bot.Platform.Time;
using Microsoft.EntityFrameworkCore;
using Modules.MovieNight.Application;
using Modules.MovieNight.Domain;

namespace Modules.MovieNight.Persistence;

internal sealed class EfCatalogStore(MovieNightDbContext db, IClock clock, ILogger<EfCatalogStore> logger) : ICatalogStore
{
    public Task<Title?> FindByTmdbAsync(TitleKind kind, int tmdbId, CancellationToken ct) =>
        db.Titles.AsNoTracking().FirstOrDefaultAsync(t => t.Kind == kind && t.TmdbId == tmdbId, ct);

    public Task<Title?> FindByImdbAsync(string imdbId, CancellationToken ct) =>
        db.Titles.AsNoTracking().FirstOrDefaultAsync(t => t.ImdbId == imdbId, ct);

    public Task<Title?> FindAsync(Guid id, CancellationToken ct) =>
        db.Titles.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct);

    public async Task<IReadOnlyList<string>> GenresAsync(Guid titleId, CancellationToken ct) =>
        await db.TitleGenres.AsNoTracking()
            .Where(g => g.TitleId == titleId)
            .OrderBy(g => g.Position)
            .Select(g => g.Name)
            .ToListAsync(ct);

    public Task<Title> SaveTitleAsync(TitleMetadata metadata, CancellationToken ct)
    {
        if (metadata.Ref.Source != "tmdb"
            || !int.TryParse(metadata.Ref.ExternalId, NumberStyles.None, CultureInfo.InvariantCulture, out var tmdbId))
        {
            throw new InvalidOperationException("Only TMDB titles can be saved.");
        }

        return WriteTransaction.RunAsync(
            db,
            logger,
            async () =>
            {
                var kind = metadata.Ref.Kind;
                var existing = await db.Titles.AsNoTracking().FirstOrDefaultAsync(
                    t => (t.Kind == kind && t.TmdbId == tmdbId)
                        || (metadata.ImdbId != null && t.ImdbId == metadata.ImdbId),
                    ct);
                if (existing is not null)
                {
                    return existing;
                }

                var title = new Title
                {
                    Id = Guid.NewGuid(),
                    Kind = kind,
                    Name = metadata.Name,
                    OriginalName = metadata.OriginalName,
                    Year = metadata.Year,
                    RuntimeMinutes = metadata.RuntimeMinutes,
                    EpisodeRuntimeMinutes = metadata.EpisodeRuntimeMinutes,
                    SeasonCount = metadata.SeasonCount,
                    Overview = metadata.Overview,
                    PosterFile = metadata.PosterFile,
                    TmdbId = tmdbId,
                    ImdbId = metadata.ImdbId,
                    CreatedAt = clock.UtcNow,
                };
                db.Titles.Add(title);
                db.TitleGenres.AddRange(metadata.Genres.Select((name, index) => new TitleGenre
                {
                    TitleId = title.Id,
                    Position = index,
                    Name = name,
                }));
                await db.SaveChangesAsync(ct);
                return title;
            },
            ct);
    }

    public async Task<IReadOnlyList<TitleSearchHit>?> GetSearchCacheAsync(
        string source,
        string key,
        DateTimeOffset freshAfter,
        CancellationToken ct)
    {
        var row = await db.SearchCache.AsNoTracking().FirstOrDefaultAsync(c => c.Source == source && c.Query == key, ct);
        if (row is null || row.CachedAt <= freshAfter)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<List<TitleSearchHit>>(row.ResultJson);
        }
        catch (JsonException)
        {
            // Повреждённая запись кэша считается промахом: будет перезаписана.
            return null;
        }
    }

    public Task PutSearchCacheAsync(string source, string key, IReadOnlyList<TitleSearchHit> hits, CancellationToken ct) =>
        WriteTransaction.RunAsync(
            db,
            logger,
            async () =>
            {
                var json = JsonSerializer.Serialize(hits);
                var row = await db.SearchCache.FirstOrDefaultAsync(c => c.Source == source && c.Query == key, ct);
                if (row is null)
                {
                    db.SearchCache.Add(new SearchCacheEntry
                    {
                        Source = source,
                        Query = key,
                        ResultJson = json,
                        CachedAt = clock.UtcNow,
                    });
                }
                else
                {
                    row.ResultJson = json;
                    row.CachedAt = clock.UtcNow;
                }

                await db.SaveChangesAsync(ct);
                return 0;
            },
            ct);

    public async Task<IReadOnlySet<(TitleKind Kind, int TmdbId)>> CollectedTmdbKeysAsync(
        long userId,
        IEnumerable<(TitleKind Kind, int TmdbId)> keys,
        CancellationToken ct)
    {
        var wanted = keys.ToHashSet();
        var ids = wanted.Select(k => (int?)k.TmdbId).Distinct().ToList();
        var rows = await (
            from e in db.CollectionEntries.AsNoTracking()
            join t in db.Titles.AsNoTracking() on e.TitleId equals t.Id
            where e.UserId == userId && ids.Contains(t.TmdbId)
            select new { t.Kind, t.TmdbId })
            .ToListAsync(ct);
        return rows
            .Select(r => (r.Kind, r.TmdbId!.Value))
            .Where(wanted.Contains)
            .ToHashSet();
    }

    public Task<CollectionEntry?> FindEntryAsync(long userId, Guid titleId, CancellationToken ct) =>
        db.CollectionEntries.AsNoTracking().FirstOrDefaultAsync(e => e.UserId == userId && e.TitleId == titleId, ct);

    public async Task<IReadOnlyList<(CollectionEntry Entry, Title Title)>> ListEntriesAsync(long userId, CancellationToken ct)
    {
        var rows = await (
            from e in db.CollectionEntries.AsNoTracking()
            join t in db.Titles.AsNoTracking() on e.TitleId equals t.Id
            where e.UserId == userId
            orderby e.Seq descending
            select new { Entry = e, Title = t })
            .ToListAsync(ct);
        return rows.Select(r => (r.Entry, r.Title)).ToList();
    }

    public Task<AddEntryOutcome> AddEntryAsync(long userId, Guid titleId, int maxEntries, CancellationToken ct) =>
        WriteTransaction.RunAsync(
            db,
            logger,
            async () =>
            {
                if (!await db.Titles.AnyAsync(t => t.Id == titleId, ct))
                {
                    return new AddEntryOutcome(AddEntryStatus.TitleNotFound, null);
                }

                var existing = await db.CollectionEntries.AsNoTracking()
                    .FirstOrDefaultAsync(e => e.UserId == userId && e.TitleId == titleId, ct);
                if (existing is not null)
                {
                    return new AddEntryOutcome(AddEntryStatus.AlreadyExists, existing);
                }

                if (await db.CollectionEntries.CountAsync(e => e.UserId == userId, ct) >= maxEntries)
                {
                    return new AddEntryOutcome(AddEntryStatus.LimitReached, null);
                }

                var entry = new CollectionEntry { UserId = userId, TitleId = titleId, AddedAt = clock.UtcNow };
                db.CollectionEntries.Add(entry);
                await db.SaveChangesAsync(ct);
                return new AddEntryOutcome(AddEntryStatus.Added, entry);
            },
            ct);

    // Один DELETE — атомарен и затрагивает только запись этого пользователя.
    public async Task<bool> RemoveEntryAsync(long userId, Guid titleId, CancellationToken ct) =>
        await db.CollectionEntries.Where(e => e.UserId == userId && e.TitleId == titleId).ExecuteDeleteAsync(ct) > 0;

    public async Task<PosterBytes?> GetPosterAsync(string size, string file, CancellationToken ct)
    {
        var row = await db.Posters.AsNoTracking().FirstOrDefaultAsync(p => p.Size == size && p.File == file, ct);
        return row is null ? null : new PosterBytes(row.ContentType, row.Data);
    }

    public Task PutPosterAsync(string size, string file, PosterBytes poster, CancellationToken ct) =>
        WriteTransaction.RunAsync(
            db,
            logger,
            async () =>
            {
                if (!await db.Posters.AnyAsync(p => p.Size == size && p.File == file, ct))
                {
                    db.Posters.Add(new PosterImage
                    {
                        Size = size,
                        File = file,
                        ContentType = poster.ContentType,
                        Data = poster.Data,
                        FetchedAt = clock.UtcNow,
                    });
                    await db.SaveChangesAsync(ct);
                }

                return 0;
            },
            ct);
}
