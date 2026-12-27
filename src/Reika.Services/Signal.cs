// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Tmds.DBus.Protocol;

namespace Reika.Services;

using Interfaces = Dictionary<string, Dictionary<string, VariantValue>>;

/// <summary>A signal of a program with objects (NetworkManager, BlueZ), read on the bus's thread.</summary>
sealed record Signal(string Path, string Interface, string Member)
{
    /// <summary>Of PropertiesChanged; <see cref="Interface"/> is the one whose properties they are.</summary>
    public Dictionary<string, VariantValue>? Changed { get; init; }

    /// <summary>Of PropertiesChanged: properties that are gone, or that have to be read again.</summary>
    public string[] Invalidated { get; init; } = [];

    /// <summary>Of InterfacesAdded; <see cref="Path"/> is the new object's.</summary>
    public Interfaces? Added { get; init; }

    /// <summary>Of InterfacesRemoved; <see cref="Path"/> is the object's.</summary>
    public string[]? Removed { get; init; }

    /// <summary>Of StateChanged.</summary>
    public uint[]? Numbers { get; init; }

    /// <summary>The signal, or null if it is not of use or not as documented.</summary>
    public static Signal? Read(Message message)
    {
        var path = message.PathAsString ?? "";
        var name = message.InterfaceAsString ?? "";
        var member = message.MemberAsString ?? "";
        var signature = message.SignatureAsString ?? "";
        try
        {
            var reader = message.GetBodyReader();
            switch (member, signature)
            {
                case ("PropertiesChanged", "sa{sv}as"):
                    return new Signal(path, reader.ReadString(), member)
                    {
                        Changed = reader.ReadDictionaryOfStringToVariantValue(),
                        Invalidated = reader.ReadArrayOfString(),
                    };
                case ("InterfacesAdded", "oa{sa{sv}}"):
                    return new Signal(reader.ReadObjectPathAsString(), name, member) { Added = ReadInterfaces(ref reader) };
                case ("InterfacesRemoved", "oas"):
                    return new Signal(reader.ReadObjectPathAsString(), name, member) { Removed = reader.ReadArrayOfString() };
                case ("StateChanged", "uuu"):
                    return new Signal(path, name, member) { Numbers = [reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32()] };
                case ("Updated" or "CheckPermissions", ""):
                    return new Signal(path, name, member);
                default:
                    return null;
            }
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static Interfaces ReadInterfaces(ref Reader reader)
    {
        var interfaces = new Interfaces();
        var end = reader.ReadDictionaryStart();
        while (reader.HasNext(end))
        {
            var name = reader.ReadString();
            interfaces[name] = reader.ReadDictionaryOfStringToVariantValue();
        }
        return interfaces;
    }
}
