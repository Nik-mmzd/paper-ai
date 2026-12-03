namespace PaperAi.Core.Settings;

/// <summary>Default editorial content for new installations.</summary>
public static class DefaultContent
{
    /// <summary>Default rubrics in the issue language. The last one is the catch-all.</summary>
    public static IReadOnlyList<string> Rubrics(string language) => language == "ru"
        ? ["Политика", "Экономика", "Технологии", "Наука", "Общество", "Культура", "Спорт", "Происшествия", "Разное"]
        : ["Politics", "Economy", "Technology", "Science", "Society", "Culture", "Sports", "Incidents", "Other"];

    /// <summary>Default editorial instructions in the issue language.</summary>
    public static string EditorialInstructions(string language) => language == "ru"
        ? """
          Интересны значимые события: политика, экономика, технологии, наука, общество.
          Отсеивай рекламу, розыгрыши, опросы, мемы и посты без новостного содержания.
          Тон нейтральный, без оценок и кликбейта. Пересказ короткий и по фактам.
          """
        : """
          Focus on significant events: politics, economy, technology, science, society.
          Drop ads, giveaways, polls, memes and posts without news value.
          Keep a neutral tone without opinions or clickbait. Summaries are short and factual.
          """;

    /// <summary>Default publication names for the masthead.</summary>
    public static IReadOnlyList<string> PublicationNames(string language) =>
        language == "ru" ? ["Первый кAIнал", "AI Times"] : ["AI Times"];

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
}
