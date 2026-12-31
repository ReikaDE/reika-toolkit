// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Tmds.DBus.Protocol;

namespace Reika.Services.Tests;

/// <summary>fprintd with one reader, as far as the service needs it.</summary>
sealed class FingerprintStandIn(DBusConnection connection) : IPathMethodHandler
{
    public const string Name = "net.reactivated.Fprint";
    const string Device = "/net/reactivated/Fprint/Device/0", DeviceInterface = "net.reactivated.Fprint.Device";

    readonly List<string> _fingers = [];
    string _learning = "";

    /// <summary>A finger is drawn over it.</summary>
    public bool Swipe { get; set; }

    /// <summary>What the reader says at once when it starts to learn; the rest with <see cref="Say"/>.</summary>
    public string[] Statuses { get; set; } = ["enroll-completed"];

    public (string Member, string Error)? Refuse { get; set; }

    public bool Claimed { get; private set; }

    public bool Running { get; private set; }

    public bool Stopped { get; private set; }

    public string Path => "/net/reactivated/Fprint";

    public bool HandlesChildPaths => true;

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        var member = context.Request.MemberAsString ?? "";
        var reader = context.Request.GetBodyReader();
        if (Refuse is { } refuse && refuse.Member == member)
        {
            context.ReplyError(refuse.Error, "refused");
            return default;
        }
        switch (member)
        {
            case "GetDefaultDevice":
                using (var writer = context.CreateReplyWriter("o"))
                {
                    writer.WriteObjectPath(Device);
                    context.Reply(writer.CreateMessage());
                }
                break;
            case "GetAll":
                using (var writer = context.CreateReplyWriter("a{sv}"))
                {
                    writer.WriteDictionary(new Dictionary<string, VariantValue> { ["name"] = "A reader", ["scan-type"] = Swipe ? "swipe" : "press", ["num-enroll-stages"] = Claimed ? 3 : -1 });
                    context.Reply(writer.CreateMessage());
                }
                break;
            case "ListEnrolledFingers" when _fingers.Count == 0:
                context.ReplyError("net.reactivated.Fprint.Error.NoEnrolledPrints", "none");
                break;
            case "ListEnrolledFingers":
                using (var writer = context.CreateReplyWriter("as"))
                {
                    writer.WriteArray(_fingers.ToArray());
                    context.Reply(writer.CreateMessage());
                }
                break;
            case "Claim" when !Claimed:
                Claimed = true;
                Done(context);
                break;
            case "Release" when Claimed && !Running:
                Claimed = false;
                Done(context);
                break;
            case "EnrollStart" when Claimed && !Running:
                _learning = reader.ReadString();
                Running = true;
                Done(context);
                foreach (var status in Statuses)
                    Say(status);
                break;
            case "EnrollStop" when Running:
                Running = false;
                Stopped = true;
                Done(context);
                break;
            case "DeleteEnrolledFinger" when Claimed:
                _fingers.Remove(reader.ReadString());
                Done(context);
                break;
            default:
                context.ReplyError("net.reactivated.Fprint.Error.Internal", member);
                break;
        }
        return default;
    }

    /// <summary>The user has a finger already, by fprintd's name for it.</summary>
    public void Knows(string finger) => _fingers.Add(finger);

    /// <summary>The reader says something while it learns.</summary>
    public void Say(string status)
    {
        if (status == "enroll-completed")
            _fingers.Add(_learning);
        if (status == "enroll-disconnected")
            Running = false;
        using var writer = connection.GetMessageWriter();
        writer.WriteSignalHeader(null, Device, DeviceInterface, "EnrollStatus", "sb");
        writer.WriteString(status);
        writer.WriteBool(status is not ("enroll-stage-passed" or "enroll-retry-scan"));
        connection.TrySendMessage(writer.CreateMessage());
    }

    static void Done(MethodContext context)
    {
        using var writer = context.CreateReplyWriter(null);
        context.Reply(writer.CreateMessage());
    }
}
