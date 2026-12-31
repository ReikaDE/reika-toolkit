// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Reika.Services.Accounts;

/// <summary>
/// A password's hash as in <c>/etc/shadow</c>, through libxcrypt with its own
/// default method: the accounts service takes no password, only a hash.
/// </summary>
static unsafe class PasswordHash
{
    // CRYPT_GENSALT_OUTPUT_SIZE and sizeof(struct crypt_data).
    const int SaltSize = 192, DataSize = 32768;

    [DllImport("libcrypt.so.2", EntryPoint = "crypt_gensalt_rn")]
    static extern byte* MakeSalt(byte* prefix, uint count, byte* random, int randomSize, byte* output, int size);

    [DllImport("libcrypt.so.2", EntryPoint = "crypt_rn")]
    static extern byte* Crypt(byte* phrase, byte* setting, void* data, int size);

    /// <summary>The hash of a password (UTF-8).</summary>
    public static string Of(ReadOnlySpan<byte> password)
    {
        if (password.IsEmpty || password.Contains((byte)0))
            throw new ArgumentException("not a password", nameof(password));
        var phrase = GC.AllocateArray<byte>(password.Length + 1, pinned: true);
        var data = (byte*)NativeMemory.AlignedAlloc(DataSize, 16);
        try
        {
            password.CopyTo(phrase);
            new Span<byte>(data, DataSize).Clear();
            var salt = stackalloc byte[SaltSize];
            if (MakeSalt(null, 0, null, 0, salt, SaltSize) is null)
                throw new CryptographicException($"crypt_gensalt: error {Marshal.GetLastSystemError()}");
            fixed (byte* p = phrase)
            {
                var hash = Crypt(p, salt, data, DataSize);
                return hash is null || Marshal.PtrToStringUTF8((nint)hash) is not { Length: > 0 } text || text[0] == '*'
                    ? throw new CryptographicException($"crypt: error {Marshal.GetLastSystemError()}")
                    : text;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(phrase);
            CryptographicOperations.ZeroMemory(new Span<byte>(data, DataSize));
            NativeMemory.AlignedFree(data);
        }
    }
}
