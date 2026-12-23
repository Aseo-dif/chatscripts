using System.Globalization;
using System.Text;

namespace ChatScripts.Core.Formatting;

/// <summary>
/// HTML для буфера обмена (формат «HTML Format», CF_HTML). Его берут поля с оформлением — веб-чаты, CRM, почта;
/// простые поля ввода берут обычный текст, который кладётся в буфер вместе с HTML.
/// </summary>
public static class TemplateHtml
{
    private static readonly (TextStyle Style, string Tag)[] Tags =
    [
        (TextStyle.Bold, "b"),
        (TextStyle.Italic, "i"),
        (TextStyle.Underline, "u"),
        (TextStyle.Strikethrough, "s"),
        (TextStyle.Code, "code"),
    ];

    /// <summary>
    /// Фрагмент HTML. Переводы строк — &lt;br&gt;; пробелы, которые браузер схлопнул бы (повторные, в начале и конце строки), — &amp;nbsp;;
    /// табуляция — широкий пробел (&amp;emsp;), чтобы число символов совпадало с обычным текстом (важно для позиции курсора).
    /// </summary>
    public static string ToFragment(IReadOnlyList<StyledRun> runs)
    {
        var text = new StringBuilder();
        var styles = new List<TextStyle>();
        foreach (var run in runs)
        {
            text.Append(run.Text);
            for (var k = 0; k < run.Text.Length; k++) styles.Add(run.Style);
        }

        var s = text.ToString();
        var sb = new StringBuilder(s.Length + 64);
        var current = TextStyle.None;
        for (var i = 0; i < s.Length; i++)
        {
            if (styles[i] != current)
            {
                Close(sb, current);
                current = styles[i];
                Open(sb, current);
            }

            var ch = s[i];
            switch (ch)
            {
                case '\r':
                    if (i + 1 < s.Length && s[i + 1] == '\n') continue;
                    sb.Append("<br>");
                    break;
                case '\n':
                    sb.Append("<br>");
                    break;
                case '\t':
                    sb.Append("&emsp;");
                    break;
                case ' ':
                    var prev = i == 0 ? '\n' : s[i - 1];
                    var next = i + 1 < s.Length ? s[i + 1] : '\n';
                    sb.Append(prev is ' ' or '\n' or '\r' or '\t' || next is '\n' or '\r' ? "&nbsp;" : " ");
                    break;
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                default: sb.Append(ch); break;
            }
        }

        Close(sb, current);
        return sb.ToString();
    }

    /// <summary>Полное содержимое формата CF_HTML: заголовок со смещениями в байтах UTF-8 и документ с маркерами фрагмента.</summary>
    public static string ToClipboardFormat(string fragment)
    {
        const string header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        const string prefix = "<html><body>\r\n<!--StartFragment-->";
        const string suffix = "<!--EndFragment-->\r\n</body></html>";

        var headerLength = Encoding.UTF8.GetByteCount(string.Format(CultureInfo.InvariantCulture, header, 0, 0, 0, 0));
        var startHtml = headerLength;
        var startFragment = startHtml + Encoding.UTF8.GetByteCount(prefix);
        var endFragment = startFragment + Encoding.UTF8.GetByteCount(fragment);
        var endHtml = endFragment + Encoding.UTF8.GetByteCount(suffix);
        return string.Format(CultureInfo.InvariantCulture, header, startHtml, endHtml, startFragment, endFragment) + prefix + fragment + suffix;
    }

    private static void Open(StringBuilder sb, TextStyle style)
    {
        foreach (var (s, tag) in Tags)
            if (style.HasFlag(s)) sb.Append('<').Append(tag).Append('>');
    }

    private static void Close(StringBuilder sb, TextStyle style)
    {
        for (var i = Tags.Length - 1; i >= 0; i--)
            if (style.HasFlag(Tags[i].Style)) sb.Append("</").Append(Tags[i].Tag).Append('>');
    }
}
