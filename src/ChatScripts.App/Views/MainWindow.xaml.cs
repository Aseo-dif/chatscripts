using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ChatScripts.App.ViewModels;

namespace ChatScripts.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private Point _dragStart;
    private TemplateItemViewModel? _dragCandidate;
    private Point _categoryDragStart;
    private CategoryItemViewModel? _categoryDragCandidate;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
    }

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            FocusSearch();
            e.Handled = true;
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape when SearchBox.Text.Length > 0:
                _vm.SearchText = string.Empty;
                e.Handled = true;
                break;
            case Key.Down:
                // Стрелка вниз из поиска — к первому найденному шаблону.
                if (TemplateList.Items.Count > 0)
                {
                    TemplateList.SelectedIndex = 0;
                    (TemplateList.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
                    e.Handled = true;
                }

                break;
        }
    }

    private void MoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.DataContext = button.DataContext;
        menu.IsOpen = true;
    }

    private void TemplateList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideInteractive(e.OriginalSource as DependencyObject)) return;
        if (FindItem(e.OriginalSource as DependencyObject) is { } item) item.EditCommand.Execute(null);
    }

    // ---------- Перетаскивание: порядок и перенос в категорию ----------

    private void TemplateList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        var source = e.OriginalSource as DependencyObject;
        _dragCandidate = IsInsideInteractive(source) ? null : FindItem(source);
    }

    private void TemplateList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragCandidate is null) return;
        var delta = e.GetPosition(null) - _dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var item = _dragCandidate;
        _dragCandidate = null;
        DragDrop.DoDragDrop(TemplateList, new DataObject(typeof(TemplateItemViewModel), item), DragDropEffects.Move);
    }

    private void TemplateList_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(TemplateItemViewModel)) && _vm.CanReorder ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void TemplateList_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(TemplateItemViewModel)) is not TemplateItemViewModel dragged) return;
        var container = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (container?.DataContext is not TemplateItemViewModel target) return;
        var after = e.GetPosition(container).Y > container.ActualHeight / 2;
        _vm.MoveTemplateTo(dragged, target, after);
        e.Handled = true;
    }

    private void Category_DragOver(object sender, DragEventArgs e)
    {
        var target = (sender as FrameworkElement)?.DataContext as CategoryItemViewModel;
        var ok = e.Data.GetDataPresent(typeof(TemplateItemViewModel))
            ? target is { Kind: not CategoryItemViewModel.CategoryKind.All }
            : e.Data.GetData(typeof(CategoryItemViewModel)) is CategoryItemViewModel dragged && target is { IsUser: true } && target != dragged;
        e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void Category_Drop(object sender, DragEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CategoryItemViewModel category) return;
        if (e.Data.GetData(typeof(CategoryItemViewModel)) is CategoryItemViewModel draggedCategory)
        {
            // Категорию перетащили на другую: ставим выше или ниже — по половине строки, над которой отпустили.
            if (sender is FrameworkElement fe && category.IsUser)
                _vm.MoveCategoryTo(draggedCategory, category, e.GetPosition(fe).Y > fe.ActualHeight / 2);
            e.Handled = true;
            return;
        }

        if (e.Data.GetData(typeof(TemplateItemViewModel)) is not TemplateItemViewModel dragged) return;
        if (category.Kind == CategoryItemViewModel.CategoryKind.All) return;
        _vm.MoveToCategory(dragged, category.Id);
        e.Handled = true;
    }

    // ---------- Категории: перетаскивание порядка и клавиши ----------

    private void CategoryList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _categoryDragStart = e.GetPosition(null);
        var source = e.OriginalSource as DependencyObject;
        _categoryDragCandidate = IsInsideInteractive(source) ? null : FindAncestor<ListBoxItem>(source)?.DataContext as CategoryItemViewModel;
        if (_categoryDragCandidate is { IsUser: false }) _categoryDragCandidate = null;
    }

    private void CategoryList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _categoryDragCandidate is null) return;
        var delta = e.GetPosition(null) - _categoryDragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var item = _categoryDragCandidate;
        _categoryDragCandidate = null;
        DragDrop.DoDragDrop(CategoryList, new DataObject(typeof(CategoryItemViewModel), item), DragDropEffects.Move);
    }

    private void CategoryList_KeyDown(object sender, KeyEventArgs e)
    {
        if (_vm.SelectedCategory is not { IsUser: true } category) return;
        switch (e.Key)
        {
            case Key.F2:
                category.RenameCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Delete:
                category.DeleteCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Up when Keyboard.Modifiers == ModifierKeys.Alt:
            case Key.System when e.SystemKey == Key.Up && Keyboard.Modifiers == ModifierKeys.Alt:
                category.MoveUpCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Down when Keyboard.Modifiers == ModifierKeys.Alt:
            case Key.System when e.SystemKey == Key.Down && Keyboard.Modifiers == ModifierKeys.Alt:
                category.MoveDownCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private static TemplateItemViewModel? FindItem(DependencyObject? source) =>
        FindAncestor<ListBoxItem>(source)?.DataContext as TemplateItemViewModel;

    private static bool IsInsideInteractive(DependencyObject? source)
    {
        for (var d = source; d is not null && d is not ListBoxItem; d = GetParent(d))
        {
            if (d is ButtonBase or TextBox) return true;
        }

        return false;
    }

    private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        for (var d = source; d is not null; d = GetParent(d))
        {
            if (d is T match) return match;
        }

        return null;
    }

    private static DependencyObject? GetParent(DependencyObject d) =>
        d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
}
