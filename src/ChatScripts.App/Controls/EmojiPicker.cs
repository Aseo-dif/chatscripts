using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ChatScripts.App.Localization;

namespace ChatScripts.App.Controls;

/// <summary>
/// Выбор эмодзи: «Нещодавні», «Популярні» (частые в переписке с клиентами) и все группы Unicode.
/// Эмодзи рисуются в цвете через Emoji.Wpf (сам WPF показывает их чёрно-белыми).
/// </summary>
public sealed class EmojiPicker : Border
{
    /// <summary>Подборка для переписки с клиентами: приветствие, благодарность, статусы заказа, контакты.</summary>
    public static readonly string[] Popular =
    [
        "😊", "🙂", "😉", "😀", "😁", "😄", "😂", "🤗", "🥰", "😍", "😘", "😅", "🤔", "😔", "😢", "🙈",
        "🙏", "👍", "👌", "👋", "🤝", "👏", "🙌", "💪", "👉", "👇", "👆", "☝️", "✌️", "🫶", "❤️", "🧡",
        "💛", "💚", "💙", "💜", "🔥", "⭐", "✨", "🎉", "🎁", "🎊", "✅", "☑️", "✔️", "❌", "⚠️", "❗",
        "❓", "ℹ️", "📦", "🚚", "🛒", "🏷️", "💳", "💰", "🧾", "📞", "☎️", "📱", "📧", "💬", "📝", "🔗",
        "📍", "⏰", "📅", "🕐", "⏳", "🔔", "💡", "🔒", "🇺🇦",
    ];

    private static readonly string[] GroupNames =
    [
        "Emoji_GroupSmileys", "Emoji_GroupPeople", "Emoji_GroupNature", "Emoji_GroupFood", "Emoji_GroupTravel",
        "Emoji_GroupActivities", "Emoji_GroupObjects", "Emoji_GroupSymbols", "Emoji_GroupFlags",
    ];

    private readonly WrapPanel _grid = new() { Margin = new Thickness(6, 4, 6, 6) };
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _title = new() { Margin = new Thickness(12, 8, 12, 2) };
    private readonly List<ToggleButton> _tabs = [];
    private Func<IReadOnlyList<string>> _recent = () => [];

    public EmojiPicker()
    {
        Width = 400;
        Height = 340;
        CornerRadius = new CornerRadius(10);
        BorderThickness = new Thickness(1);
        SetResourceReference(BackgroundProperty, "WindowBackgroundBrush");
        SetResourceReference(BorderBrushProperty, "BorderStrongBrush");
        AutomationProperties.SetAutomationId(this, "EmojiPicker");

        var root = new DockPanel();
        var tabs = new WrapPanel { Margin = new Thickness(6, 6, 6, 0) };
        DockPanel.SetDock(tabs, Dock.Top);
        root.Children.Add(tabs);

        AddTab(tabs, "🕘", Loc.Get("Emoji_Recent"), () => _recent());
        AddTab(tabs, "⭐", Loc.Get("Emoji_Popular"), () => Popular);
        var groups = Emoji.Wpf.EmojiData.AllGroups;
        for (var i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            var name = i < GroupNames.Length ? Loc.Get(GroupNames[i]) : group.Name;
            AddTab(tabs, group.Icon, name, () => group.EmojiList.Select(e => e.Text).ToList());
        }

        _title.SetResourceReference(StyleProperty, "CaptionText");
        DockPanel.SetDock(_title, Dock.Top);
        root.Children.Add(_title);

        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _grid };
        root.Children.Add(_scroll);
        Child = root;
    }

    /// <summary>Выбран эмодзи.</summary>
    public event EventHandler<string>? Picked;

    /// <summary>Открывает «Нещодавні», если они есть, иначе «Популярні».</summary>
    public void Open(Func<IReadOnlyList<string>> recent)
    {
        _recent = recent;
        Select(_tabs[_recent().Count > 0 ? 0 : 1]);
    }

    private void AddTab(Panel host, string icon, string name, Func<IReadOnlyList<string>> items)
    {
        var tab = new ToggleButton
        {
            Content = new Emoji.Wpf.TextBlock { Text = icon, FontSize = 16 },
            ToolTip = name,
            Tag = (name, items),
            Width = 33,
            Height = 32,
            Margin = new Thickness(0, 0, 1, 0),
        };
        tab.SetResourceReference(StyleProperty, "FormatToggle");
        AutomationProperties.SetName(tab, name);
        tab.Click += (_, _) => Select(tab);
        _tabs.Add(tab);
        host.Children.Add(tab);
    }

    private void Select(ToggleButton tab)
    {
        foreach (var t in _tabs) t.IsChecked = t == tab;
        var (name, items) = ((string, Func<IReadOnlyList<string>>))tab.Tag;
        _title.Text = name;
        _grid.Children.Clear();
        var list = items();
        if (list.Count == 0)
        {
            var empty = new TextBlock { Text = Loc.Get("Emoji_RecentEmpty"), Margin = new Thickness(6, 8, 6, 0), TextWrapping = TextWrapping.Wrap };
            empty.SetResourceReference(StyleProperty, "CaptionText");
            _grid.Children.Add(empty);
        }

        foreach (var emoji in list)
        {
            var cell = new Button
            {
                Content = new Emoji.Wpf.TextBlock { Text = emoji, FontSize = 20 },
                Width = 40,
                Height = 38,
                Padding = new Thickness(0),
                Focusable = false,
            };
            cell.SetResourceReference(StyleProperty, "EmojiCell");
            AutomationProperties.SetName(cell, emoji);
            cell.Click += (_, _) => Picked?.Invoke(this, emoji);
            _grid.Children.Add(cell);
        }

        _scroll.ScrollToTop();
    }
}
