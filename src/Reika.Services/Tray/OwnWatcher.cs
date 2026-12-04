// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Reika.Services.Tray.Handlers;
using Tmds.DBus.Protocol;

namespace Reika.Services.Tray;

/// <summary>
/// The StatusNotifierWatcher, when the host is it: the list of items, for
/// this host and any other. Runs on the connection's threads.
/// </summary>
sealed class OwnWatcher(DBusConnection connection, TrayHost host)
    : DBusHandler(connection, TrayHost.WatcherPath, false, handleOnCapturedContext: false), IStatusNotifierWatcherHandler
{
    readonly List<string> _registered = [];
    readonly AsyncLocal<string?> _sender = new();

    sealed class Properties(OwnWatcher watcher) : IStatusNotifierWatcherProperties
    {
        public string[] RegisteredStatusNotifierItems
        {
            get
            {
                lock (watcher._registered)
                    return [.. watcher._registered];
            }
        }

        public bool IsStatusNotifierHostRegistered => true;

        public int ProtocolVersion => 0;
    }

    protected override ValueTask InvokeAsync(DBusMethod method, MethodContext context)
    {
        _sender.Value = context.Request.SenderAsString;
        return base.InvokeAsync(method, context);
    }

    public ValueTask HandleGetPropertyAsync(IStatusNotifierWatcherHandler.GetPropertyContext context) => context.Handle(new Properties(this));

    public ValueTask HandleGetAllPropertiesAsync(IStatusNotifierWatcherHandler.GetAllPropertiesContext context) => context.Handle(new Properties(this));

    public ValueTask RegisterStatusNotifierItemAsync(string service)
    {
        // A bus name, or only an object path: then the caller's name is meant.
        var full = service.StartsWith('/') ? _sender.Value + service : service;
        if (!TrayHost.TryParse(full, out _, out _))
            return default;
        lock (_registered)
        {
            if (_registered.Contains(full))
                return default;
            _registered.Add(full);
        }
        StatusNotifierWatcherSignal.EmitStatusNotifierItemRegistered(Connection, TrayHost.WatcherPath, full);
        host.Registered(full);
        return default;
    }

    public ValueTask RegisterStatusNotifierHostAsync(string service)
    {
        StatusNotifierWatcherSignal.EmitStatusNotifierHostRegistered(Connection, TrayHost.WatcherPath);
        return default;
    }

    /// <summary>Items the host already has, when it becomes the watcher.</summary>
    public void Remember(IEnumerable<string> services)
    {
        lock (_registered)
            _registered.AddRange(services.Except(_registered));
    }

    public void Forget(string service)
    {
        lock (_registered)
        {
            if (!_registered.Remove(service))
                return;
        }
        StatusNotifierWatcherSignal.EmitStatusNotifierItemUnregistered(Connection, TrayHost.WatcherPath, service);
    }

    /// <summary>Every item of a program that left the bus.</summary>
    public void ForgetOwner(string busName)
    {
        List<string> gone;
        lock (_registered)
            gone = _registered.Where(s => TrayHost.TryParse(s, out var name, out _) && name == busName).ToList();
        foreach (var service in gone)
            Forget(service);
    }
}
