// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.Win32;
using RemoteBuddy.Core.Diagnostics;

namespace RemoteBuddy.Platform.Windows.Input;

/// <summary>
/// Verifies and configures Windows Bluetooth driver (BthPort) registry settings
/// required for real-time ETW event capture of Chromecast (G9N9N) button ACL frames.
/// </summary>
public static class BthPortRegistryHelper
{
    private const string BthPortParametersKey = @"SYSTEM\CurrentControlSet\Services\BthPort\Parameters";
    private const string EtwLogSensitiveData = "EtwLogSensitiveData";
    private const string MaxEtwBytes = "MaxEtwBytes";
    private const string EtwDropLargeEvents = "EtwDropLargeEvents";

    private static volatile bool _justConfigured;
    private static int _configurationRevision;
    public static int ConfigurationRevision => Volatile.Read(ref _configurationRevision);
    public static bool JustConfigured => _justConfigured;

    public static bool IsConfigured() => IsConfigured(Registry.LocalMachine, BthPortParametersKey);

    internal static bool IsConfigured(RegistryKey baseKey, string subKeyPath)
    {
        try
        {
            using var key = baseKey.OpenSubKey(subKeyPath, false);
            if (key == null) return false;

            object? sensitive = key.GetValue(EtwLogSensitiveData);
            object? maxBytes = key.GetValue(MaxEtwBytes);
            object? dropLarge = key.GetValue(EtwDropLargeEvents);

            bool sensitiveOk = sensitive is int s && s == 1;
            bool maxBytesOk = maxBytes is int m && m >= 1024;
            bool dropLargeOk = dropLarge is int d && d == 0;

            return sensitiveOk && maxBytesOk && dropLargeOk;
        }
        catch (Exception ex)
        {
            AppLogger.Debug($"Failed to check BthPort registry settings: {ex.Message}", "BthPortRegistryHelper");
            return false;
        }
    }

    public static bool TryConfigure()
    {
        bool configured = TryConfigure(Registry.LocalMachine, BthPortParametersKey, out bool changed);
        if (changed) Interlocked.Increment(ref _configurationRevision);
        return configured;
    }

    internal static bool TryConfigure(RegistryKey baseKey, string subKeyPath) =>
        TryConfigure(baseKey, subKeyPath, out _);

    private static bool TryConfigure(RegistryKey baseKey, string subKeyPath, out bool changed)
    {
        changed = false;
        if (IsConfigured(baseKey, subKeyPath)) return true;

        try
        {
            using var key = baseKey.CreateSubKey(subKeyPath, RegistryKeyPermissionCheck.ReadWriteSubTree);
            if (key == null) return false;

            key.SetValue(EtwLogSensitiveData, 1, RegistryValueKind.DWord);
            key.SetValue(MaxEtwBytes, 1024, RegistryValueKind.DWord);
            key.SetValue(EtwDropLargeEvents, 0, RegistryValueKind.DWord);
            key.Flush();
            _justConfigured = true;
            changed = true;

            AppLogger.Info("Successfully configured BthPort ETW registry parameters. Note: BthPort.sys driver applies sensitive logging upon Bluetooth adapter cycle or reboot.", "BthPortRegistryHelper");
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            AppLogger.Warn("Administrator privileges required to write BthPort registry parameters", "BthPortRegistryHelper");
            return false;
        }
        catch (Exception ex)
        {
            AppLogger.Error("Exception configuring BthPort registry parameters", ex, "BthPortRegistryHelper");
            return false;
        }
    }

    internal static void ResetJustConfiguredForTest(bool value = false) => _justConfigured = value;
}
