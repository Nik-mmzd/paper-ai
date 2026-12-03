namespace PaperAi.Core.Settings;

/// <summary>Default editorial content for new installations and for a change of the issue language.</summary>
public static class DefaultContent
{
    /// <summary>Default rubrics in the issue language (English for languages without a built-in list). The last one is the catch-all.</summary>
    public static IReadOnlyList<string> Rubrics(string language) => BaseLanguage(language) switch
    {
        "ru" => ["Политика", "Экономика", "Технологии", "Наука", "Общество", "Культура", "Спорт", "Происшествия", "Разное"],
        "uk" => ["Політика", "Економіка", "Технології", "Наука", "Суспільство", "Культура", "Спорт", "Події", "Різне"],
        _ => ["Politics", "Economy", "Technology", "Science", "Society", "Culture", "Sports", "Incidents", "Other"],
    };

    /// <summary>Default editorial instructions (English for languages without built-in text; the model reads any language).</summary>
    public static string EditorialInstructions(string language) => BaseLanguage(language) switch
    {
        "ru" => """
                Нужны значимые новости любой тематики — то, что стоит знать о прошедшем дне.
                Отсеивай рекламу, розыгрыши, опросы, мемы, поздравления, анонсы самого канала и посты без новостного содержания.
                Тон нейтральный, без оценок и кликбейта. Пересказ короткий и по фактам.
                """,
        "uk" => """
                Потрібні значущі новини будь-якої тематики — те, що варто знати про минулий день.
                Відсіюй рекламу, розіграші, опитування, меми, привітання, анонси самого каналу та пости без новинного змісту.
                Тон нейтральний, без оцінок і клікбейту. Переказ короткий і за фактами.
                """,
        _ => """
             Cover significant news on any subject: what is worth knowing about the past day.
             Drop ads, giveaways, polls, memes, greetings, announcements of the channel itself and posts without news value.
             Keep a neutral tone without opinions or clickbait. Summaries are short and factual.
             """,
    };

    /// <summary>
    /// Default publication names for the masthead: plays on well-known newspapers of the language (English for
    /// languages without a list of their own).
    /// </summary>
    public static IReadOnlyList<string> PublicationNames(string language) => BaseLanguage(language) switch
    {
        "ru" => ["Первый кAIнал", "Алгоритмы и факты", "ВедомостИИ", "ИИзвестия", "ПрAIвда", "Московский кодсомолец", "Советский софт"],
        "uk" => ["Нейродзеркало тижня", "День ШІ", "Вечірній датасет", "УкрШІнформ", "Факти і промпти", "Нейрон.НЕТ", "Генеративна Україна"],
        _ => ["AI Times", "The Neural York Times", "The Washington Prompt", "The Tokenomist", "Inference Times", "The Wall Street Neural"],
    };

    /// <summary>Conservative default ad phrases.</summary>
    public static IReadOnlyList<string> AdTextPatterns { get; } =
    [
        "#реклама",
        "#промо",
        "на правах рекламы",
        "#партнерский",
        "#ad",
        "#sponsored",
    ];

    /// <summary>
    /// Changes the issue language. Rubrics, editorial instructions and publication names that still hold the
    /// defaults of the previous language are replaced by the defaults of the new one; edited values stay.
    /// </summary>
    public static void SwitchIssueLanguage(AppSettings settings, string language)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var previous = settings.Model.IssueLanguage;
        var next = IssueLanguages.Normalize(language);
        if (string.Equals(previous, next, StringComparison.OrdinalIgnoreCase))
            return;

        settings.Model.IssueLanguage = next;
        if (SameItems(settings.Model.Rubrics, Rubrics(previous)))
            settings.Model.Rubrics = Rubrics(next).ToList();
        if (SameText(settings.Model.EditorialInstructions, EditorialInstructions(previous)))
            settings.Model.EditorialInstructions = EditorialInstructions(next);
        if (SameItems(settings.Issue.PublicationNames, PublicationNames(previous)))
            settings.Issue.PublicationNames = PublicationNames(next).ToList();
    }

    private static bool SameItems(IEnumerable<string>? a, IEnumerable<string> b) =>
        (a ?? []).Select(x => x.Trim()).Where(x => x.Length > 0).SequenceEqual(b);

    private static bool SameText(string? a, string b) =>
        string.Join(' ', (a ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) ==
        string.Join(' ', b.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string BaseLanguage(string language)
    {
        var code = (language ?? "").Trim().ToLowerInvariant();
        var dash = code.IndexOfAny(['-', '_']);
        return dash > 0 ? code[..dash] : code;
    }
}
