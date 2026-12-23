using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using ChatScripts.App.Native;
using ChatScripts.Core.Formatting;
using ChatScripts.Core.Logging;

namespace ChatScripts.App.Services;

/// <summary>Снимок буфера обмена в памяти процесса. Никогда не пишется на диск и в логи.</summary>
public sealed class ClipboardSnapshot
{
    internal sealed record Entry(uint Format, byte[] Data, bool IsEnhMetafile);

    internal ClipboardSnapshot(IReadOnlyList<Entry> entries, int skippedFormats)
    {
        Entries = entries;
        SkippedFormats = skippedFormats;
    }

    internal IReadOnlyList<Entry> Entries { get; }

    /// <summary>Сколько форматов не удалось сохранить (приватные дескрипторы, ошибки чтения).</summary>
    public int SkippedFormats { get; }

    /// <summary>Источник (например, менеджер паролей) запретил мониторам буфера обрабатывать эти данные.</summary>
    public bool ExcludedFromMonitoring { get; init; }

    public bool IsEmpty => Entries.Count == 0;

    public long TotalBytes => Entries.Sum(e => (long)e.Data.Length);
}

public enum SnapshotStatus
{
    Ok,
    Busy,
    TooLarge,
    Failed,
}

public interface IClipboardService
{
    uint SequenceNumber { get; }
    Task<(SnapshotStatus Status, ClipboardSnapshot? Snapshot)> TrySnapshotAsync();
    /// <summary>Кладёт текст шаблона; <paramref name="htmlFragment"/> — тот же текст с оформлением (или null).</summary>
    Task<bool> TrySetTextAsync(string text, string? htmlFragment = null);
    Task<bool> TryRestoreAsync(ClipboardSnapshot snapshot);
}

/// <summary>
/// Работа с буфером обмена через Win32 (OpenClipboard/GetClipboardData/SetClipboardData).
/// Сохраняет все форматы, которые можно корректно скопировать как данные HGLOBAL, и EMF.
/// Форматы с приватными дескрипторами (CF_BITMAP, палитры, GDI-объекты, owner-display) не копируются —
/// для изображений Windows сама синтезирует CF_BITMAP из сохранённого CF_DIB/CF_DIBV5.
/// Все операции выполняются в отдельном STA-потоке: если программа-владелец буфера долго
/// отрисовывает отложенный формат (GetClipboardData ждёт её), интерфейс приложения не зависает.
/// </summary>
public sealed class ClipboardService : IClipboardService, IDisposable
{
    public const long MaxSnapshotBytes = 256L * 1024 * 1024;
    private const int OpenAttempts = 12;

    private static readonly int[] RetryDelaysMs = [5, 10, 15, 20, 30, 40, 50, 60, 80, 100, 120];

    private readonly Dispatcher _worker;
    private readonly ILogService _log;
    private readonly uint _cfExcludeMonitoring;
    private readonly uint _cfCanIncludeInHistory;
    private readonly uint _cfCanUploadToCloud;
    private readonly uint _cfHtml;
    private readonly HashSet<uint> _neverCopy;
    private MessageWindow? _owner;

