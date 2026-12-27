// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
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
    private const uint Alt = 1;
    private const uint Control = 2;
    private const uint Shift = 4;

    // What Windows makes of Pause and of Scroll Lock while Ctrl is held.
    private const uint Cancel = 0x03;

    private const uint HotKeyMessage = 0x0312;
    private const uint QuitMessage = 0x0012;

    private readonly Action _pressed;
    private readonly StopKeyChoice _key;
    private readonly ManualResetEventSlim _ready = new();
    private volatile bool _works;
    private uint _thread;
    private readonly Thread? _listener;

    public StopKey(Action pressed, StopKeyChoice key = StopKeyChoice.Pause)
    {
        _key = key;
        _pressed = pressed;
        if (!OperatingSystem.IsWindows())
            return;

        // The key goes to the thread that asked for it, so it has one of its own that never does anything else.
        _listener = new Thread(Listen) { IsBackground = true, Name = "Stop key", Priority = ThreadPriority.AboveNormal };
        _listener.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>False if another program already took the key.</summary>
    public bool Works => _works;

    [SupportedOSPlatform("windows")]
    private void Listen()
    {
        _thread = GetCurrentThreadId();
        var wanted = GetCombinations(_key);
        var count = 0;
        while (count < wanted.Count && RegisterHotKey(IntPtr.Zero, count + 1, wanted[count].Modifiers | NoRepeat, wanted[count].Key))
        {
            count++;
        }

        // A key that only works sometimes is worse than none.
        _works = count == wanted.Count;
        _ready.Set();
        if (!_works)
        {
            Unregister(count);
            return;
        }

        while (GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            if (message.Message == HotKeyMessage)
                _pressed();
        }

        _works = false;
        Unregister(count);
    }

    [SupportedOSPlatform("windows")]
    private static void Unregister(int count)
    {
        for (var i = 1; i <= count; i++)
        {
            UnregisterHotKey(IntPtr.Zero, i);
        }
    }

    /// <summary>
    /// Windows only reports a key together with exactly the other keys that were asked for. Somebody who plays often holds Shift or Ctrl.
    /// </summary>
    internal static IReadOnlyList<(uint Modifiers, uint Key)> GetCombinations(StopKeyChoice key)
    {
        var all = new List<(uint, uint)>();
        for (uint modifiers = 0; modifiers <= (Alt | Control | Shift); modifiers++)
        {
            all.Add((modifiers, (uint)key));
            if ((modifiers & Control) != 0 && key is StopKeyChoice.Pause or StopKeyChoice.ScrollLock)
                all.Add((modifiers, Cancel));
        }

        return all;
    }

    /// <summary>For tests: as if Windows had seen the key.</summary>
    [SupportedOSPlatform("windows")]
    internal void Simulate() => PostThreadMessageW(_thread, HotKeyMessage, 1, 0);

    public void Dispose()
    {
        if (OperatingSystem.IsWindows() && _works)
            PostThreadMessageW(_thread, QuitMessage, 0, 0);

        // Until it is gone, the next one can't have the combinations that both use.
        if (_listener != Thread.CurrentThread)
            _listener?.Join(TimeSpan.FromSeconds(1));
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
