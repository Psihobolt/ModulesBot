using Bot.Platform.Api;
using Bot.Platform.Auth;
using Microsoft.Net.Http.Headers;
using Modules.MovieNight.Application;

namespace Modules.MovieNight.Api;

internal static class CatalogEndpoints
{
    private const string QueryError = "Введите название или ссылку — до 200 символов.";
    private const string PosterCacheControl = "private, max-age=604800";

    public static void Map(IEndpointRouteBuilder api)
    {
        var catalog = api.MapGroup("/catalog");
        catalog.MapGet("/search", (string? query, HttpContext http, ICatalogService service, CancellationToken ct) =>
            Run(async () =>
            {
                var items = await service.SearchAsync(http.GetTelegramUserId(), query, ct);
                return Results.Ok(new CatalogSearchDto(items.Select(i => new SearchItemDto(
                    i.Ref.Source,
                    TitleKindNames.ToWire(i.Ref.Kind),
                    i.Ref.ExternalId,
                    i.Name,
                    i.OriginalName,
                    i.Year,
                    i.PosterFile,
                    i.InCollection)).ToList()));
            }));

        // Другой kind и нечисловой/нулевой tmdbId не совпадают с маршрутом → 404 not_found (fallback платформы).
        catalog.MapGet(
            "/tmdb/{kind:regex(^(movie|series)$)}/{tmdbId:int:min(1)}",
            (string kind, int tmdbId, HttpContext http, ICatalogService service, CancellationToken ct) =>
                Run(async () =>
                {
                    if (!TitleKindNames.TryParse(kind, out var parsed))
                    {
                        return ApiErrors.NotFound();
                    }

                    return Results.Ok(ToDto(await service.GetExternalAsync(http.GetTelegramUserId(), parsed, tmdbId, ct)));
                }));

        catalog.MapGet("/titles/{id:guid}", (Guid id, HttpContext http, ICatalogService service, CancellationToken ct) =>
            Run(async () => Results.Ok(ToDto(await service.GetAsync(http.GetTelegramUserId(), id, ct)))));

        var collection = api.MapGroup("/collection");
        collection.MapGet("/", (HttpContext http, ICatalogService service, CancellationToken ct) =>
            Run(async () =>
            {
                var items = await service.ListCollectionAsync(http.GetTelegramUserId(), ct);
                return Results.Ok(items.Select(ToDto).ToList());
            }));

        collection.MapPut("/{titleId:guid}", (Guid titleId, HttpContext http, ICatalogService service, CancellationToken ct) =>
            Run(async () =>
            {
                var result = await service.AddAsync(http.GetTelegramUserId(), titleId, ct);
                return Results.Ok(new AddToCollectionResultDto(result.Added, ToDto(result.Item)));
            }));

        collection.MapDelete("/{titleId:guid}", (Guid titleId, HttpContext http, ICatalogService service, CancellationToken ct) =>
            Run(async () =>
            {
                await service.RemoveAsync(http.GetTelegramUserId(), titleId, ct);
                return Results.NoContent();
            }));

        // Постеры идут через наш сервер с авторизацией initData; в regex фигурные скобки удвоены (route template).
        api.MapGet(
            "/posters/{size:regex(^w(154|342)$)}/{file:regex(^[A-Za-z0-9]{{1,64}}\\.(jpg|png)$)}",
            (string size, string file, HttpContext http, ICatalogService service, CancellationToken ct) =>
                Run(async () =>
                {
                    var poster = await service.GetPosterAsync(size, file, ct);
                    http.Response.Headers[HeaderNames.CacheControl] = PosterCacheControl;
                    var contentType = file.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : "image/jpeg";
                    return Results.Bytes(poster.Data, contentType);
                }));
    }

    private static async Task<IResult> Run(Func<Task<IResult>> handler)
    {
        try
        {
            return await handler();
        }
        catch (CatalogException e)
        {
            return ToProblem(e.Error);
        }
    }

    private static IResult ToProblem(CatalogError error) => error switch
    {
        CatalogError.InvalidQuery => ApiErrors.Validation(new Dictionary<string, string[]> { ["query"] = [QueryError] }),
        CatalogError.LinkUnsupported => ApiErrors.Problem(
            StatusCodes.Status400BadRequest,
            "movienight_link_unsupported",
            "Поддерживаются ссылки TMDB и IMDb. Или введите название."),
        CatalogError.TitleNotFound => ApiErrors.NotFound("movienight_title_not_found", "Фильм или сериал не найден."),
        CatalogError.EntryNotFound => ApiErrors.NotFound("movienight_entry_not_found", "Этого тайтла нет в вашей коллекции."),
        CatalogError.PosterNotFound => ApiErrors.NotFound("movienight_poster_not_found", "Постер не найден."),
        CatalogError.CollectionLimit => ApiErrors.Problem(
            StatusCodes.Status409Conflict,
            "movienight_collection_limit",
            "В коллекции может быть не больше 1000 фильмов и сериалов."),
        CatalogError.ProviderUnavailable => ApiErrors.Problem(
            StatusCodes.Status502BadGateway,
            "movienight_provider_unavailable",
            "TMDB сейчас недоступен. Попробуйте позже."),
        CatalogError.CatalogDisabled => ApiErrors.Problem(
            StatusCodes.Status503ServiceUnavailable,
            "movienight_catalog_disabled",
            "Поиск фильмов не настроен."),
        _ => throw new ArgumentOutOfRangeException(nameof(error)),
    };

    private static TitleDto ToDto(TitleDetails d) => new(
        d.Id,
        TitleKindNames.ToWire(d.Kind),
        d.Name,
        d.OriginalName,
        d.Year,
        d.Genres,
        d.RuntimeMinutes,
        d.EpisodeRuntimeMinutes,
        d.SeasonCount,
        d.Overview,
        d.PosterFile,
        d.AddedAt is not null,
        d.AddedAt);

    private static CollectionItemDto ToDto(CollectionItem i) => new(
        i.TitleId,
        TitleKindNames.ToWire(i.Kind),
        i.Name,
        i.Year,
        i.PosterFile,
        i.AddedAt);
}
