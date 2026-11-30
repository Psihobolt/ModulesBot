using System.Net;
using System.Text.Json;
using Bot.Platform.Messaging;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace Modules.MovieNight.Tests.Helpers;

/// <summary>Результат одного обновления: что добавилось в журнал отправителя и в запросы к Bot API.</summary>
public sealed class BotOutcome(IReadOnlyList<SenderEntry> journal, IReadOnlyList<TelegramCall> calls, string? queryId)
{
    public IReadOnlyList<SenderEntry> Journal => journal;

    public IReadOnlyList<SenderEntry> Sends => journal.Where(e => !e.IsEdit).ToArray();

    public IReadOnlyList<SenderEntry> Edits => journal.Where(e => e.IsEdit).ToArray();

    /// <summary>Единственная новая отправка в чат пользователя.</summary>
    public SenderEntry SendTo(long chatId) => Assert.Single(Sends, e => e.ChatId == chatId);

    public IReadOnlyList<SenderEntry> SendsTo(long chatId) => Sends.Where(e => e.ChatId == chatId).ToArray();

    public SenderEntry Edit => Assert.Single(Edits);

    public IReadOnlyList<TelegramCall> Answers =>
        calls.Where(c => c.Method == "answerCallbackQuery"
            && c.Body.TryGetProperty("callback_query_id", out var id) && id.GetString() == queryId).ToArray();

    private JsonElement AnswerBody => Assert.Single(Answers).Body;

    /// <summary>text ответа на callback; null = поля нет (пустой ответ).</summary>
    public string? AnswerText => AnswerBody.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;

    public bool AnswerAlert => AnswerBody.TryGetProperty("show_alert", out var a) && a.ValueKind == JsonValueKind.True;
}

public static class BotDriver
{
    /// <summary>Отправляет обновление через webhook (ожидает 200) и возвращает наблюдаемые эффекты.</summary>
    public static async Task<BotOutcome> Do(this MovieNightFactory f, Update update)
    {
        var journalBefore = f.Sender.Journal.Count;
        var callsBefore = f.BotApi.Calls.Count;
        var response = await f.PostUpdateAsync(update);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return new BotOutcome(
            f.Sender.Journal.Skip(journalBefore).ToArray(),
            f.BotApi.Calls.Skip(callsBefore).ToArray(),
            update.CallbackQuery?.Id);
    }

    public static Task<BotOutcome> Click(this MovieNightFactory f, long user, string data, int messageId = 4242) =>
        f.Do(BotUpdates.Click(user, data, messageId));

    public static Task<BotOutcome> Text(this MovieNightFactory f, long user, string text) => f.Do(BotUpdates.Text(user, text));

    public static Task<BotOutcome> Cmd(this MovieNightFactory f, long user, string command, string? args = null) =>
        f.Do(BotUpdates.Command(user, command, args));

    public static Task<BotOutcome> Start(this MovieNightFactory f, long user, string? payload = null) =>
        f.Do(BotUpdates.Start(user, payload));

    /// <summary>Фабрика с PublicUrl; пользователи 1..users посеяны; журнал очищен.</summary>
    public static async Task<MovieNightFactory> NewAsync(int users = 4, string? publicUrl = "https://example.test/", string? username = "MovieNightBot")
    {
        var f = new MovieNightFactory { PublicUrl = publicUrl, Username = username };
        await f.SeedDefaultsAsync(users);
        f.Sender.Clear();
        return f;
    }

    /// <summary>Строки клавиатуры: "текст|callback" или "текст|web:url"; пустой массив, если клавиатуры нет.</summary>
    public static string[][] Rows(OutgoingMessage message) =>
        message.ReplyMarkup is InlineKeyboardMarkup m
            ? m.InlineKeyboard.Select(r => r.Select(b => b.Text + "|" + (b.WebApp is { } w ? "web:" + w.Url : b.CallbackData)).ToArray()).ToArray()
            : [];

    public static string[] Buttons(OutgoingMessage message) => Rows(message).SelectMany(r => r).ToArray();

    public static void AssertNoKeyboard(OutgoingMessage message) => Assert.Empty(Buttons(message));

