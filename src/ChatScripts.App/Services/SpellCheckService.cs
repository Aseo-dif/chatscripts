using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using ChatScripts.Core.Formatting;
using ChatScripts.Core.Logging;

namespace ChatScripts.App.Services;

/// <summary>Язык проверки: тег Windows (uk-UA…), название и есть ли его словарь в системе.</summary>
public sealed record SpellLanguage(string Tag, string Name, bool IsInstalled);

public interface ISpellCheckService
{
    /// <summary>Проверка включена в настройках и для выбранных языков есть словари Windows.</summary>
    bool IsActive { get; }

    IReadOnlyList<SpellLanguage> Languages { get; }

    /// <summary>Слова с ошибками: смещение и длина в <paramref name="text"/>.</summary>
    IReadOnlyList<(int Start, int Length)> Check(string text);

    IReadOnlyList<string> Suggest(string word);

    /// <summary>Добавить слово в словарь Windows — оно больше не подчёркивается нигде.</summary>
    void Add(string word);

    /// <summary>Не подчёркивать слово до перезапуска программы.</summary>
    void Ignore(string word);
}

/// <summary>
/// Проверка орфографии словарями Windows (Spell Checking API, Windows 8+): программа ничего не скачивает и не хранит.
/// Слово считается ошибкой, только если его не знает ни один выбранный словарь его алфавита — так украинский текст
/// с английскими названиями не пестрит подчёркиваниями. Переменные {…}, ссылки и почта не проверяются.
/// </summary>
public sealed class SpellCheckService : ISpellCheckService
{
    public static readonly (string Tag, string Name)[] KnownLanguages =
    [
        ("uk-UA", "Українська"),
        ("en-US", "English"),
        ("pl-PL", "Polski"),
    ];

    private const int MaxSuggestions = 7;
    private static readonly Guid FactoryClsid = new("7AB36653-1796-484B-BDFA-E74F1DB7C1DC");

    private readonly ISettingsService _settings;
    private readonly ILogService _log;
    private readonly Dictionary<string, ISpellChecker> _checkers = new(StringComparer.OrdinalIgnoreCase);
    private ISpellCheckerFactory? _factory;
    private bool _factoryFailed;

    public SpellCheckService(ISettingsService settings, ILogService log)
    {
        _settings = settings;
        _log = log;
    }

    public IReadOnlyList<SpellLanguage> Languages =>
        KnownLanguages.Select(l => new SpellLanguage(l.Tag, l.Name, IsInstalled(l.Tag))).ToList();

    public bool IsActive => _settings.Current.SpellCheckEnabled && ActiveCheckers().Count > 0;

    public IReadOnlyList<(int Start, int Length)> Check(string text)
    {
        var checkers = ActiveCheckers();
        if (checkers.Count == 0 || text.Length == 0) return [];

        try
        {
            // Кандидаты — всё, что подчеркнул хоть один словарь; затем каждое слово проверяют словари его алфавита.
            var candidates = new SortedDictionary<int, int>();
            foreach (var (_, checker) in checkers)
                foreach (var (start, length) in Errors(checker, text))
                    candidates.TryAdd(start, length);

            var ignored = SpellingText.IgnoredRanges(text);
            var result = new List<(int, int)>();
            foreach (var (start, length) in candidates)
            {
                if (ignored.Any(r => start < r.Start + r.Length && r.Start < start + length)) continue;
                var word = text.Substring(start, length);
                if (word.Any(char.IsDigit)) continue;
                var relevant = checkers.Where(c => SpellingText.SameScript(c.Tag, word)).ToList();
                if (relevant.Count == 0) continue;
                if (relevant.Any(c => IsCorrect(c.Checker, word))) continue;
                result.Add((start, length));
            }

            return result;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            _log.Warn("Spell check failed: " + ex.Message);
            return [];
        }
    }

