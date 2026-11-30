using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Modules.MovieNight.Providers.Tmdb;

/// <summary>Одно предупреждение при старте, если токен TMDB не задан (поиск отключён, AC-1).</summary>
internal sealed class TmdbStartupCheck(IOptions<TmdbOptions> options, ILogger<TmdbStartupCheck> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.Value.AccessToken))
        {
            logger.LogWarning("MovieNight:Tmdb:AccessToken is not set: title search is disabled.");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