    public ClipboardService(ILogService log)
    {
        _log = log;
        Dispatcher? worker = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            worker = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(worker));
            _owner = new MessageWindow();
            ready.Set();
            Dispatcher.Run();
            _owner.Dispose();
        })
        {
            IsBackground = true,
            Name = "ChatScripts.Clipboard",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        _worker = worker!;

        _cfExcludeMonitoring = NativeMethods.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
        _cfCanIncludeInHistory = NativeMethods.RegisterClipboardFormat("CanIncludeInClipboardHistory");
        _cfCanUploadToCloud = NativeMethods.RegisterClipboardFormat("CanUploadToCloudClipboard");
        _cfHtml = NativeMethods.RegisterClipboardFormat("HTML Format");
        _neverCopy =
        [
            _cfExcludeMonitoring,
            _cfCanIncludeInHistory,
            _cfCanUploadToCloud,
            // Данные OLE привязаны к процессу-источнику; их восстановление запутало бы OleGetClipboard.
            NativeMethods.RegisterClipboardFormat("Ole Private Data"),
        ];
    }

    public uint SequenceNumber => NativeMethods.GetClipboardSequenceNumber();

    public Task<(SnapshotStatus Status, ClipboardSnapshot? Snapshot)> TrySnapshotAsync() => OnWorker(SnapshotCoreAsync);

    public Task<bool> TrySetTextAsync(string text, string? htmlFragment = null) => OnWorker(() => SetTextCoreAsync(text, htmlFragment));

    public Task<bool> TryRestoreAsync(ClipboardSnapshot snapshot) => OnWorker(() => RestoreCoreAsync(snapshot));

    public void Dispose() => _worker.InvokeShutdown();

    private Task<T> OnWorker<T>(Func<Task<T>> work) => _worker.InvokeAsync(work).Task.Unwrap();

    private async Task<(SnapshotStatus Status, ClipboardSnapshot? Snapshot)> SnapshotCoreAsync()
    {
        if (!await OpenAsync()) return (SnapshotStatus.Busy, null);
        try
        {
            var formats = new List<uint>();
            uint format = 0;
            while ((format = NativeMethods.EnumClipboardFormats(format)) != 0)
                formats.Add(format);

            var hasUnicode = formats.Contains(NativeMethods.CF_UNICODETEXT);
            var entries = new List<ClipboardSnapshot.Entry>();
            var skipped = 0;
            long total = 0;

            foreach (var f in formats)
            {
                if (!ShouldCopy(f, hasUnicode)) continue;

                byte[]? data;
                var tooLarge = false;
                var isEmf = f == NativeMethods.CF_ENHMETAFILE;
                try
                {
                    data = isEmf ? ReadEnhMetafile(out tooLarge) : ReadHGlobal(f, out tooLarge);
                }
                catch (Exception ex)
                {
                    _log.Warn($"Clipboard format {f} could not be read: {ex.GetType().Name}");
                    data = null;
                }

                if (tooLarge) return (SnapshotStatus.TooLarge, null);
                if (data is null)
                {
                    skipped++;
                    continue;
                }

                total += data.Length;
                if (total > MaxSnapshotBytes) return (SnapshotStatus.TooLarge, null);
                entries.Add(new ClipboardSnapshot.Entry(f, data, isEmf));
            }

            return (SnapshotStatus.Ok, new ClipboardSnapshot(entries, skipped)
            {
                ExcludedFromMonitoring = formats.Contains(_cfExcludeMonitoring),
            });
        }
        catch (Exception ex)
        {
            _log.Error("Clipboard snapshot failed.", ex);
            return (SnapshotStatus.Failed, null);
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    private async Task<bool> SetTextCoreAsync(string text, string? htmlFragment)
    {
        if (!await OpenAsync()) return false;
        try
        {
            if (!NativeMethods.EmptyClipboard()) return false;
            var bytes = Encoding.Unicode.GetBytes(text + "\0");
            if (!SetHGlobal(NativeMethods.CF_UNICODETEXT, bytes)) return false;

            // Оформленный вариант берут поля с оформлением (веб-чаты, CRM), простые поля — обычный текст выше.
            if (htmlFragment is not null
                && !SetHGlobal(_cfHtml, Encoding.UTF8.GetBytes(TemplateHtml.ToClipboardFormat(htmlFragment) + "\0")))
                _log.Warn("HTML clipboard format could not be set; plain text only.");

            // Текст шаблона не должен попадать в журнал буфера обмена (Win+V) и облачную синхронизацию.
            SetHGlobal(_cfExcludeMonitoring, BitConverter.GetBytes(0));
            SetHGlobal(_cfCanIncludeInHistory, BitConverter.GetBytes(0));
            SetHGlobal(_cfCanUploadToCloud, BitConverter.GetBytes(0));
            return true;
        }
        catch (Exception ex)
        {
            _log.Error("Setting clipboard text failed.", ex);
            return false;
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    private async Task<bool> RestoreCoreAsync(ClipboardSnapshot snapshot)
    {
        if (!await OpenAsync()) return false;
        try
        {
            if (!NativeMethods.EmptyClipboard()) return false;
            var allOk = true;
            foreach (var entry in snapshot.Entries)
            {
                var ok = entry.IsEnhMetafile ? SetEnhMetafile(entry.Data) : SetHGlobal(entry.Format, entry.Data);
                allOk &= ok;
            }

            // Исходное содержимое уже прошло через журнал Win+V и облако, если источник это разрешал, — не отправляем его повторно.
            // Метку «не обрабатывать мониторами» возвращаем, иначе скопированный пароль попал бы в менеджеры буфера.
            if (!snapshot.IsEmpty)
            {
                if (snapshot.ExcludedFromMonitoring)
                    SetHGlobal(_cfExcludeMonitoring, BitConverter.GetBytes(0));
                SetHGlobal(_cfCanIncludeInHistory, BitConverter.GetBytes(0));
                SetHGlobal(_cfCanUploadToCloud, BitConverter.GetBytes(0));
            }

            return allOk;
        }
        catch (Exception ex)
        {
            _log.Error("Clipboard restore failed.", ex);
            return false;
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    private bool ShouldCopy(uint format, bool hasUnicode)
    {
        if (_neverCopy.Contains(format)) return false;
        if (format is NativeMethods.CF_BITMAP or NativeMethods.CF_METAFILEPICT or NativeMethods.CF_PALETTE
            or NativeMethods.CF_OWNERDISPLAY or NativeMethods.CF_DSPBITMAP or NativeMethods.CF_DSPMETAFILEPICT
            or NativeMethods.CF_DSPENHMETAFILE)
            return false;
        if (format is >= NativeMethods.CF_PRIVATEFIRST and <= NativeMethods.CF_PRIVATELAST) return false;
        if (format is >= NativeMethods.CF_GDIOBJFIRST and <= NativeMethods.CF_GDIOBJLAST) return false;

        // CF_TEXT и CF_OEMTEXT Windows синтезирует из CF_UNICODETEXT (с учётом CF_LOCALE).
        if (hasUnicode && format is NativeMethods.CF_TEXT or NativeMethods.CF_OEMTEXT) return false;
        return true;
    }

    private static byte[]? ReadHGlobal(uint format, out bool tooLarge)
    {
        tooLarge = false;
        var handle = NativeMethods.GetClipboardData(format);
        if (handle == IntPtr.Zero) return null;
        var size = (long)NativeMethods.GlobalSize(handle).ToUInt64();
        tooLarge = size > MaxSnapshotBytes;
        if (size <= 0 || tooLarge) return null;
        var ptr = NativeMethods.GlobalLock(handle);
        if (ptr == IntPtr.Zero) return null;
        try
        {
            var data = GC.AllocateUninitializedArray<byte>((int)size);
            Marshal.Copy(ptr, data, 0, (int)size);
            return data;
        }
        finally
        {
            NativeMethods.GlobalUnlock(handle);
        }
    }

    private static byte[]? ReadEnhMetafile(out bool tooLarge)
    {
        tooLarge = false;
        var handle = NativeMethods.GetClipboardData(NativeMethods.CF_ENHMETAFILE);
        if (handle == IntPtr.Zero) return null;
        var size = NativeMethods.GetEnhMetaFileBits(handle, 0, null);
        tooLarge = size > MaxSnapshotBytes;
        if (size == 0 || tooLarge) return null;
        var data = new byte[size];
        return NativeMethods.GetEnhMetaFileBits(handle, size, data) == size ? data : null;
    }

    private static bool SetHGlobal(uint format, byte[] data)
    {
        var handle = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, (UIntPtr)Math.Max(1, data.Length));
        if (handle == IntPtr.Zero) return false;
        var ptr = NativeMethods.GlobalLock(handle);
        if (ptr == IntPtr.Zero)
        {
            NativeMethods.GlobalFree(handle);
            return false;
        }

        try
        {
            Marshal.Copy(data, 0, ptr, data.Length);
        }
        finally
        {
            NativeMethods.GlobalUnlock(handle);
        }

        // После успешного SetClipboardData памятью владеет система.
        if (NativeMethods.SetClipboardData(format, handle) != IntPtr.Zero) return true;
        NativeMethods.GlobalFree(handle);
        return false;
    }

    private static bool SetEnhMetafile(byte[] data)
    {
        var handle = NativeMethods.SetEnhMetaFileBits((uint)data.Length, data);
        if (handle == IntPtr.Zero) return false;
        if (NativeMethods.SetClipboardData(NativeMethods.CF_ENHMETAFILE, handle) != IntPtr.Zero) return true;
        NativeMethods.DeleteEnhMetaFile(handle);
        return false;
    }

    /// <summary>Буфер может быть временно занят другим процессом — ограниченное число попыток с паузами.</summary>
    private async Task<bool> OpenAsync()
    {
        for (var attempt = 0; attempt < OpenAttempts; attempt++)
        {
            if (NativeMethods.OpenClipboard(_owner!.Handle)) return true;
            if (attempt < RetryDelaysMs.Length)
                await Task.Delay(RetryDelaysMs[attempt]);
        }

        _log.Warn("Clipboard is busy (OpenClipboard failed after retries).");
        return false;
    }
}
