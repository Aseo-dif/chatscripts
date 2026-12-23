using ChatScripts.Core.Formatting;
using ChatScripts.Core.Models;

namespace ChatScripts.Tests;

public class ComposerTests
{
    private static Template T(string name, string content, string? markup = null) => new() { Name = name, Content = content, Markup = markup };

    private static Func<string, Template?> Lookup(params Template[] templates) =>
        name => templates.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.CurrentCultureIgnoreCase));

    [Fact]
    public void Variants_rotate_by_turn_and_are_trimmed()
    {
        var t = T("Привітання", "Добрий день!\r\n{варіант}\r\nВітаю!\r\n{ВАРІАНТ}\r\n\r\nЗдрастуйте!  ");
        Assert.Equal(3, TemplateComposer.CountVariants(t.Content));
        Assert.Equal("Добрий день!", TemplateComposer.Compose(t, 0, Lookup()).Content);
        Assert.Equal("Вітаю!", TemplateComposer.Compose(t, 1, Lookup()).Content);
        Assert.Equal("Здрастуйте!", TemplateComposer.Compose(t, 2, Lookup()).Content);
        Assert.Equal("Добрий день!", TemplateComposer.Compose(t, 3, Lookup()).Content);
    }

    [Fact]
    public void Text_without_separator_is_unchanged()
    {
        var t = T("Т", "  Текст з пробілами \r\n");
        Assert.Equal(1, TemplateComposer.CountVariants(t.Content));
        Assert.Equal(t.Content, TemplateComposer.Compose(t, 5, Lookup()).Content);
    }

    [Fact]
    public void Empty_variants_are_skipped()
    {
        var t = T("Т", "{варіант}\r\nОдин\r\n{варіант}\r\n{варіант}");
        Assert.Equal(1, TemplateComposer.CountVariants(t.Content));
        Assert.Equal("Один", TemplateComposer.Compose(t, 7, Lookup()).Content);
    }

    [Fact]
    public void Variants_keep_formatting()
    {
        var markup = TemplateMarkup.Serialize([new StyledRun("Перший ", TextStyle.None), new StyledRun("жирний", TextStyle.Bold), new StyledRun("\r\n{варіант}\r\nДругий", TextStyle.None)]);
        var t = T("Т", "Перший жирний\r\n{варіант}\r\nДругий", markup);
        var (content, composedMarkup) = TemplateComposer.Compose(t, 0, Lookup());
        Assert.Equal("Перший жирний", content);
        Assert.Equal("Перший <b>жирний</b>", composedMarkup);
        Assert.Null(TemplateComposer.Compose(t, 1, Lookup()).Markup);
    }

    [Fact]
    public void Nested_template_is_inserted_with_its_formatting()
    {
        var signature = T("Підпис", "З повагою, Олена", "З повагою, <i>Олена</i>");
        var t = T("Відповідь", "Дякуємо!\r\n{шаблон: підпис }");
        var (content, markup) = TemplateComposer.Compose(t, 0, Lookup(signature));
        Assert.Equal("Дякуємо!\r\nЗ повагою, Олена", content);
        Assert.Equal("Дякуємо!\r\nЗ повагою, <i>Олена</i>", markup);
        Assert.Equal(["підпис"], TemplateComposer.GetNestedNames(t.Content));
    }

    [Fact]
    public void Missing_nested_template_stays_as_text()
    {
        var t = T("Т", "Текст {шаблон:Немає такого}");
        Assert.Equal(t.Content, TemplateComposer.Compose(t, 0, Lookup()).Content);
    }

    [Fact]
    public void Nested_cycles_do_not_loop()
    {
        var a = T("А", "a{шаблон:Б}");
        var b = T("Б", "b{шаблон:А}");
        Assert.Equal("ab{шаблон:А}", TemplateComposer.Compose(a, 0, Lookup(a, b)).Content);

        var self = T("Сам", "x{шаблон:Сам}");
        Assert.Equal("x{шаблон:Сам}", TemplateComposer.Compose(self, 0, Lookup(self)).Content);
    }

    [Fact]
    public void Nested_template_variants_follow_the_same_turn()
    {
        var thanks = T("Подяка", "Дякую{варіант}Спасибі");
        var t = T("Т", "{шаблон:Подяка}!");
        Assert.Equal("Дякую!", TemplateComposer.Compose(t, 0, Lookup(thanks)).Content);
        Assert.Equal("Спасибі!", TemplateComposer.Compose(t, 1, Lookup(thanks)).Content);
    }

    [Fact]
    public void Composed_text_then_renders_variables_and_prompts()
    {
        var name = T("Звертання", "{привітання}, {?Ім’я}!");
        var t = T("Т", "{шаблон:Звертання}\r\nЧим допомогти?");
        var (content, markup) = TemplateComposer.Compose(t, 0, Lookup(name));
        Assert.Equal(["Ім’я"], TemplateRenderer.GetPromptFields(content));
        var rendered = TemplateRenderer.Render(content, markup,
            new RenderContext(new DateTime(2026, 12, 23, 9, 0, 0), GreetingTexts.Default, new Dictionary<string, string> { ["Ім’я"] = "Олено" }));
        Assert.Equal("Доброго ранку, Олено!\r\nЧим допомогти?", rendered.Plain);
    }

    [Theory]
    [InlineData("Перевірте {?Ім’я} і https://example.com/a?b=1 та mail@site.ua", 3)]
    [InlineData("Без нічого", 0)]
    public void Spelling_ignores_variables_links_and_mail(string text, int count) =>
        Assert.Equal(count, SpellingText.IgnoredRanges(text).Count);

    [Theory]
    [InlineData("uk-UA", "привіт", true)]
    [InlineData("uk-UA", "hello", false)]
    [InlineData("en-US", "hello", true)]
    [InlineData("pl-PL", "dzień", true)]
    public void Spelling_matches_word_script_to_language(string tag, string word, bool expected) =>
        Assert.Equal(expected, SpellingText.SameScript(tag, word));
}

public class WhatsNewPolicyTests
{
    [Theory]
    [InlineData(null, "1.3.0", false, true)]     // обновление с версии, которая ещё не запоминала себя (1.2.x)
    [InlineData("1.2.3", "1.3.0", false, true)]
    [InlineData("1.3.0", "1.3.0", false, false)]
    [InlineData("1.4.0", "1.3.0", false, false)] // откат на старую версию
    [InlineData(null, "1.3.0", true, false)]     // новая установка — без окна
    public void Shows_once_after_update(string? lastSeen, string current, bool fresh, bool expected) =>
        Assert.Equal(expected, ChatScripts.Core.Services.WhatsNewPolicy.ShouldShow(lastSeen, current, fresh));
}
