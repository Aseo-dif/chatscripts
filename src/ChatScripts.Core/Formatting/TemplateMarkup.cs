using System.Text;

namespace ChatScripts.Core.Formatting;

[Flags]
public enum TextStyle
{
    None = 0,
    Bold = 1,
    Italic = 2,
    Underline = 4,
    Strikethrough = 8,
    Code = 16,
}

/// <summary>Фрагмент текста с одним набором стилей.</summary>
public readonly record struct StyledRun(string Text, TextStyle Style);

/// <summary>
/// Хранимое представление форматированного шаблона: текст с тегами &lt;b&gt;, &lt;i&gt;, &lt;u&gt;, &lt;s&gt;, &lt;code&gt;
/// и экранированием &amp;lt; &amp;gt; &amp;amp;. Переводы строк, табуляция и пробелы хранятся как есть.
/// Обычный текст шаблона (<c>Template.Content</c>) всегда равен <see cref="ToPlain"/> от разметки.
/// </summary>
public static class TemplateMarkup
{
    private static readonly (TextStyle Style, string Tag)[] Tags =
    [
        (TextStyle.Bold, "b"),
        (TextStyle.Italic, "i"),
        (TextStyle.Underline, "u"),
        (TextStyle.Strikethrough, "s"),
        (TextStyle.Code, "code"),
    ];

    /// <summary>Склеивает соседние фрагменты с одинаковым стилем и выбрасывает пустые.</summary>
    public static IReadOnlyList<StyledRun> Normalize(IEnumerable<StyledRun> runs)
    {
        var result = new List<StyledRun>();
        foreach (var run in runs)
        {
            if (string.IsNullOrEmpty(run.Text)) continue;
            if (result.Count > 0 && result[^1].Style == run.Style)
                result[^1] = result[^1] with { Text = result[^1].Text + run.Text };
            else
                result.Add(run);
        }

        return result;
    }

    public static bool HasFormatting(IEnumerable<StyledRun> runs) => runs.Any(r => r.Style != TextStyle.None && r.Text.Length > 0);

    public static string ToPlain(IEnumerable<StyledRun> runs) => string.Concat(runs.Select(r => r.Text));

    /// <summary>Разметка для хранения или null, если оформления нет (тогда шаблон хранится только обычным текстом).</summary>
    public static string? Serialize(IEnumerable<StyledRun> runs)
    {
        var normalized = Normalize(runs);
        if (!HasFormatting(normalized)) return null;

        var sb = new StringBuilder();
        foreach (var run in normalized)
        {
            foreach (var (style, tag) in Tags)
                if (run.Style.HasFlag(style)) sb.Append('<').Append(tag).Append('>');
            foreach (var ch in run.Text)
            {
                switch (ch)
                {
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '&': sb.Append("&amp;"); break;
                    default: sb.Append(ch); break;
                }
            }

            for (var i = Tags.Length - 1; i >= 0; i--)
                if (run.Style.HasFlag(Tags[i].Style)) sb.Append("</").Append(Tags[i].Tag).Append('>');
        }

        return sb.ToString();
    }

    public static bool TryParse(string? markup, out IReadOnlyList<StyledRun> runs)
    {
        runs = [];
        if (markup is null) return false;

        var result = new List<StyledRun>();
        var depth = new Dictionary<TextStyle, int>();
        var text = new StringBuilder();
        var style = TextStyle.None;

        void Flush()
        {
            if (text.Length == 0) return;
            result.Add(new StyledRun(text.ToString(), style));
            text.Clear();
        }

        var i = 0;
        while (i < markup.Length)
        {
            var ch = markup[i];
            if (ch == '<')
            {
                var end = markup.IndexOf('>', i + 1);
                if (end < 0) return false;
                var name = markup[(i + 1)..end];
                var closing = name.StartsWith('/');
                if (closing) name = name[1..];
                var tag = Array.FindIndex(Tags, t => t.Tag == name);
                if (tag < 0) return false;

                var s = Tags[tag].Style;
                depth.TryGetValue(s, out var d);
                if (closing && d == 0) return false;
                Flush();
                depth[s] = closing ? d - 1 : d + 1;
                style = depth[s] > 0 ? style | s : style & ~s;
                i = end + 1;
                continue;
            }

            if (ch == '>') return false;
            if (ch == '&')
            {
                var end = markup.IndexOf(';', i + 1);
                if (end < 0) return false;
                switch (markup[(i + 1)..end])
                {
                    case "lt": text.Append('<'); break;
                    case "gt": text.Append('>'); break;
                    case "amp": text.Append('&'); break;
                    default: return false;
                }

                i = end + 1;
                continue;
            }

            text.Append(ch);
            i++;
        }

        if (depth.Values.Any(d => d != 0)) return false;
        Flush();
        runs = Normalize(result);
        return true;
    }

    /// <summary>Фрагменты шаблона: из разметки, а если её нет или она повреждена — весь текст без оформления.</summary>
    public static IReadOnlyList<StyledRun> GetRuns(string content, string? markup) =>
        markup is not null && TryParse(markup, out var runs) ? runs : content.Length == 0 ? [] : [new StyledRun(content, TextStyle.None)];
}
