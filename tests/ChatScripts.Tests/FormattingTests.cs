using System.Text;
using ChatScripts.Core.Formatting;
using ChatScripts.Core.ImportExport;
using ChatScripts.Core.Models;

namespace ChatScripts.Tests;

public class FormattingTests
{
    private static readonly RenderContext Morning = new(new DateTime(2026, 12, 23, 9, 5, 0), GreetingTexts.Default);

    private static StyledRun R(string text, TextStyle style = TextStyle.None) => new(text, style);

    [Fact]
    public void Markup_round_trips_styles_and_special_characters()
    {
        IReadOnlyList<StyledRun> runs =
        [
            R("Ціна <100 & "),
            R("жирний", TextStyle.Bold),
            R(" і ", TextStyle.None),
            R("курсив+підкреслений", TextStyle.Italic | TextStyle.Underline),
            R("\r\n\t👋 кінець  "),
        ];

        var markup = TemplateMarkup.Serialize(runs);
        Assert.NotNull(markup);
        Assert.True(TemplateMarkup.TryParse(markup, out var parsed));
        Assert.Equal(runs, parsed);
        Assert.Equal("Ціна <100 & жирний і курсив+підкреслений\r\n\t👋 кінець  ", TemplateMarkup.ToPlain(parsed));
    }

    [Fact]
    public void Plain_text_has_no_markup()
    {
        Assert.Null(TemplateMarkup.Serialize([R("просто текст"), R(" ще")]));
        Assert.Null(TemplateMarkup.Serialize([]));
    }

    [Theory]
    [InlineData("<b>без закриття")]
    [InlineData("закриття</i>")]
    [InlineData("<script>x</script>")]
    [InlineData("a > b")]
    [InlineData("&nbsp;")]
    [InlineData("<b")]
    public void Damaged_markup_is_rejected_and_content_is_used(string markup)
    {
        Assert.False(TemplateMarkup.TryParse(markup, out _));
        Assert.Equal([R("запасний текст")], TemplateMarkup.GetRuns("запасний текст", markup));
    }

    [Fact]
    public void Nested_tags_are_parsed()
    {
        Assert.True(TemplateMarkup.TryParse("<b>Ж<i>ЖК</i></b><s>З</s><code>М</code>", out var runs));
        Assert.Equal([R("Ж", TextStyle.Bold), R("ЖК", TextStyle.Bold | TextStyle.Italic), R("З", TextStyle.Strikethrough), R("М", TextStyle.Code)], runs);
    }

    [Fact]
    public void Html_fragment_uses_tags_line_breaks_and_keeps_spaces()
    {
        var html = TemplateHtml.ToFragment([R("Добрий "), R("день", TextStyle.Bold), R("!\r\n  Тут <b>\t&"), R("так", TextStyle.Italic | TextStyle.Underline)]);
        Assert.Equal("Добрий <b>день</b>!<br>&nbsp;&nbsp;Тут &lt;b&gt;&emsp;&amp;<i><u>так</u></i>", html);
    }

    [Fact]
    public void Clipboard_html_offsets_point_to_fragment()
    {
        var fragment = "<b>Привіт</b> 👋";
        var cf = TemplateHtml.ToClipboardFormat(fragment);
        var bytes = Encoding.UTF8.GetBytes(cf);

        int Offset(string name)
        {
            var i = cf.IndexOf(name + ":", StringComparison.Ordinal) + name.Length + 1;
            return int.Parse(cf.Substring(i, 10));
        }

        Assert.Equal(fragment, Encoding.UTF8.GetString(bytes, Offset("StartFragment"), Offset("EndFragment") - Offset("StartFragment")));
        Assert.StartsWith("<html>", Encoding.UTF8.GetString(bytes, Offset("StartHTML"), 6));
        Assert.Equal(bytes.Length, Offset("EndHTML"));
    }

    [Theory]
    [InlineData(4, "Доброго вечора")]
    [InlineData(5, "Доброго ранку")]
    [InlineData(11, "Доброго ранку")]
    [InlineData(12, "Доброго дня")]
    [InlineData(17, "Доброго дня")]
    [InlineData(18, "Доброго вечора")]
    [InlineData(23, "Доброго вечора")]
    public void Greeting_depends_on_time_of_day(int hour, string expected) =>
        Assert.Equal(expected, GreetingTexts.Default.For(new DateTime(2026, 1, 1, hour, 30, 0)));

