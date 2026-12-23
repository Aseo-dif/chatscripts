using System.Collections.Specialized;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ChatScripts.App.Native;
using ChatScripts.App.Services;
using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.ImportExport;
using ChatScripts.Core.Logging;

namespace ChatScripts.Tests;

/// <summary>
/// Интеграционные тесты с реальной Windows: системный буфер обмена и RegisterHotKey.
/// Они временно меняют буфер обмена компьютера (в конце возвращают исходное содержимое).
/// </summary>
[Trait("Category", "Integration")]
[Collection("RealClipboard")]
public class ClipboardIntegrationTests
{
    private static async Task WithPreservedClipboard(Func<ClipboardService, Task> body)
    {
        using var clipboard = new ClipboardService(NullLogService.Instance);
        var (_, original) = await clipboard.TrySnapshotAsync();
        try
        {
            await body(clipboard);
        }
        finally
        {
            if (original is not null) await clipboard.TryRestoreAsync(original);
        }
    }

    [Fact]
    public void Text_html_and_custom_formats_survive_insertion() => StaRunner.Run(() => WithPreservedClipboard(async clipboard =>
    {
        var data = new DataObject();
        data.SetText("Скопійований текст ✅", TextDataFormat.UnicodeText);
        data.SetData(DataFormats.Html, "Version:0.9\r\nStartHTML:0\r\nEndHTML:0\r\n<b>жирний</b>");
        data.SetData("ChatScripts.TestFormat", "секрет");
        Clipboard.SetDataObject(data, true);

        var (status, snapshot) = await clipboard.TrySnapshotAsync();
        Assert.Equal(SnapshotStatus.Ok, status);

        const string template = "Шаблон 👋\r\n\tз табуляцією";
        Assert.True(await clipboard.TrySetTextAsync(template));
        Assert.Equal(template, Clipboard.GetText(TextDataFormat.UnicodeText));

        Assert.True(await clipboard.TryRestoreAsync(snapshot!));
        Assert.Equal("Скопійований текст ✅", Clipboard.GetText(TextDataFormat.UnicodeText));
        Assert.Contains("<b>жирний</b>", Clipboard.GetData(DataFormats.Html) as string ?? ReadHtml());
        Assert.True(Clipboard.ContainsData("ChatScripts.TestFormat"));
    }));

    [Fact]
    public void Image_and_file_list_survive_insertion() => StaRunner.Run(() => WithPreservedClipboard(async clipboard =>
    {
        var bitmap = new WriteableBitmap(64, 48, 96, 96, PixelFormats.Bgra32, null);
        var pixels = Enumerable.Repeat(unchecked((int)0xFF7C5CD6), 64 * 48).ToArray();
        bitmap.WritePixels(new Int32Rect(0, 0, 64, 48), pixels, 64 * 4, 0);
        Clipboard.SetImage(bitmap);
        var (_, imageSnapshot) = await clipboard.TrySnapshotAsync();
        await clipboard.TrySetTextAsync("текст");
        Assert.False(Clipboard.ContainsImage());
        await clipboard.TryRestoreAsync(imageSnapshot!);
        Assert.True(Clipboard.ContainsImage());
        Assert.Equal(64, Clipboard.GetImage()!.PixelWidth);

        var file = Path.Combine(Path.GetTempPath(), "chatscripts-clip-test.txt");
        File.WriteAllText(file, "x");
        Clipboard.SetFileDropList(new StringCollection { file });
        var (_, filesSnapshot) = await clipboard.TrySnapshotAsync();
        await clipboard.TrySetTextAsync("текст");
        await clipboard.TryRestoreAsync(filesSnapshot!);
        Assert.True(Clipboard.ContainsFileDropList());
        Assert.Equal(file, Clipboard.GetFileDropList()[0]);
    }));

