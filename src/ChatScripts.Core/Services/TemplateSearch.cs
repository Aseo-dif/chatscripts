using System.Globalization;
using ChatScripts.Core.Models;

namespace ChatScripts.Core.Services;

/// <summary>Поиск по названию, тексту, категории и горячей клавише. Все слова запроса должны найтись.</summary>
public static class TemplateSearch
{
    private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;
    private const CompareOptions Options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth;

    public static string[] Tokenize(string? query) =>
        string.IsNullOrWhiteSpace(query)
            ? []
            : Normalize(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    public static bool Matches(Template template, string? categoryName, IReadOnlyList<string> tokens)
    {
        if (tokens.Count == 0) return true;
        var hotkey = template.Hotkey?.SearchText ?? string.Empty;
        foreach (var token in tokens)
        {
            if (Contains(template.Name, token)) continue;
            if (Contains(template.Content, token)) continue;
            if (categoryName is not null && Contains(categoryName, token)) continue;
            if (hotkey.Length > 0 && hotkey.Contains(token.Replace(" ", string.Empty), StringComparison.OrdinalIgnoreCase)) continue;
            return false;
        }

        return true;
    }

    /// <summary>Чем меньше число, тем выше в результатах: совпадение в начале названия, затем в названии, затем в тексте.</summary>
    public static int Rank(Template template, IReadOnlyList<string> tokens)
    {
        if (tokens.Count == 0) return 0;
        var first = tokens[0];
        var name = Normalize(template.Name);
        if (Compare.IsPrefix(name, first, Options)) return 0;
        if (Compare.IndexOf(name, first, Options) >= 0) return 1;
        return 2;
    }

    private static bool Contains(string text, string token) => Compare.IndexOf(Normalize(text), token, Options) >= 0;

    // «ё» и «е» считаем одной буквой: операторы часто пишут без «ё».
    private static string Normalize(string s) => s.Replace('ё', 'е').Replace('Ё', 'Е');
}
