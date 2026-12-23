using ChatScripts.App.Native;
using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.Logging;

namespace ChatScripts.App.Services;

public enum BindingState
{
    /// <summary>Сочетание зарегистрировано в Windows и работает.</summary>
    Registered,

    /// <summary>Windows отказала в регистрации (занято другой программой или зарезервировано).</summary>
    Failed,

    /// <summary>Горячие клавиши приостановлены пользователем или на время записи сочетания.</summary>
    Paused,
}

public sealed record BindingStatus(HotkeyGesture Gesture, BindingState State, int ErrorCode);

public sealed record RebindResult(bool Success, int ErrorCode, BindingState? NewState)
{
    public static RebindResult Ok(BindingState? state) => new(true, 0, state);
    public static RebindResult Fail(int error) => new(false, error, null);
}

public enum ProbeResult
{
    Available,
    TakenByOtherApp,
    TakenByThisApp,
    Failed,
}

public interface IHotkeyManager : IDisposable
{
    bool IsActive { get; }
    bool IsSuspended { get; }
    event EventHandler<Guid>? Pressed;
    event EventHandler? StatusChanged;
    void SetActive(bool active);
    IDisposable Suspend();
    void SyncAll(IReadOnlyDictionary<Guid, HotkeyGesture> desired);
    RebindResult Rebind(Guid key, HotkeyGesture? gesture);
    (ProbeResult Result, Guid? Owner, int ErrorCode) Probe(HotkeyGesture gesture, Guid? ignoreKey = null);
    BindingStatus? GetStatus(Guid key);
    int RetryFailed();
}

/// <summary>
/// Связывает ключи (шаблоны, палитра) с зарегистрированными в ОС сочетаниями.
/// Гарантирует безопасную перерегистрацию: новое сочетание регистрируется до освобождения старого,
/// при неудаче старое продолжает работать.
/// </summary>
public sealed class HotkeyManager : IHotkeyManager
{
    private sealed class Binding(HotkeyGesture gesture)
    {
        public HotkeyGesture Gesture { get; set; } = gesture;
        public int NativeId { get; set; }
        public BindingState State { get; set; } = BindingState.Paused;
        public int ErrorCode { get; set; }
    }

    private readonly IHotkeyService _native;
    private readonly ILogService _log;
    private readonly Dictionary<Guid, Binding> _bindings = [];
    private readonly Dictionary<int, Guid> _byNativeId = [];
    private int _suspendCount;
    private bool _active;
    private bool _disposed;

    public HotkeyManager(IHotkeyService native, ILogService log)
    {
        _native = native;
        _log = log;
        _native.HotkeyPressed += OnNativePressed;
    }

    public bool IsActive => _active;

    public bool IsSuspended => _suspendCount > 0;

    private bool ShouldBeRegistered => _active && _suspendCount == 0 && !_disposed;

    public event EventHandler<Guid>? Pressed;

    public event EventHandler? StatusChanged;

