using Modules.MovieNight.Domain;

namespace Modules.MovieNight.Application;

public sealed record ExternalTitleRef(string Source, TitleKind Kind, string ExternalId);

public sealed record TitleSearchHit(ExternalTitleRef Ref, string Name, string? OriginalName, int? Year, string? PosterFile);

public sealed record TitleMetadata(
    ExternalTitleRef Ref,
    string Name,
    string? OriginalName,
    int? Year,
    IReadOnlyList<string> Genres,
    int? RuntimeMinutes,
    int? EpisodeRuntimeMinutes,
    int? SeasonCount,
    string? Overview,
    string? PosterFile,
    string? ImdbId);

public sealed record PosterBytes(string ContentType, byte[] Data);

public sealed class TitleProviderException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Провайдер данных о фильмах и сериалах; этап 5 добавит вторую реализацию (Source = "kinopoisk").</summary>
public interface ITitleMetadataProvider
{
    string Source { get; }

    bool IsEnabled { get; }

    Task<IReadOnlyList<TitleSearchHit>> SearchAsync(string query, CancellationToken ct);

    Task<TitleMetadata?> GetAsync(TitleKind kind, string externalId, CancellationToken ct);

    Task<TitleSearchHit?> FindByImdbIdAsync(string imdbId, CancellationToken ct);

    Task<PosterBytes?> GetPosterAsync(string size, string file, CancellationToken ct);
}

public enum CatalogError
{
    InvalidQuery,
    LinkUnsupported,
    CatalogDisabled,
    ProviderUnavailable,
    TitleNotFound,
    EntryNotFound,
    PosterNotFound,
    CollectionLimit,
}

public sealed class CatalogException(CatalogError error) : Exception($"Catalog error: {error}")
{
    public CatalogError Error { get; } = error;
}

public sealed record SearchItem(
    ExternalTitleRef Ref,
    string Name,
    string? OriginalName,
    int? Year,
    string? PosterFile,
    bool InCollection);

/// <summary>AddedAt != null ⇔ тайтл в коллекции пользователя.</summary>
public sealed record TitleDetails(
    Guid Id,
    TitleKind Kind,
    string Name,
    string? OriginalName,
    int? Year,
    IReadOnlyList<string> Genres,
    int? RuntimeMinutes,
    int? EpisodeRuntimeMinutes,
    int? SeasonCount,
    string? Overview,
    string? PosterFile,
    DateTimeOffset? AddedAt);

public sealed record CollectionItem(
    Guid TitleId,
    TitleKind Kind,
    string Name,
    int? Year,
    string? PosterFile,
    DateTimeOffset AddedAt);

public sealed record AddToCollectionResult(bool Added, CollectionItem Item);

/// <summary>Scoped; ошибки — CatalogException; используют Api (012) и бот (013).</summary>
public interface ICatalogService
{
    Task<IReadOnlyList<SearchItem>> SearchAsync(long userId, string? query, CancellationToken ct);

    Task<TitleDetails> GetExternalAsync(long userId, TitleKind kind, int tmdbId, CancellationToken ct);

    Task<TitleDetails> GetAsync(long userId, Guid titleId, CancellationToken ct);

    Task<IReadOnlyList<CollectionItem>> ListCollectionAsync(long userId, CancellationToken ct);

    Task<AddToCollectionResult> AddAsync(long userId, Guid titleId, CancellationToken ct);

    Task RemoveAsync(long userId, Guid titleId, CancellationToken ct);

    Task<PosterBytes> GetPosterAsync(string size, string file, CancellationToken ct);
}

/// <summary>Строковые имена категорий для API/бота (чтобы слои Api и Telegram не обращались к Domain).</summary>
public static class TitleKindNames
{
    public const string Movie = "movie";
    public const string Series = "series";

    public static string ToWire(TitleKind kind) => kind switch
    {
        TitleKind.Movie => Movie,
        TitleKind.Series => Series,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static bool TryParse(string? value, out TitleKind kind)
    {
        kind = value switch
        {
            Movie => TitleKind.Movie,
            Series => TitleKind.Series,
            _ => default,
        };
        return kind != default;
    }
}