    [Fact]
    public void Template_text_is_excluded_from_clipboard_history() => StaRunner.Run(() => WithPreservedClipboard(async clipboard =>
    {
        await clipboard.TrySetTextAsync("приватний текст");
        Assert.True(Clipboard.ContainsData("CanIncludeInClipboardHistory"));
        Assert.True(Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing"));
    }));

    [Fact]
    public void Exclusion_marker_of_original_content_survives_insertion() => StaRunner.Run(() => WithPreservedClipboard(async clipboard =>
    {
        // Так копируют пароли менеджеры паролей; TrySetTextAsync ставит те же метки.
        await clipboard.TrySetTextAsync("пароль");
        var (_, snapshot) = await clipboard.TrySnapshotAsync();
        Clipboard.SetText("шаблон");
        Assert.False(Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing"));

        Assert.True(await clipboard.TryRestoreAsync(snapshot!));
        Assert.Equal("пароль", Clipboard.GetText(TextDataFormat.UnicodeText));
        Assert.True(Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing"));
        Assert.True(Clipboard.ContainsData("CanUploadToCloudClipboard"));
    }));

    private static string ReadHtml() => Clipboard.GetText(TextDataFormat.Html);
}

[Trait("Category", "Integration")]
public class HotkeyIntegrationTests
{
    // Редкое сочетание, которое вряд ли занято на машине разработчика.
    private static readonly HotkeyGesture Rare = new(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0x87);

    [Fact]
    public void RegisterHotKey_detects_conflict_and_releases_on_dispose() => StaRunner.Run(() =>
    {
        using var w1 = new MessageWindow();
        using var w2 = new MessageWindow();
        var first = new HotkeyService(w1, NullLogService.Instance);
        var second = new HotkeyService(w2, NullLogService.Instance);

        var reg = first.Register(Rare);
        Assert.True(reg.Success, $"error {reg.ErrorCode}");
        var conflict = second.Register(Rare);
        Assert.False(conflict.Success);
        Assert.Equal(NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED, conflict.ErrorCode);

        first.Dispose();
        var again = second.Register(Rare);
        Assert.True(again.Success);
        second.Dispose();
        return Task.CompletedTask;
    });

    [Fact]
    public void Windows_reserved_combination_is_refused_by_os() => StaRunner.Run(() =>
    {
        using var w = new MessageWindow();
        var service = new HotkeyService(w, NullLogService.Instance);
        // Win+L обрабатывает сама система — регистрация должна провалиться.
        Assert.False(service.Register(new HotkeyGesture(HotkeyModifiers.Win, 'L')).Success);
        service.Dispose();
        return Task.CompletedTask;
    });
}

[Trait("Category", "Integration")]
public class StartupIntegrationTests
{
    [Theory]
    [InlineData("\"C:\\old\\ChatScripts.exe\" --autostart", false, "\"D:\\new\\ChatScripts.exe\" --autostart")]
    [InlineData("\"C:\\old\\ChatScripts.exe\" --autostart --data-dir \"E:\\d\"", false, "\"D:\\new\\ChatScripts.exe\" --autostart --data-dir \"E:\\d\"")]
    [InlineData("\"C:\\old\\ChatScripts.exe\" --autostart", true, null)]
    public void Autostart_path_is_repaired_only_if_old_exe_is_gone(string current, bool oldExists, string? expected) =>
        Assert.Equal(expected, StartupService.RepairCommand(current, "D:\\new\\ChatScripts.exe", _ => oldExists));

    [Fact]
    public void Autostart_writes_and_removes_run_entry()
    {
        using (var existing = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
        {
            // Не трогаем настоящую установку, если автозапуск уже включён пользователем.
            if (existing?.GetValue("ChatScripts") is not null) return;
        }

        var service = new StartupService(NullLogService.Instance, App.Infrastructure.StartupOptions.Parse([]));
        try
        {
            Assert.True(service.SetEnabled(true));
            Assert.Equal(AutostartState.Enabled, service.GetState());
            using var run = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            Assert.Contains("--autostart", run!.GetValue("ChatScripts") as string);
        }
        finally
        {
            service.SetEnabled(false);
        }

        Assert.Equal(AutostartState.Disabled, service.GetState());
    }
}

/// <summary>Все ключи строк, используемые в коде и XAML, есть в Strings.resx (украинский).</summary>
public class LocalizationTests
{
    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    [Fact]
    public void All_used_keys_exist_in_resources()
    {
        var root = Path.Combine(RepoRoot(), "src", "ChatScripts.App");
        var resx = File.ReadAllText(Path.Combine(root, "Localization", "Strings.resx"));
        var defined = Regex.Matches(resx, "<data name=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet();

        var used = new HashSet<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
                     .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml")) && !f.Contains("\\obj\\") && !f.Contains("\\bin\\")))
        {
            var text = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(text, @"Loc\.(?:Get|Format)\(\s*(?:[^""()]*\?\s*)?""([A-Za-z_]+)""(?:\s*:\s*""([A-Za-z_]+)"")?"))
            {
                used.Add(m.Groups[1].Value);
                if (m.Groups[2].Success) used.Add(m.Groups[2].Value);
            }

            foreach (Match m in Regex.Matches(text, @"Loc\.PluralFormat\(\s*""([A-Za-z_]+)"""))
            {
                used.Add(m.Groups[1].Value + "_One");
                used.Add(m.Groups[1].Value + "_Few");
                used.Add(m.Groups[1].Value + "_Many");
            }

            foreach (Match m in Regex.Matches(text, @"\{l:Loc\s+([A-Za-z_]+)\}"))
                used.Add(m.Groups[1].Value);
        }

        foreach (var reason in Enum.GetNames<ImportInvalidReason>()) used.Add("ImportInvalid_" + reason);
        foreach (var detail in KnownShortcutDetails()) used.Add("Shortcut_" + detail);

        // Префиксы вида "Shortcut_" + detail проверены выше перечислением всех значений.
        var missing = used.Where(k => !k.EndsWith('_') && !defined.Contains(k)).OrderBy(k => k).ToList();
        Assert.True(missing.Count == 0, "Missing keys: " + string.Join(", ", missing));
        Assert.True(used.Count > 300);
    }

    private static IEnumerable<string> KnownShortcutDetails()
    {
        var details = new HashSet<string>();
        for (var mods = 0; mods < 16; mods++)
        for (var vk = 1; vk < 255; vk++)
        {
            var result = HotkeyValidator.Validate(new HotkeyGesture((HotkeyModifiers)mods, vk));
            foreach (var issue in result.Issues.Where(i => i.Code == HotkeyIssueCode.KnownShortcut))
                details.Add(issue.Detail!);
        }

        return details;
    }

    [Fact]
    public void Ukrainian_plural_forms()
    {
        Assert.Equal("1 шаблон", App.Localization.Loc.PluralFormat("List_Count", 1));
        Assert.Equal("3 шаблони", App.Localization.Loc.PluralFormat("List_Count", 3));
        Assert.Equal("11 шаблонів", App.Localization.Loc.PluralFormat("List_Count", 11));
        Assert.Equal("21 шаблон", App.Localization.Loc.PluralFormat("List_Count", 21));
    }
}
