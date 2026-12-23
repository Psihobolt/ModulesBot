using System.Net;
using System.Text.Json;
using Bot.Platform.Tests.Helpers;
using Modules.Workout.Tests.Helpers;

namespace Modules.Workout.Tests;

public sealed partial class WorkoutApiTests
{
    [Fact]
    public async Task ConcurrentStartsAndExplicitResumeKeepOneActiveSession()
    {
        await using var factory = Factory();
        var original = await factory.GetAsync(State);
        Assert.Equal(JsonValueKind.Null, Active(original).ValueKind);
        var version = Version(original);
        var body1 = new { operationId = OperationId(), version, timeZone = "Europe/Moscow" };
        var body2 = new { operationId = OperationId(), version, timeZone = "Europe/Moscow" };
        var (first, second) = await RaceAsync(
            () => factory.SendAsync(HttpMethod.Post, Sessions, body1),
            () => factory.SendAsync(HttpMethod.Post, Sessions, body2));
        using (first)
        using (second)
        {
            Assert.Equal([200, 409], new[] { (int)first.StatusCode, (int)second.StatusCode }.Order().ToArray());
            var created = await ApiCall.JsonAsync(first.StatusCode == HttpStatusCode.OK ? first : second);
            var active = Active(await factory.GetAsync(State));
            Assert.Equal(Id(Active(created)), Id(active));
            Assert.Equal(factory.Clock.UtcNow, active.GetProperty("startedAt").GetDateTimeOffset());
            var existing = await factory.SendAsync(HttpMethod.Post, Sessions, new
            {
                operationId = OperationId(),
                version = Version(created),
                timeZone = "Europe/Moscow",
            });
            await WorkoutFactory.ProblemAsync(existing, 409, "active_exists");
        }
    }

