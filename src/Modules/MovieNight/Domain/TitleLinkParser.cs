using System.Text.RegularExpressions;

namespace Modules.MovieNight.Domain;

public abstract record TitleLink
{
    public sealed record NotALink : TitleLink;

    public sealed record Tmdb(TitleKind Kind, int Id) : TitleLink;

    public sealed record Imdb(string ImdbId) : TitleLink;

    public sealed record Unsupported : TitleLink;
}

public static partial class TitleLinkParser
{
    /// <summary>Разбор нормализованного запроса без сети: ссылка TMDB/IMDb, неподдерживаемая ссылка или обычный текст.</summary>
    public static TitleLink Parse(string normalizedQuery)
    {
        ArgumentNullException.ThrowIfNull(normalizedQuery);
        if (ImdbIdPattern().IsMatch(normalizedQuery))
        {
            return new TitleLink.Imdb(normalizedQuery);
        }

        if (!normalizedQuery.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !normalizedQuery.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return new TitleLink.NotALink();
        }

        if (!Uri.TryCreate(normalizedQuery, UriKind.Absolute, out var uri))
        {
            return new TitleLink.Unsupported();
        }

        var segments = uri.AbsolutePath.TrimStart('/').Split('/');
        var host = uri.Host.ToLowerInvariant();
        return host switch
        {
            "themoviedb.org" or "www.themoviedb.org" => ParseTmdb(segments),
            "imdb.com" or "www.imdb.com" or "m.imdb.com" => ParseImdb(segments),
            _ => new TitleLink.Unsupported(),
        };
    }

    public static bool IsImdbId(string? value) => value is not null && ImdbIdPattern().IsMatch(value);

    private static TitleLink ParseTmdb(string[] segments)
    {
        if (segments.Length < 2)
        {
            return new TitleLink.Unsupported();
        }

        var kind = segments[0] switch
        {
            "movie" => TitleKind.Movie,
            "tv" => TitleKind.Series,
            _ => (TitleKind?)null,
        };
        if (kind is null)
        {
            return new TitleLink.Unsupported();
        }

        // {id} или {id}-{слаг}: цифры 1..2147483647.
        var segment = segments[1];
        var dash = segment.IndexOf('-', StringComparison.Ordinal);
        var digits = dash < 0 ? segment : segment[..dash];
        if (digits.Length is 0 or > 10 || !digits.All(char.IsAsciiDigit)
            || !long.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id)
            || id is < 1 or > int.MaxValue)
        {
            return new TitleLink.Unsupported();
        }

        return new TitleLink.Tmdb(kind.Value, (int)id);
    }

    private static TitleLink ParseImdb(string[] segments)
    {
        var index = 0;
        if (segments.Length > 0 && segments[0].Length == 2 && segments[0].All(char.IsAsciiLetter))
        {
            index = 1;
        }

        if (segments.Length < index + 2 || segments[index] != "title" || !ImdbIdPattern().IsMatch(segments[index + 1]))
        {
            return new TitleLink.Unsupported();
        }

        return new TitleLink.Imdb(segments[index + 1]);
    }

    [GeneratedRegex("^tt[0-9]{7,10}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex ImdbIdPattern();
}