    public const string NotInGroup = "Вы не состоите в этой группе";
    public const string NotOwner = "Это может сделать только владелец группы.";
    public const string NameInvalid = "Название должно быть от 1 до 64 символов, без переводов строк.";
    public const string LimitText = "Можно состоять не больше чем в 20 группах.";
    public const string NotACommand = "Я понимаю только команды. Список команд — /help";
    public const string InviteInvalid = "Приглашение недействительно или группа больше не существует.";
    public const string MemberGone = "Этот участник уже не в группе";
    public const string GroupsHeader = "Ваши группы:";
    public const string NewGroupBtn = "➕ Создать группу|movienight:new";
    public const string WebBtn = "Открыть приложение|web:https://example.test/";

    public static string MiniLink(string code) => $"https://t.me/MovieNightBot/app?startapp=movienight_join_{code}";

    public static string BotLink(string code) => $"https://t.me/MovieNightBot?start=movienight_join_{code}";

    public static string ShareText(string name) => $"Присоединяйся к группе «{name}» в Киновечере";

    /// <summary>010 AC-9: формула url-кнопки «Поделиться» (U = Uri.EscapeDataString).</summary>
    public static string ShareUrl(string name, string code) =>
        $"https://t.me/share/url?url={Uri.EscapeDataString(MiniLink(code))}&text={Uri.EscapeDataString(ShareText(name))}";

    /// <summary>010 AC-9: клавиатура приглашения — две строки по одной кнопке; проверяет форму кнопок.</summary>
    public static void AssertInviteKeyboard(OutgoingMessage message, string name, string code)
    {
        var markup = Assert.IsType<InlineKeyboardMarkup>(message.ReplyMarkup);
        var rows = markup.InlineKeyboard.Select(r => r.ToArray()).ToArray();
        Assert.Equal(2, rows.Length);
        Assert.All(rows, r => Assert.Single(r));

        var share = rows[0][0];
        Assert.Equal("Поделиться", share.Text);
        Assert.Equal(ShareUrl(name, code), share.Url);
        Assert.Null(share.CallbackData);
        Assert.Null(share.CopyText);
        Assert.Null(share.WebApp);

        var copy = rows[1][0];
        Assert.Equal("Скопировать ссылку", copy.Text);
        Assert.NotNull(copy.CopyText);
        Assert.Equal(MiniLink(code), copy.CopyText.Text);
        Assert.Null(copy.CallbackData);
        Assert.Null(copy.Url);
        Assert.Null(copy.WebApp);
    }

    /// <summary>011 «Тексты» Invite: ShareText + ссылки + строка срока ({minutes} — форма «минуту/минуты/минут»).</summary>
    public static string InviteText(string name, string code, int minutes = 10) =>
        $"{ShareText(name)}!\nОткрыть приложение: {MiniLink(code)}\nЧерез бота: {BotLink(code)}\nСсылка действует {Minutes(minutes)}.";

    public static string Minutes(int n)
    {
        var mod100 = n % 100;
        var mod10 = n % 10;
        var word = mod100 is >= 11 and <= 14 ? "минут" : mod10 == 1 ? "минуту" : mod10 is >= 2 and <= 4 ? "минуты" : "минут";
        return $"{n} {word}";
    }

    public const string InviteExpiredText = "Срок действия ссылки истёк. Попросите участника группы прислать новую.";
    public const string BannedText = "Вас исключили из этой группы. Вернуться можно только по ссылке от владельца группы.";
    public const string InvitesDisabledText = "Ссылка-приглашение недоступна.";
    public const string NewLinkObsoleteText = "Ссылки-приглашения теперь временные. Нажмите «Пригласить», чтобы получить новую.";

    public static string RemovedText(string groupName) =>
        $"Вас исключили из группы «{groupName}». Вернуться можно только по ссылке-приглашению от владельца группы.";

    public static string ExpiredNoticeText(string displayName, string groupName) =>
        $"{displayName} пытается вступить в группу «{groupName}» по вашей ссылке-приглашению, но срок её действия истёк. Отправьте новую ссылку.";

}
