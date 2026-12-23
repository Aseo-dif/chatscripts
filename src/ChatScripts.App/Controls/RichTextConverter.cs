using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using ChatScripts.Core.Formatting;

namespace ChatScripts.App.Controls;

/// <summary>
/// Преобразование между документом редактора (FlowDocument) и фрагментами шаблона.
/// Абзацы и LineBreak — переводы строк «\r\n», эмодзи (EmojiInline из Emoji.Wpf) — их исходный текст.
/// </summary>
public static class RichTextConverter
{
    public static readonly FontFamily CodeFont = new("Consolas");

    public static IReadOnlyList<StyledRun> ToRuns(FlowDocument document)
    {
        var runs = new List<StyledRun>();
        var first = true;
        WalkBlocks(document.Blocks, runs, ref first);
        return TemplateMarkup.Normalize(runs);
    }

    public static void Fill(FlowDocument document, IReadOnlyList<StyledRun> runs)
    {
        document.Blocks.Clear();
        var paragraph = NewParagraph();
        foreach (var run in runs)
        {
            var lines = run.Text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                {
                    document.Blocks.Add(paragraph);
                    paragraph = NewParagraph();
                }

                if (lines[i].Length > 0) paragraph.Inlines.Add(CreateRun(lines[i], run.Style));
            }
        }

        document.Blocks.Add(paragraph);
    }

    public static Paragraph NewParagraph() => new() { Margin = new Thickness(0) };

    public static Run CreateRun(string text, TextStyle style)
    {
        var run = new Run(text);
        if (style.HasFlag(TextStyle.Bold)) run.FontWeight = FontWeights.Bold;
        if (style.HasFlag(TextStyle.Italic)) run.FontStyle = FontStyles.Italic;
        if (style.HasFlag(TextStyle.Code)) run.FontFamily = CodeFont;
        var decorations = Decorations(style.HasFlag(TextStyle.Underline), style.HasFlag(TextStyle.Strikethrough));
        if (decorations is not null) run.TextDecorations = decorations;
        return run;
    }

    public static TextDecorationCollection? Decorations(bool underline, bool strikethrough)
    {
        if (!underline && !strikethrough) return null;
        var collection = new TextDecorationCollection();
        if (underline) collection.Add(TextDecorations.Underline);
        if (strikethrough) collection.Add(TextDecorations.Strikethrough);
        return collection;
    }

    public static (bool Underline, bool Strikethrough) ReadDecorations(object? value) =>
        value is TextDecorationCollection c
            ? (c.Any(d => d.Location == TextDecorationLocation.Underline), c.Any(d => d.Location == TextDecorationLocation.Strikethrough))
            : (false, false);

    public static bool IsCodeFont(object? value) =>
        value is FontFamily f && f.Source.Contains(CodeFont.Source, StringComparison.OrdinalIgnoreCase);

    private static void WalkBlocks(BlockCollection blocks, List<StyledRun> runs, ref bool first)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Paragraph p:
                    if (!first) runs.Add(new StyledRun("\r\n", TextStyle.None));
                    first = false;
                    WalkInlines(p.Inlines, runs, null);
                    break;
                case Section s:
                    WalkBlocks(s.Blocks, runs, ref first);
                    break;
                case List list:
                    foreach (var item in list.ListItems) WalkBlocks(item.Blocks, runs, ref first);
                    break;
            }
        }
    }

    private static void WalkInlines(InlineCollection inlines, List<StyledRun> runs, TextDecorationCollection? inherited)
    {
        foreach (var inline in inlines)
        {
            // TextDecorations не наследуется как свойство, но рисуется для всех вложенных элементов — накапливаем сами.
            var decorations = inline.TextDecorations is { Count: > 0 } own ? Merge(inherited, own) : inherited;
            switch (inline)
            {
                case Run r:
                    runs.Add(new StyledRun(r.Text, StyleOf(r, decorations)));
                    break;
                case LineBreak:
                    runs.Add(new StyledRun("\r\n", TextStyle.None));
                    break;
                case Emoji.Wpf.EmojiInline e:
                    runs.Add(new StyledRun(e.Text, StyleOf(e, decorations)));
                    break;
                case Span s:
                    WalkInlines(s.Inlines, runs, decorations);
                    break;
            }
        }
    }

    private static TextDecorationCollection Merge(TextDecorationCollection? a, TextDecorationCollection b)
    {
        if (a is null) return b;
        var result = new TextDecorationCollection(a);
        foreach (var d in b) result.Add(d);
        return result;
    }

    private static TextStyle StyleOf(TextElement e, TextDecorationCollection? decorations)
    {
        var style = TextStyle.None;
        if (e.FontWeight.ToOpenTypeWeight() >= FontWeights.SemiBold.ToOpenTypeWeight()) style |= TextStyle.Bold;
        if (e.FontStyle == FontStyles.Italic || e.FontStyle == FontStyles.Oblique) style |= TextStyle.Italic;
        if (IsCodeFont(e.FontFamily)) style |= TextStyle.Code;
        var (underline, strike) = ReadDecorations(decorations);
        if (underline) style |= TextStyle.Underline;
        if (strike) style |= TextStyle.Strikethrough;
        return style;
    }
}
