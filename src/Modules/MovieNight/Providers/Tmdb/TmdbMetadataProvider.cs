using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Modules.MovieNight.Application;
using Modules.MovieNight.Domain;

namespace Modules.MovieNight.Providers.Tmdb;

internal sealed partial class TmdbMetadataProvider(
    IHttpClientFactory http,
    IOptions<TmdbOptions> options,
    ILogger<TmdbMetadataProvider> logger) : ITitleMetadataProvider
{
    public const string ApiClientName = "tmdb";
    public const string ImagesClientName = "tmdb-images";
    public const int MaxPosterBytes = 2 * 1024 * 1024;

    private const string Language = "ru-RU";
    private const string UnnamedTitle = "Без названия";

    public string Source => "tmdb";

    public bool IsEnabled => !string.IsNullOrWhiteSpace(options.Value.AccessToken);

    public async Task<IReadOnlyList<TitleSearchHit>> SearchAsync(string query, CancellationToken ct)
    {
        var path = $"search/multi?query={Uri.EscapeDataString(query)}&include_adult=false&language={Language}&page=1";
        var root = await GetJsonAsync("search", path, ct) ?? throw Failure("search", "empty");
        using (root)
        {
            var hits = new List<TitleSearchHit>();
            if (!TryGetArray(root.RootElement, "results", out var results))
            {
                return hits;
            }

            foreach (var item in results.EnumerateArray())
            {
                if (hits.Count >= CatalogRules.MaxSearchResults)
                {
                    break;
                }

                var kind = GetString(item, "media_type") switch
                {
                    "movie" => TitleKind.Movie,
                    "tv" => TitleKind.Series,
                    _ => (TitleKind?)null,
                };
                if (kind is not null && ParseHit(item, kind.Value) is { } hit)
                {
                    hits.Add(hit);
                }
            }

            return hits;
        }
    }

    public async Task<TitleMetadata?> GetAsync(TitleKind kind, string externalId, CancellationToken ct)
    {
        if (!int.TryParse(externalId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id < 1)
        {
            return null;
        }

        var operation = kind == TitleKind.Movie ? "movie" : "tv";
        var path = $"{operation}/{id.ToString(CultureInfo.InvariantCulture)}?language={Language}&append_to_response=external_ids";
        var document = await GetJsonAsync(operation, path, ct, notFoundIsNull: true);
        if (document is null)
        {
            return null;
        }

        using (document)
        {
            try
            {
                return ParseDetails(document.RootElement, kind, externalId);
            }
            catch (JsonException e)
            {
                throw Failure(operation, e.GetType().Name);
            }
        }
    }

    public async Task<TitleSearchHit?> FindByImdbIdAsync(string imdbId, CancellationToken ct)
    {
        if (!TitleLinkParser.IsImdbId(imdbId))
        {
            return null;
        }

        var path = $"find/{imdbId}?external_source=imdb_id&language={Language}";
        var root = await GetJsonAsync("find", path, ct) ?? throw Failure("find", "empty");
        using (root)
        {
            foreach (var (name, kind) in new[] { ("movie_results", TitleKind.Movie), ("tv_results", TitleKind.Series) })
            {
                if (!TryGetArray(root.RootElement, name, out var array))
                {
                    continue;
                }

                foreach (var item in array.EnumerateArray())
                {
                    if (ParseHit(item, kind) is { } hit)
                    {
                        return hit;
                    }
                }
            }

            return null;
        }
    }

    public async Task<PosterBytes?> GetPosterAsync(string size, string file, CancellationToken ct)
    {
        if (!PosterSizePattern().IsMatch(size) || !PosterFilePattern().IsMatch(file))
        {
            return null;
        }

        try
        {
            using var client = http.CreateClient(ImagesClientName);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{size}/{file}");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw Failure("poster", ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
            }

            var contentType = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant();
            if (contentType is not ("image/jpeg" or "image/png"))
            {
                throw Failure("poster", "content-type");
            }

            if (response.Content.Headers.ContentLength > MaxPosterBytes)
            {
                throw Failure("poster", "too-large");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaxPosterBytes)
                {
                    throw Failure("poster", "too-large");
                }
            }

            return new PosterBytes(contentType, buffer.ToArray());
        }
        catch (TitleProviderException)
        {
            throw;
        }
        catch (Exception e) when (IsTransportFailure(e, ct))
        {
            throw Failure("poster", e.GetType().Name);
        }
    }

    // Возвращает null только при 404 и notFoundIsNull; остальное — документ либо TitleProviderException.
    private async Task<JsonDocument?> GetJsonAsync(string operation, string path, CancellationToken ct, bool notFoundIsNull = false)
    {
        try
        {
            using var client = http.CreateClient(ApiClientName);
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.AccessToken);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode == HttpStatusCode.NotFound && notFoundIsNull)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw Failure(operation, ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        }
        catch (TitleProviderException)
        {
            throw;
        }
        catch (Exception e) when (IsTransportFailure(e, ct))
        {
            throw Failure(operation, e.GetType().Name);
        }
    }

    // Отмена по токену вызывающего пробрасывается; таймаут HttpClient (TaskCanceledException), сеть и JSON — сбой провайдера.
    private static bool IsTransportFailure(Exception e, CancellationToken ct) =>
        e is HttpRequestException or JsonException or IOException or InvalidOperationException
        || (e is OperationCanceledException && !ct.IsCancellationRequested);

    // Сообщение и журнал — без URL, текста запроса и токена.
    private TitleProviderException Failure(string operation, string reason)
    {
        logger.LogWarning("TMDB request failed: {Operation} {Reason}", operation, reason);
        return new TitleProviderException($"TMDB request failed: {operation}");
    }

    private static TitleSearchHit? ParseHit(JsonElement item, TitleKind kind)
    {
        if (item.ValueKind != JsonValueKind.Object || GetInt(item, "id") is not { } id || id < 1)
        {
            return null;
        }

        return new TitleSearchHit(
            new ExternalTitleRef("tmdb", kind, id.ToString(CultureInfo.InvariantCulture)),
            NameOf(item, kind),
            OriginalNameOf(item, kind),
            YearOf(item, kind),
            PosterOf(item));
    }

    private static TitleMetadata? ParseDetails(JsonElement root, TitleKind kind, string externalId)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Unexpected TMDB payload.");
        }

        var genres = new List<string>();
        if (TryGetArray(root, "genres", out var genreArray))
        {
            foreach (var genre in genreArray.EnumerateArray())
            {
                var name = genre.ValueKind == JsonValueKind.Object ? GetString(genre, "name")?.Trim() : null;
                if (!string.IsNullOrEmpty(name))
                {
                    genres.Add(name);
                }
            }
        }

        int? runtime = null;
        int? episodeRuntime = null;
        int? seasons = null;
        if (kind == TitleKind.Movie)
        {
            runtime = Positive(GetInt(root, "runtime"));
        }
        else
        {
            if (TryGetArray(root, "episode_run_time", out var runtimes))
            {
                episodeRuntime = runtimes.EnumerateArray()
                    .Select(e => e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var v) ? v : 0)
                    .Where(v => v > 0)
                    .Select(v => (int?)v)
                    .FirstOrDefault();
            }

            if (episodeRuntime is null
                && root.TryGetProperty("last_episode_to_air", out var last)
                && last.ValueKind == JsonValueKind.Object)
            {
                episodeRuntime = Positive(GetInt(last, "runtime"));
            }

            seasons = Positive(GetInt(root, "number_of_seasons"));
        }

        var overview = GetString(root, "overview")?.Trim();
        // Фильм — imdb_id корня ответа; сериал — external_ids.imdb_id.
        string? imdb;
        if (kind == TitleKind.Movie)
        {
            imdb = ValidImdb(GetString(root, "imdb_id"));
        }
        else
        {
            imdb = root.TryGetProperty("external_ids", out var external) ? ValidImdb(GetString(external, "imdb_id")) : null;
        }

        return new TitleMetadata(
            new ExternalTitleRef("tmdb", kind, externalId),
            NameOf(root, kind),
            OriginalNameOf(root, kind),
            YearOf(root, kind),
            genres,
            runtime,
            episodeRuntime,
            seasons,
            string.IsNullOrEmpty(overview) ? null : overview,
            PosterOf(root),
            imdb);
    }

    private static string NameOf(JsonElement item, TitleKind kind)
    {
        var name = GetString(item, kind == TitleKind.Movie ? "title" : "name")?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            name = OriginalNameOf(item, kind);
        }

        return string.IsNullOrEmpty(name) ? UnnamedTitle : name;
    }

    private static string? OriginalNameOf(JsonElement item, TitleKind kind)
    {
        var name = GetString(item, kind == TitleKind.Movie ? "original_title" : "original_name")?.Trim();
        return string.IsNullOrEmpty(name) ? null : name;
    }

    private static int? YearOf(JsonElement item, TitleKind kind)
    {
        var date = GetString(item, kind == TitleKind.Movie ? "release_date" : "first_air_date");
        return date is not null && DatePattern().IsMatch(date)
            ? int.Parse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture)
            : null;
    }

    private static string? PosterOf(JsonElement item)
    {
        var path = GetString(item, "poster_path");
        return path is not null && PosterPathPattern().IsMatch(path) ? path[1..] : null;
    }

    private static string? ValidImdb(string? value) => TitleLinkParser.IsImdbId(value) ? value : null;

    private static int? Positive(int? value) => value > 0 ? value : null;

    private static string? GetString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? GetInt(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out var number)
            ? number
            : null;

    private static bool TryGetArray(JsonElement element, string name, out JsonElement array)
    {
        array = default;
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Array)
        {
            array = value;
            return true;
        }

        return false;
    }

    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"^/[A-Za-z0-9]{1,64}\.(jpg|png)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PosterPathPattern();

    [GeneratedRegex(@"^[A-Za-z0-9]{1,64}\.(jpg|png)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PosterFilePattern();

    [GeneratedRegex(@"^w(154|342)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PosterSizePattern();
}
