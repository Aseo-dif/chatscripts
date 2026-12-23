using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using ChatScripts.Core.Data;
using ChatScripts.Core.Formatting;
using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.Logging;
using ChatScripts.Core.Models;
using Clipboard = System.Windows.Clipboard;
using Condition = System.Windows.Automation.Condition;

namespace ChatScripts.E2E;

/// <summary>
/// Сквозная проверка на реальной Windows: собранный ChatScripts.exe + Chrome/Edge + настоящие нажатия (SendInput).
/// Текст поля страница отдаёт в заголовок окна, поэтому проверяется фактически вставленный текст.
/// Запуск: ChatScripts.E2E run &lt;путь к ChatScripts.exe&gt;   |   ChatScripts.E2E shot &lt;exe&gt; &lt;out.png&gt; [theme]
/// </summary>
internal static class Program
{
    private static readonly HotkeyGesture KeyA = new(HotkeyModifiers.Control | HotkeyModifiers.Shift, '1');
    private static readonly HotkeyGesture KeyB = new(HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x78); // F9
    private static readonly HotkeyGesture KeyC = new(HotkeyModifiers.Control, 0x65); // NumPad 5
    private static readonly HotkeyGesture KeyD = new(HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0x71); // F2
    private static readonly HotkeyGesture KeyNew = new(HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x7A); // F11

    private const string TextA = "Добрий день! 👋\r\nZażółć gęślą jaźń\r\n\tҐанок, їжак, ёлка — https://example.com/?a=1&b=2";
    private const string TextB = "ВСТАВКА";
    private const string TextC = "[C]";
    private const string TextD = "[D]";
    private const string TextNew = "Створено через редактор ✍️";

    private static readonly HotkeyGesture KeyRich = new(HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x75); // F6
    private static readonly HotkeyGesture KeyCaret = new(HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x76); // F7
    private static readonly HotkeyGesture KeyFill = new(HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x77); // F8
    private const string MarkupRich = "<b>Жирний</b> <i>курсив</i> <u>підкреслений</u> <s>закреслений</s> {дата}";
    private const string TextCaret = "Замовлення №{курсор} готове 📦";
    private const string TextFill = "{?Ім'я}, вітаю! {?Ім'я}";

    // 1.3: варианты по очереди, шаблон в шаблоне, закреплённый шаблон и Ctrl+1 в быстром поиске.
    private static readonly HotkeyGesture KeyVariants = new(HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x79); // F10
    private const string TextVariants = "Перший — {шаблон:Підпис}\r\n{варіант}\r\nДругий — {шаблон:Підпис}";
    private const string TextSignature = "З повагою, Олена";

    private static readonly List<(string Name, bool Ok, string Detail)> Results = [];
    private static string _exe = "";
    private static string _dataDir = "";

