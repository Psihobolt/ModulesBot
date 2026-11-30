using System.Globalization;
using Bot.Platform.Time;
using Modules.MovieNight.Domain;

namespace Modules.MovieNight.Application;

internal sealed class CatalogService(ICatalogStore store, ITitleMetadataProvider provider, IClock clock) : ICatalogService
{
    private static readonly string[] PosterSizes = ["w154", "w342"];

    public async Task<IReadOnlyList<SearchItem>> SearchAsync(long userId, string? query, CancellationToken ct)
    {
        // Порядок AC-6: валидация → неподдерживаемая ссылка → каталог выключен → ссылка/поиск.
        if (!CatalogRules.TryNormalizeQuery(query, out var normalized))
        {
            throw new CatalogException(CatalogError.InvalidQuery);
        }

        var link = TitleLinkParser.Parse(normalized);
        if (link is TitleLink.Unsupported)
        {
            throw new CatalogException(CatalogError.LinkUnsupported);
        }

        if (!provider.IsEnabled)
        {
            throw new CatalogException(CatalogError.CatalogDisabled);
        }

        IReadOnlyList<TitleSearchHit> hits;
        switch (link)
        {
            case TitleLink.Tmdb tmdb:
                hits = [await ResolveTmdbLinkAsync(tmdb, ct)];
                break;
            case TitleLink.Imdb imdb:
                hits = [await ResolveImdbLinkAsync(imdb, ct)];
                break;
            default:
                hits = await SearchByNameAsync(normalized, ct);
                break;
        }

        return await MarkCollectedAsync(userId, hits, ct);
    }

    public async Task<TitleDetails> GetExternalAsync(long userId, TitleKind kind, int tmdbId, CancellationToken ct)
    {
        var title = await store.FindByTmdbAsync(kind, tmdbId, ct);
        if (title is null)
        {
            title = await LoadAndSaveAsync(kind, tmdbId, ct);
        }

        return await DetailsAsync(userId, title, ct);
    }

    public async Task<TitleDetails> GetAsync(long userId, Guid titleId, CancellationToken ct)
    {
        var title = await store.FindAsync(titleId, ct) ?? throw new CatalogException(CatalogError.TitleNotFound);
        return await DetailsAsync(userId, title, ct);
    }

    public async Task<IReadOnlyList<CollectionItem>> ListCollectionAsync(long userId, CancellationToken ct)
    {
        var entries = await store.ListEntriesAsync(userId, ct);
        return entries.Select(e => ToItem(e.Entry, e.Title)).ToList();
    }

    public async Task<AddToCollectionResult> AddAsync(long userId, Guid titleId, CancellationToken ct)
    {
        var outcome = await store.AddEntryAsync(userId, titleId, CatalogRules.MaxCollectionSize, ct);
        switch (outcome.Status)
        {
            case AddEntryStatus.TitleNotFound:
                throw new CatalogException(CatalogError.TitleNotFound);
            case AddEntryStatus.LimitReached:
                throw new CatalogException(CatalogError.CollectionLimit);
        }

        var entry = outcome.Entry ?? throw new InvalidOperationException("Store returned no entry.");
        var title = await store.FindAsync(titleId, ct) ?? throw new CatalogException(CatalogError.TitleNotFound);
        return new AddToCollectionResult(outcome.Status == AddEntryStatus.Added, ToItem(entry, title));
    }

    public async Task RemoveAsync(long userId, Guid titleId, CancellationToken ct)
    {
        if (!await store.RemoveEntryAsync(userId, titleId, ct))
        {
            throw new CatalogException(CatalogError.EntryNotFound);
        }
    }

    public async Task<PosterBytes> GetPosterAsync(string size, string file, CancellationToken ct)
    {
        if (!PosterSizes.Contains(size, StringComparer.Ordinal) || !IsPosterFile(file))
        {
            throw new CatalogException(CatalogError.PosterNotFound);
        }

        var cached = await store.GetPosterAsync(size, file, ct);
        if (cached is not null)
        {
            return cached;
        }

        PosterBytes? poster;
        try
        {
            poster = await provider.GetPosterAsync(size, file, ct);
        }
        catch (TitleProviderException)
        {
            throw new CatalogException(CatalogError.ProviderUnavailable);
        }

        if (poster is null)
        {
            throw new CatalogException(CatalogError.PosterNotFound);
        }

        await store.PutPosterAsync(size, file, poster, ct);
        return poster;
    }

    private static bool IsPosterFile(string file)
    {
        var dot = file.LastIndexOf('.');
        if (dot < 1 || dot > 64)
        {
            return false;
        }

        var extension = file[(dot + 1)..];
        return extension is "jpg" or "png" && file[..dot].All(char.IsAsciiLetterOrDigit);
    }