    public IReadOnlyList<string> Suggest(string word)
    {
        var result = new List<string>();
        try
        {
            foreach (var (tag, checker) in ActiveCheckers())
            {
                if (!SpellingText.SameScript(tag, word)) continue;
                foreach (var s in Strings(checker.Suggest(word)))
                    if (!result.Contains(s, StringComparer.CurrentCulture)) result.Add(s);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            _log.Warn("Spelling suggestions failed: " + ex.Message);
        }

        return result.Take(MaxSuggestions).ToList();
    }

    public void Add(string word)
    {
        var target = ActiveCheckers().FirstOrDefault(c => SpellingText.SameScript(c.Tag, word));
        try
        {
            target.Checker?.Add(word);
        }
        catch (COMException ex)
        {
            _log.Warn("Adding word to dictionary failed: " + ex.Message);
        }
    }

    public void Ignore(string word)
    {
        foreach (var (_, checker) in ActiveCheckers())
        {
            try
            {
                checker.Ignore(word);
            }
            catch (COMException ex)
            {
                _log.Warn("Ignoring word failed: " + ex.Message);
            }
        }
    }

    private List<(string Tag, ISpellChecker Checker)> ActiveCheckers()
    {
        var result = new List<(string, ISpellChecker)>();
        if (!_settings.Current.SpellCheckEnabled) return result;
        foreach (var tag in _settings.Current.SpellCheckLanguageTags)
            if (GetChecker(tag) is { } checker) result.Add((tag, checker));
        return result;
    }

    private bool IsInstalled(string tag)
    {
        try
        {
            return Factory() is { } f && f.IsSupported(tag);
        }
        catch (COMException)
        {
            return false;
        }
    }

    private ISpellChecker? GetChecker(string tag)
    {
        if (_checkers.TryGetValue(tag, out var existing)) return existing;
        if (!IsInstalled(tag)) return null;
        try
        {
            var checker = Factory()!.CreateSpellChecker(tag);
            _checkers[tag] = checker;
            return checker;
        }
        catch (COMException ex)
        {
            _log.Warn($"Spell checker for {tag} is unavailable: {ex.Message}");
            return null;
        }
    }

    private ISpellCheckerFactory? Factory()
    {
        if (_factory is not null || _factoryFailed) return _factory;
        try
        {
            _factory = (ISpellCheckerFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(FactoryClsid, throwOnError: true)!)!;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or TypeLoadException)
        {
            _factoryFailed = true;
            _log.Warn("Windows spell checking is unavailable: " + ex.Message);
        }

        return _factory;
    }

    private static IEnumerable<(int Start, int Length)> Errors(ISpellChecker checker, string text)
    {
        var errors = checker.Check(text);
        try
        {
            while (errors.Next(out var error) == 0)
            {
                // CORRECTIVE_ACTION_DELETE — повтор слова («і і»); такие не подчёркиваем, остальное — ошибки написания.
                if (error.CorrectiveAction != 3) yield return ((int)error.StartIndex, (int)error.Length);
                Marshal.ReleaseComObject(error);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(errors);
        }
    }

    private static bool IsCorrect(ISpellChecker checker, string word)
    {
        var errors = checker.Check(word);
        try
        {
            if (errors.Next(out var error) != 0) return true;
            var correct = error.CorrectiveAction == 3;
            Marshal.ReleaseComObject(error);
            return correct;
        }
        finally
        {
            Marshal.ReleaseComObject(errors);
        }
    }

    private static List<string> Strings(IEnumString values)
    {
        var result = new List<string>();
        var buffer = new string[1];
        try
        {
            while (values.Next(1, buffer, IntPtr.Zero) == 0) result.Add(buffer[0]);
        }
        finally
        {
            Marshal.ReleaseComObject(values);
        }

        return result;
    }

    // ---------- Windows Spell Checking API (spellcheck.h) ----------

    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellCheckerFactory
    {
        IEnumString SupportedLanguages { get; }

        [return: MarshalAs(UnmanagedType.Bool)]
        bool IsSupported([MarshalAs(UnmanagedType.LPWStr)] string languageTag);

        ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
    }

    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellChecker
    {
        string LanguageTag { [return: MarshalAs(UnmanagedType.LPWStr)] get; }

        IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);

        IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);

        void Add([MarshalAs(UnmanagedType.LPWStr)] string word);

        void Ignore([MarshalAs(UnmanagedType.LPWStr)] string word);

        // Остальные методы интерфейса программе не нужны и не объявлены: вызываются только первые пять.
    }

    [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumSpellingError
    {
        /// <summary>S_OK — есть следующая ошибка, S_FALSE — ошибок больше нет.</summary>
        [PreserveSig]
        int Next(out ISpellingError value);
    }

    [ComImport, Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellingError
    {
        uint StartIndex { get; }

        uint Length { get; }

        int CorrectiveAction { get; }

        string Replacement { [return: MarshalAs(UnmanagedType.LPWStr)] get; }
    }
}
