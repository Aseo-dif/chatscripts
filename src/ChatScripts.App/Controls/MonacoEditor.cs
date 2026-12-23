using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using ChatScripts.App.Services;
using ChatScripts.Core.Formatting;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ChatScripts.App.Controls;

/// <summary>Переменная для подсказки по «{» в редакторе.</summary>
public sealed record EditorVariable(string Label, string Detail, string Insert, bool Snippet = false);

/// <summary>Цвета редактора под тему приложения.</summary>
public sealed record EditorTheme(bool Dark, string Background, string Foreground, string Accent, string Prompt, string Selection, string Widget, string Scroll,
    string Variant, string Error);

/// <summary>
/// Редактор текста шаблона на Monaco (редактор VS Code) внутри WebView2. Страница и файлы Monaco лежат в папке Editor
/// рядом с программой и открываются через виртуальный адрес https://chatscripts.local/ — без сети.
/// Если WebView2 Runtime на компьютере нет, окно шаблона использует прежний редактор (RichTextBox).
/// </summary>
public sealed class MonacoEditor : Border
{
    private const string Host = "chatscripts.local";
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly WebView2 _web = new();
    private Func<string>? _initScript;
    private bool _loaded;

    public MonacoEditor()
    {
        Child = _web;
        _web.DefaultBackgroundColor = System.Drawing.Color.Transparent;
        _web.GotFocus += (_, _) => Run("window.cs && window.cs.focus()");
    }

    /// <summary>Monaco загрузилась и показывает текст — окно может переключиться на неё.</summary>
    public event EventHandler? Ready;

    public void SetAutomationId(string id) => AutomationProperties.SetAutomationId(_web, id);

    /// <summary>
    /// Можно открыть редактор VS Code. CHATSCRIPTS_NO_WEBVIEW2=1 — проверка прежнего редактора и плашки установки
    /// на компьютере, где WebView2 есть (только при открытии окна; после «установки» проверяется по-настоящему).
    /// </summary>
    public static bool IsAvailable => Environment.GetEnvironmentVariable("CHATSCRIPTS_NO_WEBVIEW2") != "1" && IsRuntimeInstalled();

