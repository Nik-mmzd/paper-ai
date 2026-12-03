using PaperAi.Plugins;

namespace PaperAi.Sources.Telegram;

/// <summary>Texts the core shows for this plugin, in English and Russian.</summary>
internal static class Texts
{
    public static readonly LocalizedText Name = "Telegram";

    public static readonly LocalizedText Description = LocalizedText.EnRu(
        "Public and private channels your Telegram account can read. Read only: Paper AI never posts, joins channels or marks messages as read.",
        "Публичные и закрытые каналы, которые может читать ваш аккаунт Telegram. Только чтение: Paper AI ничего не отправляет, не вступает в каналы и не отмечает сообщения прочитанными.");

    public static readonly LocalizedText ApiId = LocalizedText.EnRu("api_id", "api_id");

    public static readonly LocalizedText ApiIdHelp = LocalizedText.EnRu(
        "Your own keys from my.telegram.org → API development tools. Step by step: docs/telegram-keys.en.md next to the program.",
        "Ваши собственные ключи с my.telegram.org → API development tools. По шагам — в docs/telegram-keys.ru.md рядом с программой.");

    public static readonly LocalizedText ApiIdHelpBuiltIn = LocalizedText.EnRu(
        "This build has default keys, so both fields may stay empty. Your own keys from my.telegram.org take precedence: docs/telegram-keys.en.md next to the program.",
        "В этой сборке есть ключи по умолчанию, поэтому оба поля можно оставить пустыми. Ваши собственные ключи с my.telegram.org важнее: docs/telegram-keys.ru.md рядом с программой.");

    public static readonly LocalizedText ApiHash = LocalizedText.EnRu("api_hash", "api_hash");

    public static readonly LocalizedText Channel = LocalizedText.EnRu("Channel", "Канал");

    public static readonly LocalizedText ChannelHelp = LocalizedText.EnRu(
        "@username, a t.me link, or the channel id shown in the search results. An id works only for channels your account already knows.",
        "@имя, ссылка t.me или ID канала из результатов поиска. По ID находится только канал, который аккаунт уже знает.");

    public static readonly LocalizedText SearchHint = LocalizedText.EnRu(
        "Part of the channel title, @username or a t.me link. Your subscriptions come first, then public channels. Sign in on the “Plugins” screen first.",
        "Часть названия канала, @имя или ссылка t.me. Сначала показываются ваши подписки, потом публичные каналы. Перед этим войдите на экране «Плагины».");

    public static readonly LocalizedText NotSignedIn = LocalizedText.EnRu(
        "Not signed in to Telegram: sign in on the Plugins screen.",
        "Вход в Telegram не выполнен: войдите на экране «Плагины».");

    public static readonly LocalizedText AskPhone = LocalizedText.EnRu(
        "Phone number of your Telegram account, with the country code, for example +79991234567",
        "Номер телефона аккаунта Telegram с кодом страны, например +79991234567");

    public static readonly LocalizedText AskCode = LocalizedText.EnRu(
        "The code Telegram has just sent you (in the Telegram app, chat “Telegram”)",
        "Код, который Telegram только что прислал (в приложении Telegram, чат «Telegram»)");

    public static readonly LocalizedText AskPassword = LocalizedText.EnRu(
        "Password of two-step verification (cloud password)",
        "Пароль двухэтапной проверки (облачный пароль)");

    public static readonly LocalizedText NeedKeys = LocalizedText.EnRu(
        "Enter api_id and api_hash above and save them first.",
        "Сначала укажите выше api_id и api_hash и сохраните их.");

    public static readonly LocalizedText BadPhone = LocalizedText.EnRu(
        "Telegram does not accept this number. Check it and include the country code.",
        "Telegram не принимает этот номер. Проверьте его и укажите код страны.");

    public static readonly LocalizedText BadCode = LocalizedText.EnRu("The code is wrong. Try again.", "Код неверный. Попробуйте ещё раз.");

    public static readonly LocalizedText CodeExpired = LocalizedText.EnRu(
        "The code has expired. Start signing in again.", "Код устарел. Начните вход заново.");

    public static readonly LocalizedText BadPassword = LocalizedText.EnRu("The password is wrong. Try again.", "Пароль неверный. Попробуйте ещё раз.");

    public static readonly LocalizedText BadKeys = LocalizedText.EnRu(
        "Telegram does not accept api_id and api_hash. Copy them again from my.telegram.org.",
        "Telegram не принимает api_id и api_hash. Скопируйте их заново с my.telegram.org.");

    public static readonly LocalizedText NoAccount = LocalizedText.EnRu(
        "This number has no Telegram account. Sign up in the Telegram app first.",
        "На этот номер нет аккаунта Telegram. Сначала зарегистрируйтесь в приложении Telegram.");

    public static LocalizedText Wait(int seconds)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling(seconds / 60.0));
        return LocalizedText.EnRu(
            $"Telegram asks to wait {minutes} min before the next attempt.",
            $"Telegram просит подождать {minutes} мин. перед следующей попыткой.");
    }

    public static LocalizedText Failed(string code) => LocalizedText.EnRu($"Telegram refused: {code}.", $"Telegram отказал: {code}.");
}
