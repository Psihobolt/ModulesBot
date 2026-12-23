using System.Globalization;
using Bot.Platform.Api;
using Bot.Platform.Auth;
using Bot.Platform.Modules;
using Bot.Platform.Persistence;
using Modules.Workout.Api;
using Modules.Workout.Application;
using Modules.Workout.Persistence;

namespace Modules.Workout;

public sealed class WorkoutModule : IBotModule
{
    public string Name => "workout";

    public void AddServices(IServiceCollection services, IConfiguration config)
    {
        services.AddModuleDbContext<WorkoutDbContext>(config, Name);
        services.AddScoped<IWorkoutService, EfWorkoutService>();
    }

    public bool IsAvailable(long telegramUserId, IServiceProvider services)
    {
        var config = services.GetRequiredService<IConfiguration>();
        return long.TryParse(config["Workout:OwnerTelegramId"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var owner)
            && owner > 0
            && owner == telegramUserId;
    }

    public void MapApi(IEndpointRouteBuilder api)
    {
        // Workout endpoints parse bodies inside their handlers, after this check.
        ((RouteGroupBuilder)api).AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (!IsAvailable(http.GetTelegramUserId(), http.RequestServices))
            {
                return ApiErrors.Forbidden("workout_forbidden", "Дневник тренировок недоступен.");
            }

            return await next(context);
        });
        WorkoutEndpoints.Map(api);
    }
}