    [MTAThread]
    private static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "run") return Run(args[1]);
        if (args.Length >= 3 && args[0] == "shot") return Shot(args[1], args[2], args.Length > 3 ? args[3] : "Lavender");
        if (args.Length >= 2 && args[0] == "webview") return WebViewFallback(args[1]);
        Console.WriteLine("usage: run <ChatScripts.exe> | shot <ChatScripts.exe> <out-prefix> [theme]");
        return 2;
    }

    // ================= Сценарии =================

    private static int Run(string exe)
    {
        Console.OutputEncoding = Encoding.UTF8;
        _exe = Path.GetFullPath(exe);
        _dataDir = Path.Combine(Path.GetTempPath(), "chatscripts-e2e-" + DateTime.Now.ToString("HHmmss"));
        Seed(_dataDir, Theme: ThemeKind.Lavender, withSamples: false);
        var originalClipboard = SafeGetClipboardText();

        Process? app = null;
        Process? browser = null;
        try
        {
            app = StartApp("--minimized");
            Check("Запуск у треї (без вікна)", WaitUntil(() => IsHotkeyTaken(KeyB), 8000), "сполучення зареєстровано в Windows");
            Check("Реєстрація всіх сполучень (Ctrl+Shift+1, Ctrl+Shift+F9, Ctrl+NumPad5, Alt+Shift+F2)",
                new[] { KeyA, KeyB, KeyC, KeyD }.All(IsHotkeyTaken), "RegisterHotKey з тестового процесу відхилено — отже, зайнято ChatScripts");

            // ---------- Chrome ----------
            var chrome = FindBrowser("chrome.exe", @"Google\Chrome\Application\chrome.exe");
            if (chrome is null)
            {
                Check("Chrome", false, "Chrome не знайдено");
            }
            else
            {
                var states = new object[]
                {
                    new { text = "", ss = 0, se = 0 },
                    new { text = "Hello World", ss = 6, se = 6 },
                    new { text = "Hello WORLD", ss = 6, se = 11 },
                    new { text = "", ss = 0, se = 0 },
                    new { text = "", ss = 0, se = 0 },
                    new { text = "", ss = 0, se = 0 },
                    new { text = "", ss = 0, se = 0 },
                    new { text = "", ss = 0, se = 0 },
                    new { text = "", ss = 0, se = 0 },
                    new { text = "", ss = 0, se = 0 },
                    new { text = "", ss = 0, se = 0 },
                    new { text = "", ss = 0, se = 0 },
                };
                browser = StartBrowser(chrome, "textarea", states);
                var page = WaitForPage(0);
                Check("Chrome: тестова сторінка відкрита", page != IntPtr.Zero, "");

                if (page != IntPtr.Zero)
                {
                    // 1. Багаторядковий Unicode + збереження буфера обміну.
                    SetClipboard("ORIGINAL-CLIP ✅", "<b>html</b>");
                    Refocus(page);
                    ScreenshotWindow(page, Path.Combine(_dataDir, "chrome-before-first.png"));
                    SendHotkey(KeyA);
                    var value = WaitForValue(page, 0, v => v.Length > 0);
                    ScreenshotWindow(page, Path.Combine(_dataDir, "chrome-after-first.png"));
                    Check("Chrome: вставка багаторядкового тексту (кирилиця, польська, емодзі, табуляція, URL)", Normalize(value) == Normalize(TextA), Show(value));
                    Check("Фокус не перехоплено", NativeE2E.GetForegroundWindow() == page, "");
                    Thread.Sleep(1200);
                    Check("Попередній вміст буфера обміну відновлено (текст + HTML)",
                        SafeGetClipboardText() == "ORIGINAL-CLIP ✅" && ClipboardHasHtml(), Show(SafeGetClipboardText()));
                    Check("Немає автоматичного Enter/відправлення", !Normalize(value).EndsWith('\n'), "");

                    // 2. Вставка в середину тексту + зміна буфера під час вставлення.
                    NextState(page, 1);
                    SendHotkey(KeyB);
                    Thread.Sleep(120);
                    SetClipboard("NEW-BY-USER", null);
                    value = WaitForValue(page, 1, v => v != "Hello World");
                    Check("Вставка в середину наявного тексту", value == "Hello ВСТАВКАWorld", Show(value));
                    Thread.Sleep(1200);
                    Check("Новий вміст буфера, скопійований під час вставлення, не перезаписано", SafeGetClipboardText() == "NEW-BY-USER", Show(SafeGetClipboardText()));

                    // 3. Заміна виділеного фрагмента.
                    NextState(page, 2);
                    SendHotkey(KeyB);
                    value = WaitForValue(page, 2, v => v != "Hello WORLD");
                    Check("Заміна виділеного фрагмента", value == "Hello ВСТАВКА", Show(value));

                    // 4. Утримання клавіші (автоповтор) — одна вставка (MOD_NOREPEAT).
                    NextState(page, 3);
                    SendHotkeyHeld(KeyC, repeats: 8);
                    value = WaitForValue(page, 3, v => v.Length > 0);
                    Thread.Sleep(800);
                    value = ReadValue(page, 3) ?? value;
                    Check("Утримання клавіші: рівно одна вставка", value == TextC, Show(value));

                    // 5. Кілька швидких натискань поспіль — усі по черзі.
                    NextState(page, 4);
                    SendHotkey(KeyB);
                    SendHotkey(KeyC);
                    SendHotkey(KeyD);
                    value = WaitForValue(page, 4, v => v.Length >= (TextB + TextC + TextD).Length, 6000);
                    Check("Швидкі послідовні натискання: порядок збережено", value == TextB + TextC + TextD, Show(value));
                    Check("Alt-сполучення не відкриває меню вікна (фокус у полі)", NativeE2E.GetForegroundWindow() == page && value.EndsWith(TextD), "");

                    // 6–8. Розкладки клавіатури: українська, російська, англійська (натискання через скан-коди).
                    var layouts = new[] { ("00020422", "українська", 5), ("00000419", "російська", 6), ("00000409", "англійська", 7) };
                    foreach (var (klid, name, state) in layouts)
                    {
                        NextState(page, state);
                        var switched = SwitchLayout(page, klid);
                        SendHotkey(KeyB, scanCodes: true);
                        value = WaitForValue(page, state, v => v.Length > 0);
                        Check($"Розкладка {name}: гаряча клавіша працює", switched && value == TextB, (switched ? "" : "розкладку не перемкнено; ") + Show(value));
                    }

                    SwitchLayout(page, "00000409");

                    // 9. Пауза через головне вікно (повторний запуск показує вікно існуючого екземпляра).
                    NextState(page, 8);
                    var second = Process.Start(new ProcessStartInfo(_exe, $"--data-dir \"{_dataDir}\"") { UseShellExecute = true });
                    var secondExited = second!.WaitForExit(8000);
                    var main = WaitForElement(app.Id, "MainWindow", 6000);
                    Check("Другий екземпляр не запускається, відкривається вікно першого", secondExited && main is not null && !app.HasExited, $"exit={secondExited}");
                    if (main is not null)
                    {
                        Screenshot(main, Path.Combine(_dataDir, "main-empty.png"));
                        var toggle = main.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "HotkeysToggle"));
                        ((TogglePattern)toggle.GetCurrentPattern(TogglePattern.Pattern)).Toggle();
                        Check("Пауза: сполучення звільнено", WaitUntil(() => !IsHotkeyTaken(KeyB), 3000), "");
                        Refocus(page);
                        SendHotkey(KeyB);
                        Thread.Sleep(900);
                        Check("Пауза: вставка не виконується", (ReadValue(page, 8) ?? "?") == "", Show(ReadValue(page, 8)));
                        ((TogglePattern)toggle.GetCurrentPattern(TogglePattern.Pattern)).Toggle();
                        Check("Відновлення: сполучення знову зареєстровано", WaitUntil(() => IsHotkeyTaken(KeyB), 3000), "");
                        Refocus(page);
                        SendHotkey(KeyB);
                        value = WaitForValue(page, 8, v => v.Length > 0);
                        Check("Відновлення: вставка працює", value == TextB, Show(value));

                        // 10. Новий шаблон через редактор: запис сполучення фізичним натисканням.
                        NextState(page, 9);
                        CreateTemplateViaEditor(app, main);
                        Refocus(page);
                        SendHotkey(KeyNew);
                        value = WaitForValue(page, 9, v => v.Length > 0);
                        Check("Шаблон, створений у редакторі, вставляється", value == TextNew, Show(value));

                        // 11. Хрестик ховає в трей — процес працює далі.
                        main = WaitForElement(app.Id, "MainWindow", 3000);
                        if (main is not null) ((WindowPattern)main.GetCurrentPattern(WindowPattern.Pattern)).Close();
                        Thread.Sleep(800);
                        Focus(page);
                        NextState(page, 10);
                        SendHotkey(KeyC);
                        value = WaitForValue(page, 10, v => v.Length > 0);
                        Check("Закриття вікна → робота у треї, вставка працює", !app.HasExited && value == TextC, Show(value));

                        // 12. Швидкий пошук: Ctrl+Shift+Space → запит → Enter → вставка в попереднє вікно.
                        NextState(page, 11);
                        SendHotkey(AppSettings.DefaultPaletteHotkey);
                        var palette = WaitForElement(app.Id, "PaletteWindow", 4000);
                        Check("Швидкий пошук відкривається поверх браузера", palette is not null, "");
                        if (palette is not null)
                        {
                            Screenshot(palette, Path.Combine(_dataDir, "palette.png"));
                            Find(palette, "PaletteQuery").SetValue("встав");
                            Thread.Sleep(400);
                            NativeE2E.Key(0x0D, false);
                            NativeE2E.Key(0x0D, true);
                            value = WaitForValue(page, 11, v => v.Length > 0);
                            Check("Швидкий пошук: Enter вставляє знайдений шаблон туди, де був курсор", value == TextB, Show(value));
                            Check("Швидкий пошук: фокус повернувся в браузер", NativeE2E.GetForegroundWindow() == page, "");
                        }
                    }
                }

                KillTree(browser);
                browser = null;
            }

            // ---------- Edge: textarea і contenteditable ----------
            var edge = FindBrowser("msedge.exe", @"Microsoft\Edge\Application\msedge.exe");
            if (edge is null)
            {
                Check("Edge", false, "Edge не знайдено");
            }
            else
            {
                browser = StartBrowser(edge, "textarea", [new { text = "", ss = 0, se = 0 }]);
                var page = WaitForPage(0);
                if (page != IntPtr.Zero)
                {
                    Refocus(page);
                    SendHotkey(KeyA);
                    var value = WaitForValue(page, 0, v => v.Length > 0);
                    Check("Edge: вставка в textarea", Normalize(value) == Normalize(TextA), Show(value));
                }
                else Check("Edge: сторінка", false, "не відкрилась");

                KillTree(browser);
                browser = StartBrowser(edge, "ce", [new { text = "Привіт світ", ss = 7, se = 7 }]);
                page = WaitForPage(0);
                if (page != IntPtr.Zero)
                {
                    Refocus(page);
                    ScreenshotWindow(page, Path.Combine(_dataDir, "edge-ce-before.png"));
                    SendHotkey(KeyB);
                    var value = WaitForValue(page, 0, v => v != "Привіт світ");
                    ScreenshotWindow(page, Path.Combine(_dataDir, "edge-ce-after.png"));
                    Check("Edge: вставка в contenteditable (як у веб-месенджерах)", value == "Привіт ВСТАВКАсвіт", Show(value));
                }

                // ---------- 1.1: оформлення, змінні, курсор, поле для введення ----------
                KillTree(browser);
                browser = StartBrowser(edge, "ceh", [new { text = "", ss = 0, se = 0 }]);
                page = WaitForPage(0);
                if (page != IntPtr.Zero)
                {
                    Refocus(page);
                    SendHotkey(KeyRich);
                    var html = WaitForValue(page, 0, v => v.Contains("Жирний", StringComparison.Ordinal));
                    ScreenshotWindow(page, Path.Combine(_dataDir, "edge-rich.png"));
                    bool Styled(string tag, string word, string css) =>
                        System.Text.RegularExpressions.Regex.IsMatch(html, $"<({tag})[^>]*>[^<]*{word}|{css}[^\"]*\"[^>]*>[^<]*{word}");
                    Check("Оформлення: жирний, курсив, підкреслений, закреслений збережено в полі з оформленням",
                        Styled("b|strong", "Жирний", "font-weight: (bold|700)") && Styled("i|em", "курсив", "font-style: italic")
                        && Styled("u", "підкреслений", "underline") && Styled("s|strike|del", "закреслений", "line-through"), Show(html));
                    Check("Змінна {дата} підставлена", html.Contains(DateTime.Now.ToString("dd.MM.yyyy"), StringComparison.Ordinal), Show(html));
                }

                KillTree(browser);
                browser = StartBrowser(edge, "textarea", [new { text = "", ss = 0, se = 0 }, new { text = "", ss = 0, se = 0 }]);
                page = WaitForPage(0);
                if (page != IntPtr.Zero)
                {
                    // Простое поле: оформленный шаблон вставляется обычным текстом, без тегов.
                    Refocus(page);
                    SendHotkey(KeyRich);
                    var plain = WaitForValue(page, 0, v => v.Length > 0);
                    Check("Оформлений шаблон у простому полі — звичайний текст без тегів",
                        plain == "Жирний курсив підкреслений закреслений " + DateTime.Now.ToString("dd.MM.yyyy"), Show(plain));

                    NextState(page, 1);
                    SendHotkey(KeyCaret);
                    WaitForValue(page, 1, v => v.Length > 0);
                    Thread.Sleep(400);
                    NativeE2E.Key(0x37, false); // «7» — набирается там, где встал курсор
                    NativeE2E.Key(0x37, true);
                    var caretValue = WaitForValue(page, 1, v => v.Contains('7'));
                    Check("{курсор}: після вставлення курсор стоїть у потрібному місці", caretValue == "Замовлення №7 готове 📦", Show(caretValue));
                }

                KillTree(browser);
                browser = StartBrowser(edge, "textarea", [new { text = "", ss = 0, se = 0 }]);
                page = WaitForPage(0);
                if (page != IntPtr.Zero)
                {
                    Refocus(page);
                    SendHotkey(KeyFill);
                    var fill = WaitForElement(app.Id, "FillWindow", 4000);
                    Check("Поле {?Ім'я}: віконце з'являється поверх браузера", fill is not null, "");
                    if (fill is not null)
                    {
                        ScreenshotWindow(new IntPtr(fill.Current.NativeWindowHandle), Path.Combine(_dataDir, "fill.png"));
                        var box = fill.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
                        ((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).SetValue("Олена");
                        Thread.Sleep(200);
                        NativeE2E.Key(0x0D, false);
                        NativeE2E.Key(0x0D, true);
                        var filled = WaitForValue(page, 0, v => v.Length > 0);
                        Check("Поле {?Ім'я}: значення підставлено (одне питання на два входження)", filled == "Олена, вітаю! Олена", Show(filled));
                        Check("Поле {?Ім'я}: фокус повернувся в браузер", NativeE2E.GetForegroundWindow() == page, "");
                    }
                }

                // ---------- 1.3: варіанти, шаблон у шаблоні, закріплений шаблон ----------
                KillTree(browser);
                browser = StartBrowser(edge, "textarea", [new { text = "", ss = 0, se = 0 }, new { text = "", ss = 0, se = 0 }, new { text = "", ss = 0, se = 0 }]);
                page = WaitForPage(0);
                if (page != IntPtr.Zero)
                {
                    Refocus(page);
                    SendHotkey(KeyVariants);
                    var first = WaitForValue(page, 0, v => v.Length > 0);
                    Check("Шаблон у шаблоні: текст «Підпис» підставлено", first == "Перший — " + TextSignature, Show(first));

                    NextState(page, 1);
                    SendHotkey(KeyVariants);
                    var second = WaitForValue(page, 1, v => v.Length > 0);
                    Check("Варіанти: наступна вставка — другий варіант", second == "Другий — " + TextSignature, Show(second));

                    NextState(page, 2);
                    SendHotkey(AppSettings.DefaultPaletteHotkey);
                    var palette = WaitForElement(app.Id, "PaletteWindow", 4000);
                    if (palette is not null)
                    {
                        Thread.Sleep(400);
                        Screenshot(palette, Path.Combine(_dataDir, "palette-13.png"));
                        var preview = palette.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "PalettePreview"));
                        var previewText = preview?.GetCurrentPattern(TextPattern.Pattern) is TextPattern tp ? tp.DocumentRange.GetText(-1) : "";
                        Check("Швидкий пошук: праворуч повний текст закріпленого шаблону (він перший)", previewText.Contains(TextSignature, StringComparison.Ordinal), Show(previewText));
                        NativeE2E.Key(0x11, false); // Ctrl+1 — вставити перший рядок
                        NativeE2E.Key(0x31, false);
                        NativeE2E.Key(0x31, true);
                        NativeE2E.Key(0x11, true);
                        var quick = WaitForValue(page, 2, v => v.Length > 0);
                        Check("Швидкий пошук: Ctrl+1 вставляє закріплений шаблон", quick == TextSignature, Show(quick));
                    }
                    else Check("Швидкий пошук (1.3) відкривається", false, "");
                }

                KillTree(browser);
                browser = null;
            }

            // ---------- Вихід і перезапуск ----------
            ExitAppGracefully(app);
            Check("Повне завершення: процес вийшов", app.HasExited, "");
            Check("Після виходу всі сполучення звільнено", new[] { KeyA, KeyB, KeyC, KeyD, KeyNew }.All(k => !IsHotkeyTaken(k)), "");

            // Как после обновления с 1.2.3: при запуске один раз появляется «Що нового».
            SetLastSeenVersion("1.2.3");
            app = StartApp("--minimized");
            WaitUntil(() => IsHotkeyTaken(KeyNew), 8000);
            var whatsNew = WaitForElement(app.Id, "WhatsNewWindow", 6000);
            Check("Після оновлення показано вікно «Що нового»", whatsNew is not null, "");
            if (whatsNew is not null)
            {
                Thread.Sleep(500);
                Screenshot(whatsNew, Path.Combine(_dataDir, "whatsnew.png"));
                var close = whatsNew.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "WhatsNewClose"));
                ((InvokePattern)close.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                Check("«Що нового» закривається кнопкою «Зрозуміло»", WaitUntil(() => WaitForElement(app.Id, "WhatsNewWindow", 300) is null, 3000), "");
            }

            if (chrome is not null)
            {
                browser = StartBrowser(chrome, "textarea", [new { text = "", ss = 0, se = 0 }]);
                var page = WaitForPage(0);
                Refocus(page);
                SendHotkey(KeyNew);
                var value = WaitForValue(page, 0, v => v.Length > 0);
                Check("Після перезапуску шаблони й сполучення збережено", value == TextNew, Show(value));
                KillTree(browser);
                browser = null;
            }

            ExitAppGracefully(app);
        }
        catch (Exception ex)
        {
            Check("Непередбачена помилка стенда", false, ex.ToString());
        }
        finally
        {
            if (browser is not null) KillTree(browser);
            if (app is { HasExited: false })
            {
                app.Kill();
            }

            if (originalClipboard is not null) SetClipboard(originalClipboard, null);
        }

        Console.WriteLine();
        foreach (var (name, ok, detail) in Results)
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(ok || detail.Length == 0 ? "" : "  — " + detail)}");
        var failed = Results.Count(r => !r.Ok);
        Console.WriteLine($"\nИтог: {Results.Count - failed} из {Results.Count} проверок пройдено. Данные теста: {_dataDir}");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// Компьютер «без WebView2» (CHATSCRIPTS_NO_WEBVIEW2=1): в окне шаблона — прежний редактор и плашка; кнопка «Встановити»
    /// по-настоящему скачивает и запускает загрузчик Microsoft, после чего окно переключается на редактор VS Code.
    /// </summary>
    private static int WebViewFallback(string exe)
    {
        Console.OutputEncoding = Encoding.UTF8;
        _exe = Path.GetFullPath(exe);
        _dataDir = Path.Combine(Path.GetTempPath(), "chatscripts-webview-" + Guid.NewGuid().ToString("N")[..6]);
        Seed(_dataDir, ThemeKind.Lavender, withSamples: true);
        Environment.SetEnvironmentVariable("CHATSCRIPTS_NO_WEBVIEW2", "1");
        var app = StartApp();
        try
        {
            var main = WaitForElement(app.Id, "MainWindow", 10000);
            if (main is null) return 1;
            var newButton = main.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "NewTemplateButton"));
            var invoke = Task.Run(() => ((InvokePattern)newButton.GetCurrentPattern(InvokePattern.Pattern)).Invoke());
            var editor = WaitForElement(app.Id, "EditorWindow", 5000, TreeScope.Descendants);
            if (editor is null) return 1;
            Thread.Sleep(800);

            AutomationElement? ById(string id) => editor.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
            var banner = ById("WebViewInstallButton"); // сама рамка плашки (Border) в дереве UIA не видна — смотрим её кнопку
            var fallback = ById("ContentBox");
            Check("Без WebView2: плашка «встановити» показана", banner is not null && !banner.Current.IsOffscreen, "");
            Check("Без WebView2: працює прежній редактор", fallback?.Current.ControlType == ControlType.Document, fallback?.Current.ControlType.ProgrammaticName ?? "нет");
            ScreenshotWindow(new IntPtr(editor.Current.NativeWindowHandle), Path.Combine(_dataDir, "webview-banner.png"));

            var install = ById("WebViewInstallButton");
            ((InvokePattern)install!.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            var switched = WaitUntil(() => ById("WebViewInstallButton") is not { } b || b.Current.IsOffscreen, 240000, 500);
            WaitUntil(() => ById("ContentBox") is { } cb && cb.Current.ControlType != ControlType.Document, 10000);
            var content = ById("ContentBox");
            Check("Кнопка «Встановити»: загрузчик Microsoft відпрацював, плашка зникла", switched, "");
            Check("Після встановлення вікно перейшло на редактор VS Code", content is not null && content.Current.ControlType != ControlType.Document,
                content?.Current.ControlType.ProgrammaticName ?? "нет");
            ScreenshotFromScreen(new IntPtr(editor.Current.NativeWindowHandle), Path.Combine(_dataDir, "webview-after.png"));
            if (editor.TryGetCurrentPattern(WindowPattern.Pattern, out var wp)) ((WindowPattern)wp).Close();
            invoke.Wait(3000);
        }
        finally
        {
            if (!app.HasExited) app.Kill();
            Environment.SetEnvironmentVariable("CHATSCRIPTS_NO_WEBVIEW2", null);
        }

        Console.WriteLine($"Итог: {Results.Count(r => r.Ok)} из {Results.Count} проверок пройдено. Данные: {_dataDir}");
        return Results.All(r => r.Ok) ? 0 : 1;
    }

    private static void CreateTemplateViaEditor(Process app, AutomationElement main)
    {
        var newButton = main.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "NewTemplateButton"));
        // Invoke блокирует, пока модальное окно открыто, — вызываем асинхронно.
        var invoke = Task.Run(() => ((InvokePattern)newButton.GetCurrentPattern(InvokePattern.Pattern)).Invoke());
        var editor = WaitForElement(app.Id, "EditorWindow", 5000, TreeScope.Descendants);
        if (editor is null)
        {
            Check("Редактор шаблону відкривається", false, "");
            return;
        }

        Find(editor, "NameBox").SetValue("E2E шаблон");
        // Текст шаблона — редактор VS Code (WebView2, без ValuePattern): вставляем через буфер, как сделал бы пользователь.
        // Пока Monaco грузится, на её месте прежний редактор; ждём подмены, чтобы проверить именно Monaco.
        AutomationElement? content = null;
        var monaco = WaitUntil(() => (content = editor.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, "ContentBox"))) is { } c && c.Current.ControlType != ControlType.Document, 10000);
        Check("Редактор VS Code (Monaco) завантажився у вікні шаблону", monaco, content?.Current.ControlType.ProgrammaticName ?? "нет");
        // SetFocus через UIA в WebView2 не работает — щёлкаем в поле текста, как пользователь.
        Focus(new IntPtr(editor.Current.NativeWindowHandle));
        var box = content!.Current.BoundingRectangle;
        NativeE2E.Click((int)(box.Left + box.Width / 2), (int)(box.Top + Math.Min(60, box.Height / 2)));
        Thread.Sleep(400);
        SetClipboard(TextNew, null);
        SendHotkey(new HotkeyGesture(HotkeyModifiers.Control, 'V'));
        Thread.Sleep(300);
        Focus(new IntPtr(editor.Current.NativeWindowHandle));
        var recorder = editor.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "HotkeyRecorder"));
        ((InvokePattern)recorder.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        Thread.Sleep(300);
        SendHotkey(KeyNew);
        Thread.Sleep(600);
        var recorded = recorder.Current.Name;
        var recorderContent = TextOf(recorder);
        Check("Запис сполучення фізичним натисканням (без введення рядка)", recorderContent.Contains("Ctrl + Shift + F11"), Show(recorderContent));
        var messages = TextOf(editor.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "HotkeyMessages")));
        Check("Редактор показує, що сполучення вільне (пробна реєстрація)", messages.Contains("вільне"), Show(messages));
        Screenshot(editor, Path.Combine(_dataDir, "editor.png"));
        var save = editor.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "SaveButton"));
        ((InvokePattern)save.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        invoke.Wait(5000);
        Check("Шаблон збережено, сполучення зареєстровано", WaitUntil(() => IsHotkeyTaken(KeyNew), 3000), recorded);
    }

    private static void ExitAppGracefully(Process app)
    {
        // Вимикаємо «хрестик у трей» у налаштуваннях і закриваємо вікно — це повний вихід.
        Process.Start(new ProcessStartInfo(_exe, $"--data-dir \"{_dataDir}\"") { UseShellExecute = true })!.WaitForExit(8000);
        var main = WaitForElement(app.Id, "MainWindow", 6000);
        if (main is null) return;
        var settingsButton = main.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "SettingsButton"));
        var invoke = Task.Run(() => ((InvokePattern)settingsButton.GetCurrentPattern(InvokePattern.Pattern)).Invoke());
        var settings = WaitForElement(app.Id, "SettingsWindow", 5000, TreeScope.Descendants);
        if (settings is not null)
        {
            Screenshot(settings, Path.Combine(_dataDir, "settings.png"));
            var toggle = settings.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "CloseToTrayToggle"));
            var pattern = (TogglePattern)toggle.GetCurrentPattern(TogglePattern.Pattern);
            if (pattern.Current.ToggleState == ToggleState.On) pattern.Toggle();
            var done = settings.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "SettingsDone"));
            ((InvokePattern)done.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        }

        invoke.Wait(5000);
        main = WaitForElement(app.Id, "MainWindow", 3000);
        if (main is not null) ((WindowPattern)main.GetCurrentPattern(WindowPattern.Pattern)).Close();
        app.WaitForExit(8000);
    }

    // ================= Скриншоты интерфейса =================

    private static int Shot(string exe, string outPrefix, string theme)
    {
        _exe = Path.GetFullPath(exe);
        _dataDir = Path.Combine(Path.GetTempPath(), "chatscripts-shot-" + Guid.NewGuid().ToString("N")[..6]);
        Seed(_dataDir, Enum.Parse<ThemeKind>(theme), withSamples: true);
        var app = StartApp();
        try
        {
            var main = WaitForElement(app.Id, "MainWindow", 10000);
            if (main is null) return 1;
            Thread.Sleep(1500);
            Screenshot(main, outPrefix + "-main.png");
            var list = main.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "TemplateList"));
            var first = list?.FindFirst(TreeScope.Children, Condition.TrueCondition);
            if (first is not null)
            {
                var invoke = Task.Run(() =>
                {
                    ((SelectionItemPattern)first.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
                    var edit = first.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Редагувати"));
                    ((InvokePattern)edit.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                });
                var editor = WaitForElement(app.Id, "EditorWindow", 5000, TreeScope.Descendants);
                if (editor is not null)
                {
                    Thread.Sleep(2500); // редактор VS Code (WebView2) загружается чуть дольше
                    Screenshot(editor, outPrefix + "-editor.png");
                    // Содержимое WebView2 PrintWindow не захватывает — снимаем окно прямо с экрана.
                    ScreenshotFromScreen(new IntPtr(editor.Current.NativeWindowHandle), outPrefix + "-editor-screen.png");

                    // Выбор эмодзи — отдельное всплывающее окно (Popup), снимаем его своим HWND.
                    var emojiButton = editor.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "EmojiButton"));
                    if (emojiButton?.GetCurrentPattern(TogglePattern.Pattern) is TogglePattern toggle)
                    {
                        editor.SetFocus();
                        toggle.Toggle();
                        Thread.Sleep(1000);
                        Console.WriteLine("emoji toggle: " + toggle.Current.ToggleState);
                        // Popup — отдельное окно верхнего уровня того же процесса.
                        var known = new[] { new IntPtr(main.Current.NativeWindowHandle), new IntPtr(editor.Current.NativeWindowHandle) };
                        foreach (var h in NativeE2E.TopWindows())
                        {
                            NativeE2E.GetWindowThreadProcessId(h, out var pid);
                            if (pid != app.Id || known.Contains(h)) continue;
                            NativeE2E.GetWindowRect(h, out var r);
                            Console.WriteLine($"popup window {h}: {r.Right - r.Left}x{r.Bottom - r.Top}");
                            if (r.Right - r.Left > 200) ScreenshotWindow(h, outPrefix + "-emoji.png");
                        }

                        Screenshot(editor, outPrefix + "-editor-emoji.png");
                        toggle.Toggle();
                        Thread.Sleep(300);
                    }

                    if (editor.TryGetCurrentPattern(WindowPattern.Pattern, out var wp)) ((WindowPattern)wp).Close();
                }

                invoke.Wait(3000);
            }

            var settingsButton = main.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "SettingsButton"));
            var openSettings = Task.Run(() => ((InvokePattern)settingsButton.GetCurrentPattern(InvokePattern.Pattern)).Invoke());
            var settings = WaitForElement(app.Id, "SettingsWindow", 5000, TreeScope.Descendants);
            if (settings is not null)
            {
                Thread.Sleep(800);
                Screenshot(settings, outPrefix + "-settings.png");
                ((WindowPattern)settings.GetCurrentPattern(WindowPattern.Pattern)).Close();
            }

            openSettings.Wait(3000);

            var guideButton = main.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "GuideButton"));
            if (guideButton is not null)
            {
                ((InvokePattern)guideButton.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                var guide = WaitForElement(app.Id, "GuideWindow", 5000, TreeScope.Descendants);
                if (guide is not null)
                {
                    Thread.Sleep(800);
                    Screenshot(guide, outPrefix + "-guide.png");
                    ((WindowPattern)guide.GetCurrentPattern(WindowPattern.Pattern)).Close();
                }
            }

            return 0;
        }
        finally
        {
            if (!app.HasExited) app.Kill();
        }
    }

    // ================= Подготовка данных =================

    /// <summary>Версия, «просмотренная» при прошлом запуске (окно «Що нового» показывается для более новой).</summary>
    private static void SetLastSeenVersion(string? version)
    {
        var settings = new SettingsRepository(new Database(_dataDir, NullLogService.Instance));
        var s = settings.Load();
        s.LastSeenVersion = version;
        settings.Save(s);
    }

    private static void Seed(string dataDir, ThemeKind Theme, bool withSamples)
    {
        var db = new Database(dataDir, NullLogService.Instance);
        db.Initialize();
        var repo = new TemplateRepository(db);
        var settings = new SettingsRepository(db);
        var s = settings.Load();
        s.Theme = Theme;
        s.RestoreDelayMs = 500;
        s.TrayHintShown = true;
        // Иначе программа решит, что это обновление со старой версии, и покажет «Що нового» посреди проверок.
        s.LastSeenVersion = FileVersionInfo.GetVersionInfo(_exe).ProductVersion?.Split('+')[0];
        settings.Save(s);

        if (!withSamples)
        {
            var i = 0;
            foreach (var (name, text, key) in new[] { ("Привітання", TextA, KeyA), ("Вставка", TextB, KeyB), ("C", TextC, KeyC), ("D", TextD, KeyD) })
                repo.InsertTemplate(new Template { Name = name, Content = text, Hotkey = key, SortOrder = i++ });

            // Версия 1.1: оформление, переменные, курсор, поле для ввода.
            TemplateMarkup.TryParse(MarkupRich, out var richRuns);
            repo.InsertTemplate(new Template { Name = "Оформлення", Content = TemplateMarkup.ToPlain(richRuns), Markup = MarkupRich, Hotkey = KeyRich, SortOrder = i++ });
            repo.InsertTemplate(new Template { Name = "Курсор", Content = TextCaret, Hotkey = KeyCaret, SortOrder = i++ });
            repo.InsertTemplate(new Template { Name = "Поле", Content = TextFill, Hotkey = KeyFill, SortOrder = i++ });

            // Версия 1.3: варианты по очереди и шаблон в шаблоне; «Підпис» закреплён — первый в быстром поиске.
            repo.InsertTemplate(new Template { Name = "Варіанти", Content = TextVariants, Hotkey = KeyVariants, SortOrder = i++ });
            repo.InsertTemplate(new Template { Name = "Підпис", Content = TextSignature, IsFavorite = true, SortOrder = i++ });
            return;
        }

        var sales = new Category { Name = "Продажі", SortOrder = 0 };
        var support = new Category { Name = "Підтримка", SortOrder = 1 };
        repo.InsertCategory(sales);
        repo.InsertCategory(support);
        var samples = new (string Name, string Text, HotkeyGesture? Key, Category? Cat, int Usage, bool Enabled)[]
        {
            ("Привітання", "Добрий день! 👋 Мене звати Анна, я допоможу вам з замовленням.\r\nЧим можу бути корисна?", KeyA, sales, 42, true),
            ("Уточнення адреси", "Підкажіть, будь ласка, адресу доставки та зручний час — і я все оформлю.", KeyB, sales, 17, true),
            ("Оплата", "Оплатити можна карткою на сайті або при отриманні. Посилання на оплату: https://example.com/pay", KeyC, sales, 9, true),
            ("Повернення товару", "Повернути товар можна протягом 14 днів. Надішліть, будь ласка, фото та номер замовлення.", KeyD, support, 5, true),
            ("Очікування", "Дякую за очікування! Уже перевіряю інформацію.", null, support, 3, true),
            ("Прощання", "Дякую, що звернулися! Гарного дня 🌸", new HotkeyGesture(HotkeyModifiers.None, 0x77), null, 31, false),
        };
        var order = 0;
        foreach (var x in samples)
            repo.InsertTemplate(new Template { Name = x.Name, Content = x.Text, Hotkey = x.Key, CategoryId = x.Cat?.Id, UsageCount = x.Usage, IsEnabled = x.Enabled, SortOrder = order++ });

        // Шаблон с оформлением и переменными — первым в списке, его и открывает скриншот редактора.
        const string markup = "<b>{привітання}</b>, {?Ім'я}! 👋 Мене звати Анна, я допоможу вам із <i>замовленням</i> №<code>{курсор}</code>.\r\n<u>Чим можу бути корисна?</u> ✅";
        TemplateMarkup.TryParse(markup, out var runs);
        repo.InsertTemplate(new Template { Name = "Привітання з ім'ям", Content = TemplateMarkup.ToPlain(runs), Markup = markup, Hotkey = new HotkeyGesture(HotkeyModifiers.Control | HotkeyModifiers.Shift, '5'), CategoryId = sales.Id, UsageCount = 12, SortOrder = -1 });
    }

    // ================= Приложение и браузер =================

    private static Process StartApp(string extra = "")
    {
        var p = Process.Start(new ProcessStartInfo(_exe, $"--data-dir \"{_dataDir}\" {extra}") { UseShellExecute = true })!;
        Thread.Sleep(500);
        return p;
    }

    private static string? FindBrowser(string exeName, string relative)
    {
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) })
        {
            var path = Path.Combine(root, relative);
            if (File.Exists(path)) return path;
        }

        return null;
    }

    private static Process StartBrowser(string exe, string mode, object[] states)
    {
        var page = new Uri(Path.Combine(AppContext.BaseDirectory, "testpage.html")).AbsoluteUri
                   + "?mode=" + mode + "&states=" + Uri.EscapeDataString(JsonSerializer.Serialize(states));
        var profile = Path.Combine(_dataDir, "browser-" + Path.GetFileNameWithoutExtension(exe) + "-" + Guid.NewGuid().ToString("N")[..6]);
        var args = $"--user-data-dir=\"{profile}\" --no-first-run --no-default-browser-check --disable-features=Translate,msEdgeSidebarV2 --window-size=900,600 --app=\"{page}\"";
        // Edge с новым профилем показывает диалоги первого запуска поверх страницы; в InPrivate их нет.
        if (exe.Contains("msedge", StringComparison.OrdinalIgnoreCase)) args = "--inprivate " + args;
        var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false })!;
        return p;
    }

    private static void KillTree(Process p)
    {
        try
        {
            // Браузер с отдельным профилем — закрываем все его процессы по профилю.
            foreach (var hwnd in NativeE2E.TopWindows().Where(h => NativeE2E.Title(h).StartsWith("CS|", StringComparison.Ordinal)))
                NativeE2E.PostMessage(hwnd, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
            Thread.Sleep(1200);
            if (!p.HasExited) p.Kill(entireProcessTree: true);
        }
        catch
        {
            // Уже закрыт.
        }
    }

    private static IntPtr WaitForPage(int state)
    {
        var hwnd = IntPtr.Zero;
        WaitUntil(() =>
        {
            hwnd = NativeE2E.TopWindows().FirstOrDefault(h => NativeE2E.Title(h).StartsWith($"CS|{state}|", StringComparison.Ordinal));
            return hwnd != IntPtr.Zero;
        }, 20000);
        if (hwnd != IntPtr.Zero) Thread.Sleep(700);
        return hwnd;
    }

    private static string? ReadValue(IntPtr page, int state)
    {
        var parts = NativeE2E.Title(page).Split('|');
        if (parts.Length < 5 || parts[0] != "CS" || parts[1] != state.ToString()) return null;
        return Uri.UnescapeDataString(parts[3]);
    }

    private static string WaitForValue(IntPtr page, int state, Func<string, bool> done, int timeoutMs = 4000)
    {
        string? value = null;
        WaitUntil(() => (value = ReadValue(page, state)) is not null && done(value), timeoutMs);
        Thread.Sleep(250);
        return ReadValue(page, state) ?? value ?? "<нет>";
    }

    private static void NextState(IntPtr page, int expected)
    {
        Focus(page);
        NativeE2E.Key(0x71, false); // F2 — следующая заготовка поля на тестовой странице
        NativeE2E.Key(0x71, true);
        WaitUntil(() => NativeE2E.Title(page).StartsWith($"CS|{expected}|", StringComparison.Ordinal), 3000);
        Thread.Sleep(200);
    }

    private static bool SwitchLayout(IntPtr page, string klid)
    {
        var hkl = NativeE2E.LoadKeyboardLayout(klid, 0);
        NativeE2E.PostMessage(page, 0x0050 /* WM_INPUTLANGCHANGEREQUEST */, IntPtr.Zero, hkl);
        var thread = NativeE2E.GetWindowThreadProcessId(page, out _);
        var expected = ushort.Parse(klid[4..], System.Globalization.NumberStyles.HexNumber);
        var ok = WaitUntil(() => ((long)NativeE2E.GetKeyboardLayout(thread) & 0xFFFF) == expected, 2000);
        Thread.Sleep(200);
        return ok;
    }

    // ================= Ввод =================

    private static void Focus(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        for (var attempt = 0; attempt < 5 && NativeE2E.GetForegroundWindow() != hwnd; attempt++)
        {
            var fg = NativeE2E.GetForegroundWindow();
            var fgThread = NativeE2E.GetWindowThreadProcessId(fg, out _);
            var me = NativeE2E.GetCurrentThreadId();
            NativeE2E.AttachThreadInput(me, fgThread, true);
            NativeE2E.ShowWindow(hwnd, 9);
            NativeE2E.BringWindowToTop(hwnd);
            NativeE2E.SetForegroundWindow(hwnd);
            NativeE2E.AttachThreadInput(me, fgThread, false);
            Thread.Sleep(150);
        }

        Thread.Sleep(150);
    }

    /// <summary>
    /// Как пользователь: активирует окно, щёлкает в поле ввода (в свежем окне браузера фокус клавиатуры
    /// иначе остаётся на рамке) и просит страницу восстановить исходный текст и выделение (F4).
    /// </summary>
    private static void Refocus(IntPtr page)
    {
        Focus(page);
        NativeE2E.Key(0x1B, false); // Esc закрывает всплывающие подсказки браузера, если они есть
        NativeE2E.Key(0x1B, true);
        Thread.Sleep(150);
        NativeE2E.GetWindowRect(page, out var r);
        NativeE2E.Click(r.Left + 140, r.Top + 140);
        Thread.Sleep(200);
        NativeE2E.Key(0x73, false);
        NativeE2E.Key(0x73, true);
        Thread.Sleep(250);
    }

    private static void SendHotkey(HotkeyGesture g, bool scanCodes = false)
    {
        var mods = Modifiers(g);
        foreach (var m in mods) NativeE2E.Key(m, false);
        Thread.Sleep(15);
        NativeE2E.Key(g.VirtualKey, false, scanCodes);
        Thread.Sleep(15);
        NativeE2E.Key(g.VirtualKey, true, scanCodes);
        foreach (var m in mods.AsEnumerable().Reverse()) NativeE2E.Key(m, true);
        Thread.Sleep(60);
    }

    private static void SendHotkeyHeld(HotkeyGesture g, int repeats)
    {
        var mods = Modifiers(g);
        foreach (var m in mods) NativeE2E.Key(m, false);
        for (var i = 0; i < repeats; i++)
        {
            NativeE2E.Key(g.VirtualKey, false); // повторные WM_KEYDOWN без отпускания = автоповтор
            Thread.Sleep(35);
        }

        NativeE2E.Key(g.VirtualKey, true);
        foreach (var m in mods.AsEnumerable().Reverse()) NativeE2E.Key(m, true);
        Thread.Sleep(60);
    }

    private static List<int> Modifiers(HotkeyGesture g)
    {
        var list = new List<int>();
        if (g.Has(HotkeyModifiers.Control)) list.Add(0x11);
        if (g.Has(HotkeyModifiers.Alt)) list.Add(0x12);
        if (g.Has(HotkeyModifiers.Shift)) list.Add(0x10);
        if (g.Has(HotkeyModifiers.Win)) list.Add(0x5B);
        return list;
    }

    /// <summary>Сочетание занято, если RegisterHotKey из тестового процесса не проходит.</summary>
    private static bool IsHotkeyTaken(HotkeyGesture g)
    {
        if (!NativeE2E.RegisterHotKey(IntPtr.Zero, 0x7777, (uint)g.Modifiers | 0x4000, (uint)g.VirtualKey)) return true;
        NativeE2E.UnregisterHotKey(IntPtr.Zero, 0x7777);
        return false;
    }

    // ================= Буфер обмена =================

    // Буфер обмена — из отдельного STA-потока с циклом сообщений: владелец буфера обязан отвечать
    // на запросы отрисовки форматов, иначе другие программы (и ChatScripts) ждут его.
    private static readonly Lazy<System.Windows.Threading.Dispatcher> ClipboardThread = new(() =>
    {
        System.Windows.Threading.Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            ready.Set();
            System.Windows.Threading.Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    });

    private static T OnClipboardThread<T>(Func<T> action) => ClipboardThread.Value.Invoke(action);

    private static void SetClipboard(string text, string? html) => OnClipboardThread(() =>
    {
        for (var i = 0; i < 10; i++)
        {
            try
            {
                var data = new DataObject();
                data.SetText(text, TextDataFormat.UnicodeText);
                if (html is not null) data.SetData(DataFormats.Html, "Version:0.9\r\nStartHTML:0\r\nEndHTML:0\r\n" + html);
                Clipboard.SetDataObject(data, true);
                return true;
            }
            catch (COMException)
            {
                Thread.Sleep(50);
            }
        }

        return false;
    });

    private static string? SafeGetClipboardText() => OnClipboardThread(() =>
    {
        for (var i = 0; i < 10; i++)
        {
            try
            {
                return Clipboard.ContainsText() ? Clipboard.GetText() : null;
            }
            catch (COMException)
            {
                Thread.Sleep(50);
            }
        }

        return null;
    });

    private static bool ClipboardHasHtml() => OnClipboardThread(() =>
    {
        try
        {
            return Clipboard.ContainsData(DataFormats.Html);
        }
        catch (COMException)
        {
            return false;
        }
    });

    // ================= UI Automation и скриншоты =================

    private static AutomationElement? WaitForElement(int processId, string automationId, int timeoutMs, TreeScope scope = TreeScope.Children)
    {
        AutomationElement? found = null;
        WaitUntil(() =>
        {
            found = AutomationElement.RootElement.FindFirst(scope, new AndCondition(
                new PropertyCondition(AutomationElement.ProcessIdProperty, processId),
                new PropertyCondition(AutomationElement.AutomationIdProperty, automationId)));
            return found is not null;
        }, timeoutMs, 200);
        return found;
    }

    private static ValuePattern Find(AutomationElement root, string id) =>
        (ValuePattern)root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id)).GetCurrentPattern(ValuePattern.Pattern);

    private static string TextOf(AutomationElement? element)
    {
        if (element is null) return "";
        var texts = element.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));
        return string.Join(" | ", texts.Cast<AutomationElement>().Select(t => t.Current.Name));
    }

    private static void Screenshot(AutomationElement window, string path) => ScreenshotWindow(new IntPtr(window.Current.NativeWindowHandle), path);

    /// <summary>Ближайшее окно Win32, в котором находится элемент (для Popup — его собственное окно).</summary>
    private static IntPtr FindHostWindow(AutomationElement element)
    {
        for (var e = element; e is not null && e != AutomationElement.RootElement; e = TreeWalker.RawViewWalker.GetParent(e))
            if (e.Current.NativeWindowHandle != 0) return new IntPtr(e.Current.NativeWindowHandle);
        return IntPtr.Zero;
    }

    private static void ScreenshotFromScreen(IntPtr hwnd, string path)
    {
        if (hwnd == IntPtr.Zero) return;
        NativeE2E.SetForegroundWindow(hwnd);
        Thread.Sleep(400);
        NativeE2E.GetWindowRect(hwnd, out var r);
        using var bmp = new Bitmap(r.Right - r.Left, r.Bottom - r.Top, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
            g.CopyFromScreen(r.Left, r.Top, 0, 0, bmp.Size);
        bmp.Save(path, ImageFormat.Png);
    }

    private static void ScreenshotWindow(IntPtr hwnd, string path)
    {
        if (hwnd == IntPtr.Zero) return;
        NativeE2E.GetWindowRect(hwnd, out var r);
        using var bmp = new Bitmap(r.Right - r.Left, r.Bottom - r.Top, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            var hdc = g.GetHdc();
            NativeE2E.PrintWindow(hwnd, hdc, 2 /* PW_RENDERFULLCONTENT */);
            g.ReleaseHdc(hdc);
        }

        bmp.Save(path, ImageFormat.Png);
    }

    // ================= Утилиты =================

    private static bool WaitUntil(Func<bool> condition, int timeoutMs, int stepMs = 40)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            try
            {
                if (condition()) return true;
            }
            catch
            {
                // UIA может временно не находить элемент.
            }

            Thread.Sleep(stepMs);
        }

        return false;
    }

    private static void Check(string name, bool ok, string detail)
    {
        Results.Add((name, ok, detail));
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
    }

    private static string Normalize(string s) => s.Replace("\r\n", "\n");

    private static string Show(string? s) => s is null ? "<null>" : "\"" + s.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t") + "\"";
}

