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

    /// <summary>
    /// Default editorial instructions (English for languages without built-in text; the model reads any language).
    /// They say nothing about the length of the period: issues may be daily, weekly or for any period.
    /// </summary>
    public static string EditorialInstructions(string language) => BaseLanguage(language) switch
    {
        "ru" => """
                Нужны значимые новости любой тематики — то, что стоит знать.
                Отсеивай рекламу, розыгрыши, опросы, мемы, поздравления, анонсы самого канала и посты без новостного содержания.
                Тон нейтральный, без оценок и кликбейта. Пересказ короткий и по фактам.
                """,
        "uk" => """
                Потрібні значущі новини будь-якої тематики — те, що варто знати.
                Відсіюй рекламу, розіграші, опитування, меми, привітання, анонси самого каналу та пости без новинного змісту.
                Тон нейтральний, без оцінок і клікбейту. Переказ короткий і за фактами.
                """,
        _ => """
             Cover significant news on any subject: what is worth knowing.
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

    /// <summary>
    /// Name of the first edition for an interface language: the one the first start creates and the one the settings
    /// of earlier versions become.
    /// </summary>
    public static string EditionName(string uiLanguage) => BaseLanguage(uiLanguage) == "ru" ? "Основное" : "Main";

    /// <summary>Whether the language has defaults of its own; other languages get the English ones.</summary>
    public static bool HasOwnDefaults(string language) => BaseLanguage(language) is "ru" or "uk" or "en";

    /// <summary>Whether the instructions still hold a default of the language, the current one or an earlier one.</summary>
    public static bool WereDefaultInstructions(string? text, string language) =>
        SameText(text, EditorialInstructions(language)) || EarlierInstructions(language).Any(e => SameText(text, e));

    /// <summary>Whether the publication names still hold a default list of the language, the current one or an earlier one.</summary>
    public static bool WereDefaultPublicationNames(IEnumerable<string>? names, string language)
    {
        var list = names?.ToList();
        return SameItems(list, PublicationNames(language)) || EarlierPublicationNames(language).Any(e => SameItems(list, e));
    }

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
    public static void SwitchIssueLanguage(Edition edition, string language)
    {
        ArgumentNullException.ThrowIfNull(edition);
        var previous = edition.Content.IssueLanguage;
        var next = IssueLanguages.Normalize(language);
        if (string.Equals(previous, next, StringComparison.OrdinalIgnoreCase))
            return;

        edition.Content.IssueLanguage = next;
        var content = LanguageContent.Of(edition).SwitchLanguage(previous, next);
        content.ApplyTo(edition);
    }

    internal static bool SameItems(IEnumerable<string>? a, IEnumerable<string> b) =>
        Clean(a).SequenceEqual(Clean(b));

    internal static bool SameText(string? a, string b) =>
        string.Join(' ', (a ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) ==
        string.Join(' ', b.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static IEnumerable<string> Clean(IEnumerable<string>? items) =>
        (items ?? []).Select(x => x.Trim()).Where(x => x.Length > 0);

    /// <summary>Defaults of earlier versions, so that a change of language still recognizes them as untouched.</summary>
    private static IEnumerable<string> EarlierInstructions(string language) => BaseLanguage(language) switch
    {
        "ru" =>
        [
            """
            Нужны значимые новости любой тематики — то, что стоит знать о прошедшем дне.
            Отсеивай рекламу, розыгрыши, опросы, мемы, поздравления, анонсы самого канала и посты без новостного содержания.
            Тон нейтральный, без оценок и кликбейта. Пересказ короткий и по фактам.
            """,
            """
            Интересны значимые события: политика, экономика, технологии, наука, общество.
            Отсеивай рекламу, розыгрыши, опросы, мемы и посты без новостного содержания.
            Тон нейтральный, без оценок и кликбейта. Пересказ короткий и по фактам.
            """,
        ],
        "uk" =>
        [
            """
            Потрібні значущі новини будь-якої тематики — те, що варто знати про минулий день.
            Відсіюй рекламу, розіграші, опитування, меми, привітання, анонси самого каналу та пости без новинного змісту.
            Тон нейтральний, без оцінок і клікбейту. Переказ короткий і за фактами.
            """,
            """
            Цікаві значущі події: політика, економіка, технології, наука, суспільство.
            Відсіюй рекламу, розіграші, опитування, меми та пости без новинного змісту.
            Тон нейтральний, без оцінок і клікбейту. Переказ короткий і за фактами.
            """,
        ],
        _ =>
        [
            """
            Cover significant news on any subject: what is worth knowing about the past day.
            Drop ads, giveaways, polls, memes, greetings, announcements of the channel itself and posts without news value.
            Keep a neutral tone without opinions or clickbait. Summaries are short and factual.
            """,
            """
            Focus on significant events: politics, economy, technology, science, society.
            Drop ads, giveaways, polls, memes and posts without news value.
            Keep a neutral tone without opinions or clickbait. Summaries are short and factual.
            """,
        ],
    };

    private static IEnumerable<IReadOnlyList<string>> EarlierPublicationNames(string language) =>
        BaseLanguage(language) == "ru" ? [["Первый кAIнал", "AI Times"]] : [["AI Times"]];

    private static string BaseLanguage(string language)
    {
        var code = (language ?? "").Trim().ToLowerInvariant();
        var dash = code.IndexOfAny(['-', '_']);
        return dash > 0 ? code[..dash] : code;
    }
}

/// <summary>Parts of the editorial content that follow the issue language.</summary>
[Flags]
public enum LanguageParts
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>Rubrics.</summary>
    Rubrics = 1,

    /// <summary>Editorial instructions.</summary>
    Instructions = 2,

    /// <summary>Publication names.</summary>
    PublicationNames = 4,
}

/// <summary>Editorial content that follows the issue language: rubrics, instructions, publication names.</summary>
/// <param name="Rubrics">Rubrics.</param>
/// <param name="Instructions">Editorial instructions.</param>
/// <param name="PublicationNames">Publication names.</param>
public sealed record LanguageContent(IReadOnlyList<string> Rubrics, string Instructions, IReadOnlyList<string> PublicationNames)
{
    /// <summary>The content of an edition.</summary>
    public static LanguageContent Of(Edition edition)
    {
        ArgumentNullException.ThrowIfNull(edition);
        return new LanguageContent(edition.Content.Rubrics, edition.Content.EditorialInstructions, edition.Issue.PublicationNames);
    }

    /// <summary>Writes the content into an edition.</summary>
    public void ApplyTo(Edition edition)
    {
        ArgumentNullException.ThrowIfNull(edition);
        edition.Content.Rubrics = Rubrics.ToList();
        edition.Content.EditorialInstructions = Instructions;
        edition.Issue.PublicationNames = PublicationNames.ToList();
    }

    /// <summary>Parts that still hold a default of <paramref name="previous"/> become the defaults of <paramref name="next"/>.</summary>
    public LanguageContent SwitchLanguage(string previous, string next) =>
        WithDefaults(StillDefaultFor(previous), next);

    /// <summary>Parts that differ from the current defaults of the language.</summary>
    public LanguageParts NotDefaultFor(string language)
    {
        var parts = LanguageParts.None;
        if (!DefaultContent.SameItems(Rubrics, DefaultContent.Rubrics(language)))
            parts |= LanguageParts.Rubrics;
        if (!DefaultContent.SameText(Instructions, DefaultContent.EditorialInstructions(language)))
            parts |= LanguageParts.Instructions;
        if (!DefaultContent.SameItems(PublicationNames, DefaultContent.PublicationNames(language)))
            parts |= LanguageParts.PublicationNames;
        return parts;
    }

    /// <summary>The given parts replaced by the current defaults of the language.</summary>
    public LanguageContent WithDefaults(LanguageParts parts, string language) => new(
        parts.HasFlag(LanguageParts.Rubrics) ? DefaultContent.Rubrics(language) : Rubrics,
        parts.HasFlag(LanguageParts.Instructions) ? DefaultContent.EditorialInstructions(language) : Instructions,
        parts.HasFlag(LanguageParts.PublicationNames) ? DefaultContent.PublicationNames(language) : PublicationNames);

    /// <summary>Parts that still hold a default of the language, the current one or an earlier one.</summary>
    public LanguageParts StillDefaultFor(string language)
    {
        var parts = LanguageParts.None;
        if (DefaultContent.SameItems(Rubrics, DefaultContent.Rubrics(language)))
            parts |= LanguageParts.Rubrics;
        if (DefaultContent.WereDefaultInstructions(Instructions, language))
            parts |= LanguageParts.Instructions;
        if (DefaultContent.WereDefaultPublicationNames(PublicationNames, language))
            parts |= LanguageParts.PublicationNames;
        return parts;
    }
}
