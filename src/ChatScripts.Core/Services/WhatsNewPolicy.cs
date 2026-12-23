namespace ChatScripts.Core.Services;

/// <summary>Когда показывать окно «Що нового»: один раз после обновления, но не при первом запуске программы.</summary>
public static class WhatsNewPolicy
{
    /// <param name="lastSeen">Версия при прошлом запуске; null — версии до 1.3.0 её не запоминали.</param>
    /// <param name="freshDatabase">База создана только что — это новая установка, а не обновление.</param>
    public static bool ShouldShow(string? lastSeen, string current, bool freshDatabase)
    {
        if (freshDatabase || !Version.TryParse(current, out var now)) return false;
        if (lastSeen is null) return true;
        return !Version.TryParse(lastSeen, out var before) || now > before;
    }

    /// <summary>Ключ текста в ресурсах: WhatsNew_1_3_0.</summary>
    public static string NotesKey(string version) => "WhatsNew_" + version.Replace('.', '_');
}
