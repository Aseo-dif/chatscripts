using System.Windows;

namespace ChatScripts.App.Controls;

/// <summary>Вложенные свойства для стилей: подсказка в пустом поле и глиф иконки на кнопке.</summary>
public static class Ui
{
    public static readonly DependencyProperty PlaceholderProperty =
        DependencyProperty.RegisterAttached("Placeholder", typeof(string), typeof(Ui), new PropertyMetadata(string.Empty));

    public static string GetPlaceholder(DependencyObject d) => (string)d.GetValue(PlaceholderProperty);

    public static void SetPlaceholder(DependencyObject d, string value) => d.SetValue(PlaceholderProperty, value);

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.RegisterAttached("Icon", typeof(string), typeof(Ui), new PropertyMetadata(string.Empty));

    public static string GetIcon(DependencyObject d) => (string)d.GetValue(IconProperty);

    public static void SetIcon(DependencyObject d, string value) => d.SetValue(IconProperty, value);
}