    private async Task<TitleSearchHit> ResolveTmdbLinkAsync(TitleLink.Tmdb link, CancellationToken ct)
    {
        var title = await store.FindByTmdbAsync(link.Kind, link.Id, ct) ?? await LoadAndSaveAsync(link.Kind, link.Id, ct);
        return ToHit(title);
    }

    private async Task<TitleSearchHit> ResolveImdbLinkAsync(TitleLink.Imdb link, CancellationToken ct)
    {
        var title = await store.FindByImdbAsync(link.ImdbId, ct);
        if (title is not null)
        {
            return ToHit(title);
        }

        var hit = await CallProviderAsync(() => provider.FindByImdbIdAsync(link.ImdbId, ct));
        return hit ?? throw new CatalogException(CatalogError.TitleNotFound);
    }

    private async Task<IReadOnlyList<TitleSearchHit>> SearchByNameAsync(string normalized, CancellationToken ct)
    {
        var key = CatalogRules.CacheKey(normalized);
        var freshAfter = clock.UtcNow - CatalogRules.SearchCacheLifetime;
        var cached = await store.GetSearchCacheAsync(provider.Source, key, freshAfter, ct);
        if (cached is not null)
        {
            return cached;
        }

        var found = await CallProviderAsync(() => provider.SearchAsync(normalized, ct));
        var hits = found.Take(CatalogRules.MaxSearchResults).ToList();
        await store.PutSearchCacheAsync(provider.Source, key, hits, ct);
        return hits;
    }

    // Сетевой вызов — вне транзакций хранилища: сначала провайдер, затем атомарное сохранение.
    private async Task<Title> LoadAndSaveAsync(TitleKind kind, int tmdbId, CancellationToken ct)
    {
        if (!provider.IsEnabled)
        {
            throw new CatalogException(CatalogError.CatalogDisabled);
        }

        var metadata = await CallProviderAsync(
            () => provider.GetAsync(kind, tmdbId.ToString(CultureInfo.InvariantCulture), ct))
            ?? throw new CatalogException(CatalogError.TitleNotFound);
        return await store.SaveTitleAsync(metadata, ct);
    }

    private static async Task<T> CallProviderAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (TitleProviderException)
        {
            throw new CatalogException(CatalogError.ProviderUnavailable);
        }
    }

    private async Task<IReadOnlyList<SearchItem>> MarkCollectedAsync(
        long userId,
        IReadOnlyList<TitleSearchHit> hits,
        CancellationToken ct)
    {
        var keys = hits
            .Select(h => TryTmdbKey(h.Ref, out var key) ? ((TitleKind, int)?)key : null)
            .OfType<(TitleKind, int)>()
            .Distinct()
            .ToList();
        var collected = keys.Count == 0
            ? new HashSet<(TitleKind, int)>()
            : await store.CollectedTmdbKeysAsync(userId, keys, ct);
        return hits
            .Select(h => new SearchItem(
                h.Ref,
                h.Name,
                h.OriginalName,
                h.Year,
                h.PosterFile,
                TryTmdbKey(h.Ref, out var key) && collected.Contains(key)))
            .ToList();
    }

    private static bool TryTmdbKey(ExternalTitleRef reference, out (TitleKind Kind, int TmdbId) key)
    {
        key = default;
        if (reference.Source != "tmdb"
            || !int.TryParse(reference.ExternalId, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            return false;
        }

        key = (reference.Kind, id);
        return true;
    }

    private async Task<TitleDetails> DetailsAsync(long userId, Title title, CancellationToken ct)
    {
        var genres = await store.GenresAsync(title.Id, ct);
        var entry = await store.FindEntryAsync(userId, title.Id, ct);
        return new TitleDetails(
            title.Id,
            title.Kind,
            title.Name,
            title.OriginalName,
            title.Year,
            genres,
            title.RuntimeMinutes,
            title.EpisodeRuntimeMinutes,
            title.SeasonCount,
            title.Overview,
            title.PosterFile,
            entry?.AddedAt);
    }

    private static TitleSearchHit ToHit(Title title) => new(
        new ExternalTitleRef("tmdb", title.Kind, (title.TmdbId ?? 0).ToString(CultureInfo.InvariantCulture)),
        title.Name,
        title.OriginalName,
        title.Year,
        title.PosterFile);

    private static CollectionItem ToItem(CollectionEntry entry, Title title) =>
        new(title.Id, title.Kind, title.Name, title.Year, title.PosterFile, entry.AddedAt);
}
