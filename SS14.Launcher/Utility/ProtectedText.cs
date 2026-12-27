// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Serilog;

namespace SS14.Launcher.Utility;

/// <summary>
/// Keeps a secret in a file so that a copy of the file is worth nothing to anybody else. On Windows the system encrypts it for this user on this
/// PC. The other systems have no such thing without another program, so there it stays as it is, in a file that only the user can read.
/// </summary>
public static class ProtectedText
{
    // Says which way it was protected, so another one can follow later.
    private const string WindowsPrefix = "win1:";

    // So that something else that Windows encrypted for this user isn't taken for one of ours.
    private static readonly byte[] Purpose = "Gantry login"u8.ToArray();

    /// <summary>Whether it is stored as well as this system can.</summary>
    public static bool IsProtected(string stored) => !OperatingSystem.IsWindows() || stored.StartsWith(WindowsPrefix, StringComparison.Ordinal);

    public static string Protect(string text)
    {
        if (!OperatingSystem.IsWindows())
            return text;

        try
        {
            return WindowsPrefix + Convert.ToBase64String(Run(Encoding.UTF8.GetBytes(text), encrypt: true));
        }
        catch (Win32Exception e)
        {
            // Better a login as it was always stored than none.
            Log.Warning(e, "Windows didn't encrypt a login");
            return text;
        }
    }

    /// <returns>Null if it can't be read here, such as on another PC or by another user of this one.</returns>
    public static string? Unprotect(string stored)
    {
        if (!stored.StartsWith(WindowsPrefix, StringComparison.Ordinal))
            return stored;

        if (!OperatingSystem.IsWindows())
            return null;

        try
        {
            return Encoding.UTF8.GetString(Run(Convert.FromBase64String(stored[WindowsPrefix.Length..]), encrypt: false));
        }
        catch (Exception e) when (e is Win32Exception or FormatException)
        {
            Log.Warning("A saved login can't be read on this PC: {Reason}", e.Message);
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static unsafe byte[] Run(byte[] data, bool encrypt)
    {
        const uint noQuestions = 1;
        fixed (byte* input = data)
        fixed (byte* purpose = Purpose)
        {
            var from = new Blob { Size = (uint)data.Length, Data = input };
            var entropy = new Blob { Size = (uint)Purpose.Length, Data = purpose };
            Blob to = default;
            var isDone = encrypt
                ? CryptProtectData(&from, null, &entropy, null, null, noQuestions, &to)
                : CryptUnprotectData(&from, null, &entropy, null, null, noQuestions, &to);
            if (!isDone)
                throw new Win32Exception(Marshal.GetLastPInvokeError());

            var result = new Span<byte>(to.Data, (int)to.Size);
            var copy = result.ToArray();
            CryptographicOperations.ZeroMemory(result);
            Marshal.FreeHGlobal((IntPtr)to.Data);
            return copy;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct Blob
    {
        public uint Size;
        public byte* Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern unsafe bool CryptProtectData(Blob* input, char* description, Blob* entropy, void* reserved, void* prompt, uint flags, Blob* output);

    [DllImport("crypt32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern unsafe bool CryptUnprotectData(Blob* input, char** description, Blob* entropy, void* reserved, void* prompt, uint flags, Blob* output);
}
