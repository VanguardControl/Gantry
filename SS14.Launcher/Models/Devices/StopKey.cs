// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

namespace SS14.Launcher.Models.Devices;

/// <summary>Keys that hardly any program uses, and that are easy to hit. The numbers are the ones of Windows.</summary>
public enum StopKeyChoice : uint
{
    Pause = 0x13,
    ScrollLock = 0x91,
    End = 0x23,
    F9 = 0x78,
    F10 = 0x79,
    F11 = 0x7A
}

/// <summary>
/// The key that the player chose, which stops every device from any window. Windows only for now. Elsewhere it never works, so no real device can be used there.
/// </summary>
public sealed class StopKey : IDisposable
{
    private const uint NoRepeat = 0x4000;
    private const uint HotKeyMessage = 0x0312;
    private const uint QuitMessage = 0x0012;

    private readonly Action _pressed;
    private readonly StopKeyChoice _key;
    private readonly ManualResetEventSlim _ready = new();
    private volatile bool _works;
    private uint _thread;

    public StopKey(Action pressed, StopKeyChoice key = StopKeyChoice.Pause)
    {
        _key = key;
        _pressed = pressed;
        if (!OperatingSystem.IsWindows())
            return;

        // The key goes to the thread that asked for it, so it has one of its own that never does anything else.
        var thread = new Thread(Listen) { IsBackground = true, Name = "Stop key", Priority = ThreadPriority.AboveNormal };
        thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>False if another program already took the key.</summary>
    public bool Works => _works;

    [SupportedOSPlatform("windows")]
    private void Listen()
    {
        _thread = GetCurrentThreadId();
        _works = RegisterHotKey(IntPtr.Zero, 1, NoRepeat, (uint)_key);
        _ready.Set();
        if (!_works)
            return;

        while (GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            if (message.Message == HotKeyMessage)
                _pressed();
        }

        _works = false;
        UnregisterHotKey(IntPtr.Zero, 1);
    }

    /// <summary>For tests: as if Windows had seen the key.</summary>
    [SupportedOSPlatform("windows")]
    internal void Simulate() => PostThreadMessageW(_thread, HotKeyMessage, 1, 0);

    public void Dispose()
    {
        if (OperatingSystem.IsWindows() && _works)
            PostThreadMessageW(_thread, QuitMessage, 0, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr Window;
        public uint Message;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetMessageW(out Msg message, IntPtr window, uint first, uint last);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessageW(uint thread, uint message, nint wParam, nint lParam);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentThreadId();
}
