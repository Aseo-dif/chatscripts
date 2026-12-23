using System.Globalization;
using System.Resources;
using System.Windows.Markup;

namespace ChatScripts.App.Localization;

/// <summary>
/// Доступ к строкам интерфейса. Нейтральный язык ресурсов — украинский (Strings.resx);
/// русский и английский добавляются файлами Strings.ru.resx и Strings.en.resx без изменения кода.
/// </summary>
public static class Loc
{
    private static readonly ResourceManager Resources = new("ChatScripts.App.Localization.Strings", typeof(Loc).Assembly);

    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("uk-UA");

    public static void SetLanguage(string language)
    {
        try
        {
            Culture = CultureInfo.GetCultureInfo(language);
        }
        catch (CultureNotFoundException)
        {
            Culture = CultureInfo.GetCultureInfo("uk-UA");
        }

        CultureInfo.DefaultThreadCurrentUICulture = Culture;
        CultureInfo.CurrentUICulture = Culture;
    }

    public static string Get(string key) => Resources.GetString(key, Culture) ?? $"[{key}]";

    public static string Format(string key, params object?[] args) => string.Format(Culture, Get(key), args);

    /// <summary>Форма множественного числа (украинский и русский): 1 шаблон, 2 шаблони, 5 шаблонів.</summary>
    public static string Plural(long n, string one, string few, string many)
    {
        var mod100 = Math.Abs(n) % 100;
        var mod10 = mod100 % 10;
        if (mod100 is >= 11 and <= 14) return many;
        return mod10 switch
        {
            1 => one,
            >= 2 and <= 4 => few,
            _ => many,
        };
    }

    /// <summary>Множественное число по ключам вида Key_One / Key_Few / Key_Many; в строке {0} — число.</summary>
    public static string PluralFormat(string key, long n) =>
        string.Format(Culture, Plural(n, Get(key + "_One"), Get(key + "_Few"), Get(key + "_Many")), n);
}

/// <summary>Разметка XAML: Text="{l:Loc Main_NewTemplate}".</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension : MarkupExtension
{
    public LocExtension() { }

    public LocExtension(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.Get(Key);
}
