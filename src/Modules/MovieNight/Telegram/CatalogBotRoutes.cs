using System.Globalization;
using Bot.Platform.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Modules.MovieNight.Application;

namespace Modules.MovieNight.Telegram;

internal static class CatalogBotRoutes
{
    private const string Module = "movienight";
    private const string SearchAction = "search";

    public static void Map(IBotRouteBuilder bot)
    {
        bot.MapCommand("collection", "моя коллекция", async ctx => await ctx.ReplyAsync(await CollectionMessageAsync(ctx, 1)));
        bot.MapCommand("find", "найти фильм или сериал", FindCommandAsync);

        bot.MapCallback("col", async ctx => await ctx.EditAsync(await CollectionMessageAsync(ctx, ParsePage(ctx.Payload))));
        bot.MapCallback("find", ctx => AskQueryAsync(ctx));
        bot.MapCallback("tt", OpenExternalAsync);
        bot.MapCallback("ti", WithTitle(OpenAsync));
        bot.MapCallback("add", WithTitle(AddAsync));
        bot.MapCallback("rm", WithTitle(RemoveAsync));
        bot.MapCallback("rmok", WithTitle(RemoveOkAsync));

        bot.MapReply(SearchAction, ctx => SearchAsync(ctx, ctx.Text));
    }

    private static ICatalogService Catalog(BotContext ctx) => ctx.Services.GetRequiredService<ICatalogService>();

    private static IBotConversation Conversation(BotContext ctx) => ctx.Services.GetRequiredService<IBotConversation>();

    private static Task ExpectSearchAsync(BotContext ctx) =>
        Conversation(ctx).ExpectReplyAsync(ctx.From.Id, Module, SearchAction, null, ctx.CancellationToken);

    // ---- разбор payload ----

    private static int ParsePage(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var page) && page >= 1 ? page : 1;

    private static (string Head, string Tail) Split(string payload)
    {
        var parts = payload.Split(':', 2);
        return (parts[0], parts.Length > 1 ? parts[1] : string.Empty);
    }

    // ---- поиск ----

    private static async Task FindCommandAsync(BotCommandContext ctx)
    {
        if (ctx.Arguments.Length == 0)
        {
            await AskQueryAsync(ctx);
            return;
        }

        await SearchAsync(ctx, ctx.Arguments);
    }

    private static async Task AskQueryAsync(BotContext ctx)
    {
        await ctx.ReplyAsync(new OutgoingMessage(CatalogBotTexts.AskQuery, GroupBotKeyboards.Cancel()));
        await ExpectSearchAsync(ctx);
    }

    private static async Task SearchAsync(BotContext ctx, string query)
    {
        try
        {
            var items = await Catalog(ctx).SearchAsync(ctx.From.Id, query, ctx.CancellationToken);
            if (items.Count == 0)
            {
                await RetryAsync(ctx, CatalogBotTexts.NothingFound);
                return;
            }

            await ctx.ReplyAsync(new OutgoingMessage(CatalogBotTexts.Results(items.Count), CatalogBotKeyboards.Results(items)));
        }
        catch (CatalogException e) when (e.Error == CatalogError.InvalidQuery)
        {
            await RetryAsync(ctx, CatalogBotTexts.InvalidQuery);
        }
        catch (CatalogException e) when (e.Error == CatalogError.LinkUnsupported)
        {
            await RetryAsync(ctx, CatalogBotTexts.LinkUnsupported);
        }
        catch (CatalogException e) when (e.Error == CatalogError.TitleNotFound)
        {
            await RetryAsync(ctx, CatalogBotTexts.TitleNotFound);
        }
        catch (CatalogException e) when (e.Error == CatalogError.CatalogDisabled)
        {
            await ctx.ReplyAsync(new OutgoingMessage(CatalogBotTexts.CatalogDisabled));
        }
        catch (CatalogException e) when (e.Error == CatalogError.ProviderUnavailable)
        {
            await ctx.ReplyAsync(new OutgoingMessage(CatalogBotTexts.ProviderUnavailable));
        }
    }

    private static async Task RetryAsync(BotContext ctx, string text)
    {
        await ctx.ReplyAsync(new OutgoingMessage(text, GroupBotKeyboards.Cancel()));
        await ExpectSearchAsync(ctx);
    }

    // ---- карточка ----

    private static async Task OpenExternalAsync(BotCallbackContext ctx)
    {
        var (kindText, idText) = Split(ctx.Payload);
        if (!TitleKindNames.TryParse(kindText, out var kind)
            || !int.TryParse(idText, NumberStyles.None, CultureInfo.InvariantCulture, out var tmdbId)
            || tmdbId < 1)
        {
            await ctx.AnswerAsync(CatalogBotTexts.TitleNotFound, showAlert: true);
            return;
        }

        try
        {
            var title = await Catalog(ctx).GetExternalAsync(ctx.From.Id, kind, tmdbId, ctx.CancellationToken);
            await ctx.ReplyAsync(CardMessage(title, 1));
        }
        catch (CatalogException e) when (e.Error is CatalogError.TitleNotFound or CatalogError.CatalogDisabled or CatalogError.ProviderUnavailable)
        {
            await ctx.AnswerAsync(AlertText(e.Error), showAlert: true);
        }
    }