    /// <summary>WebView2 Runtime установлен (в Windows 11 — всегда, в Windows 10 — почти всегда через обновления).</summary>
    public static bool IsRuntimeInstalled()
    {
        try
        {
            return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString());
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static string EditorFolder => Path.Combine(AppContext.BaseDirectory, "Editor");

    /// <summary>Текст изменён: фрагменты с оформлением.</summary>
    public event EventHandler<IReadOnlyList<StyledRun>>? ContentChanged;

    /// <summary>Изменилось выделение: оформление под курсором (для подсветки кнопок Ж/К/П…).</summary>
    public event EventHandler<TextStyle>? SelectionStyleChanged;

    public event EventHandler? SaveRequested;
    public event EventHandler? EscapeRequested;

    /// <summary>Monaco не загрузилась (повреждены файлы и т. п.) — окно переключается на прежний редактор.</summary>
    public event EventHandler<string>? Failed;

    public bool IsReady => _loaded;

    /// <summary>Проверка орфографии; null или выключена в настройках — без подчёркиваний.</summary>
    public ISpellCheckService? Spelling { get; set; }

    /// <summary>Подсказка ошибки при наведении на подчёркнутое слово.</summary>
    public string SpellMessage { get; set; } = string.Empty;

    /// <summary>Названия шаблонов для подсказки после «{шаблон:».</summary>
    public IReadOnlyList<string> TemplateNames { get; set; } = [];

    /// <summary>Правый щелчок по подчёркнутому слову: окно показывает варианты исправления.</summary>
    public event EventHandler<string>? SpellMenuRequested;

    /// <summary>
    /// Запускает загрузку. Текст берётся из <paramref name="getRuns"/> в момент готовности Monaco: пока она грузится
    /// (1–2 с), пользователь печатает в прежнем редакторе, и набранное не теряется.
    /// </summary>
    public async Task StartAsync(Func<IReadOnlyList<StyledRun>> getRuns, EditorTheme theme, string placeholder, IReadOnlyList<EditorVariable> variables, Func<bool> focus)
    {
        _initScript = () => "window.cs.init(" + JsonSerializer.Serialize(new
        {
            runs = getRuns().Select(r => new { t = r.Text, s = (int)r.Style }),
            theme,
            placeholder,
            variables,
            templates = TemplateNames,
            spell = Spelling?.IsActive == true,
            spellMessage = SpellMessage,
            focus = focus(),
        }, Json) + ")";

        try
        {
            // Кэш WebView2 — во временной папке: в папке программы (current) он пропадал бы при каждом обновлении,
            // а в папке данных портативной версии занимал бы место.
            var userData = Path.Combine(Path.GetTempPath(), "ChatScripts.WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, userData);
            await _web.EnsureCoreWebView2Async(env);
            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.SetVirtualHostNameToFolderMapping(Host, EditorFolder, CoreWebView2HostResourceAccessKind.DenyCors);
            // Никаких переходов и окон: страница редактора — единственное, что здесь открывается.
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith($"https://{Host}/", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
            };
            core.WebMessageReceived += OnMessage;
            core.Navigate($"https://{Host}/editor.html");
        }
        catch (Exception ex)
        {
            Failed?.Invoke(this, ex.Message);
        }
    }

    public void ToggleStyle(TextStyle style) => Run($"window.cs.toggle({(int)style})");

    public void ClearFormatting() => Run("window.cs.clear()");

    public void InsertText(string text) => Run("window.cs.insert(" + JsonSerializer.Serialize(text) + ")");

    /// <summary>Заменить слово, по которому щёлкнули правой кнопкой (<see cref="SpellMenuRequested"/>).</summary>
    public void ReplaceMisspelled(string text) => Run("window.cs.replaceSpell(" + JsonSerializer.Serialize(text) + ")");

    /// <summary>Проверить текст заново — после «Додати до словника» или «Пропустити».</summary>
    public void RecheckSpelling() => Run("window.cs.recheck()");

    public void FocusEditor()
    {
        _web.Focus();
        Run("window.cs.focus()");
    }

    private void Run(string script)
    {
        if (_web.CoreWebView2 is null || !_loaded) return;
        _ = _web.CoreWebView2.ExecuteScriptAsync(script);
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        using var doc = JsonDocument.Parse(e.WebMessageAsJson);
        var root = doc.RootElement;
        switch (root.GetProperty("type").GetString())
        {
            case "ready":
                _ = _web.CoreWebView2.ExecuteScriptAsync(_initScript!());
                break;
            case "loaded":
                _loaded = true;
                Ready?.Invoke(this, EventArgs.Empty);
                break;
            case "changed":
                var runs = root.GetProperty("runs").EnumerateArray()
                    .Select(r => new StyledRun(r.GetProperty("t").GetString() ?? string.Empty, (TextStyle)r.GetProperty("s").GetInt32()))
                    .ToList();
                ContentChanged?.Invoke(this, TemplateMarkup.Normalize(runs));
                break;
            case "state":
                SelectionStyleChanged?.Invoke(this, (TextStyle)root.GetProperty("flags").GetInt32());
                break;
            case "save":
                SaveRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "escape":
                EscapeRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "spell":
                var errors = Spelling?.Check(root.GetProperty("text").GetString() ?? string.Empty) ?? [];
                Run("window.cs.spell(" + root.GetProperty("v").GetInt32() + "," + JsonSerializer.Serialize(errors.Select(e => new[] { e.Start, e.Length })) + ")");
                break;
            case "spellmenu":
                SpellMenuRequested?.Invoke(this, root.GetProperty("word").GetString() ?? string.Empty);
                break;
            case "error":
                Failed?.Invoke(this, root.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "");
                break;
        }
    }

    /// <summary>Цвет кисти темы в формате #RRGGBB для Monaco.</summary>
    public static string Hex(FrameworkElement scope, string brushKey, string fallback)
    {
        if (scope.TryFindResource(brushKey) is SolidColorBrush b)
            return $"#{b.Color.R:X2}{b.Color.G:X2}{b.Color.B:X2}";
        return fallback;
    }
}
