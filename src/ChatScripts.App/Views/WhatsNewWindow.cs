using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ChatScripts.App.Localization;

namespace ChatScripts.App.Views;

/// <summary>
/// «Що нового» — появляется один раз после обновления. Текст — в Strings.resx (WhatsNew_1_3_0 и т. п.):
/// блоки начинаются строкой «## Заголовок», дальше — как в инструкции (пункты «• », плашки [[…]]).
/// </summary>
internal sealed class WhatsNewWindow : Window
{
    public WhatsNewWindow(string version, string notes)
    {
        Title = Loc.Get("WhatsNew_Title");
        SetResourceReference(StyleProperty, "AppWindowStyle");
        Width = 680;
        Height = 720;
        MinWidth = 520;
        MinHeight = 420;
        ShowInTaskbar = false;
        AutomationProperties.SetAutomationId(this, "WhatsNewWindow");

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var content = new StackPanel { Margin = new Thickness(28, 20, 28, 20) };
        var header = new TextBlock { Text = Loc.Format("WhatsNew_Header", version), Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap };
        header.SetResourceReference(StyleProperty, "TitleText");
        content.Children.Add(header);
        var intro = new TextBlock { Text = Loc.Get("WhatsNew_Intro"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
        intro.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        content.Children.Add(intro);

        foreach (var (title, body) in Parse(notes))
            content.Children.Add(GuideWindow.CreateCard(title, body));

        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content });

        var footer = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(28, 14, 28, 14) };
        footer.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        Grid.SetRow(footer, 1);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var guide = new Button { Content = Loc.Get("WhatsNew_OpenGuide"), MinWidth = 150 };
        AutomationProperties.SetAutomationId(guide, "WhatsNewGuide");
        guide.Click += (_, _) =>
        {
            Close();
            GuideRequested?.Invoke(this, EventArgs.Empty);
        };
        var ok = new Button { Content = Loc.Get("WhatsNew_Close"), MinWidth = 130, Margin = new Thickness(10, 0, 0, 0), IsDefault = true, IsCancel = true };
        ok.SetResourceReference(StyleProperty, "AccentButton");
        AutomationProperties.SetAutomationId(ok, "WhatsNewClose");
        ok.Click += (_, _) => Close();
        buttons.Children.Add(guide);
        buttons.Children.Add(ok);
        footer.Child = buttons;
        root.Children.Add(footer);

        Content = root;
    }

    /// <summary>«Відкрити інструкцію».</summary>
    public event EventHandler? GuideRequested;

    private static IEnumerable<(string Title, string Body)> Parse(string notes)
    {
        string? title = null;
        var body = new List<string>();
        foreach (var line in notes.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                if (title is not null) yield return (title, string.Join("\n", body).Trim('\n'));
                title = line[3..].Trim();
                body.Clear();
            }
            else
            {
                body.Add(line);
            }
        }

        if (title is not null) yield return (title, string.Join("\n", body).Trim('\n'));
    }
}
