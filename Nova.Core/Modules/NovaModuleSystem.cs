using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace Nova.Core.Modules;

public enum NovaModuleState
{
    Disabled,
    Enabled,
    DependencyMissing,
    Faulted,
}

/// <summary>
/// Declarative descriptor for a unified NOVA capability module.
/// Modules declare their required permissions and dependencies so disabling a module
/// halts background execution cleanly without bypassing central permission enforcement.
/// </summary>
public sealed record NovaModuleDescriptor(
    string Id,
    string Name,
    string Description,
    string Category,
    bool IsCore,
    bool DefaultEnabled,
    IReadOnlyList<string> RequiredPermissions,
    IReadOnlyList<string> Dependencies,
    string OriginEdition);

public sealed record NovaModuleSnapshot(
    string Id,
    string Name,
    string Description,
    string Category,
    bool IsCore,
    bool Enabled,
    NovaModuleState State,
    IReadOnlyList<string> RequiredPermissions,
    IReadOnlyList<string> Dependencies,
    string OriginEdition,
    string? LastError);

public interface INovaModule
{
    NovaModuleDescriptor Descriptor { get; }
    bool IsRunning { get; }
    void Start();
    void Stop();
}

/// <summary>
/// Lightweight delegate-backed module adapter so native services can plug into the
/// unified module registry without redundant boilerplate subclasses.
/// </summary>
public sealed class DelegateNovaModule : INovaModule
{
    private readonly Action? _onStart;
    private readonly Action? _onStop;

    public NovaModuleDescriptor Descriptor { get; }
    public bool IsRunning { get; private set; }

    public DelegateNovaModule(NovaModuleDescriptor descriptor, Action? onStart = null, Action? onStop = null)
    {
        Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
        _onStart = onStart;
        _onStop = onStop;
    }

    public void Start()
    {
        if (IsRunning) return;
        _onStart?.Invoke();
        IsRunning = true;
    }

    public void Stop()
    {
        if (!IsRunning) return;
        try
        {
            _onStop?.Invoke();
        }
        finally
        {
            IsRunning = false;
        }
    }
}

/// <summary>
/// Zero-dependency, thread-safe service container for unified NOVA composition.
/// Supports singleton instances and lazy factories with deterministic disposal.
/// </summary>
public sealed class NovaServiceContainer : IDisposable
{
    private readonly ConcurrentDictionary<Type, object> _singletons = new();
    private readonly ConcurrentDictionary<Type, Func<NovaServiceContainer, object>> _factories = new();
    private readonly object _resolveLock = new();
    private bool _disposed;

    public void RegisterSingleton<TService>(TService instance) where TService : class
    {
        if (instance is null) throw new ArgumentNullException(nameof(instance));
        ThrowIfDisposed();
        _singletons[typeof(TService)] = instance;
        _factories.TryRemove(typeof(TService), out _);
    }

    public void RegisterFactory<TService>(Func<NovaServiceContainer, TService> factory) where TService : class
    {
        if (factory is null) throw new ArgumentNullException(nameof(factory));
        ThrowIfDisposed();
        _factories[typeof(TService)] = c => factory(c);
        _singletons.TryRemove(typeof(TService), out _);
    }

    public bool IsRegistered<TService>() where TService : class =>
        _singletons.ContainsKey(typeof(TService)) || _factories.ContainsKey(typeof(TService));

    public bool TryResolve<TService>(out TService? service) where TService : class
    {
        service = null;
        if (_disposed) return false;

        if (_singletons.TryGetValue(typeof(TService), out var existing))
        {
            service = (TService)existing;
            return true;
        }

        if (_factories.TryGetValue(typeof(TService), out var factory))
        {
            lock (_resolveLock)
            {
                if (_singletons.TryGetValue(typeof(TService), out existing))
                {
                    service = (TService)existing;
                    return true;
                }
                var created = (TService)factory(this);
                _singletons[typeof(TService)] = created;
                service = created;
                return true;
            }
        }

        return false;
    }

    public TService Resolve<TService>() where TService : class
    {
        if (TryResolve<TService>(out var service) && service is not null)
        {
            return service;
        }
        throw new InvalidOperationException($"Service '{typeof(TService).FullName}' is not registered in NovaServiceContainer.");
    }

    public IReadOnlyCollection<Type> RegisteredTypes =>
        _singletons.Keys.Concat(_factories.Keys).Distinct().ToArray();

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(NovaServiceContainer));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var instance in _singletons.Values.Distinct())
        {
            if (instance is IDisposable disposable)
            {
                try { disposable.Dispose(); } catch { }
            }
        }
        _singletons.Clear();
        _factories.Clear();
    }
}

