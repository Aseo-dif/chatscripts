using System.IO;
using System.Windows;
using System.Windows.Controls;
using ChatScripts.App.Localization;
using ChatScripts.App.ViewModels;
using ChatScripts.App.Views;
using ChatScripts.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;

namespace ChatScripts.App.Services;

public interface IDialogService
{
    void ShowMessage(string title, string message, MessageLevel level = MessageLevel.Info);
    bool Confirm(string title, string message, string confirmText, bool danger = false);

    /// <summary>Поле ввода; <paramref name="apply"/> применяет значение и возвращает текст ошибки или null.</summary>
    string? Prompt(string title, string label, string initial, Func<string, string?> apply);

    bool ShowTemplateEditor(TemplateEditorViewModel vm);
    void ShowSettings();
    void ShowGuide();

    /// <summary>«Що нового» после обновления (немодально).</summary>
    void ShowWhatsNew(string version, string notes);
    bool ShowImport(ImportViewModel vm);
    (bool Confirmed, Guid? MoveTo) ConfirmDeleteCategory(string name, int count, IReadOnlyList<Category> targets);
    string? PickOpenFile(string filter, string? initialDirectory);
    string? PickSaveFile(string filter, string defaultName, string? initialDirectory);
}

public sealed class DialogService : IDialogService
{
    private readonly IServiceProvider _services;
    private readonly IThemeService _theme;
    private SettingsWindow? _settingsWindow;
    private GuideWindow? _guideWindow;

    public DialogService(IServiceProvider services, IThemeService theme)
    {
        _services = services;
        _theme = theme;
    }

    public void ShowMessage(string title, string message, MessageLevel level = MessageLevel.Info)
    {
        var dialog = new DialogWindow(title, message, level, Loc.Get("Dialog_Ok"), null, false);
        ShowModal(dialog);
    }

    public bool Confirm(string title, string message, string confirmText, bool danger = false)
    {
        var dialog = new DialogWindow(title, message, danger ? MessageLevel.Warning : MessageLevel.Info, confirmText, Loc.Get("Dialog_Cancel"), danger);
        return ShowModal(dialog) == true;
    }

    public string? Prompt(string title, string label, string initial, Func<string, string?> apply)
    {
        var input = DialogWindow.CreateInput(initial);
        var dialog = new DialogWindow(title, label, MessageLevel.Info, Loc.Get("Dialog_Save"), Loc.Get("Dialog_Cancel"), false, input)
        {
            Validate = () => apply(input.Text),
        };
        return ShowModal(dialog) == true ? input.Text : null;
    }

    public bool ShowTemplateEditor(TemplateEditorViewModel vm)
    {
        var window = new TemplateEditorWindow(vm);
        return ShowModal(window) == true;
    }

    /// <summary>Инструкция открывается немодально: её можно читать, параллельно настраивая шаблоны.</summary>
    public void ShowWhatsNew(string version, string notes)
    {
        var window = new WhatsNewWindow(version, notes);
        window.GuideRequested += (_, _) => ShowGuide();
        var owner = FindOwner();
        if (owner is not null)
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            // Программа запущена в трей: окно — по центру экрана и с кнопкой на панели задач, чтобы его не потерять.
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.ShowInTaskbar = true;
        }

        _theme.Attach(window);
        window.Show();
        window.Activate();
    }

    public void ShowGuide()
    {
        if (_guideWindow is { IsLoaded: true })
        {
            if (_guideWindow.WindowState == WindowState.Minimized) _guideWindow.WindowState = WindowState.Normal;
            _guideWindow.Activate();
            return;
        }

        _guideWindow = new GuideWindow();
        _guideWindow.Closed += (_, _) => _guideWindow = null;
        var owner = FindOwner();
        if (owner is not null)
        {
            _guideWindow.Owner = owner;
            _guideWindow.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            _guideWindow.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            _guideWindow.ShowInTaskbar = true;
        }

        _theme.Attach(_guideWindow);
        _guideWindow.Show();
    }

    public void ShowSettings()
    {
        if (_settingsWindow is { IsLoaded: true })
        {
            _settingsWindow.Activate();
            return;
        }

        var vm = ActivatorUtilities.CreateInstance<SettingsViewModel>(_services);
        _settingsWindow = new SettingsWindow(vm);
        _settingsWindow.Closed += (_, _) =>
        {
            vm.Detach();
            _settingsWindow = null;
        };
        ShowModal(_settingsWindow);
    }

    public bool ShowImport(ImportViewModel vm) => ShowModal(new ImportWindow(vm)) == true;

    public (bool Confirmed, Guid? MoveTo) ConfirmDeleteCategory(string name, int count, IReadOnlyList<Category> targets)
    {
        var panel = new StackPanel();
        var move = new RadioButton { Content = Loc.Get("CategoryDelete_Move"), IsChecked = targets.Count > 0, IsEnabled = targets.Count > 0, GroupName = "cd" };
        var combo = new ComboBox { ItemsSource = targets, DisplayMemberPath = nameof(Category.Name), SelectedIndex = targets.Count > 0 ? 0 : -1, Margin = new Thickness(30, 4, 0, 8), MinWidth = 260, IsEnabled = targets.Count > 0 };
        var keep = new RadioButton { Content = Loc.Get("CategoryDelete_Keep"), IsChecked = targets.Count == 0, GroupName = "cd" };
        move.Checked += (_, _) => combo.IsEnabled = true;
        keep.Checked += (_, _) => combo.IsEnabled = false;
        panel.Children.Add(move);
        panel.Children.Add(combo);
        panel.Children.Add(keep);

        var dialog = new DialogWindow(Loc.Get("CategoryDelete_Title"), Loc.Format("CategoryDelete_Message", name, Loc.PluralFormat("Count_Templates", count)),
            MessageLevel.Warning, Loc.Get("Delete_Confirm"), Loc.Get("Dialog_Cancel"), true, panel);
        if (ShowModal(dialog) != true) return (false, null);
        return (true, move.IsChecked == true && combo.SelectedItem is Category target ? target.Id : null);
    }

    public string? PickOpenFile(string filter, string? initialDirectory)
    {
        var dialog = new OpenFileDialog { Filter = filter, CheckFileExists = true };
        if (initialDirectory is not null && Directory.Exists(initialDirectory)) dialog.InitialDirectory = initialDirectory;
        return dialog.ShowDialog(FindOwner()) == true ? dialog.FileName : null;
    }

    public string? PickSaveFile(string filter, string defaultName, string? initialDirectory)
    {
        var dialog = new SaveFileDialog { Filter = filter, FileName = defaultName, OverwritePrompt = true, AddExtension = true };
        if (initialDirectory is not null)
        {
            Directory.CreateDirectory(initialDirectory);
            dialog.InitialDirectory = initialDirectory;
        }

        return dialog.ShowDialog(FindOwner()) == true ? dialog.FileName : null;
    }

    private bool? ShowModal(Window window)
    {
        var owner = FindOwner();
        if (owner is not null && owner != window)
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.ShowInTaskbar = true;
        }

        _theme.Attach(window);
        return window.ShowDialog();
    }

    private static Window? FindOwner()
    {
        var windows = Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible && w is not PaletteWindow).ToList();
        return windows.FirstOrDefault(w => w.IsActive) ?? windows.LastOrDefault();
    }
}
