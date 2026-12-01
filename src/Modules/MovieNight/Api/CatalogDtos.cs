namespace Modules.MovieNight.Api;

public sealed record SearchItemDto(
    string Source,
    string Kind,
    string ExternalId,
    string Title,
    string? OriginalTitle,
    int? Year,
    string? PosterFile,
    bool InCollection);

public sealed record CatalogSearchDto(IReadOnlyList<SearchItemDto> Items);

public sealed record TitleDto(
    Guid Id,
    string Kind,
    string Title,
    string? OriginalTitle,
    int? Year,
    IReadOnlyList<string> Genres,
    int? RuntimeMinutes,
    int? EpisodeRuntimeMinutes,
    int? SeasonCount,
    string? Overview,
    string? PosterFile,
    bool InCollection,
    DateTimeOffset? AddedAt);

public sealed record CollectionItemDto(
    Guid TitleId,
    string Kind,
    string Title,
    int? Year,
    string? PosterFile,
    DateTimeOffset AddedAt);

public sealed record AddToCollectionResultDto(bool Added, CollectionItemDto Item);
