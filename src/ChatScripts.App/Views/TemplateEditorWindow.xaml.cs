using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using ChatScripts.App.Controls;
using ChatScripts.App.Localization;
using ChatScripts.App.Native;
using ChatScripts.App.Services;
using ChatScripts.App.ViewModels;
using ChatScripts.Core.Formatting;

namespace ChatScripts.App.Views;

public partial class TemplateEditorWindow : Window
{
    private readonly TemplateEditorViewModel _vm;
    private bool _closingConfirmed;
    private bool _loadingDocument;

    /// <summary>Настоящее выделение RichTextBox (у Emoji.Wpf своё свойство Selection — копия только для чтения).</summary>
    private TextSelection Sel => ((RichTextBox)ContentBox).Selection;

    public TemplateEditorWindow(TemplateEditorViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        vm.CloseRequested += (_, saved) =>
        {
            if (saved) _closingConfirmed = true;
            if (saved) DialogResult = true;
            else Close();
        };

        _loadingDocument = true;
        RichTextConverter.Fill(ContentBox.Document, TemplateMarkup.GetRuns(vm.Content, vm.Markup));
        ContentBox.Document.PagePadding = new Thickness(0);
        _loadingDocument = false;
        UpdatePlaceholder();

        // Вставка из других программ — только текстом: чужие шрифты, цвета и картинки шаблону не нужны.
        DataObject.AddPastingHandler(ContentBox, OnPasting);

        // Ctrl+U у RichTextBox заменяет все линии на подчёркивание и стирает зачёркивание — используем свою логику.
        ContentBox.CommandBindings.Add(new CommandBinding(EditingCommands.ToggleUnderline, (_, _) => ToggleDecoration(underline: true)));
        ContentBox.InputBindings.Add(new KeyBinding(new RelayUiCommand(() => ToggleDecoration(underline: false)), Key.X, ModifierKeys.Control | ModifierKeys.Shift));
        ContentBox.InputBindings.Add(new KeyBinding(new RelayUiCommand(ToggleCode), Key.M, ModifierKeys.Control | ModifierKeys.Shift));
        ContentBox.InputBindings.Add(new KeyBinding(new RelayUiCommand(ClearFormatting), Key.Space, ModifierKeys.Control));

        // Прежний редактор проверяет орфографию средствами WPF (те же словари Windows).
        if (vm.Spelling.IsActive)
        {
            SpellCheck.SetIsEnabled(ContentBox, true);
            ContentBox.Language = XmlLanguage.GetLanguage(vm.SpellLanguage);
        }

        if (MonacoEditor.IsAvailable) StartMonaco(focus: !string.IsNullOrEmpty(vm.Name));
        else WebViewBanner.Visibility = Visibility.Visible;

        Loaded += (_, _) =>
        {
            if (string.IsNullOrEmpty(vm.Name)) NameBox.Focus();
            else
            {
                ContentBox.Focus();
                ContentBox.CaretPosition = ContentBox.Document.ContentEnd;
            }
        };
    }

    // ---------- Редактор VS Code (Monaco) ----------

    private MonacoEditor? _monaco;

    private bool MonacoReady => _monaco is { IsReady: true };

