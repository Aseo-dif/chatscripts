using System.Text;
using System.Text.RegularExpressions;
using ChatScripts.Core.Models;

namespace ChatScripts.Core.Formatting;

/// <summary>
/// Сборка текста перед вставкой: выбор одного из вариантов (разделитель {варіант}) и подстановка других шаблонов
/// ({шаблон:Назва}). Переменные ({дата}, {?Ім’я}…) после этого подставляет <see cref="TemplateRenderer"/>.
/// </summary>
public static partial class TemplateComposer
{
    public const string Variant = "варіант";
    public const string NestedPrefix = "шаблон:";

    /// <summary>Глубина вложенности: шаблон в шаблоне в шаблоне… дальше — ссылка остаётся текстом.</summary>
    public const int MaxDepth = 5;

    public static string VariantToken => "{" + Variant + "}";

    public static string NestedToken(string name) => "{" + NestedPrefix + name + "}";

    [GeneratedRegex(@"\{\s*варіант\s*\}", RegexOptions.IgnoreCase)]
    private static partial Regex VariantRegex();

    [GeneratedRegex(@"\{\s*шаблон\s*:\s*([^{}\r\n]{1,200}?)\s*\}", RegexOptions.IgnoreCase)]
    private static partial Regex NestedRegex();

    /// <summary>Сколько вариантов в тексте (1 — разделителя нет).</summary>
    public static int CountVariants(string content) => Math.Max(1, SplitVariants(StyledText.From([new StyledRun(content, TextStyle.None)])).Count);

    /// <summary>Названия шаблонов, на которые ссылается текст ({шаблон:Назва}).</summary>
    public static IReadOnlyList<string> GetNestedNames(string content) =>
        NestedRegex().Matches(content).Select(m => m.Groups[1].Value.Trim()).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>
    /// Текст шаблона для вставки. Варианты чередуются по счётчику <paramref name="turn"/> (обычно — число вставок шаблона),
    /// поэтому подряд один и тот же вариант не повторяется, а повторный вызов с тем же счётчиком даёт тот же текст.
    /// </summary>
    /// <param name="find">Поиск шаблона по названию для {шаблон:Назва}; null — не найден (ссылка остаётся как есть).</param>
    public static (string Content, string? Markup) Compose(Template template, long turn, Func<string, Template?> find)
    {
        var runs = Compose(TemplateMarkup.GetRuns(template.Content, template.Markup), turn, find, [template.Id], 0);
        return (TemplateMarkup.ToPlain(runs), TemplateMarkup.Serialize(runs));
    }

    private static IReadOnlyList<StyledRun> Compose(IReadOnlyList<StyledRun> runs, long turn, Func<string, Template?> find, HashSet<Guid> path, int depth)
    {
        var text = StyledText.From(runs);
        var variants = SplitVariants(text);
        if (variants.Count == 0) return [];
        var chosen = variants[(int)(Math.Abs(turn) % variants.Count)];

        var result = new List<StyledRun>();
        var position = 0;
        foreach (Match m in NestedRegex().Matches(chosen.Text))
        {
            var nested = depth < MaxDepth ? find(m.Groups[1].Value.Trim()) : null;
            if (nested is null || path.Contains(nested.Id)) continue;

            result.AddRange(chosen.Slice(position, m.Index).ToRuns());
            path.Add(nested.Id);
            result.AddRange(Compose(TemplateMarkup.GetRuns(nested.Content, nested.Markup), turn, find, path, depth + 1));
            path.Remove(nested.Id);
            position = m.Index + m.Length;
        }

        result.AddRange(chosen.Slice(position, chosen.Text.Length).ToRuns());
        return TemplateMarkup.Normalize(result);
    }

    /// <summary>Части между разделителями {варіант}, без пустых строк и пробелов по краям. Без разделителя — весь текст как есть.</summary>
    private static List<StyledText> SplitVariants(StyledText text)
    {
        var matches = VariantRegex().Matches(text.Text);
        if (matches.Count == 0) return text.Text.Length == 0 ? [] : [text];

        var parts = new List<StyledText>();
        var position = 0;
        foreach (Match m in matches)
        {
            parts.Add(text.Slice(position, m.Index));
            position = m.Index + m.Length;
        }

        parts.Add(text.Slice(position, text.Text.Length));
        return parts.Select(p => p.Trim()).Where(p => p.Text.Length > 0).ToList();
    }

    /// <summary>Текст со стилем каждого символа — удобно резать на части, не теряя оформления.</summary>
    private sealed class StyledText(string text, TextStyle[] styles)
    {
        public string Text { get; } = text;

        public static StyledText From(IEnumerable<StyledRun> runs)
        {
            var sb = new StringBuilder();
            var styles = new List<TextStyle>();
            foreach (var run in runs)
            {
                sb.Append(run.Text);
                for (var i = 0; i < run.Text.Length; i++) styles.Add(run.Style);
            }

            return new StyledText(sb.ToString(), styles.ToArray());
        }

        public StyledText Slice(int from, int to) => new(Text[from..to], styles[from..to]);

        public StyledText Trim()
        {
            var start = 0;
            var end = Text.Length;
            while (start < end && char.IsWhiteSpace(Text[start])) start++;
            while (end > start && char.IsWhiteSpace(Text[end - 1])) end--;
            return Slice(start, end);
        }

        public IEnumerable<StyledRun> ToRuns()
        {
            for (var i = 0; i < Text.Length;)
            {
                var j = i;
                while (j < Text.Length && styles[j] == styles[i]) j++;
                yield return new StyledRun(Text[i..j], styles[i]);
                i = j;
            }
        }
    }
}