/// <summary>
/// Central registry controlling optional NOVA capability modules, dependency enforcement,
/// permission declarations, and lifecycle state. Disabled modules cannot run background loops
/// and never bypass central L1/L2/L3 permission checks.
/// </summary>
public sealed class NovaModuleRegistry : IDisposable
{
    private readonly object _sync = new();
    private readonly Dictionary<string, INovaModule> _modules = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _enabledFlags = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, NovaModuleState> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _errors = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _grantedPermissions = new(StringComparer.OrdinalIgnoreCase);

    public event Action<NovaModuleSnapshot>? ModuleStateChanged;
    public event Action<string, string, bool, string>? PermissionChecked;

    public static IReadOnlyList<NovaModuleDescriptor> CreateDefaultCatalog() =>
    [
        new("ai_orchestrator", "AI Orchestration", "Core reasoning, multi-provider routing, and response planning.", "Core", true, true, ["network.ai_provider"], [], "Shared Core"),
        new("permissions_vault", "Permissions & Privacy Vault", "Central L1/L2/L3 payload-hash approval gate and DPAPI credential vault.", "Core", true, true, ["security.dpapi"], [], "Shared Core"),
        new("voice", "Voice & Live Audio", "Gemini Live bidirectional audio and wake-word pipeline.", "Assistant", false, true, ["audio.microphone", "network.ai_provider"], ["ai_orchestrator"], "Both"),
        new("context_awareness", "Context Intelligence", "Active window metadata & ephemeral screen awareness under privacy mode.", "Intelligence", false, true, ["desktop.active_window"], ["permissions_vault"], "Both"),
        new("memory", "Memory & History", "Searchable approved memory, talk history, and verified activity log.", "Intelligence", false, true, ["storage.local_data"], ["permissions_vault"], "Both"),
        new("messaging", "Messaging Intelligence", "Contacts, confirmation-gated drafts, and reply assistance.", "Productivity", false, true, ["messaging.drafts"], ["ai_orchestrator", "permissions_vault"], "Both"),
        new("clipboard", "Clipboard Manager", "Local searchable clipboard history with sensitive-item guard.", "Utilities", false, true, ["desktop.clipboard"], [], "WindowsNotchPro"),
        new("file_shelf", "File Shelf", "Drag-and-drop staging shelf for quick file sharing.", "Utilities", false, true, ["storage.user_files"], [], "WindowsNotchPro"),
        new("media", "Media Controls", "WinRT SMTC session controls, metadata, and synced lyrics.", "Utilities", false, true, ["desktop.media_session"], [], "Both"),
        new("developer_intelligence", "Developer Intelligence", "Safe workspace checks, build awareness, and project insights.", "Productivity", false, true, ["storage.user_files"], ["ai_orchestrator"], "Both"),
        new("weather", "Weather & Ambient Scene", "Keyless GeoJS/Open-Meteo weather, sun/moon position, and ambient theme.", "Experience", false, true, ["network.weather_api"], [], "WindowsNotch"),
        new("writing_assistant", "Writing & Document Writer", "Inline typo fixes, tone rewrites, and safe OOXML .docx generation.", "Productivity", false, true, ["storage.user_files"], ["ai_orchestrator"], "WindowsNotch"),
        new("phone_link", "Android Companion Link", "LAN pairing (nova-companion-v2) with 5-attempt lockout and 25 MB limit.", "Connectivity", false, false, ["network.local_lan"], ["permissions_vault"], "WindowsNotch"),
        new("screen_watcher", "Ephemeral Screen Watcher", "User-authorized single-window watcher that never stores screenshots on disk.", "Intelligence", false, false, ["desktop.screen_capture"], ["context_awareness", "permissions_vault"], "WindowsNotch"),
    ];

    public void GrantPermission(string permission)
    {
        if (string.IsNullOrWhiteSpace(permission)) return;
        lock (_sync)
        {
            _grantedPermissions.Add(permission.Trim());
        }
    }

    public void RevokePermission(string permission)
    {
        if (string.IsNullOrWhiteSpace(permission)) return;
        lock (_sync)
        {
            _grantedPermissions.Remove(permission.Trim());
        }
    }

    public void ApplyGrantedPermissions(IEnumerable<string>? permissions)
    {
        if (permissions is null) return;
        lock (_sync)
        {
            foreach (var perm in permissions)
            {
                if (!string.IsNullOrWhiteSpace(perm))
                {
                    _grantedPermissions.Add(perm.Trim());
                }
            }
        }
    }