    public void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        ApplyRegistrationState();
        _log.Info(active ? "Hotkeys activated." : "Hotkeys paused.");
    }

    public IDisposable Suspend()
    {
        _suspendCount++;
        if (_suspendCount == 1) ApplyRegistrationState();
        return new SuspendToken(this);
    }

    private void Resume()
    {
        if (_suspendCount == 0) return;
        _suspendCount--;
        if (_suspendCount == 0) ApplyRegistrationState();
    }

    public void SyncAll(IReadOnlyDictionary<Guid, HotkeyGesture> desired)
    {
        foreach (var key in _bindings.Keys.ToList())
        {
            if (!desired.TryGetValue(key, out var gesture) || gesture != _bindings[key].Gesture)
                Remove(key);
        }

        foreach (var (key, gesture) in desired)
        {
            if (_bindings.ContainsKey(key)) continue;
            var binding = new Binding(gesture);
            _bindings[key] = binding;
            if (ShouldBeRegistered) TryRegister(key, binding);
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    public RebindResult Rebind(Guid key, HotkeyGesture? gesture)
    {
        _bindings.TryGetValue(key, out var old);

        if (gesture is null)
        {
            if (old is not null)
            {
                Remove(key);
                StatusChanged?.Invoke(this, EventArgs.Empty);
            }

            return RebindResult.Ok(null);
        }

        if (old is not null && old.Gesture == gesture.Value)
        {
            if (ShouldBeRegistered && old.State == BindingState.Failed)
            {
                TryRegister(key, old);
                StatusChanged?.Invoke(this, EventArgs.Empty);
            }

            return RebindResult.Ok(old.State);
        }

        if (!ShouldBeRegistered)
        {
            // Пока горячие клавиши выключены, проверяем доступность пробной регистрацией.
            var probe = _native.Register(gesture.Value);
            if (!probe.Success) return RebindResult.Fail(probe.ErrorCode);
            _native.Unregister(probe.Id);

            if (old is not null) Remove(key);
            _bindings[key] = new Binding(gesture.Value) { State = BindingState.Paused };
            StatusChanged?.Invoke(this, EventArgs.Empty);
            return RebindResult.Ok(BindingState.Paused);
        }

        // Сначала регистрируем новое сочетание, и только потом освобождаем старое.
        var registration = _native.Register(gesture.Value);
        if (!registration.Success)
        {
            _log.Warn($"Rebind failed, previous binding kept. Error {registration.ErrorCode}.");
            return RebindResult.Fail(registration.ErrorCode);
        }

        if (old is not null) Remove(key);
        var binding = new Binding(gesture.Value) { NativeId = registration.Id, State = BindingState.Registered };
        _bindings[key] = binding;
        _byNativeId[registration.Id] = key;
        StatusChanged?.Invoke(this, EventArgs.Empty);
        return RebindResult.Ok(BindingState.Registered);
    }

    public (ProbeResult Result, Guid? Owner, int ErrorCode) Probe(HotkeyGesture gesture, Guid? ignoreKey = null)
    {
        foreach (var (key, binding) in _bindings)
        {
            if (key == ignoreKey) continue;
            if (binding.Gesture == gesture && binding.State == BindingState.Registered)
                return (ProbeResult.TakenByThisApp, key, 0);
        }

        // Если сочетание сейчас зарегистрировано на ignoreKey, оно наше и доступно.
        if (ignoreKey is { } ik && _bindings.TryGetValue(ik, out var own) && own.Gesture == gesture && own.State == BindingState.Registered)
            return (ProbeResult.Available, null, 0);

        var registration = _native.Register(gesture);
        if (!registration.Success)
        {
            return registration.ErrorCode == NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED
                ? (ProbeResult.TakenByOtherApp, null, registration.ErrorCode)
                : (ProbeResult.Failed, null, registration.ErrorCode);
        }

        _native.Unregister(registration.Id);
        return (ProbeResult.Available, null, 0);
    }

    public BindingStatus? GetStatus(Guid key) =>
        _bindings.TryGetValue(key, out var b) ? new BindingStatus(b.Gesture, b.State, b.ErrorCode) : null;

    public int RetryFailed()
    {
        if (!ShouldBeRegistered) return 0;
        var recovered = 0;
        foreach (var (key, binding) in _bindings)
        {
            if (binding.State != BindingState.Failed) continue;
            if (TryRegister(key, binding)) recovered++;
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
        return recovered;
    }

    private void ApplyRegistrationState()
    {
        if (ShouldBeRegistered)
        {
            foreach (var (key, binding) in _bindings)
            {
                if (binding.State != BindingState.Registered) TryRegister(key, binding);
            }
        }
        else
        {
            foreach (var binding in _bindings.Values)
            {
                UnregisterNative(binding);
                binding.State = BindingState.Paused;
                binding.ErrorCode = 0;
            }
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool TryRegister(Guid key, Binding binding)
    {
        var result = _native.Register(binding.Gesture);
        if (result.Success)
        {
            binding.NativeId = result.Id;
            binding.State = BindingState.Registered;
            binding.ErrorCode = 0;
            _byNativeId[result.Id] = key;
            return true;
        }

        binding.NativeId = 0;
        binding.State = BindingState.Failed;
        binding.ErrorCode = result.ErrorCode;
        _log.Warn($"Hotkey registration failed with error {result.ErrorCode}.");
        return false;
    }

    private void Remove(Guid key)
    {
        if (!_bindings.Remove(key, out var binding)) return;
        UnregisterNative(binding);
    }

    private void UnregisterNative(Binding binding)
    {
        if (binding.NativeId == 0) return;
        _byNativeId.Remove(binding.NativeId);
        _native.Unregister(binding.NativeId);
        binding.NativeId = 0;
    }

    private void OnNativePressed(object? sender, HotkeyPressedEventArgs e)
    {
        if (!ShouldBeRegistered) return;
        if (_byNativeId.TryGetValue(e.Id, out var key))
            Pressed?.Invoke(this, key);
    }

    public void Dispose()
    {
        if (_disposed) return;
        foreach (var binding in _bindings.Values)
            UnregisterNative(binding);
        _bindings.Clear();
        _native.HotkeyPressed -= OnNativePressed;
        _disposed = true;
    }

    private sealed class SuspendToken(HotkeyManager owner) : IDisposable
    {
        private HotkeyManager? _owner = owner;

        public void Dispose()
        {
            _owner?.Resume();
            _owner = null;
        }
    }
}