    private static string AlertText(CatalogError error) => error switch
    {
        CatalogError.CatalogDisabled => CatalogBotTexts.CatalogDisabled,
        CatalogError.ProviderUnavailable => CatalogBotTexts.ProviderUnavailable,
        _ => CatalogBotTexts.TitleNotFound,
    };

    private static OutgoingMessage CardMessage(TitleDetails title, int page) =>
        new(CatalogBotTexts.Card(title), CatalogBotKeyboards.Card(title, page));

    // ---- обёртка колбэков с {id}:{page} ----

    private static BotHandler<BotCallbackContext> WithTitle(Func<BotCallbackContext, Guid, int, Task> handler) =>
        async ctx =>
        {
            var (idText, pageText) = Split(ctx.Payload);
            var page = ParsePage(pageText);
            if (!Guid.TryParseExact(idText, "D", out var id))
            {
                await NotFoundAsync(ctx, page);
                return;
            }

            try
            {
                await handler(ctx, id, page);
            }
            catch (CatalogException e) when (e.Error == CatalogError.TitleNotFound)
            {
                await NotFoundAsync(ctx, page);
            }
        };

    private static async Task NotFoundAsync(BotCallbackContext ctx, int page)
    {
        await ctx.AnswerAsync(CatalogBotTexts.TitleNotFound, showAlert: true);
        await ctx.EditAsync(await CollectionMessageAsync(ctx, page));
    }

    private static async Task OpenAsync(BotCallbackContext ctx, Guid id, int page)
    {
        var title = await Catalog(ctx).GetAsync(ctx.From.Id, id, ctx.CancellationToken);
        await ctx.EditAsync(CardMessage(title, page));
    }

    private static async Task AddAsync(BotCallbackContext ctx, Guid id, int page)
    {
        var service = Catalog(ctx);
        AddToCollectionResult result;
        try
        {
            result = await service.AddAsync(ctx.From.Id, id, ctx.CancellationToken);
        }
        catch (CatalogException e) when (e.Error == CatalogError.CollectionLimit)
        {
            await ctx.AnswerAsync(CatalogBotTexts.CollectionLimit, showAlert: true);
            return;
        }

        var title = await service.GetAsync(ctx.From.Id, id, ctx.CancellationToken);
        await ctx.AnswerAsync(result.Added ? CatalogBotTexts.Added : CatalogBotTexts.AlreadyAdded);
        await ctx.EditAsync(CardMessage(title, page));
    }

    private static async Task RemoveAsync(BotCallbackContext ctx, Guid id, int page)
    {
        var title = await Catalog(ctx).GetAsync(ctx.From.Id, id, ctx.CancellationToken);
        if (title.AddedAt is null)
        {
            await ctx.AnswerAsync(CatalogBotTexts.EntryNotFound, showAlert: true);
            await ctx.EditAsync(CardMessage(title, page));
            return;
        }

        await ctx.EditAsync(new OutgoingMessage(
            CatalogBotTexts.RemoveConfirm(title.Name),
            CatalogBotKeyboards.RemoveConfirm(id, page)));
    }

    private static async Task RemoveOkAsync(BotCallbackContext ctx, Guid id, int page)
    {
        try
        {
            await Catalog(ctx).RemoveAsync(ctx.From.Id, id, ctx.CancellationToken);
        }
        catch (CatalogException e) when (e.Error == CatalogError.EntryNotFound)
        {
            // Повтор или удаление с другого устройства: результат тот же, запись отсутствует.
        }

        await ctx.AnswerAsync(CatalogBotTexts.Removed);
        await ctx.EditAsync(await CollectionMessageAsync(ctx, page));
    }

    // ---- коллекция ----

    private static async Task<OutgoingMessage> CollectionMessageAsync(BotContext ctx, int requestedPage)
    {
        var items = await Catalog(ctx).ListCollectionAsync(ctx.From.Id, ctx.CancellationToken);
        var webAppUrl = ctx.Services.GetRequiredService<IDeepLinks>().WebAppUrl;
        if (items.Count == 0)
        {
            return new OutgoingMessage(CatalogBotTexts.EmptyCollection, CatalogBotKeyboards.Collection([], 1, 1, webAppUrl));
        }

        var pageCount = Math.Max(1, (items.Count + CatalogBotKeyboards.PageSize - 1) / CatalogBotKeyboards.PageSize);
        var page = Math.Min(requestedPage, pageCount);
        var pageItems = items.Skip((page - 1) * CatalogBotKeyboards.PageSize).Take(CatalogBotKeyboards.PageSize).ToList();
        return new OutgoingMessage(
            CatalogBotTexts.CollectionTitle(items.Count, page, pageCount),
            CatalogBotKeyboards.Collection(pageItems, page, pageCount, webAppUrl));
    }
}
