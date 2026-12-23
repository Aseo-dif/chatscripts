using System.Text.RegularExpressions;

namespace ChatScripts.Core.Formatting;

/// <summary>Что не проверять на орфографию и какие словари подходят слову.</summary>
public static partial class SpellingText
{
    // Переменные и вложенные шаблоны {…}, ссылки, адреса почты.
    [GeneratedRegex(@"\{[^{}\r\n]{1,200}\}|\b(?:https?://|www\.)\S+|[\w.+-]+@[\w-]+(?:\.[\w-]+)+", RegexOptions.IgnoreCase)]
    private static partial Regex IgnoredRegex();

    private static readonly HashSet<string> CyrillicLanguages = new(StringComparer.OrdinalIgnoreCase) { "uk", "ru", "be", "bg", "sr", "mk", "kk" };

    public static IReadOnlyList<(int Start, int Length)> IgnoredRanges(string text) =>
        IgnoredRegex().Matches(text).Select(m => (m.Index, m.Length)).ToList();

    /// <summary>Слово написано алфавитом языка <paramref name="languageTag"/> (кириллица или латиница).</summary>
    public static bool SameScript(string languageTag, string word)
    {
        var cyrillicWord = word.Any(IsCyrillic);
        var cyrillicLanguage = CyrillicLanguages.Contains(languageTag.Split('-')[0]);
        return cyrillicWord == cyrillicLanguage;
    }

    private static bool IsCyrillic(char c) => c is >= 'Ѐ' and <= 'ԯ';
}
