// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace RemoteBuddy.App.Services;

internal readonly record struct ForegroundApplication(
    uint ProcessId,
    string? ExecutablePath,
    string? PackageFamilyName,
    nint WindowHandle)
{
    public bool IsRemoteBuddyProcess => ProcessId == (uint)Environment.ProcessId;

    public static ForegroundApplication? Capture()
    {
        nint window = GetForegroundWindow();
        if (window == 0 || GetWindowThreadProcessId(window, out uint processId) == 0) return null;

        return new(processId, ReadExecutablePath(processId), TryReadPackageFamilyName(processId), window);
    }

    public bool IsCurrentApplication()
    {
        nint window = GetForegroundWindow();
        if (window == 0 || GetWindowThreadProcessId(window, out uint processId) == 0) return false;

        return processId == ProcessId ||
            (PackageFamilyName is not null &&
             string.Equals(PackageFamilyName, TryReadPackageFamilyName(processId), StringComparison.OrdinalIgnoreCase)) ||
            (ExecutablePath is not null &&
             string.Equals(ExecutablePath, ReadExecutablePath(processId), StringComparison.OrdinalIgnoreCase));
    }

    internal bool IsExactForegroundWindow() =>
        WindowHandle != 0 && GetForegroundWindow() == WindowHandle &&
        GetWindowThreadProcessId(WindowHandle, out uint pid) != 0 && pid == ProcessId;

    internal static string? TryReadPackageFamilyName(uint processId)
    {
        const uint queryLimitedInformation = 0x1000;
        using var process = OpenProcess(queryLimitedInformation, false, processId);
        if (process.IsInvalid) return null;

        uint length = 0;
        int result = GetPackageFamilyNameLength(process.DangerousGetHandle(), ref length, IntPtr.Zero);
        if (result != 122 || length == 0) return null; // ERROR_INSUFFICIENT_BUFFER

        var name = new StringBuilder((int)length);
        result = GetPackageFamilyName(process.DangerousGetHandle(), ref length, name);
        return result == 0 && name.Length > 0 ? name.ToString() : null;
    }

    internal static string? TryReadApplicationUserModelId(uint processId)
    {
        const uint queryLimitedInformation = 0x1000;
        using var process = OpenProcess(queryLimitedInformation, false, processId);
        if (process.IsInvalid) return null;

        uint length = 0;
        int result = GetApplicationUserModelIdLength(process.DangerousGetHandle(), ref length, IntPtr.Zero);
        if (result != 122 || length == 0) return null;
        var id = new StringBuilder((int)length);
        result = GetApplicationUserModelId(process.DangerousGetHandle(), ref length, id);
        return result == 0 && id.Length > 0 ? id.ToString() : null;
    }

    internal static string? ReadExecutablePath(uint processId)
    {
        const uint queryLimitedInformation = 0x1000;
        using var process = OpenProcess(queryLimitedInformation, false, processId);
        if (process.IsInvalid) return null;

        var path = new StringBuilder(1024);
        int length = path.Capacity;
        bool found = QueryFullProcessImageNameW(process, 0, path, ref length);
        if (!found && Marshal.GetLastPInvokeError() == 122)
        {
            path.EnsureCapacity(32768);
            length = path.Capacity;
            found = QueryFullProcessImageNameW(process, 0, path, ref length);
        }

        return found ? path.ToString() : null;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, int flags, StringBuilder path, ref int length);

    [DllImport("kernel32.dll", EntryPoint = "GetPackageFamilyName", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern int GetPackageFamilyNameLength(IntPtr process, ref uint length, IntPtr buffer);

    [DllImport("kernel32.dll", EntryPoint = "GetPackageFamilyName", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern int GetPackageFamilyName(IntPtr process, ref uint length, StringBuilder buffer);

    [DllImport("kernel32.dll", EntryPoint = "GetApplicationUserModelId", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetApplicationUserModelIdLength(IntPtr process, ref uint length, IntPtr buffer);

    [DllImport("kernel32.dll", EntryPoint = "GetApplicationUserModelId", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetApplicationUserModelId(IntPtr process, ref uint length, StringBuilder buffer);
}
