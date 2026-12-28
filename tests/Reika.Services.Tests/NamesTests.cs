// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Services.Tests;

/// <summary>What logs may say of devices.</summary>
public sealed class NamesTests
{
    [Theory]
    [InlineData("at 00:1A:7D:DA:71:13.", "at (address).")]
    [InlineData("/org/bluez/hci0/dev_00_1A_7D_DA_71_13/fd0", "/org/bluez/hci0/dev_(address)/fd0")]
    [InlineData("devices/battery_hid_00o1ao7dodao71o13_battery_4", "devices/battery_hid_(address)_battery_4")]
    [InlineData("bluez_output.00_1A_7D_DA_71_13.1", "bluez_output.(address).1")]
    [InlineData("00-1a-7d-da-71-13 and 00:1a:7d:da:71:14", "(address) and (address)")]
    [InlineData("no answer in 5000 ms", "no answer in 5000 ms")]
    [InlineData("2026-12-28 10:11:12", "2026-12-28 10:11:12")]
    [InlineData("alsa_output.pci-0000_c1_00.6.analog-stereo", "alsa_output.pci-0000_c1_00.6.analog-stereo")]
    public void LogsHaveNoAddresses(string text, string expected) => Assert.Equal(expected, Names.WithoutAddresses(text));
}
