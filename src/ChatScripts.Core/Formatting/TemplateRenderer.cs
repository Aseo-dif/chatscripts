using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ChatScripts.Core.Formatting;

/// <summary>Тексты для {привітання}: до 12:00, с 12:00 до 18:00 и с 18:00.</summary>
public sealed record GreetingTexts(string Morning, string Day, string Evening)
{
    public static readonly GreetingTexts Default = new("Доброго ранку", "Доброго дня", "Доброго вечора");

    public string For(DateTime now) => now.Hour switch
    {
        >= 5 and < 12 => Morning,
        >= 12 and < 18 => Day,
        _ => Evening,
    };
}

public sealed record RenderContext(DateTime Now, GreetingTexts Greetings, IReadOnlyDictionary<string, string>? Values = null);

/// <param name="CaretStepsFromEnd">Сколько раз нажать «←» после вставки, чтобы курсор встал на место {курсор}; 0 — не двигать.</param>
public sealed record RenderedTemplate(IReadOnlyList<StyledRun> Runs, string Plain, string? Html, int CaretStepsFromEnd);

/// <summary>
/// Переменные в тексте шаблона: {привітання}, {дата}, {час}, {курсор} и поля для ввода {?Назва}
/// (их значения оператор вводит перед вставкой). Неизвестные выражения в фигурных скобках остаются как есть.
/// </summary>
public static partial class TemplateRenderer
{
    public const string Greeting = "привітання";
    public const string Date = "дата";
    public const string Time = "час";
    public const string Cursor = "курсор";
    public const char PromptPrefix = '?';
    public const int MaxPromptLabelLength = 40;

    /// <summary>Курсор дальше этого числа символов от конца не двигаем: столько нажатий «←» — уже не мгновенно.</summary>
    public const int MaxCaretSteps = 3000;

    [GeneratedRegex(@"\{([^{}\r\n]{1,60})\}")]
    private static partial Regex TokenRegex();

    /// <summary>Поля для ввода в порядке появления, без повторов (без учёта регистра).</summary>
    public static IReadOnlyList<string> GetPromptFields(string text)
    {
        var result = new List<string>();
        foreach (Match m in TokenRegex().Matches(text))
        {
            if (TryGetPromptLabel(m.Groups[1].Value, out var label) && !result.Contains(label, StringComparer.CurrentCultureIgnoreCase))
                result.Add(label);
        }

        return result;
    }

    public static RenderedTemplate Render(string content, string? markup, RenderContext context)
    {
        var runs = TemplateMarkup.GetRuns(content, markup);
        var source = new StringBuilder();
        var sourceStyles = new List<TextStyle>();
        foreach (var run in runs)
        {
            source.Append(run.Text);
            for (var k = 0; k < run.Text.Length; k++) sourceStyles.Add(run.Style);
        }

        var text = source.ToString();
        var output = new StringBuilder(text.Length);
        var styles = new List<TextStyle>(text.Length);
        var caret = -1;
        var position = 0;

        void Append(string value, TextStyle style)
        {
            output.Append(value);
            for (var k = 0; k < value.Length; k++) styles.Add(style);
        }

        void CopySource(int from, int to)
        {
            for (var k = from; k < to; k++)
            {
                output.Append(text[k]);
                styles.Add(sourceStyles[k]);
            }
        }

        foreach (Match m in TokenRegex().Matches(text))
        {
            var replacement = Resolve(m.Groups[1].Value, context, out var isCursor);
            if (replacement is null && !isCursor) continue;

            CopySource(position, m.Index);
            if (isCursor)
            {
                if (caret < 0) caret = output.Length;
            }
            else
            {
                Append(replacement!, sourceStyles[m.Index]);
            }

            position = m.Index + m.Length;
        }

        CopySource(position, text.Length);

        var plain = output.ToString();
        var rendered = new List<StyledRun>();
        for (var i = 0; i < plain.Length;)
        {
            var j = i;
            while (j < plain.Length && styles[j] == styles[i]) j++;
            rendered.Add(new StyledRun(plain[i..j], styles[i]));
            i = j;
        }

        var html = TemplateMarkup.HasFormatting(rendered) ? TemplateHtml.ToFragment(rendered) : null;
        var steps = caret < 0 ? 0 : new StringInfo(plain[caret..]).LengthInTextElements;
        if (steps > MaxCaretSteps) steps = 0;
        return new RenderedTemplate(rendered, plain, html, steps);
    }

    private static string? Resolve(string token, RenderContext context, out bool isCursor)
    {
        isCursor = false;
        if (TryGetPromptLabel(token, out var label))
        {
            if (context.Values is null) return string.Empty;
            foreach (var (key, value) in context.Values)
                if (string.Equals(key, label, StringComparison.CurrentCultureIgnoreCase)) return value;
            return string.Empty;
        }

        switch (token.Trim().ToLowerInvariant())
        {
            case Greeting: return context.Greetings.For(context.Now);
            case Date: return context.Now.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            case Time: return context.Now.ToString("HH:mm", CultureInfo.InvariantCulture);
            case Cursor:
                isCursor = true;
                return null;
            default: return null;
        }
    }

    private static bool TryGetPromptLabel(string token, out string label)
    {
        label = string.Empty;
        var t = token.Trim();
        if (t.Length < 2 || t[0] != PromptPrefix) return false;
        label = t[1..].Trim();
        return label.Length is > 0 and <= MaxPromptLabelLength;
    }
}
