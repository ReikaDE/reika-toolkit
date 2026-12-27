// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Globalization;
using Tmds.DBus.Protocol;

namespace Reika.Services.Bluetooth;

/// <summary>A question of BlueZ's to the pairing agent. It waits until <see cref="Reply"/>.</summary>
sealed class AgentCall(MethodContext context, string member, string device, string code, int typed)
{
    MethodContext? _context = context;

    public string Member { get; } = member;

    public string Device { get; } = device;

    public string Code { get; } = code;

    public int Typed { get; } = typed;

    /// <summary>Yes, or no. Only the first answer counts.</summary>
    public void Reply(bool yes)
    {
        if (Interlocked.Exchange(ref _context, null) is not { } context)
            return;
        using (context)
        {
            try
            {
                if (!yes)
                {
                    context.ReplyError(BluetoothObjects.Name + ".Error.Rejected", "Rejected");
                    return;
                }
                using var writer = context.CreateReplyWriter(null);
                context.Reply(writer.CreateMessage());
            }
            catch (Exception)
            {
                // The bus is gone, and the question with it.
            }
        }
    }
}

/// <summary>
/// The object BlueZ asks while pairing (<c>org.bluez.Agent1</c>). It takes
/// questions from BlueZ only, and passes them on from the bus's thread.
/// </summary>
sealed class PairingAgent(Func<string?> bluez, Action<AgentCall> asked) : IPathMethodHandler
{
    public const string ObjectPath = "/org/reika/Bluetooth/Agent";

    /// <summary>
    /// It shows codes and compares them, but none can be typed here: old
    /// devices with a PIN of their own are not supported.
    /// </summary>
    public const string Capability = "DisplayYesNo";

    public string Path => ObjectPath;

    public bool HandlesChildPaths => false;

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        var request = context.Request;
        if (request.InterfaceAsString != BluetoothObjects.AgentInterface)
        {
            context.ReplyUnknownMethodError();
            return default;
        }
        if (bluez() is not { } owner || request.SenderAsString != owner)
        {
            context.ReplyError("org.freedesktop.DBus.Error.AccessDenied", "Only for BlueZ.");
            return default;
        }
        var member = request.MemberAsString ?? "";
        var reader = request.GetBodyReader();
        var (device, code, typed) = ("", "", 0);
        switch (member, request.SignatureAsString ?? "")
        {
            case ("RequestConfirmation", "ou"):
                device = reader.ReadObjectPathAsString();
                code = Digits(reader.ReadUInt32());
                break;
            case ("DisplayPasskey", "ouq"):
                device = reader.ReadObjectPathAsString();
                code = Digits(reader.ReadUInt32());
                typed = Math.Min((int)reader.ReadUInt16(), code.Length);
                break;
            case ("DisplayPinCode", "os"):
                device = reader.ReadObjectPathAsString();
                code = Names.Clean(reader.ReadString());
                break;
            case ("RequestPinCode" or "RequestPasskey" or "RequestAuthorization", "o"):
            case ("AuthorizeService", "os"):
                device = reader.ReadObjectPathAsString();
                break;
            case ("Cancel" or "Release", ""):
                break;
            default:
                context.ReplyUnknownMethodError();
                return default;
        }
        // Answered later; the connection reads on meanwhile.
        context.DisposesAsynchronously = true;
        asked(new AgentCall(context, member, device, code, typed));
        return default;
    }

    static string Digits(uint passkey) => passkey.ToString("D6", CultureInfo.InvariantCulture);
}
