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
                Интересны значимые события: политика, экономика, технологии, наука, общество.
                Отсеивай рекламу, розыгрыши, опросы, мемы и посты без новостного содержания.
                Тон нейтральный, без оценок и кликбейта. Пересказ короткий и по фактам.
                """,
        "uk" => """
                Цікаві значущі події: політика, економіка, технології, наука, суспільство.
                Відсіюй рекламу, розіграші, опитування, меми та пости без новинного змісту.
                Тон нейтральний, без оцінок і клікбейту. Переказ короткий і за фактами.
                """,
        _ => """
             Focus on significant events: politics, economy, technology, science, society.
             Drop ads, giveaways, polls, memes and posts without news value.
             Keep a neutral tone without opinions or clickbait. Summaries are short and factual.
             """,
    };

    /// <summary>Default publication names for the masthead.</summary>
    public static IReadOnlyList<string> PublicationNames(string language) =>
        BaseLanguage(language) == "ru" ? ["Первый кAIнал", "AI Times"] : ["AI Times"];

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

    private static string BaseLanguage(string language)
    {
        var code = (language ?? "").Trim().ToLowerInvariant();
        var dash = code.IndexOfAny(['-', '_']);
        return dash > 0 ? code[..dash] : code;
    }
}