internal static class NativeE2E
{
    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public KEYBDINPUT ki; private readonly long pad1; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr LoadKeyboardLayout(string klid, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    private delegate bool EnumProc(IntPtr h, IntPtr l);

    public static List<IntPtr> TopWindows()
    {
        var list = new List<IntPtr>();
        EnumWindows((h, _) =>
        {
            if (IsWindowVisible(h)) list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static string Title(IntPtr h)
    {
        var len = GetWindowTextLength(h);
        if (len <= 0) return "";
        var sb = new StringBuilder(len + 2);
        GetWindowText(h, sb, sb.Capacity);
        return sb.ToString();
    }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);

    public static void Click(int x, int y)
    {
        SetCursorPos(x, y);
        Thread.Sleep(30);
        mouse_event(0x0002 /* LEFTDOWN */, 0, 0, 0, IntPtr.Zero);
        mouse_event(0x0004 /* LEFTUP */, 0, 0, 0, IntPtr.Zero);
    }

    public static void Key(int vk, bool up, bool scanCode = false)
    {
        var scan = (ushort)MapVirtualKey((uint)vk, 0);
        var extended = vk is 0x25 or 0x26 or 0x27 or 0x28 or 0x2D or 0x2E or 0x21 or 0x22 or 0x23 or 0x24;
        var input = new INPUT
        {
            type = 1,
            ki = new KEYBDINPUT
            {
                wVk = scanCode ? (ushort)0 : (ushort)vk,
                wScan = scan,
                dwFlags = (up ? 2u : 0u) | (scanCode ? 8u : 0u) | (extended ? 1u : 0u),
            },
        };
        SendInput(1, [input], Marshal.SizeOf<INPUT>());
    }
}
