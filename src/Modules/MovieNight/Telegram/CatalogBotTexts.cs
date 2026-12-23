using System.Globalization;
using System.Text;
using Modules.MovieNight.Application;

namespace Modules.MovieNight.Telegram;

internal static class CatalogBotTexts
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

    public const string InCollection = "✓ В вашей коллекции";
    public const string Attribution = "Данные: TMDB";
    public const string MovieName = "Фильм";
    public const string SeriesName = "Сериал";

    public const string FindMoreButton = "🔎 Искать ещё";
    public const string AddToCollectionButton = "➕ Добавить в коллекцию";
    public const string RemoveButton = "Удалить из коллекции";
    public const string ToCollectionButton = "« Моя коллекция";
    public const string RemoveYesButton = "Да, удалить";
    public const string BackButton = "◀ Назад";
    public const string ForwardButton = "Вперёд ▶";
    public const string AddButton = "➕ Добавить";

    private const int MaxOverview = 1000;

    public static string Results(int count) =>
        $"Найдено: {count.ToString(CultureInfo.InvariantCulture)}. Выберите фильм или сериал:\n\n"
        + "Данные о фильмах — TMDB. This product uses the TMDB API but is not endorsed or certified by TMDB.";

    public static string CollectionTitle(int total, int page, int pageCount) =>
        pageCount == 1
            ? $"Моя коллекция ({total.ToString(CultureInfo.InvariantCulture)})"
            : $"Моя коллекция ({total.ToString(CultureInfo.InvariantCulture)}), страница "
                + $"{page.ToString(CultureInfo.InvariantCulture)} из {pageCount.ToString(CultureInfo.InvariantCulture)}";

    public static string RemoveConfirm(string name) => $"Удалить «{name}» из коллекции?";

    public static string KindText(string wireKind) => wireKind == TitleKindNames.Series ? SeriesName : MovieName;

    public static string ItemButton(string name, string wireKind, int? year, bool inCollection = false)
    {
        var text = $"{name} · {KindText(wireKind)}";
        if (year is { } y)
        {
            text += " · " + y.ToString(CultureInfo.InvariantCulture);
        }

        return inCollection ? text + " · в коллекции" : text;
    }

    public static string Card(TitleDetails title)
    {
        var wireKind = TitleKindNames.ToWire(title.Kind);
        var sb = new StringBuilder(title.Name);
        if (title.OriginalName is { } original && !string.Equals(original, title.Name, StringComparison.Ordinal))
        {
            sb.Append('\n').Append(original);
        }

        sb.Append('\n').Append(KindText(wireKind));
        if (title.Year is { } year)
        {
            sb.Append(" · ").Append(year.ToString(CultureInfo.InvariantCulture));
        }

        if (title.Genres.Count > 0)
        {
            sb.Append('\n').Append(string.Join(", ", title.Genres));
        }

        if (Duration(wireKind, title.RuntimeMinutes, title.EpisodeRuntimeMinutes, title.SeasonCount) is { } duration)
        {
            sb.Append('\n').Append(duration);
        }

        if (title.Overview is { } overview)
        {
            sb.Append("\n\n").Append(overview.Length > MaxOverview ? string.Concat(overview.AsSpan(0, MaxOverview - 1), "…") : overview);
        }

        if (title.AddedAt is not null)
        {
            sb.Append("\n\n").Append(InCollection);
        }

        return sb.Append('\n').Append(Attribution).ToString();
    }

    public static string? Duration(string wireKind, int? runtimeMinutes, int? episodeRuntimeMinutes, int? seasonCount)
    {
        if (wireKind != TitleKindNames.Series)
        {
            return runtimeMinutes is > 0 ? Runtime(runtimeMinutes.Value) : null;
        }

        var parts = new List<string>(2);
        if (episodeRuntimeMinutes is > 0)
        {
            parts.Add($"Серия ~{episodeRuntimeMinutes.Value.ToString(CultureInfo.InvariantCulture)} мин");
        }

        if (seasonCount is > 0)
        {
            parts.Add(Seasons(seasonCount.Value));
        }

        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    public static string Seasons(int count)
    {
        var word = (count % 100 is >= 11 and <= 14) ? "сезонов"
            : (count % 10) switch
            {
                1 => "сезон",
                2 or 3 or 4 => "сезона",
                _ => "сезонов",
            };
        return $"{count.ToString(CultureInfo.InvariantCulture)} {word}";
    }

    private static string Runtime(int minutes)
    {
        var hours = minutes / 60;
        var rest = minutes % 60;
        if (hours == 0)
        {
            return $"{rest.ToString(CultureInfo.InvariantCulture)} мин";
        }

        return rest == 0
            ? $"{hours.ToString(CultureInfo.InvariantCulture)} ч"
            : $"{hours.ToString(CultureInfo.InvariantCulture)} ч {rest.ToString(CultureInfo.InvariantCulture)} мин";
    }
}
