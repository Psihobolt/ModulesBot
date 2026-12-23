using System.Text.Json;
using Bot.Platform.Tests.Helpers;
using Modules.Workout.Tests.Helpers;

namespace Modules.Workout.Tests;

public sealed partial class WorkoutApiTests : IDisposable
{
    private const string Api = "/api/workout";
    private const string State = Api + "/state";
    private const string History = Api + "/history";
    private const string Sessions = Api + "/sessions";
    private const string Me = "/api/platform/me";
    private const string Groups = "/api/movienight/groups";
    private const long Owner = WorkoutFactory.Owner;
    private const long Other = WorkoutFactory.Other;
    private readonly string _directory = TempDir.Create();

    public void Dispose() => TempDir.TryDelete(_directory);

    private WorkoutFactory Factory(string? owner = "101") => new(_directory, owner);
    private static JsonElement Active(JsonElement state) => state.GetProperty("active");
    private static JsonElement LastCompleted(JsonElement state) => state.GetProperty("lastCompleted");
    private static int Version(JsonElement state) => state.GetProperty("version").GetInt32();
    private static Guid Id(JsonElement item) => item.GetProperty("id").GetGuid();
    private static string SessionPath(JsonElement state) => $"{Sessions}/{Id(Active(state))}";
    private static IEnumerable<JsonElement> Entries(JsonElement session) => session.GetProperty("entries").EnumerateArray();
    private static IEnumerable<JsonElement> Sets(JsonElement session) =>
        Entries(session).SelectMany(entry => entry.GetProperty("sets").EnumerateArray());
    private static Guid OperationId() => Guid.NewGuid();

    private static async Task<JsonElement> StartAsync(WorkoutFactory factory, string timeZone = "Europe/Moscow")
    {
        var before = await factory.GetAsync(State);
        return await factory.PostAsync(Sessions, new { operationId = OperationId(), version = Version(before), timeZone });
    }

    private static Task<JsonElement> PickAsync(WorkoutFactory factory, JsonElement state, Guid? exerciseId, string? name) =>
        factory.PostAsync($"{SessionPath(state)}/exercises", new { operationId = OperationId(), version = Version(state), exerciseId, name });

    private static async Task<(JsonElement State, Guid Exercise)> FirstExerciseAsync(WorkoutFactory factory)
    {
        var started = await StartAsync(factory);
        var exercise = ExamExercise(started);
        return (await PickAsync(factory, started, exercise, null), exercise);
    }

    private static Guid ExamExercise(JsonElement state) => Id(Assert.Single(
        state.GetProperty("exercises").EnumerateArray(), item =>
            item.GetProperty("name").GetString()!.Contains("жим", StringComparison.OrdinalIgnoreCase)));

    private static Task<JsonElement> AddAsync(WorkoutFactory factory, JsonElement state, Guid exerciseId, int weightGrams, int reps) =>
        factory.PostAsync($"{SessionPath(state)}/sets", new { operationId = OperationId(), version = Version(state), exerciseId, weightGrams, reps });

    private static Task<JsonElement> FinishAsync(WorkoutFactory factory, JsonElement state, DateTimeOffset finishedAt, bool confirmEmpty) =>
        factory.PostAsync($"{SessionPath(state)}/finish", new { operationId = OperationId(), version = Version(state), finishedAt, confirmEmpty });

    private static string[] Modules(JsonElement me) =>
        me.GetProperty("availableModules").EnumerateArray().Select(module => module.GetString()!).ToArray();
}