    [Fact]
    public void Variables_are_replaced_and_unknown_braces_kept()
    {
        var r = TemplateRenderer.Render("{привітання}! Сьогодні {дата}, {час}. {Дата} {невідома} {} {?}", null, Morning);
        Assert.Equal("Доброго ранку! Сьогодні 23.12.2026, 09:05. 23.12.2026 {невідома} {} {?}", r.Plain);
        Assert.Null(r.Html);
        Assert.Equal(0, r.CaretStepsFromEnd);
    }

    [Fact]
    public void Prompt_fields_are_listed_once_and_filled()
    {
        const string text = "{?Ім'я}, ваше замовлення №{?Номер замовлення} готове. Дякуємо, {?ім'я}!";
        Assert.Equal(["Ім'я", "Номер замовлення"], TemplateRenderer.GetPromptFields(text));

        var values = new Dictionary<string, string> { ["Ім'я"] = "Олена", ["Номер замовлення"] = "1042" };
        var r = TemplateRenderer.Render(text, null, Morning with { Values = values });
        Assert.Equal("Олена, ваше замовлення №1042 готове. Дякуємо, Олена!", r.Plain);
    }

    [Fact]
    public void Cursor_marker_is_removed_and_counts_text_elements_after_it()
    {
        // Эмодзи с модификатором и \r\n — по одному нажатию «←», как в браузере.
        var r = TemplateRenderer.Render("Номер: {курсор}.\r\nДякуємо 👋🏽", null, Morning);
        Assert.Equal("Номер: .\r\nДякуємо 👋🏽", r.Plain);
        Assert.Equal(11, r.CaretStepsFromEnd);

        Assert.Equal(0, TemplateRenderer.Render("Кінець{курсор}", null, Morning).CaretStepsFromEnd);
        Assert.Equal(2, TemplateRenderer.Render("а{курсор}бв{курсор}", null, Morning).CaretStepsFromEnd);
    }

    [Fact]
    public void Variables_inside_formatting_keep_the_style()
    {
        var markup = TemplateMarkup.Serialize([R("Дата: "), R("{дата}", TextStyle.Bold), R(" {курсор}")]);
        var r = TemplateRenderer.Render("Дата: {дата} {курсор}", markup, Morning);
        Assert.Equal([R("Дата: "), R("23.12.2026", TextStyle.Bold), R(" ")], r.Runs);
        Assert.Equal("Дата: <b>23.12.2026</b>&nbsp;", r.Html);
        Assert.Equal(0, r.CaretStepsFromEnd); // курсор в самом конце — двигать не нужно
    }

    [Fact]
    public void Formatting_survives_export_and_import()
    {
        var svc = new ImportExportService();
        var markup = TemplateMarkup.Serialize([R("Привіт, "), R("світ", TextStyle.Bold)]);
        var t = new Template { Name = "Ф", Content = "Привіт, світ", Markup = markup };
        var parsed = svc.Parse(svc.Export([t], [], "1"));
        Assert.Equal(markup, parsed.Items.Single().Template.Markup);
        Assert.Equal("Привіт, світ", parsed.Items.Single().Template.Content);
    }

    [Fact]
    public void Markup_is_stored_in_database()
    {
        using var tmp = new TempDb();
        var repo = tmp.CreateRepository();
        var markup = TemplateMarkup.Serialize([R("Жирний", TextStyle.Bold), R(" текст")]);
        var t = new Template { Name = "Ф", Content = "Жирний текст", Markup = markup };
        repo.InsertTemplate(t);
        Assert.Equal(markup, repo.GetTemplates().Single().Markup);

        t.Markup = null;
        repo.UpdateTemplate(t);
        Assert.Null(repo.GetTemplates().Single().Markup);
    }

    [Fact]
    public void Import_drops_damaged_markup_but_keeps_text()
    {
        var json = """
            {"format":"ChatScripts.Templates","formatVersion":1,"templates":[{"name":"А","content":"текст","markup":"<b>текст"}]}
            """;
        var item = new ImportExportService().Parse(json).Items.Single();
        Assert.Null(item.Invalid);
        Assert.Null(item.Template.Markup);
        Assert.Equal("текст", item.Template.Content);
        Assert.Contains(ImportItemNote.FormattingDropped, item.Notes);
    }
}
