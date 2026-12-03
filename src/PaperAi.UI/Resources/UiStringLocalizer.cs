using System.Globalization;
using System.Resources;
using Microsoft.Extensions.Localization;

namespace PaperAi.UI.Resources;

/// <summary>Interface strings in the language chosen in settings (<see cref="UiLanguage"/>).</summary>
internal sealed class UiStringLocalizer(UiLanguage language) : IStringLocalizer<Strings>
{
    private static readonly ResourceManager Resources = new(typeof(Strings).FullName!, typeof(Strings).Assembly);

    /// <inheritdoc />
    public LocalizedString this[string name]
    {
        get
        {
            ArgumentNullException.ThrowIfNull(name);
            var value = Resources.GetString(name, language.Culture);
            return new LocalizedString(name, value ?? name, resourceNotFound: value is null, searchedLocation: typeof(Strings).FullName);
        }
    }

    /// <inheritdoc />
    public LocalizedString this[string name, params object[] arguments]
    {
        get
        {
            var text = this[name];
            return new LocalizedString(name, string.Format(language.FormatCulture, text.Value, arguments), text.ResourceNotFound, text.SearchedLocation);
        }
    }

    /// <inheritdoc />
    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var culture = language.Culture; ; culture = culture.Parent)
        {
            if (Resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false) is { } set)
            {
                foreach (System.Collections.DictionaryEntry entry in set)
                    names.Add((string)entry.Key);
            }

            if (!includeParentCultures || Equals(culture, CultureInfo.InvariantCulture))
                break;
        }

        return names.Select(n => this[n]).ToList();
    }
}
