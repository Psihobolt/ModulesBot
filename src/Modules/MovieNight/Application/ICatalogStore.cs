using Modules.MovieNight.Domain;

namespace Modules.MovieNight.Application;

public enum AddEntryStatus
{
    Added,
    AlreadyExists,
    TitleNotFound,
    LimitReached,
}

public sealed record AddEntryOutcome(AddEntryStatus Status, CollectionEntry? Entry);

/// <summary>
/// Порт хранилища. Каждый метод — одна атомарная операция; изменяющие выполняются в транзакции записи
/// с повтором при конфликтах. Инварианты — 012 AC-10, AC-12, AC-15, AC-17, AC-19.
/// </summary>
public interface ICatalogStore
{
    Task<Title?> FindByTmdbAsync(TitleKind kind, int tmdbId, CancellationToken ct);

    Task<Title?> FindByImdbAsync(string imdbId, CancellationToken ct);

    Task<Title?> FindAsync(Guid id, CancellationToken ct);

    Task<IReadOnlyList<string>> GenresAsync(Guid titleId, CancellationToken ct);

    /// <summary>Существующий тайтл (по (Kind, TmdbId) или ImdbId) без изменений либо новый.</summary>
    Task<Title> SaveTitleAsync(TitleMetadata metadata, CancellationToken ct);

    /// <summary>Хиты, если запись есть и CachedAt &gt; freshAfter; иначе null.</summary>
    Task<IReadOnlyList<TitleSearchHit>?> GetSearchCacheAsync(string source, string key, DateTimeOffset freshAfter, CancellationToken ct);

    Task PutSearchCacheAsync(string source, string key, IReadOnlyList<TitleSearchHit> hits, CancellationToken ct);

    Task<IReadOnlySet<(TitleKind Kind, int TmdbId)>> CollectedTmdbKeysAsync(
        long userId,
        IEnumerable<(TitleKind Kind, int TmdbId)> keys,
        CancellationToken ct);

    Task<CollectionEntry?> FindEntryAsync(long userId, Guid titleId, CancellationToken ct);

    /// <summary>Новые сверху (Seq по убыванию).</summary>
    Task<IReadOnlyList<(CollectionEntry Entry, Title Title)>> ListEntriesAsync(long userId, CancellationToken ct);

    Task<AddEntryOutcome> AddEntryAsync(long userId, Guid titleId, int maxEntries, CancellationToken ct);

    /// <summary>true — удалена ровно запись этого пользователя.</summary>
    Task<bool> RemoveEntryAsync(long userId, Guid titleId, CancellationToken ct);

    Task<PosterBytes?> GetPosterAsync(string size, string file, CancellationToken ct);

    /// <summary>Существующая строка не дублируется.</summary>
    Task PutPosterAsync(string size, string file, PosterBytes poster, CancellationToken ct);
}
