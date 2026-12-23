using ChatScripts.Core.Logging;

namespace ChatScripts.App.Services;

public enum NotificationKind
{
    Info,
    Success,
    Warning,
    Error,
}

public sealed record AppNotification(NotificationKind Kind, string Message, string? Title = null);

public interface INotificationService
{
    /// <summary>Главное окно активно — показать уведомление внутри окна (без модальных диалогов).</summary>
    event EventHandler<AppNotification>? InAppRequested;

    Func<bool>? IsMainWindowActive { get; set; }

    /// <summary>Показывает уведомление с учётом настроек. <paramref name="always"/> — служебные сообщения, которые нельзя отключить.</summary>
    void Notify(NotificationKind kind, string message, string? title = null, bool always = false);
}

/// <summary>
/// Неблокирующие уведомления: внутри окна, если оно активно, иначе — всплывающее сообщение значка в трее.
/// Повторяющиеся одинаковые сообщения подавляются.
/// </summary>
public sealed class NotificationService : INotificationService
{
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromSeconds(3);

    private readonly ISettingsService _settings;
    private readonly ITrayService _tray;
    private readonly ILogService _log;
    private string? _lastMessage;
    private DateTime _lastShownUtc;

    public NotificationService(ISettingsService settings, ITrayService tray, ILogService log)
    {
        _settings = settings;
        _tray = tray;
        _log = log;
    }

    public event EventHandler<AppNotification>? InAppRequested;

    public Func<bool>? IsMainWindowActive { get; set; }

    public void Notify(NotificationKind kind, string message, string? title = null, bool always = false)
    {
        if (!always)
        {
            var s = _settings.Current;
            if (kind == NotificationKind.Success && !s.NotifySuccess) return;
            if (kind is NotificationKind.Error or NotificationKind.Warning && !s.NotifyErrors) return;
        }

        var now = DateTime.UtcNow;
        if (message == _lastMessage && now - _lastShownUtc < DuplicateWindow) return;
        _lastMessage = message;
        _lastShownUtc = now;

        var notification = new AppNotification(kind, message, title);
        try
        {
            if (IsMainWindowActive?.Invoke() == true && InAppRequested is not null)
                InAppRequested.Invoke(this, notification);
            else
                _tray.ShowBalloon(notification);
        }
        catch (Exception ex)
        {
            _log.Error("Showing notification failed.", ex);
        }
    }
}
