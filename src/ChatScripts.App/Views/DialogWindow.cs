using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ChatScripts.App.Localization;
using ChatScripts.App.ViewModels;

namespace ChatScripts.App.Views;

/// <summary>Небольшое модальное окно в стиле приложения: сообщение, подтверждение, ввод текста или выбор варианта.</summary>
internal sealed class DialogWindow : Window
{
    private readonly TextBlock _error;
    private readonly Button _primary;

    public DialogWindow(string title, string message, MessageLevel level, string primaryText, string? secondaryText, bool danger, UIElement? extra = null)
    {
        Title = title;
        SetResourceReference(StyleProperty, "AppWindowStyle");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        MinWidth = 400;
        MaxWidth = 560;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new Grid { Margin = new Thickness(24, 20, 24, 20) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var (glyph, brushKey) = level switch
        {
            MessageLevel.Error => ("", "DangerBrush"),
            MessageLevel.Warning => ("", "WarningBrush"),
            MessageLevel.Success => ("", "SuccessBrush"),
            _ => ("", "AccentBrush"),
        };
        var icon = new TextBlock { Text = glyph, FontSize = 22, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.SetResourceReference(StyleProperty, "IconText");
        icon.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        icon.VerticalAlignment = VerticalAlignment.Top;
        header.Children.Add(icon);

        var text = new StackPanel();
        var titleBlock = new TextBlock { Text = title, Margin = new Thickness(0, 0, 0, 6) };
        titleBlock.SetResourceReference(StyleProperty, "SubtitleText");
        text.Children.Add(titleBlock);
        if (!string.IsNullOrEmpty(message))
        {
            var messageBlock = new TextBlock { Text = message, MaxWidth = 440 };
            messageBlock.SetResourceReference(StyleProperty, "BodyText");
            messageBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            text.Children.Add(messageBlock);
        }

        Grid.SetColumn(text, 1);
        header.Children.Add(text);
        root.Children.Add(header);

        if (extra is not null)
        {
            var host = new ContentControl { Content = extra, Margin = new Thickness(36, 16, 0, 0), Focusable = false };
            Grid.SetRow(host, 1);
            root.Children.Add(host);
        }

        _error = new TextBlock { Margin = new Thickness(36, 10, 0, 0), Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 };
        _error.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        Grid.SetRow(_error, 2);
        root.Children.Add(_error);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        _primary = new Button { Content = primaryText, IsDefault = extra is not TextBox { AcceptsReturn: true }, MinWidth = 110 };
        _primary.SetResourceReference(StyleProperty, danger ? "DangerButton" : "AccentButton");
        _primary.Click += (_, _) => OnPrimary();
        buttons.Children.Add(_primary);
        if (secondaryText is not null)
        {
            var secondary = new Button { Content = secondaryText, IsCancel = true, MinWidth = 100, Margin = new Thickness(8, 0, 0, 0) };
            buttons.Children.Add(secondary);
        }
        else
        {
            _primary.IsCancel = true;
        }

        Grid.SetRow(buttons, 3);
        root.Children.Add(buttons);
        Content = root;

        Loaded += (_, _) =>
        {
            if (extra is TextBox box)
            {
                box.Focus();
                box.SelectAll();
            }
            else if (extra is FrameworkElement fe && fe.Focusable)
            {
                fe.Focus();
            }
            else
            {
                _primary.Focus();
            }
        };
    }

    /// <summary>Вызывается по основной кнопке; возвращает текст ошибки или null, если окно можно закрыть.</summary>
    public Func<string?>? Validate { get; init; }

    private void OnPrimary()
    {
        var error = Validate?.Invoke();
        if (!string.IsNullOrEmpty(error))
        {
            _error.Text = error;
            _error.Visibility = Visibility.Visible;
            return;
        }

        DialogResult = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && !e.Handled)
        {
            DialogResult = false;
            e.Handled = true;
        }
    }

    public static TextBox CreateInput(string initial) => new() { Text = initial, MinWidth = 320 };
}
