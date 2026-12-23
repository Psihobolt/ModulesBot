using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bot.Platform.Modules;
using Bot.Platform.Tests.Helpers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Modules.MovieNight;
using Modules.Workout.Tests.Helpers;

namespace Modules.Workout.Tests;

public sealed partial class WorkoutApiTests
{
    [Fact]
    public async Task OwnerAccessIsDecidedBeforeBodyParsingAndMovieNightRemainsAvailable()
    {
        await using var factory = Factory();
        Assert.Equal(["movienight", "workout"], Modules(await factory.GetAsync(Me)).Order().ToArray());
        Assert.Equal(["movienight"], Modules(await factory.GetAsync(Me, Other)));
        Assert.Empty((await factory.GetAsync(Groups, Other)).EnumerateArray());

        await WorkoutFactory.ProblemAsync(await factory.SendAsync(HttpMethod.Post, Sessions, "{", Other), 403, "workout_forbidden");
        await WorkoutFactory.ProblemAsync(await factory.SendAsync(HttpMethod.Get, History, userId: Other), 403, "workout_forbidden");
        await WorkoutFactory.ProblemAsync(await factory.SendAsync(HttpMethod.Get, State, userId: null), 401, "auth_missing");

        var tampered = TestInitData.FlipHash(TestInitData.For(Owner, factory.Clock.UtcNow));
        await WorkoutFactory.ProblemAsync(await factory.SendAsync(HttpMethod.Get, State, authorization: ApiCall.Tma(tampered)), 401, "auth_invalid");
        var expired = TestInitData.For(Owner, factory.Clock.UtcNow.AddDays(-3));
        await WorkoutFactory.ProblemAsync(await factory.SendAsync(HttpMethod.Get, State, authorization: ApiCall.Tma(expired)), 401, "auth_expired");
        Assert.Equal(JsonValueKind.Null, Active(await factory.GetAsync(State)).ValueKind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-an-id")]
    [InlineData("0")]
    [InlineData("-17")]
    [InlineData("9223372036854775808")]
    public async Task InvalidOwnerSettingClosesOnlyWorkout(string? configuredOwner)
    {
        await using var factory = Factory(configuredOwner);
        Assert.Equal(["movienight"], Modules(await factory.GetAsync(Me)));
        await WorkoutFactory.ProblemAsync(await factory.SendAsync(HttpMethod.Get, State), 403, "workout_forbidden");
        Assert.Empty((await factory.GetAsync(Groups)).EnumerateArray());
    }

    [Fact]
    public async Task ConfigurationChangeDoesNotTransferSessionsAndRestartRestoresOwnerData()
    {
        Guid activeId;
        object replay;
        await using (var original = Factory())
        {
            var started = await StartAsync(original);
            activeId = Id(Active(started));
            var selected = await PickAsync(original, started, null, "Ходьба фермера");
            var exerciseId = Assert.Single(Entries(Active(selected))).GetProperty("exerciseId").GetGuid();
            replay = new { operationId = OperationId(), version = Version(selected), exerciseId, weightGrams = 18025, reps = 8 };
            await original.PostAsync($"{Sessions}/{activeId}/sets", replay);
        }

        await using (var reassigned = Factory("202"))
        {
            Assert.Equal(["movienight"], Modules(await reassigned.GetAsync(Me)));
            Assert.Equal(["movienight", "workout"], Modules(await reassigned.GetAsync(Me, Other)).Order().ToArray());
            await WorkoutFactory.ProblemAsync(await reassigned.SendAsync(HttpMethod.Post, $"{Sessions}/{activeId}/sets", replay), 403, "workout_forbidden");
            await WorkoutFactory.ProblemAsync(await reassigned.SendAsync(HttpMethod.Post, $"{Sessions}/{activeId}/sets", replay, Other), 404, "not_found");
            Assert.Equal(JsonValueKind.Null, Active(await reassigned.GetAsync(State, Other)).ValueKind);
            Assert.Empty((await reassigned.GetAsync(History, Other)).EnumerateArray());
        }

        await using var restored = Factory();
        var active = Active(await restored.GetAsync(State));
        Assert.Equal(activeId, Id(active));
        var entry = Assert.Single(Entries(active));
        Assert.Equal("Ходьба фермера", entry.GetProperty("name").GetString());
        var set = Assert.Single(Sets(active));
        Assert.Equal(18025, set.GetProperty("weightGrams").GetInt32());
        Assert.Equal(8, set.GetProperty("reps").GetInt32());
        Assert.Single(Sets(Active(await restored.PostAsync($"{Sessions}/{activeId}/sets", replay))));
    }

    [Fact]
    public async Task AddingWorkoutMigrationsPreservesExistingMovieNightData()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing",
            ApplicationName = typeof(Program).Assembly.GetName().Name!,
        });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Bot:Token"] = TestInitData.BotToken,
            ["Bot:WebhookSecret"] = "test-webhook-secret",
            ["Bot:SetupOnStartup"] = "false",
            ["ConnectionStrings:Default"] = WorkoutFactory.ConnectionString(_directory),
            ["WebApp:DistPath"] = Path.Combine(_directory, "no-dist"),
        });
        builder.AddPlatform();
        builder.AddModule<MovieNightModule>();

        Guid groupId;
        await using (var legacy = builder.Build())
        {
            legacy.MapPlatform();
            await legacy.StartAsync();
            using var client = legacy.GetTestClient();
            client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", ApiCall.Tma(TestInitData.For(Other, DateTimeOffset.UtcNow)));
            using var created = await client.PostAsJsonAsync(Groups, new { name = "Кино до Workout" });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            groupId = Id(await ApiCall.JsonAsync(created));
            await legacy.StopAsync();
        }

        await using var upgraded = Factory();
        Assert.Equal(0, Version(await upgraded.GetAsync(State)));
        var group = await upgraded.GetAsync($"{Groups}/{groupId}", Other);
        Assert.Equal("Кино до Workout", group.GetProperty("name").GetString());
        Assert.Equal(Other, group.GetProperty("ownerId").GetInt64());
    }
}