    [Fact]
    public async Task CatalogSelectionNameCollisionAndExerciseStepKeepStableIdentity()
    {
        await using var factory = Factory();
        var started = await StartAsync(factory);
        var seeds = started.GetProperty("exercises").EnumerateArray()
            .Select(item => item.GetProperty("name").GetString()!).ToArray();
        Assert.Contains(seeds, name => name.Contains("присед", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(seeds, name => name.Contains("станов", StringComparison.OrdinalIgnoreCase));
        var personal = await PickAsync(factory, started, null, "  Жим узким хватом  ");
        var entry = Assert.Single(Entries(Active(personal)));
        var id = entry.GetProperty("exerciseId").GetGuid();
        Assert.Equal("Жим узким хватом", entry.GetProperty("name").GetString());
        var duplicate = await factory.SendAsync(HttpMethod.Post, $"{SessionPath(personal)}/exercises", new
        {
            operationId = OperationId(),
            version = Version(personal),
            exerciseId = (Guid?)null,
            name = "  жим УЗКИМ хватом ",
        });
        await WorkoutFactory.ProblemAsync(duplicate, 409, "exercise_exists");

        var same = await PickAsync(factory, personal, id, null);
        Assert.Equal(id, Assert.Single(Entries(Active(same))).GetProperty("exerciseId").GetGuid());
        var stepped = await WorkoutFactory.OkAsync(await factory.SendAsync(HttpMethod.Put, $"{Api}/exercises/{id}/step", new
        {
            operationId = OperationId(),
            version = Version(same),
            stepGrams = 100,
        }));
        var exercise = Assert.Single(stepped.GetProperty("exercises").EnumerateArray(), item => Id(item) == id);
        Assert.True(exercise.GetProperty("personal").GetBoolean());
        Assert.Equal(100, exercise.GetProperty("stepGrams").GetInt32());
        Assert.Empty(Sets(Active(stepped)));
    }

    [Fact]
    public async Task LostResponseRetryDoesNotDuplicateSetButExplicitDuplicateDoes()
    {
        await using var factory = Factory();
        var (selected, exerciseId) = await FirstExerciseAsync(factory);
        var path = $"{SessionPath(selected)}/sets";
        var operationId = OperationId();
        var version = Version(selected);
        var body = new { operationId, version, exerciseId, weightGrams = 40250, reps = 10 };
        var first = await factory.PostAsync(path, body);
        var repeated = await factory.PostAsync(path, body);
        Assert.Equal(Version(first), Version(repeated));
        Assert.Equal(Id(Assert.Single(Sets(Active(first)))), Id(Assert.Single(Sets(Active(repeated)))));
        await WorkoutFactory.ProblemAsync(await factory.SendAsync(HttpMethod.Post, path,
            new { operationId, version, exerciseId, weightGrams = 40350, reps = 10 }), 409, "operation_conflict");

        var identical = await AddAsync(factory, repeated, exerciseId, 40250, 10);
        var sets = Sets(Active(identical)).ToArray();
        Assert.Equal(2, sets.Length);
        Assert.NotEqual(Id(sets[0]), Id(sets[1]));
        Assert.All(sets, set => Assert.Equal(40250, set.GetProperty("weightGrams").GetInt32()));
    }

    [Fact]
    public async Task CompetingEditsKeepWinnerAndRejectStaleFormWithoutChangingTimestamp()
    {
        await using var factory = Factory();
        var (selected, exerciseId) = await FirstExerciseAsync(factory);
        var recorded = await AddAsync(factory, selected, exerciseId, 40250, 10);
        var set = Assert.Single(Sets(Active(recorded)));
        var performedAt = set.GetProperty("performedAt").GetDateTimeOffset();
        var path = $"{SessionPath(recorded)}/sets/{Id(set)}";
        var version = Version(recorded);
        factory.Clock.Advance(TimeSpan.FromMinutes(8));

        var winner = await WorkoutFactory.OkAsync(await factory.SendAsync(HttpMethod.Put, path, new
        {
            operationId = OperationId(),
            version,
            weightGrams = 40350,
            reps = 12,
        }));
        await WorkoutFactory.ProblemAsync(await factory.SendAsync(HttpMethod.Put, path, new
        {
            operationId = OperationId(),
            version,
            weightGrams = 50000,
            reps = 4,
        }), 409, "stale_state");
        var actual = Assert.Single(Sets(Active(await factory.GetAsync(State))));
        Assert.Equal(40350, actual.GetProperty("weightGrams").GetInt32());
        Assert.Equal(12, actual.GetProperty("reps").GetInt32());
        Assert.Equal(performedAt, actual.GetProperty("performedAt").GetDateTimeOffset());

        var removed = await factory.PostAsync($"{path}/remove", new { operationId = OperationId(), version = Version(winner) });
        Assert.Empty(Sets(Active(removed)));
        Assert.Single(Entries(Active(removed)));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(40250, 0)]
    [InlineData(-5, 10)]
    public async Task InvalidSetValuesAreRejectedWithoutStateChange(int weightGrams, int reps)
    {
        await using var factory = Factory();
        var (selected, exerciseId) = await FirstExerciseAsync(factory);
        var response = await factory.SendAsync(HttpMethod.Post, $"{SessionPath(selected)}/sets", new
        {
            operationId = OperationId(),
            version = Version(selected),
            exerciseId,
            weightGrams,
            reps,
        });
        await WorkoutFactory.ProblemAsync(response, 400, "validation_error");
        var after = await factory.GetAsync(State);
        Assert.Equal(Version(selected), Version(after));
        Assert.Empty(Sets(Active(after)));
    }

    private static async Task<(HttpResponseMessage First, HttpResponseMessage Second)> RaceAsync(
        Func<Task<HttpResponseMessage>> first, Func<Task<HttpResponseMessage>> second)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<HttpResponseMessage> Run(Func<Task<HttpResponseMessage>> operation)
        {
            await release.Task;
            return await operation();
        }

        var one = Run(first);
        var two = Run(second);
        release.SetResult();
        var completed = await Task.WhenAll(one, two);
        return (completed[0], completed[1]);
    }
}
