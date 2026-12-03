// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Tomlyn;
using Tomlyn.Model;
using Tomlyn.Serialization;

namespace Reika.Config;

/// <summary>
/// Tomlyn's source-generated reader for plain tables: its reflection-based
/// <c>Deserialize&lt;T&gt;</c> is rejected by the AOT analyzers.
/// </summary>
[TomlSourceGenerationOptions(DuplicateKeyHandling = TomlDuplicateKeyHandling.Error)]
[TomlSerializable(typeof(TomlTable))]
internal sealed partial class TomlContext : TomlSerializerContext;
