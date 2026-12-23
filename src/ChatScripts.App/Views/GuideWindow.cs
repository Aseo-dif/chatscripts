using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using ChatScripts.App.Localization;

namespace ChatScripts.App.Views;

/// <summary>
/// Інструкція: разделы слева, текст справа. Тексты — в Strings.resx (Guide_*Title / Guide_*Body):
/// строки, начинающиеся с «• », — пункты списка, [[…]] — клавиши и переменные (выделяются плашкой).
/// </summary>
internal sealed partial class GuideWindow : Window
{
    private static readonly string[] Sections =
    [
        "Start", "Template", "Format", "Emoji", "Variables", "Variants", "Spelling", "Palette", "Categories", "Tray", "Data", "Tips",
    ];

    private readonly StackPanel _content = new() { Margin = new Thickness(28, 20, 28, 28), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ScrollViewer _scroll;
    private readonly List<FrameworkElement> _anchors = [];

    public GuideWindow()
    {
        Title = Loc.Get("Guide_Title");
        SetResourceReference(StyleProperty, "AppWindowStyle");
        Width = 980;
        Height = 720;
        MinWidth = 640;
        MinHeight = 420;
        ShowInTaskbar = false;
        AutomationProperties.SetAutomationId(this, "GuideWindow");

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var sidebar = new Border { BorderThickness = new Thickness(0, 0, 1, 0) };
        sidebar.SetResourceReference(BackgroundProperty, "SidebarBackgroundBrush");
        sidebar.SetResourceReference(BorderBrushProperty, "BorderBrush");
        var nav = new ListBox { Margin = new Thickness(10, 16, 10, 10), BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        nav.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "CategoryItemStyle");
        sidebar.Child = nav;
        root.Children.Add(sidebar);

        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _content };
        Grid.SetColumn(_scroll, 1);
        root.Children.Add(_scroll);

        var header = new TextBlock { Text = Loc.Get("Guide_Title"), Margin = new Thickness(0, 0, 0, 4) };
        header.SetResourceReference(StyleProperty, "TitleText");
        _content.Children.Add(header);
        var intro = new TextBlock { Text = Loc.Get("Guide_Intro"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        intro.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        _content.Children.Add(intro);

        foreach (var key in Sections)
        {
            var title = Loc.Get($"Guide_{key}Title");
            nav.Items.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap });
            AddSection(title, Loc.Get($"Guide_{key}Body"));
        }

        nav.SelectionChanged += (_, _) =>
        {
            if (nav.SelectedIndex < 0) return;
            // Раздел — к верху области прокрутки.
            var anchor = _anchors[nav.SelectedIndex];
            var offset = anchor.TransformToAncestor(_content).Transform(new Point(0, 0)).Y + _content.Margin.Top - 12;
            _scroll.ScrollToVerticalOffset(Math.Max(0, offset));
        };

        Content = root;
    }

    private void AddSection(string title, string body)
    {
        var card = CreateCard(title, body);
        _anchors.Add(card);
        _content.Children.Add(card);
    }

    /// <summary>Карточка раздела: заголовок и текст с пунктами «• » и плашками [[…]] (используется и окном «Що нового»).</summary>
    internal static Border CreateCard(string title, string body)
    {
        var card = new Border { Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(20, 16, 20, 16) };
        card.SetResourceReference(StyleProperty, "Card");
        var panel = new StackPanel();
        var heading = new TextBlock { Text = title, Margin = new Thickness(0, 0, 0, 8) };
        heading.SetResourceReference(StyleProperty, "SubtitleText");
        panel.Children.Add(heading);

        foreach (var raw in body.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0)
            {
                panel.Children.Add(new Border { Height = 6 });
                continue;
            }

            var bullet = line.StartsWith("• ", StringComparison.Ordinal);
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 22, Margin = new Thickness(bullet ? 18 : 0, 2, 0, 2) };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            if (bullet)
            {
                text.Inlines.Add(new Run("•  ") { FontWeight = FontWeights.Bold });
                line = line[2..];
            }

            AddInlines(text, line);
            panel.Children.Add(text);
        }

        card.Child = panel;
        return card;
    }

    /// <summary>[[…]] — плашка (клавиша, переменная, название кнопки), остальное — обычный текст.</summary>
    private static void AddInlines(TextBlock block, string line)
    {
        var position = 0;
        foreach (Match m in ChipRegex().Matches(line))
        {
            if (m.Index > position) block.Inlines.Add(new Run(line[position..m.Index]));
            var chip = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 0, 6, 1), Margin = new Thickness(1, 0, 1, -4) };
            chip.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
            var label = new TextBlock { Text = m.Groups[1].Value, FontSize = 13 };
            label.SetResourceReference(TextBlock.ForegroundProperty, "AccentSoftForegroundBrush");
            chip.Child = label;
            block.Inlines.Add(new InlineUIContainer(chip) { BaselineAlignment = BaselineAlignment.Center });
            position = m.Index + m.Length;
        }

        if (position < line.Length) block.Inlines.Add(new Run(line[position..]));
    }

    [GeneratedRegex(@"\[\[(.+?)\]\]")]
    private static partial Regex ChipRegex();
}
