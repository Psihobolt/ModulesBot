using System.Net;
using System.Text.Json;
using Modules.Workout.Tests.Helpers;

namespace Modules.Workout.Tests;

public sealed partial class WorkoutApiTests
{
    [Fact]
    public async Task EditedFinishSurvivesMidnightAndEquivalentUtcRetries()
    {
        await using var factory = Factory();
        factory.Clock.UtcNow = new DateTimeOffset(2026, 12, 31, 20, 50, 0, TimeSpan.Zero);
        var (selected, exerciseId) = await FirstExerciseAsync(factory);
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        var recorded = await AddAsync(factory, selected, exerciseId, 40250, 10);
        factory.Clock.Advance(TimeSpan.FromMinutes(20));

        var operationId = OperationId();
        var version = Version(recorded);
        var path = $"{SessionPath(recorded)}/finish";
        const string chosenAt = "2026-12-31T21:10:00.123Z";
        var first = await factory.PostAsync(path, new { operationId, version, finishedAt = chosenAt, confirmEmpty = false });
        var completed = LastCompleted(first);
        Assert.Equal("2026-12-31", completed.GetProperty("date").GetString());
        Assert.Equal("Europe/Moscow", completed.GetProperty("timeZone").GetString());
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 20, 50, 0, TimeSpan.Zero), completed.GetProperty("startedAt").GetDateTimeOffset());
        var chosen = new DateTimeOffset(2026, 12, 31, 21, 10, 0, 123, TimeSpan.Zero);
        Assert.Equal(chosen, completed.GetProperty("finishedAt").GetDateTimeOffset());
        Assert.Equal(TimeSpan.FromMinutes(20) + TimeSpan.FromMilliseconds(123),
            completed.GetProperty("finishedAt").GetDateTimeOffset() - completed.GetProperty("startedAt").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, Active(first).ValueKind);
        Assert.Equal(1, first.GetProperty("completedCount").GetInt32());

        var retry = await factory.PostAsync(path, new { operationId, version, finishedAt = "2026-12-31T21:10:00.123+00:00", confirmEmpty = false });
        Assert.Equal(Version(first), Version(retry));
        Assert.Equal(chosen, LastCompleted(retry).GetProperty("finishedAt").GetDateTimeOffset());
        await WorkoutFactory.ProblemAsync(await factory.SendAsync(HttpMethod.Post, path,
            new { operationId, version, finishedAt = "2026-12-31T21:11:00Z", confirmEmpty = false }), 409, "operation_conflict");

        var history = Assert.Single((await factory.GetAsync(History)).EnumerateArray());
        Assert.Equal(Id(completed), Id(history));
        Assert.Equal(chosen, history.GetProperty("finishedAt").GetDateTimeOffset());
        var set = Assert.Single(Sets(history));
        Assert.Equal(40250, set.GetProperty("weightGrams").GetInt32());

        var next = await StartAsync(factory);
        var exercise = Assert.Single(next.GetProperty("exercises").EnumerateArray(), item => Id(item) == exerciseId);
        Assert.Equal("2026-12-31", exercise.GetProperty("previousDate").GetString());
        Assert.Equal(Id(set), Id(Assert.Single(exercise.GetProperty("previousSets").EnumerateArray())));
        Assert.Empty(Sets(Active(next)));
    }

    [Fact]
    public async Task FinishValidatesLatestApproachAndServerClockIncludingExactBounds()
    {
        await using var factory = Factory();
        var (selected, exerciseId) = await FirstExerciseAsync(factory);
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        var recorded = await AddAsync(factory, selected, exerciseId, 40500, 5);
        var latest = Assert.Single(Sets(Active(recorded))).GetProperty("performedAt").GetDateTimeOffset();
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        var path = $"{SessionPath(recorded)}/finish";

        foreach (var finishedAt in new[] { latest.AddMilliseconds(-1), factory.Clock.UtcNow.AddMilliseconds(1) })
        {
            await WorkoutFactory.ProblemAsync(await factory.SendAsync(HttpMethod.Post, path, new
            {
                operationId = OperationId(),
                version = Version(recorded),
                finishedAt,
                confirmEmpty = false,
            }), 400, "validation_error");
        }
        Assert.Equal(Version(recorded), Version(await factory.GetAsync(State)));
        Assert.Empty((await factory.GetAsync(History)).EnumerateArray());

        var saved = await FinishAsync(factory, recorded, latest, confirmEmpty: false);
        Assert.Equal(latest, LastCompleted(saved).GetProperty("finishedAt").GetDateTimeOffset());

        var next = await StartAsync(factory);
        var finishedAtNow = await FinishAsync(factory, next, factory.Clock.UtcNow, confirmEmpty: true);
        Assert.Equal(factory.Clock.UtcNow, LastCompleted(finishedAtNow).GetProperty("finishedAt").GetDateTimeOffset());
        Assert.Equal(2, (await factory.GetAsync(History)).GetArrayLength());
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"finishedAt\":null")]
    [InlineData(",\"finishedAt\":\"17:30\"")]
    [InlineData(",\"finishedAt\":\"2026-01-15T15:00:00+03:00\"")]
    public async Task FinishRequiresExplicitUtcInstant(string field)
    {
        await using var factory = Factory();
        var started = await StartAsync(factory);
        var json = $"{{\"operationId\":\"{OperationId()}\",\"version\":{Version(started)},\"confirmEmpty\":true{field}}}";
        using var rejected = await factory.SendAsync(HttpMethod.Post, $"{SessionPath(started)}/finish", json);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal(Version(started), Version(await factory.GetAsync(State)));
        Assert.Empty((await factory.GetAsync(History)).EnumerateArray());
    }

    [Fact]
    public async Task EmptySessionNeedsExplicitConfirmationAndAppearsAsOneVisit()
    {
        await using var factory = Factory();
        var started = await StartAsync(factory);
        var selected = await PickAsync(factory, started, ExamExercise(started), null);
        var path = $"{SessionPath(selected)}/finish";
        var payload = new { operationId = OperationId(), version = Version(selected), finishedAt = factory.Clock.UtcNow, confirmEmpty = false };
        await WorkoutFactory.ProblemAsync(await factory.SendAsync(HttpMethod.Post, path, payload), 400, "validation_error");
        Assert.Empty((await factory.GetAsync(History)).EnumerateArray());
        Assert.Equal(Version(selected), Version(await factory.GetAsync(State)));

        var confirm = new { operationId = OperationId(), version = Version(selected), finishedAt = factory.Clock.UtcNow, confirmEmpty = true };
        await factory.PostAsync(path, confirm);
        await factory.PostAsync(path, confirm);
        var visit = Assert.Single((await factory.GetAsync(History)).EnumerateArray());
        Assert.Single(Entries(visit));
        Assert.Empty(Sets(visit));
    }

    [Fact]
    public async Task RemovingEmptyWorkoutIsIdempotentAndRetainsPersonalExercise()
    {
        await using var factory = Factory();
        var started = await StartAsync(factory);
        var personal = await PickAsync(factory, started, null, "Удержание гантелей");
        var exercise = Assert.Single(Entries(Active(personal))).GetProperty("exerciseId").GetGuid();
        var path = $"{SessionPath(personal)}/remove";
        var payload = new { operationId = OperationId(), version = Version(personal) };
        var removed = await factory.PostAsync(path, payload);
        var retry = await factory.PostAsync(path, payload);
        Assert.Equal(Version(removed), Version(retry));
        Assert.Equal(JsonValueKind.Null, Active(retry).ValueKind);
        Assert.Contains(retry.GetProperty("exercises").EnumerateArray(), item => Id(item) == exercise);
        Assert.Equal(0, retry.GetProperty("completedCount").GetInt32());
        Assert.Empty((await factory.GetAsync(History)).EnumerateArray());
    }

    [Fact]
    public async Task RemovingWorkoutWithApproachesIsRejectedAndRetainsWorkout()
    {
        await using var factory = Factory();
        var (selected, exerciseId) = await FirstExerciseAsync(factory);
        var recorded = await AddAsync(factory, selected, exerciseId, 40000, 10);
        await WorkoutFactory.ProblemAsync(await factory.SendAsync(HttpMethod.Post, $"{SessionPath(recorded)}/remove",
            new { operationId = OperationId(), version = Version(recorded) }), 409, "session_not_empty");
        var current = await factory.GetAsync(State);
        Assert.Equal(Version(recorded), Version(current));
        Assert.Equal(Id(Active(recorded)), Id(Active(current)));
        Assert.Single(Sets(Active(current)));
    }

    [Fact]
    public async Task RacingRemovalAndFirstApproachApplyExactlyOneOperation()
    {
        await using var factory = Factory();
        var (selected, exerciseId) = await FirstExerciseAsync(factory);
        var path = SessionPath(selected);
        var version = Version(selected);
        var (remove, add) = await RaceAsync(
            () => factory.SendAsync(HttpMethod.Post, $"{path}/remove", new { operationId = OperationId(), version }),
            () => factory.SendAsync(HttpMethod.Post, $"{path}/sets", new { operationId = OperationId(), version, exerciseId, weightGrams = 40000, reps = 10 }));
        using (remove)
        using (add)
        {
            var current = await factory.GetAsync(State);
            Assert.Equal(version + 1, Version(current));
            if (remove.StatusCode == HttpStatusCode.OK)
            {
                Assert.Contains(add.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.Conflict });
                Assert.Equal(JsonValueKind.Null, Active(current).ValueKind);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, remove.StatusCode);
                Assert.Equal(HttpStatusCode.OK, add.StatusCode);
                Assert.Single(Sets(Active(current)));
            }
        }
        Assert.Empty((await factory.GetAsync(History)).EnumerateArray());
    }
}
