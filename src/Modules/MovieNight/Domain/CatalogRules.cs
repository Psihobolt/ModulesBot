using System.Text;

namespace Modules.MovieNight.Domain;

public static class CatalogRules
{
    public const int QueryMaxLength = 200;
    public const int MaxSearchResults = 20;
    public const int MaxCollectionSize = 1000;

    public static readonly TimeSpan SearchCacheLifetime = TimeSpan.FromDays(1);

    /// <summary>Каждая последовательность пробельных символов → один пробел, trim; 1..200 символов.</summary>
    public static bool TryNormalizeQuery(string? raw, out string query)
    {
        query = string.Empty;
        if (raw is null)
        {
            return false;
        }

        var builder = new StringBuilder(raw.Length);
        var pendingSpace = false;
        foreach (var c in raw)
        {
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(c);
        }

        if (builder.Length is 0 or > QueryMaxLength)
        {
            return false;
        }

        query = builder.ToString();
        return true;
    }

    public static string CacheKey(string normalizedQuery) => normalizedQuery.ToLowerInvariant();
}