    public IReadOnlyList<string> ExportGrantedPermissions()
    {
        lock (_sync)
        {
            return _grantedPermissions.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    public void Register(INovaModule module, bool? savedEnabledState = null)
    {
        if (module is null) throw new ArgumentNullException(nameof(module));
        var desc = module.Descriptor;
        if (string.IsNullOrWhiteSpace(desc.Id))
        {
            throw new ArgumentException("Module descriptor Id is required.", nameof(module));
        }

        lock (_sync)
        {
            _modules[desc.Id] = module;
            bool enabled = desc.IsCore || (savedEnabledState ?? desc.DefaultEnabled);
            _enabledFlags[desc.Id] = enabled;
            _states[desc.Id] = NovaModuleState.Disabled;
            _errors[desc.Id] = null;
        }
    }

    public void ApplySavedStates(IReadOnlyDictionary<string, bool>? savedStates)
    {
        if (savedStates is null) return;
        lock (_sync)
        {
            foreach (var (id, enabled) in savedStates)
            {
                if (_modules.TryGetValue(id, out var mod))
                {
                    _enabledFlags[id] = mod.Descriptor.IsCore || enabled;
                }
            }
        }
    }

    public Dictionary<string, bool> ExportEnabledStates()
    {
        lock (_sync)
        {
            return new Dictionary<string, bool>(_enabledFlags, StringComparer.OrdinalIgnoreCase);
        }
    }

    public void StartEnabledModules()
    {
        List<string> orderedIds;
        lock (_sync)
        {
            orderedIds = TopologicalOrderLocked();
        }

        foreach (var id in orderedIds)
        {
            bool shouldStart;
            lock (_sync)
            {
                shouldStart = _enabledFlags.TryGetValue(id, out var flag) && flag;
            }
            if (shouldStart)
            {
                EnableModule(id);
            }
            else
            {
                DisableModule(id);
            }
        }
    }

    public (bool Success, string Message) EnableModule(string id)
    {
        NovaModuleSnapshot? snapshot = null;
        lock (_sync)
        {
            if (!_modules.TryGetValue(id, out var module))
            {
                return (false, $"Module '{id}' is not registered.");
            }

            foreach (var dep in module.Descriptor.Dependencies)
            {
                bool depEnabled = _enabledFlags.TryGetValue(dep, out var flag) && flag;
                bool depRunning = _states.TryGetValue(dep, out var st) && st == NovaModuleState.Enabled;
                if (!depEnabled || !depRunning)
                {
                    _enabledFlags[id] = module.Descriptor.IsCore;
                    _states[id] = NovaModuleState.DependencyMissing;
                    _errors[id] = $"Requires enabled module '{dep}'.";
                    snapshot = BuildSnapshotLocked(module);
                    break;
                }
            }

            if (snapshot is not null)
            {
                // Notify outside lock below
            }
            else
            {
                try
                {
                    module.Start();
                    _enabledFlags[id] = true;
                    _states[id] = NovaModuleState.Enabled;
                    _errors[id] = null;
                    snapshot = BuildSnapshotLocked(module);
                }
                catch (Exception ex)
                {
                    _enabledFlags[id] = false;
                    _states[id] = NovaModuleState.Faulted;
                    _errors[id] = ex.Message;
                    snapshot = BuildSnapshotLocked(module);
                }
            }
        }

        if (snapshot is not null) ModuleStateChanged?.Invoke(snapshot);
        return snapshot?.State == NovaModuleState.Enabled
            ? (true, $"Enabled {snapshot.Name}.")
            : (false, snapshot?.LastError ?? $"Could not enable '{id}'.");
    }

    public (bool Success, string Message) DisableModule(string id)
    {
        NovaModuleSnapshot? snapshot = null;
        lock (_sync)
        {
            if (!_modules.TryGetValue(id, out var module))
            {
                return (false, $"Module '{id}' is not registered.");
            }

            if (module.Descriptor.IsCore)
            {
                return (false, $"{module.Descriptor.Name} is a core module and cannot be disabled.");
            }

            var activeDependents = _modules.Values
                .Where(m =>
                    !string.Equals(m.Descriptor.Id, id, StringComparison.OrdinalIgnoreCase) &&
                    _states.TryGetValue(m.Descriptor.Id, out var st) &&
                    st == NovaModuleState.Enabled &&
                    m.Descriptor.Dependencies.Any(d => string.Equals(d, id, StringComparison.OrdinalIgnoreCase)))
                .Select(m => m.Descriptor.Id)
                .ToList();

            if (activeDependents.Count > 0)
            {
                return (false, $"Disable dependent module(s) first: {string.Join(", ", activeDependents)}.");
            }

            try
            {
                module.Stop();
            }
            catch
            {
                // Ensure module transitions cleanly to Disabled so background work stays halted
            }

            _enabledFlags[id] = false;
            _states[id] = NovaModuleState.Disabled;
            _errors[id] = null;
            snapshot = BuildSnapshotLocked(module);
        }

        ModuleStateChanged?.Invoke(snapshot);
        return (true, $"Disabled {snapshot.Name}.");
    }

    public bool IsModuleEnabled(string id)
    {
        lock (_sync)
        {
            return _states.TryGetValue(id, out var st) && st == NovaModuleState.Enabled;
        }
    }

    public bool HasRequiredPermission(string moduleId, string permission)
    {
        bool allowed;
        string reason;
        lock (_sync)
        {
            if (!_states.TryGetValue(moduleId, out var st) || st != NovaModuleState.Enabled)
            {
                allowed = false;
                reason = "module_disabled";
            }
            else if (!_modules.TryGetValue(moduleId, out var module))
            {
                allowed = false;
                reason = "module_not_registered";
            }
            else
            {
                bool declared = module.Descriptor.RequiredPermissions.Any(p =>
                    string.Equals(p, permission, StringComparison.OrdinalIgnoreCase));
                if (!declared)
                {
                    allowed = false;
                    reason = "permission_not_declared";
                }
                else if (_grantedPermissions.Contains(permission))
                {
                    allowed = true;
                    reason = "permission_granted";
                }
                else
                {
                    allowed = false;
                    reason = "permission_not_granted";
                }
            }
        }

        PermissionChecked?.Invoke(moduleId, permission, allowed, reason);
        return allowed;
    }

    public bool HasAllRequiredPermissions(string moduleId)
    {
        string[] required;
        lock (_sync)
        {
            if (!_states.TryGetValue(moduleId, out var st) || st != NovaModuleState.Enabled) return false;
            if (!_modules.TryGetValue(moduleId, out var module)) return false;
            required = module.Descriptor.RequiredPermissions.ToArray();
        }

        foreach (var perm in required)
        {
            if (!HasRequiredPermission(moduleId, perm)) return false;
        }
        return true;
    }

    public IReadOnlyList<NovaModuleSnapshot> GetSnapshots()
    {
        lock (_sync)
        {
            return _modules.Values
                .OrderByDescending(m => m.Descriptor.IsCore)
                .ThenBy(m => m.Descriptor.Category, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.Descriptor.Name, StringComparer.OrdinalIgnoreCase)
                .Select(BuildSnapshotLocked)
                .ToList();
        }
    }

    public void StopAll()
    {
        List<INovaModule> ordered;
        lock (_sync)
        {
            ordered = TopologicalOrderLocked()
                .AsEnumerable()
                .Reverse()
                .Select(id => _modules[id])
                .ToList();
        }

        foreach (var module in ordered)
        {
            try { module.Stop(); } catch { }
            lock (_sync)
            {
                _states[module.Descriptor.Id] = NovaModuleState.Disabled;
            }
        }
    }

    private NovaModuleSnapshot BuildSnapshotLocked(INovaModule module)
    {
        var id = module.Descriptor.Id;
        return new NovaModuleSnapshot(
            id,
            module.Descriptor.Name,
            module.Descriptor.Description,
            module.Descriptor.Category,
            module.Descriptor.IsCore,
            _enabledFlags.TryGetValue(id, out var en) && en,
            _states.TryGetValue(id, out var st) ? st : NovaModuleState.Disabled,
            module.Descriptor.RequiredPermissions,
            module.Descriptor.Dependencies,
            module.Descriptor.OriginEdition,
            _errors.TryGetValue(id, out var err) ? err : null);
    }

    private List<string> TopologicalOrderLocked()
    {
        var result = new List<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Visit(string id)
        {
            if (visited.Contains(id) || visiting.Contains(id)) return;
            if (!_modules.TryGetValue(id, out var module)) return;
            visiting.Add(id);
            foreach (var dep in module.Descriptor.Dependencies)
            {
                Visit(dep);
            }
            visiting.Remove(id);
            visited.Add(id);
            result.Add(id);
        }

        foreach (var id in _modules.Keys)
        {
            Visit(id);
        }
        return result;
    }

    public void Dispose() => StopAll();
}
