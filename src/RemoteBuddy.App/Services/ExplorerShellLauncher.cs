// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace RemoteBuddy.App.Services;

internal static class ExplorerShellLauncher
{
    private const int DesktopWindowClass = 8; // SWC_DESKTOP
    private const int NeedDispatch = 1; // SWFO_NEEDDISPATCH
    private const uint ViewBackground = 0; // SVGIO_BACKGROUND
    private const int ShowNormal = 1; // SW_SHOWNORMAL
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const int TokenElevation = 20;

    private static readonly Guid TopLevelBrowserService = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    private static readonly Guid DispatchInterface = new("00020400-0000-0000-C000-000000000046");

    public static bool IsCurrentProcessElevated()
    {
        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
        return IsElevated(identity.AccessToken);
    }

    public static void Open(string target)
    {
        // Mapping actions and their test buttons run on the WPF STA thread.
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new InvalidOperationException("当前线程无法使用桌面 Explorer 打开目标。请重试。");

        // Get the desktop view's Shell application so the launch runs inside Explorer.
        // https://learn.microsoft.com/windows/win32/shell/samples-execinexplorer
        object shellWindows = new ShellWindows();
        object? desktop = null;
        object? browser = null;
        IShellView? view = null;
        object? background = null;
        object? shell = null;
        try
        {
            object? location = null;
            object? root = null;
            desktop = ((IShellWindows)shellWindows).FindWindowSW(
                ref location, ref root, DesktopWindowClass, out int window, NeedDispatch);
            if (desktop == null || window == 0)
                throw new InvalidOperationException("找不到当前桌面的 Explorer。请确认 Windows 资源管理器正在运行后重试。");

            EnsureDesktopIsUnelevated(new IntPtr(window));

            var browserInterface = typeof(IShellBrowser).GUID;
            browser = ((IComServiceProvider)desktop).QueryService(in TopLevelBrowserService, in browserInterface);
            view = ((IShellBrowser)browser).QueryActiveShellView();
            background = view.GetItemObject(ViewBackground, in DispatchInterface);
            shell = ((IShellFolderViewDual)background).Application;
            ((IShellDispatch2)shell).ShellExecute(target, "", "", "", ShowNormal);
        }
        finally
        {
            if (shell != null) Marshal.ReleaseComObject(shell);
            if (background != null) Marshal.ReleaseComObject(background);
            if (view != null) Marshal.ReleaseComObject(view);
            if (browser != null) Marshal.ReleaseComObject(browser);
            if (desktop != null) Marshal.ReleaseComObject(desktop);
            Marshal.ReleaseComObject(shellWindows);
        }
    }

    private static void EnsureDesktopIsUnelevated(IntPtr window)
    {
        if (GetWindowThreadProcessId(window, out uint processId) == 0)
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not find the desktop Shell process.");

        using var process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process.IsInvalid)
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not open the desktop Shell process.");

        if (!OpenProcessToken(process, TokenQuery, out var token))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not open the desktop Shell token.");

        using (token)
        {
            if (IsElevated(token))
                throw new InvalidOperationException("桌面 Explorer 正在以管理员权限运行，无法代为以普通权限启动。");
        }
    }

    private static bool IsElevated(SafeAccessTokenHandle token)
    {
        if (!GetTokenInformation(token, TokenElevation, out uint elevated, sizeof(uint), out _))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not check token elevation.");

        return elevated != 0;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int informationClass, out uint information, uint length, out uint returnLength);

    [ComImport, Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")]
    private class ShellWindows;

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    private interface IShellWindows
    {
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object? FindWindowSW(
            [In, MarshalAs(UnmanagedType.Struct)] ref object? location,
            [In, MarshalAs(UnmanagedType.Struct)] ref object? root,
            int windowClass,
            out int window,
            int options);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IComServiceProvider
    {
        [return: MarshalAs(UnmanagedType.Interface)]
        object QueryService(in Guid service, in Guid interfaceId);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        // Keep the two IOleWindow and ten IShellBrowser slots before QueryActiveShellView.
        void Reserved01();
        void Reserved02();
        void Reserved03();
        void Reserved04();
        void Reserved05();
        void Reserved06();
        void Reserved07();
        void Reserved08();
        void Reserved09();
        void Reserved10();
        void Reserved11();
        void Reserved12();
        IShellView QueryActiveShellView();
    }

    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        // Keep the two IOleWindow and ten IShellView slots before GetItemObject.
        void Reserved01();
        void Reserved02();
        void Reserved03();
        void Reserved04();
        void Reserved05();
        void Reserved06();
        void Reserved07();
        void Reserved08();
        void Reserved09();
        void Reserved10();
        void Reserved11();
        void Reserved12();

        [return: MarshalAs(UnmanagedType.Interface)]
        object GetItemObject(uint aspect, in Guid interfaceId);
    }

    [ComImport, Guid("E7A1AF80-4D96-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    private interface IShellFolderViewDual
    {
        object Application { [return: MarshalAs(UnmanagedType.IDispatch)] get; }
    }

    [ComImport, Guid("A4C6892C-3BA9-11D2-9DEA-00C04FB16162"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    private interface IShellDispatch2
    {
        void ShellExecute(
            [MarshalAs(UnmanagedType.BStr)] string file,
            [MarshalAs(UnmanagedType.Struct)] object arguments,
            [MarshalAs(UnmanagedType.Struct)] object directory,
            [MarshalAs(UnmanagedType.Struct)] object operation,
            [MarshalAs(UnmanagedType.Struct)] object show);
    }
}