    /// <summary>
    /// Monaco грузится 1–2 с. Всё это время работает прежний редактор (набранное не теряется); когда Monaco готова,
    /// она забирает текущий текст и встаёт на его место. Если не загрузится — остаётся прежний редактор.
    /// </summary>
    private void StartMonaco(bool focus)
    {
        var monaco = new MonacoEditor
        {
            Visibility = Visibility.Hidden,
            Spelling = _vm.Spelling,
            SpellMessage = Loc.Get("Spell_Marker"),
            TemplateNames = _vm.OtherTemplateNames,
        };
        Grid.SetRow(monaco, 2);
        ((Grid)ContentBox.Parent).Children.Add(monaco);
        _monaco = monaco;

        monaco.Ready += (_, _) =>
        {
            var hadFocus = ContentBox.IsKeyboardFocusWithin;
            monaco.Visibility = Visibility.Visible;
            ContentBox.Visibility = Visibility.Collapsed;
            ContentPlaceholder.Visibility = Visibility.Collapsed;
            AutomationProperties.SetAutomationId(ContentBox, "ContentBoxFallback");
            monaco.SetAutomationId("ContentBox");
            if (hadFocus || focus) monaco.FocusEditor();
        };
        monaco.ContentChanged += (_, runs) => _vm.SetText(TemplateMarkup.ToPlain(runs), TemplateMarkup.Serialize(runs));
        monaco.SelectionStyleChanged += (_, style) => SetFormatButtons(style);
        monaco.SaveRequested += (_, _) => _vm.SaveCommand.Execute(null);
        monaco.EscapeRequested += (_, _) => Close();
        monaco.SpellMenuRequested += (_, word) => ShowSpellMenu(word);
        monaco.Failed += (_, message) =>
        {
            // Monaco не загрузилась — остаётся прежний редактор (он и так на экране).
            _vm.Log.Warn("Monaco editor failed: " + message);
            ((Grid)monaco.Parent).Children.Remove(monaco);
            _monaco = null;
        };

        var bg = MonacoEditor.Hex(this, "InputBackgroundBrush", "#FFFFFF");
        var color = (Color)ColorConverter.ConvertFromString(bg);
        var dark = 0.299 * color.R + 0.587 * color.G + 0.114 * color.B < 128;
        var theme = new EditorTheme(dark, bg,
            MonacoEditor.Hex(this, "TextPrimaryBrush", "#1F1A2E"),
            MonacoEditor.Hex(this, "AccentBrush", "#7C5CD6"),
            MonacoEditor.Hex(this, "SuccessBrush", "#2E8B57"),
            MonacoEditor.Hex(this, "AccentSoftBrush", "#ECE5FD"),
            MonacoEditor.Hex(this, "WindowBackgroundBrush", "#FFFFFF"),
            MonacoEditor.Hex(this, "ScrollThumbBrush", "#C8C0DD"),
            MonacoEditor.Hex(this, "WarningBrush", "#B26A00"),
            MonacoEditor.Hex(this, "DangerBrush", "#D13438"));
        EditorVariable[] variables =
        [
            new("{" + TemplateRenderer.Greeting + "}", Loc.Get("Var_Greeting"), "{" + TemplateRenderer.Greeting + "}"),
            new("{" + TemplateRenderer.Date + "}", Loc.Get("Var_Date"), "{" + TemplateRenderer.Date + "}"),
            new("{" + TemplateRenderer.Time + "}", Loc.Get("Var_Time"), "{" + TemplateRenderer.Time + "}"),
            new("{?" + Loc.Get("Var_PromptDefault") + "}", Loc.Get("Var_Prompt").TrimEnd('…'), "{?${1:" + Loc.Get("Var_PromptDefault") + "}\\}", Snippet: true),
            new("{" + TemplateRenderer.Cursor + "}", Loc.Get("Var_Cursor"), "{" + TemplateRenderer.Cursor + "}"),
            new(TemplateComposer.VariantToken, Loc.Get("Var_Variant"), TemplateComposer.VariantToken),
            new("{" + TemplateComposer.NestedPrefix + "…}", Loc.Get("Var_Nested").TrimEnd('…'), "{" + TemplateComposer.NestedPrefix),
        ];
        _ = monaco.StartAsync(() => TemplateMarkup.GetRuns(_vm.Content, _vm.Markup), theme, Loc.Get("Editor_TextPlaceholder"), variables,
            () => focus || ContentBox.IsKeyboardFocusWithin);
    }

    /// <summary>Правый щелчок по подчёркнутому слову: варианты исправления, «Додати до словника», «Пропустити».</summary>
    private void ShowSpellMenu(string word)
    {
        var menu = new ContextMenu();
        var suggestions = _vm.Spelling.Suggest(word);
        if (suggestions.Count == 0)
            menu.Items.Add(new MenuItem { Header = Loc.Get("Spell_NoSuggestions"), IsEnabled = false });
        foreach (var suggestion in suggestions)
        {
            var item = new MenuItem { Header = new TextBlock { Text = suggestion }, FontWeight = FontWeights.SemiBold };
            item.Click += (_, _) => _monaco?.ReplaceMisspelled(suggestion);
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        var add = new MenuItem { Header = Loc.Get("Spell_Add") };
        add.Click += (_, _) =>
        {
            _vm.Spelling.Add(word);
            _monaco?.RecheckSpelling();
        };
        menu.Items.Add(add);
        var ignore = new MenuItem { Header = Loc.Get("Spell_Ignore") };
        ignore.Click += (_, _) =>
        {
            _vm.Spelling.Ignore(word);
            _monaco?.RecheckSpelling();
        };
        menu.Items.Add(ignore);
        menu.Closed += (_, _) => _monaco?.FocusEditor();

        // Меню — у указателя мыши: над WebView2 WPF не знает его положения, берём его у Windows.
        menu.PlacementTarget = this;
        if (NativeMethods.GetCursorPos(out var point))
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            menu.Placement = PlacementMode.AbsolutePoint;
            menu.HorizontalOffset = point.X / dpi.DpiScaleX;
            menu.VerticalOffset = point.Y / dpi.DpiScaleY;
        }

        menu.IsOpen = true;
    }

