namespace Modules.MovieNight.Domain;

public enum TitleKind
{
    Movie = 1,
    Series = 2,
}

/// <summary>Тайтл общего каталога: один на (Kind, TmdbId) и на непустой ImdbId.</summary>
public sealed class Title
{
    public Guid Id { get; set; }

    public TitleKind Kind { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? OriginalName { get; set; }

    public int? Year { get; set; }

    public int? RuntimeMinutes { get; set; }

    public int? EpisodeRuntimeMinutes { get; set; }

    public int? SeasonCount { get; set; }

    public string? Overview { get; set; }

    /// <summary>Имя файла постера без ведущего «/».</summary>
    public string? PosterFile { get; set; }

    public int? TmdbId { get; set; }

    public string? ImdbId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class TitleGenre
{
    public Guid TitleId { get; set; }

    public int Position { get; set; }

    public string Name { get; set; } = string.Empty;
}

public sealed class CollectionEntry
{
    /// <summary>Автоинкрементный порядок добавления (новые сверху = по убыванию).</summary>
    public long Seq { get; set; }

    public long UserId { get; set; }

    public Guid TitleId { get; set; }

    public DateTimeOffset AddedAt { get; set; }
}

public sealed class SearchCacheEntry
{
    public string Source { get; set; } = string.Empty;

    public string Query { get; set; } = string.Empty;

    public string ResultJson { get; set; } = string.Empty;

    public DateTimeOffset CachedAt { get; set; }
}

public sealed class PosterImage
{
    public string Size { get; set; } = string.Empty;

    public string File { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public byte[] Data { get; set; } = [];

    public DateTimeOffset FetchedAt { get; set; }
}
