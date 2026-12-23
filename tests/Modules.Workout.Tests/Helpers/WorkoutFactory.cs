using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Bot.Platform.Tests.Helpers;
using Bot.Platform.Time;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Modules.Workout.Tests.Helpers;

internal sealed class WorkoutFactory(string directory, string? owner = "101") : WebApplicationFactory<Program>
{
    public const long Owner = 101;
    public const long Other = 202;
    private HttpClient? _client;

    public FakeClock Clock { get; } = new();
    public static string ConnectionString(string directory) => $"Data Source={Path.Combine(directory, "workout.db")};Pooling=False";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Bot:Token", TestInitData.BotToken);
        builder.UseSetting("Bot:WebhookSecret", "test-webhook-secret");
        builder.UseSetting("Bot:SetupOnStartup", "false");
        builder.UseSetting("ConnectionStrings:Default", ConnectionString(directory));
        builder.UseSetting("WebApp:DistPath", Path.Combine(directory, "no-dist"));
        if (owner is not null)
        {
            builder.UseSetting("Workout:OwnerTelegramId", owner);
        }
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);
        });
    }

    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, object? body = null, long? userId = Owner, string? authorization = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (authorization is null && userId is { } user)
        {
            authorization = ApiCall.Tma(TestInitData.For(user, authDate: Clock.UtcNow));
        }
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }
        request.Content = body switch
        {
            string json => new StringContent(json, Encoding.UTF8, "application/json"),
            null => null,
            _ => JsonContent.Create(body),
        };
        return await (_client ??= CreateClient()).SendAsync(request);
    }

    public async Task<JsonElement> GetAsync(string path, long user = Owner) =>
        await OkAsync(await SendAsync(HttpMethod.Get, path, userId: user));

    public async Task<JsonElement> PostAsync(string path, object body, long user = Owner) =>
        await OkAsync(await SendAsync(HttpMethod.Post, path, body, user));

    public static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await ApiCall.JsonAsync(response);
        }
    }

    public static async Task ProblemAsync(HttpResponseMessage response, int status, string code)
    {
        using (response)
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            await ApiCall.AssertProblemAsync(response, status, code);
        }
    }
}
