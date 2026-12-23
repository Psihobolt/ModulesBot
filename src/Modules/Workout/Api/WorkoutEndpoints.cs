using System.Text.Json;
using Bot.Platform.Api;
using Bot.Platform.Auth;
using Modules.Workout.Application;

namespace Modules.Workout.Api;

internal static class WorkoutEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/state", async (HttpContext http, IWorkoutService service, CancellationToken ct) =>
            Results.Ok(await service.GetStateAsync(http.GetTelegramUserId(), ct)));

        api.MapGet("/history", async (HttpContext http, IWorkoutService service, CancellationToken ct) =>
            Results.Ok(await service.GetHistoryAsync(http.GetTelegramUserId(), ct)));

        api.MapPost("/sessions", (HttpContext http, IWorkoutService service, CancellationToken ct) =>
            ApplyAsync<StartRequest>(http, service.StartAsync, ct));

        api.MapPost("/sessions/{id:guid}/exercises", (HttpContext http, Guid id, IWorkoutService service, CancellationToken ct) =>
            ApplyAsync<PickRequest>(http, (action, request, token) => service.PickAsync(action, id, request, token), ct));

        api.MapPut("/exercises/{exerciseId:guid}/step", (HttpContext http, Guid exerciseId, IWorkoutService service, CancellationToken ct) =>
            ApplyAsync<StepRequest>(http, (action, request, token) => service.SetStepAsync(action, exerciseId, request, token), ct));

        api.MapPost("/sessions/{id:guid}/sets", (HttpContext http, Guid id, IWorkoutService service, CancellationToken ct) =>
            ApplyAsync<AddSetRequest>(http, (action, request, token) => service.AddSetAsync(action, id, request, token), ct));

        api.MapPut("/sessions/{id:guid}/sets/{setId:guid}", (HttpContext http, Guid id, Guid setId, IWorkoutService service, CancellationToken ct) =>
            ApplyAsync<EditSetRequest>(http, (action, request, token) => service.EditSetAsync(action, id, setId, request, token), ct));

        api.MapPost("/sessions/{id:guid}/sets/{setId:guid}/remove", (HttpContext http, Guid id, Guid setId, IWorkoutService service, CancellationToken ct) =>
            ApplyAsync<ChangeRequest>(http, (action, request, token) => service.RemoveSetAsync(action, id, setId, request, token), ct));

        api.MapPost("/sessions/{id:guid}/finish", (HttpContext http, Guid id, IWorkoutService service, CancellationToken ct) =>
            ApplyAsync<FinishRequest>(http, (action, request, token) => service.FinishAsync(action, id, request, token), ct));

        api.MapPost("/sessions/{id:guid}/remove", (HttpContext http, Guid id, IWorkoutService service, CancellationToken ct) =>
            ApplyAsync<ChangeRequest>(http, (action, request, token) => service.RemoveSessionAsync(action, id, request, token), ct));
    }

    private static async Task<IResult> ApplyAsync<T>(
        HttpContext http, Func<WorkoutAction, T, CancellationToken, Task<WorkoutState>> apply, CancellationToken ct)
        where T : ChangeRequest
    {
        try
        {
            var request = await JsonSerializer.DeserializeAsync<T>(http.Request.Body, JsonOptions, ct);
            if (request is null)
            {
                return BadBody();
            }

            var action = new WorkoutAction(http.GetTelegramUserId(), http.Request.Method, http.Request.Path.Value ?? "");
            return Results.Ok(await apply(action, request, ct));
        }
        catch (JsonException)
        {
            return BadBody();
        }
        catch (WorkoutException exception)
        {
            return ToProblem(exception);
        }
    }

    private static IResult ToProblem(WorkoutException exception) => exception.Error switch
    {
        WorkoutError.NotFound => ApiErrors.NotFound(title: "Запись не найдена."),
        WorkoutError.StaleState => Conflict("stale_state", "Дневник изменился. Проверьте актуальные данные."),
        WorkoutError.ActiveExists => Conflict("active_exists", "Тренировка уже идёт."),
        WorkoutError.ExerciseExists => Conflict("exercise_exists", "Такое упражнение уже есть."),
        WorkoutError.OperationConflict => Conflict("operation_conflict", "Ключ операции уже использован для другого запроса."),
        WorkoutError.SessionNotEmpty => Conflict("session_not_empty", "Тренировка содержит записанные подходы."),
        WorkoutError.ValidationError => ApiErrors.Problem(
            StatusCodes.Status400BadRequest,
            "validation_error",
            "Проверьте введённые данные.",
            exception.Field is { } field && exception.Detail is { } detail
                ? new Dictionary<string, string[]> { [field] = [detail] }
                : null),
        _ => throw new ArgumentOutOfRangeException(nameof(exception)),
    };

    private static IResult Conflict(string code, string title) => ApiErrors.Problem(StatusCodes.Status409Conflict, code, title);

    private static IResult BadBody() =>
        ApiErrors.Problem(StatusCodes.Status400BadRequest, "bad_request", "Тело запроса должно содержать обязательные поля нужного формата.");
}