    private async void InstallWebView_Click(object sender, RoutedEventArgs e)
    {
        WebViewInstallButton.IsEnabled = false;
        WebViewBannerText.Text = Loc.Get("WebView_Installing");
        if (await WebView2Installer.InstallAsync(_vm.Log))
        {
            // Текст, набранный в прежнем редакторе, переносится в редактор VS Code.
            WebViewBanner.Visibility = Visibility.Collapsed;
            StartMonaco(focus: true);
            return;
        }

        WebViewBannerText.Text = Loc.Get("WebView_InstallFailed");
        WebViewInstallButton.IsEnabled = true;
    }

    private void SetFormatButtons(TextStyle style)
    {
        BoldButton.IsChecked = style.HasFlag(TextStyle.Bold);
        ItalicButton.IsChecked = style.HasFlag(TextStyle.Italic);
        UnderlineButton.IsChecked = style.HasFlag(TextStyle.Underline);
        StrikeButton.IsChecked = style.HasFlag(TextStyle.Strikethrough);
        CodeButton.IsChecked = style.HasFlag(TextStyle.Code);
    }

    /// <summary>Кнопка панели: в Monaco — её команда, иначе — действие над RichTextBox.</summary>
    private void Format(TextStyle style, Action fallback)
    {
        if (MonacoReady)
        {
            _monaco!.ToggleStyle(style);
            _monaco.FocusEditor();
            return;
        }

        RunOnEditor(fallback);
    }

    // ---------- Синхронизация документа с моделью ----------

