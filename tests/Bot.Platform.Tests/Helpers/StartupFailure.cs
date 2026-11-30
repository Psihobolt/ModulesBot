using Microsoft.AspNetCore.Mvc.Testing;

namespace Bot.Platform.Tests.Helpers;

public static class StartupFailure
{
    /// <summary>
    /// Запускает хост новой фабрикой (create) и возвращает исключение старта. Гонка Microsoft.AspNetCore.Mvc.Testing:
    /// при падении старта поток точки входа освобождает провайдер, а DeferredHost.StartAsync затем обращается к нему и
    /// бросает ObjectDisposedException, затирая исходную ошибку. Такая попытка повторяется; любое другое исключение
    /// возвращается как есть. Если исключения нет (хост стартовал) — Assert.Fail.
    /// </summary>
    public static Exception Capture<TFactory>(Func<TFactory> create, int attempts = 25)
        where TFactory : WebApplicationFactory<Program>
    {
        Exception? last = null;
        for (var i = 0; i < attempts; i++)
        {
            var factory = create();
            try
            {
                var ex = Record.Exception(() => factory.CreateClient());
                if (ex is null)
                {
                    Assert.Fail("Хост должен был не стартовать, но стартовал.");
                }

                if (IsDeferredHostRace(ex))
                {
                    last = ex;
                    continue;
                }

                return ex;
            }
            finally
            {
                factory.Dispose();
            }
        }

        throw new Xunit.Sdk.XunitException($"{attempts} попыток подряд затёрты гонкой DeferredHost; последняя: {last}");
    }

    private static bool IsDeferredHostRace(Exception e) =>
        e is ObjectDisposedException && (e.StackTrace ?? string.Empty).Contains("DeferredHostBuilder", StringComparison.Ordinal);
}
