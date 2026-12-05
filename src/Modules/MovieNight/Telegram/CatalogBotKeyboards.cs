using System.Globalization;
using Modules.MovieNight.Application;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace Modules.MovieNight.Telegram;

internal static class CatalogBotKeyboards
{
    public const int PageSize = 10;

    public static InlineKeyboardMarkup Results(IReadOnlyList<SearchItem> items)
    {
        var rows = items
            .Select(i =>
            {
                var kind = TitleKindNames.ToWire(i.Ref.Kind);
                return Row(
                    CatalogBotTexts.ItemButton(i.Name, kind, i.Year, i.InCollection),
                    GroupBotKeyboards.Data("tt", kind + ":" + i.Ref.ExternalId));
            })
            .ToList();
        rows.Add(Row(CatalogBotTexts.FindMoreButton, GroupBotKeyboards.Data("find")));
        return new InlineKeyboardMarkup(rows);
    }

    public static InlineKeyboardMarkup Card(TitleDetails title, int page) =>
        new(
        [
            title.AddedAt is null
                ? Row(CatalogBotTexts.AddToCollectionButton, TitleData("add", title.Id, page))
                : Row(CatalogBotTexts.RemoveButton, TitleData("rm", title.Id, page)),
            Row(CatalogBotTexts.ToCollectionButton, PageData(page)),
        ]);

    public static InlineKeyboardMarkup RemoveConfirm(Guid titleId, int page) =>
        new(
        [
            Row(CatalogBotTexts.RemoveYesButton, TitleData("rmok", titleId, page)),
            Row(GroupBotTexts.CancelButton, TitleData("ti", titleId, page)),
        ]);

    public static InlineKeyboardMarkup Collection(IReadOnlyList<CollectionItem> pageItems, int page, int pageCount, Uri? webAppUrl)
    {
        var rows = new List<InlineKeyboardButton[]>();
        if (pageItems.Count == 0)
        {
            rows.Add(Row(CatalogBotTexts.AddButton, GroupBotKeyboards.Data("find")));
            AddOpenApp(rows, webAppUrl);
            return new InlineKeyboardMarkup(rows);
        }

        rows.AddRange(pageItems.Select(i => Row(
            CatalogBotTexts.ItemButton(i.Name, TitleKindNames.ToWire(i.Kind), i.Year),
            TitleData("ti", i.TitleId, page))));
        if (pageCount > 1)
        {
            var nav = new List<InlineKeyboardButton>();
            if (page > 1)
            {
                nav.Add(InlineKeyboardButton.WithCallbackData(CatalogBotTexts.BackButton, PageData(page - 1)));
            }

            if (page < pageCount)
            {
                nav.Add(InlineKeyboardButton.WithCallbackData(CatalogBotTexts.ForwardButton, PageData(page + 1)));
            }

            rows.Add([.. nav]);
        }

        rows.Add(Row(CatalogBotTexts.AddButton, GroupBotKeyboards.Data("find")));
        AddOpenApp(rows, webAppUrl);
        return new InlineKeyboardMarkup(rows);
    }

    private static void AddOpenApp(List<InlineKeyboardButton[]> rows, Uri? webAppUrl)
    {
        if (webAppUrl is not null)
        {
            rows.Add([InlineKeyboardButton.WithWebApp(GroupBotTexts.OpenAppButton, new WebAppInfo(webAppUrl.OriginalString))]);
        }
    }

    private static string PageData(int page) => GroupBotKeyboards.Data("col", page.ToString(CultureInfo.InvariantCulture));

    private static string TitleData(string action, Guid id, int page) =>
        GroupBotKeyboards.Data(action, id.ToString("D") + ":" + page.ToString(CultureInfo.InvariantCulture));

    private static InlineKeyboardButton[] Row(string text, string data) => [InlineKeyboardButton.WithCallbackData(text, data)];
}
