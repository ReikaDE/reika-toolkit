// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Tmds.DBus.Protocol;

namespace Reika.Services;

/// <summary>Writes a call's arguments.</summary>
delegate void WriteArguments(ref MessageWriter writer);

/// <summary>Calls to a system service that may have polkit ask for a password.</summary>
static class SystemCalls
{
    /// <summary>As long as somebody may take to type a password.</summary>
    public static readonly TimeSpan Typing = TimeSpan.FromMinutes(5);

    public const string DefaultAddress = "unix:path=/run/dbus/system_bus_socket";

    public const string Properties = "org.freedesktop.DBus.Properties";

    public static MessageBuffer Prepare(DBusConnection connection, string service, string path, string name, string member,
        string? signature = null, WriteArguments? write = null)
    {
        var writer = connection.GetMessageWriter();
        try
        {
            writer.WriteMethodCallHeader(service, path, name, member, signature, MessageFlags.AllowInteractiveAuthorization);
            write?.Invoke(ref writer);
            return writer.CreateMessage();
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>All properties of an object's interface.</summary>
    public static Task<CallResult<Dictionary<string, VariantValue>>> ReadAllAsync(DBusConnection connection, string service, string path, string name, TimeSpan limit) =>
        Calls.Run(() => connection.CallMethodAsync(
            Prepare(connection, service, path, Properties, "GetAll", "s", (ref MessageWriter w) => w.WriteString(name)),
            static (Message m, object? _) => m.GetBodyReader().ReadDictionaryOfStringToVariantValue(), null), limit);

    /// <summary>Errors that say that the user did not give the password, or may not.</summary>
    public static bool IsNotAllowed(string error) => error is "org.freedesktop.DBus.Error.AccessDenied"
        or "org.freedesktop.DBus.Error.InteractiveAuthorizationRequired" or "org.freedesktop.PolicyKit1.Error.NotAuthorized"
        or "org.freedesktop.Accounts.Error.PermissionDenied" or "net.reactivated.Fprint.Error.PermissionDenied";
}
