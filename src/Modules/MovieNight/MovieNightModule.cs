using System.Text.RegularExpressions;
using Bot.Platform.Messaging;
using Bot.Platform.Modules;
using Bot.Platform.Persistence;
using Modules.MovieNight.Api;
using Modules.MovieNight.Application;
using Modules.MovieNight.Persistence;
using Modules.MovieNight.Providers.Tmdb;
using Modules.MovieNight.Telegram;

namespace Modules.MovieNight;

public sealed partial class MovieNightModule : IBotModule
{
    public string Name => "movienight";

    public void AddServices(IServiceCollection services, IConfiguration config)
    {
        services.AddModuleDbContext<MovieNightDbContext>(config, Name);
        services.AddOptions<MovieNightOptions>()
            .Bind(config.GetSection(MovieNightOptions.SectionName))
            .Validate(
                o => o.InviteLifetime >= TimeSpan.FromMinutes(1)
                    && o.InviteLifetime <= TimeSpan.FromDays(1)
                    && o.InviteLifetime.Ticks % TimeSpan.TicksPerMinute == 0,
                "Configuration key 'MovieNight:InviteLifetime' must be whole minutes between 00:01:00 and 1.00:00:00.")
            .ValidateOnStart();
        services.AddScoped<IGroupService, EfGroupService>();
        services.AddSingleton<IInviteCodeGenerator, InviteCodeGenerator>();
        AddCatalog(services, config);
    }

    public void MapApi(IEndpointRouteBuilder api)
    {
        GroupEndpoints.Map(api);
        CatalogEndpoints.Map(api);
    }

    public void MapBot(IBotRouteBuilder bot)
    {
        GroupBotRoutes.Map(bot);
        CatalogBotRoutes.Map(bot);
    }

    private static void AddCatalog(IServiceCollection services, IConfiguration config)
    {
        // Пусто/пробелы — каталог выключен (предупреждение при старте); заданное значение обязано быть JWT-подобным токеном.
        // Значение в сообщении не показывается.
        services.AddOptions<TmdbOptions>()
            .Bind(config.GetSection(TmdbOptions.SectionName))
            .Validate(
                o => string.IsNullOrWhiteSpace(o.AccessToken) || TokenPattern().IsMatch(o.AccessToken),
                "Configuration key 'MovieNight:Tmdb:AccessToken' must be a TMDB API Read Access Token.")
            .ValidateOnStart();
        services.AddHostedService<TmdbStartupCheck>();

        // Логгеры клиентов сняты: URL запросов содержит текст поиска пользователя.
        services.AddHttpClient(TmdbMetadataProvider.ApiClientName, client =>
        {
            client.BaseAddress = new Uri("https://api.themoviedb.org/3/");
            client.Timeout = TimeSpan.FromSeconds(10);
        }).RemoveAllLoggers();
        services.AddHttpClient(TmdbMetadataProvider.ImagesClientName, client =>
        {
            client.BaseAddress = new Uri("https://image.tmdb.org/t/p/");
            client.Timeout = TimeSpan.FromSeconds(10);
        }).RemoveAllLoggers();

        services.AddSingleton<ITitleMetadataProvider, TmdbMetadataProvider>();
        services.AddScoped<ICatalogStore, EfCatalogStore>();
        services.AddScoped<ICatalogService, CatalogService>();
    }

    [GeneratedRegex(@"^[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex TokenPattern();
}
