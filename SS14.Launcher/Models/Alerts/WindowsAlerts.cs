// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Threading;
using Serilog;

namespace SS14.Launcher.Models.Alerts;

/// <summary>
/// The message of an icon next to the clock, which Windows 10 and 11 show as one of their own notifications. The icon goes away again.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsAlerts : IDesktopAlerts
{
    private const uint IconId = 0x6761;
    private const int TitleLength = 63;
    private const int TextLength = 255;

    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;
    private const uint NifIcon = 0x02;
    private const uint NifTip = 0x04;
    private const uint NifInfo = 0x10;
    private const uint NiifUser = 0x04;
    private const uint NiifNoSound = 0x10;
    private const uint NiifRespectQuietTime = 0x80;

    // From SHQueryUserNotificationState.
    private const int Busy = 2;
    private const int FullScreenGame = 3;
    private const int Presentation = 4;
    private const int FullScreenApp = 7;

    private static readonly TimeSpan IconStays = TimeSpan.FromSeconds(20);

    private int _shown;

    public bool IsSupported => true;

    public bool IsScreenTaken => SHQueryUserNotificationState(out var state) == 0 && state is Busy or FullScreenGame or Presentation or FullScreenApp;

    public void Show(IntPtr window, string title, string text)
    {
        if (window == IntPtr.Zero)
            return;

        var icon = Environment.ProcessPath is { } program ? ExtractIconW(IntPtr.Zero, program, 0) : IntPtr.Zero;

        var data = MakeData(window);
        data.uFlags = NifIcon | NifTip;
        data.hIcon = icon;
        data.szTip = "Gantry";

        // It is still there if the last message is less than a few seconds old.
        if (!Shell_NotifyIconW(NimAdd, ref data) && !Shell_NotifyIconW(NimModify, ref data))
        {
            Log.Debug("Windows didn't take the icon for an alert");
            Destroy(icon);
            return;
        }

        data.uFlags = NifInfo;
        data.szInfoTitle = DesktopAlerts.Clean(title, TitleLength);
        data.szInfo = DesktopAlerts.Clean(text, TextLength);
        data.dwInfoFlags = NiifUser | NiifNoSound | NiifRespectQuietTime;
        Shell_NotifyIconW(NimModify, ref data);

        var number = ++_shown;
        DispatcherTimer.RunOnce(() =>
        {
            // A newer message uses the same icon.
            if (number == _shown)
            {
                var old = MakeData(window);
                Shell_NotifyIconW(NimDelete, ref old);
            }

            Destroy(icon);
        }, IconStays);
    }

    private static void Destroy(IntPtr icon)
    {
        if (icon != IntPtr.Zero)
            DestroyIcon(icon);
    }

    private static NotifyIconData MakeData(IntPtr window) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
        hWnd = window,
        uID = IconId,
        szTip = "",
        szInfo = "",
        szInfoTitle = ""
    };

    // ReSharper disable InconsistentNaming
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr ExtractIconW(IntPtr instance, string file, uint index);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);
}