    private void ContentBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingDocument) return;
        var runs = RichTextConverter.ToRuns(ContentBox.Document);
        _vm.SetText(TemplateMarkup.ToPlain(runs), TemplateMarkup.Serialize(runs));
        UpdatePlaceholder();
    }

    private void UpdatePlaceholder() =>
        ContentPlaceholder.Visibility = string.IsNullOrEmpty(_vm.Content) ? Visibility.Visible : Visibility.Collapsed;

    private void OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        var text = e.DataObject.GetData(DataFormats.UnicodeText) as string ?? e.DataObject.GetData(DataFormats.Text) as string;
        if (text is null)
        {
            e.CancelCommand();
            return;
        }

        e.DataObject = new DataObject(DataFormats.UnicodeText, text);
    }

    // ---------- Кнопки оформления ----------

    private void ContentBox_SelectionChanged(object sender, RoutedEventArgs e) => UpdateFormatButtons();

    private void UpdateFormatButtons()
    {
        var selection = Sel;
        BoldButton.IsChecked = selection.GetPropertyValue(TextElement.FontWeightProperty) is FontWeight w
                               && w.ToOpenTypeWeight() >= FontWeights.SemiBold.ToOpenTypeWeight();
        ItalicButton.IsChecked = selection.GetPropertyValue(TextElement.FontStyleProperty) is FontStyle s && s != FontStyles.Normal;
        var (underline, strike) = RichTextConverter.ReadDecorations(selection.GetPropertyValue(Inline.TextDecorationsProperty));
        UnderlineButton.IsChecked = underline;
        StrikeButton.IsChecked = strike;
        CodeButton.IsChecked = RichTextConverter.IsCodeFont(selection.GetPropertyValue(TextElement.FontFamilyProperty));
    }

    private void Bold_Click(object sender, RoutedEventArgs e) => Format(TextStyle.Bold, () => EditingCommands.ToggleBold.Execute(null, ContentBox));

    private void Italic_Click(object sender, RoutedEventArgs e) => Format(TextStyle.Italic, () => EditingCommands.ToggleItalic.Execute(null, ContentBox));

    private void Underline_Click(object sender, RoutedEventArgs e) => Format(TextStyle.Underline, () => ToggleDecoration(underline: true));

    private void Strike_Click(object sender, RoutedEventArgs e) => Format(TextStyle.Strikethrough, () => ToggleDecoration(underline: false));

    private void Code_Click(object sender, RoutedEventArgs e) => Format(TextStyle.Code, ToggleCode);

    private void ClearFormat_Click(object sender, RoutedEventArgs e)
    {
        if (MonacoReady)
        {
            _monaco!.ClearFormatting();
            _monaco.FocusEditor();
            return;
        }

        RunOnEditor(ClearFormatting);
    }

    private void RunOnEditor(Action action)
    {
        action();
        ContentBox.Focus();
        UpdateFormatButtons();
    }

    private void ToggleDecoration(bool underline)
    {
        var selection = Sel;
        var (hasUnderline, hasStrike) = RichTextConverter.ReadDecorations(selection.GetPropertyValue(Inline.TextDecorationsProperty));
        if (underline) hasUnderline = !hasUnderline;
        else hasStrike = !hasStrike;
        selection.ApplyPropertyValue(Inline.TextDecorationsProperty, RichTextConverter.Decorations(hasUnderline, hasStrike) ?? new TextDecorationCollection());
        UpdateFormatButtons();
    }

    private void ToggleCode()
    {
        var selection = Sel;
        var isCode = RichTextConverter.IsCodeFont(selection.GetPropertyValue(TextElement.FontFamilyProperty));
        selection.ApplyPropertyValue(TextElement.FontFamilyProperty, isCode ? ContentBox.FontFamily : RichTextConverter.CodeFont);
        UpdateFormatButtons();
    }

    private void ClearFormatting()
    {
        var selection = Sel;
        selection.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Normal);
        selection.ApplyPropertyValue(TextElement.FontStyleProperty, FontStyles.Normal);
        selection.ApplyPropertyValue(TextElement.FontFamilyProperty, ContentBox.FontFamily);
        selection.ApplyPropertyValue(Inline.TextDecorationsProperty, new TextDecorationCollection());
        UpdateFormatButtons();
    }

    // ---------- Эмодзи и переменные ----------

    private void EmojiButton_Checked(object sender, RoutedEventArgs e)
    {
        Picker.Open(() => _vm.RecentEmoji);
        EmojiPopup.IsOpen = true;
        // Пока окно выбора открыто, щелчок по кнопке должен только закрыть его, а не открыть заново.
        EmojiButton.IsHitTestVisible = false;
    }

    private void EmojiButton_Unchecked(object sender, RoutedEventArgs e) => EmojiPopup.IsOpen = false;

    private void EmojiPopup_Closed(object? sender, EventArgs e)
    {
        EmojiButton.IsChecked = false;
        EmojiButton.IsHitTestVisible = true;
    }

    private void Picker_Picked(object? sender, string emoji)
    {
        _vm.RememberEmoji(emoji);
        EmojiPopup.IsOpen = false;
        InsertText(emoji);
    }

    private void Variable_Click(object sender, RoutedEventArgs e)
    {
        // Список шаблонов для {шаблон:Назва} — на момент открытия меню.
        NestedMenu.Items.Clear();
        foreach (var name in _vm.OtherTemplateNames)
        {
            var item = new MenuItem { Header = new TextBlock { Text = name } };
            item.Click += (_, _) => InsertText(TemplateComposer.NestedToken(name));
            NestedMenu.Items.Add(item);
        }

        NestedMenu.IsEnabled = NestedMenu.Items.Count > 0;
        VariableMenu.PlacementTarget = VariableButton;
        VariableMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        VariableMenu.IsOpen = true;
    }

    private void InsertGreeting_Click(object sender, RoutedEventArgs e) => InsertText("{" + TemplateRenderer.Greeting + "}");

    private void InsertDate_Click(object sender, RoutedEventArgs e) => InsertText("{" + TemplateRenderer.Date + "}");

    private void InsertTime_Click(object sender, RoutedEventArgs e) => InsertText("{" + TemplateRenderer.Time + "}");

    private void InsertCursor_Click(object sender, RoutedEventArgs e) => InsertText("{" + TemplateRenderer.Cursor + "}");

    /// <summary>Разделитель вариантов — на отдельной строке.</summary>
    private void InsertVariant_Click(object sender, RoutedEventArgs e) => InsertText("\r\n" + TemplateComposer.VariantToken + "\r\n");

    private void InsertPrompt_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.AskPromptLabel() is { } label) InsertText("{" + TemplateRenderer.PromptPrefix + label + "}");
    }

    private void InsertText(string text)
    {
        if (MonacoReady)
        {
            _monaco!.InsertText(text);
            _monaco.FocusEditor();
            return;
        }

        ContentBox.Focus();
        var selection = Sel;
        selection.Text = text;
        var end = selection.End;
        Sel.Select(end, end);
    }

    // ---------- Окно ----------

    private void Recorder_RecordingStarted(object sender, RoutedEventArgs e) => _vm.BeginRecording();

    private void Recorder_RecordingCompleted(object sender, HotkeyRecordedEventArgs e) => _vm.EndRecording(e.Gesture);

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Esc закрывает окно (с проверкой несохранённых изменений), кроме случая, когда идёт запись сочетания.
        if (e.Key == Key.Escape && !Recorder.IsRecording && !EmojiPopup.IsOpen)
        {
            e.Handled = true;
            Close();
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (Recorder.IsRecording) Recorder.CancelRecording();
        if (!_closingConfirmed && !_vm.ConfirmDiscard())
        {
            e.Cancel = true;
            return;
        }

        _closingConfirmed = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _vm.OnClosed();
        base.OnClosed(e);
    }

    /// <summary>Команда для KeyBinding внутри окна.</summary>
    private sealed class RelayUiCommand(Action execute) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => execute();
    }
}
