// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

// Reika runs on Linux only.
[assembly: System.Runtime.Versioning.SupportedOSPlatform("linux")]
[assembly: Avalonia.Headless.AvaloniaTestApplication(typeof(Reika.UI.Tests.HeadlessApp))]
