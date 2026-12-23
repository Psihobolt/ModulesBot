using Bot.Platform.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Modules.MovieNight.Application;
using Modules.MovieNight.Domain;
using static Modules.MovieNight.Tests.Helpers.BotDriver;

namespace Modules.MovieNight.Tests.Helpers;

/// <summary>Тексты и хелперы тестов бота каталога (013). Тексты — литералами из спеки, не из production-кода.</summary>
public static class CatalogBot
{
    public const string AskQuery = "Отправьте название фильма или сериала либо ссылку TMDB или IMDb.";
    public const string NothingFound = "Ничего не найдено. Попробуйте другое название.";
    public const string InvalidQuery = "Введите название или ссылку — до 200 символов.";
    public const string LinkUnsupported = "Поддерживаются ссылки TMDB и IMDb. Или введите название.";
    public const string TitleNotFound = "Фильм или сериал не найден.";
    public const string CatalogDisabled = "Поиск фильмов не настроен.";
    public const string ProviderUnavailable = "TMDB сейчас недоступен. Попробуйте позже.";
    public const string CollectionLimit = "В коллекции может быть не больше 1000 фильмов и сериалов.";
    public const string EntryNotFound = "Этого тайтла нет в вашей коллекции.";
    public const string EmptyCollection = "В коллекции пока пусто. Добавьте фильмы и сериалы, которые хотите посмотреть.";
    public const string Added = "Добавлено в коллекцию";
    public const string AlreadyAdded = "Уже в вашей коллекции";
    public const string Removed = "Удалено из коллекции";
    public const string Cancel = "Отмена|movienight:cancel";
    public const string FindBtn = "➕ Добавить|movienight:find";
    public const string AgainBtn = "🔎 Искать ещё|movienight:find";

    public static string Results(int n) =>
        $"Найдено: {n}. Выберите фильм или сериал:\n\nДанные о фильмах — TMDB. This product uses the TMDB API but is not endorsed or certified by TMDB.";

    public static string RemoveConfirm(string name) => $"Удалить «{name}» из коллекции?";

    public static string CollectionTitle(int n, int p, int pages) =>
        pages == 1 ? $"Моя коллекция ({n})" : $"Моя коллекция ({n}), страница {p} из {pages}";

    /// <summary>Id тайтла из кнопок карточки (add/rm).</summary>
    public static string IdOfCard(OutgoingMessage card)
    {
        var data = Buttons(card).Select(b => b[(b.LastIndexOf('|') + 1)..])
            .First(d => d.StartsWith("movienight:add:", StringComparison.Ordinal) || d.StartsWith("movienight:rm:", StringComparison.Ordinal));
        return data.Split(':')[2];
    }

    /// <summary>Непустые строки текста (для проверок, не зависящих от пустых строк-разделителей).</summary>
    public static string[] NonEmptyLines(string text) => text.Split('\n').Where(l => l.Length > 0).ToArray();

    /// <summary>Все callback data кнопок (без web_app), без префикса «текст|».</summary>
    public static string[] CallbackDatas(params OutgoingMessage[] messages) =>
        messages.SelectMany(Buttons).Select(b => b[(b.LastIndexOf('|') + 1)..]).Where(d => !d.StartsWith("web:", StringComparison.Ordinal)).ToArray();

    /// <summary>Открывает тайтл (в каталог) от имени user и возвращает его Guid в формате D.</summary>
    public static async Task<string> CatalogIdAsync(MovieNightFactory f, long user, TitleMetadata metadata) =>
        (await f.OpenTmdbAsync(user, metadata)).GetProperty("id").GetString()!;

    /// <summary>
    /// Посев коллекции с разными AddedAt (часы сдвигаются на минуту перед каждой записью). Возвращает id в порядке
    /// добавления; на экране — в обратном порядке (новые сверху). Названия «Сид {i}», без года, фильмы.
    /// </summary>
    public static async Task<List<Guid>> SeedOrderedAsync(MovieNightFactory f, long user, int count, int firstTmdbId = 200000)
    {
        using var scope = f.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<ICatalogStore>();
        var ids = new List<Guid>(count);
        for (var i = 0; i < count; i++)
        {
            f.Clock.Advance(TimeSpan.FromMinutes(1));
            var title = await store.SaveTitleAsync(Samples.Bare(TitleKind.Movie, firstTmdbId + i, "Сид " + i), CancellationToken.None);
            var outcome = await store.AddEntryAsync(user, title.Id, CatalogRules.MaxCollectionSize, CancellationToken.None);
            Assert.Equal(AddEntryStatus.Added, outcome.Status);
            ids.Add(title.Id);
        }

        return ids;
    }

    /// <summary>Ожидаемая строка списка коллекции для «Сид {i}».</summary>
    public static string SeedRow(int i, Guid id, int page) => $"Сид {i} · Фильм|movienight:ti:{id:D}:{page}";
}
