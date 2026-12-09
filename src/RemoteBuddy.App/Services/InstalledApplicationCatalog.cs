// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;
using RemoteBuddy.Core.Models;
using Windows.Management.Deployment;

namespace RemoteBuddy.App.Services;

public sealed record InstalledApplication(
    string DisplayName,
    string ExecutablePath,
    string Source,
    string? PackageFamilyName = null,
    string? ApplicationUserModelId = null);

/// <summary>
/// Enumerates applications a user can reasonably pick from a dropdown.
/// Combines MSIX/Store packages, classic Win32 registry entries, App Paths,
/// and visible running processes. Results are cached because enumeration is
/// relatively expensive and does not change during a typical editing session.
/// </summary>
internal static class InstalledApplicationCatalog
{
    private static readonly object CacheLock = new();
    private static IReadOnlyList<InstalledApplication>? _cached;
    private static DateTime _cachedAtUtc;

    public static IReadOnlyList<InstalledApplication> GetInstalledApplications(bool forceRefresh = false)
    {
        lock (CacheLock)
        {
            if (!forceRefresh && _cached != null && (DateTime.UtcNow - _cachedAtUtc) < TimeSpan.FromMinutes(5))
                return _cached;
        }

        var byPath = new Dictionary<string, InstalledApplication>(StringComparer.OrdinalIgnoreCase);

        foreach (var app in ReadStorePackages())
            Add(byPath, app);
        foreach (var app in ReadRegistryApplications())
            Add(byPath, app);
        foreach (var app in ReadRunningApplications())
            Add(byPath, app);

        var result = byPath.Values
            .Where(app => !string.IsNullOrWhiteSpace(app.DisplayName) && IsExecutableAvailable(app))
            .ToList();
        MergeApplicationFamilies(result);
        result.Sort((left, right) => string.Compare(
            left.DisplayName, right.DisplayName, StringComparison.CurrentCultureIgnoreCase));

        lock (CacheLock)
        {
            _cached = result;
            _cachedAtUtc = DateTime.UtcNow;
            return result;
        }
    }

    /// <summary>
    /// WindowsApps is protected by ACL; a standard user token gets ACCESS_DENIED
    /// and File.Exists returns false even though the executable is launchable.
    /// MSIX entries come from PackageManager + a successfully loaded manifest,
    /// and running processes come from a live Process, so both already prove
    /// the executable exists. Only registry entries need a File.Exists check.
    /// </summary>
    private static bool IsExecutableAvailable(InstalledApplication app) => app.Source switch
    {
        "MSIX" or "进程" => true,
        _ => File.Exists(app.ExecutablePath)
    };

    /// <summary>
    /// A single app can surface twice: the registry uninstall entry points at a
    /// launcher in the install root (WorkBuddy.exe) while the running process
    /// points at the versioned real executable (versions\5.12.2\WorkBuddy-app.exe).
    /// Only the latter ever becomes the foreground window, so keep it and drop
    /// the launcher when both describe the same app family.
    /// </summary>
    internal static void MergeApplicationFamilies(List<InstalledApplication> apps)
    {
        for (int i = apps.Count - 1; i >= 0; i--)
        {
            var launcher = apps[i];
            if (launcher.Source is "进程" or "MSIX") continue;

            string? launcherDir = Path.GetDirectoryName(launcher.ExecutablePath);
            if (string.IsNullOrWhiteSpace(launcherDir)) continue;

            foreach (var running in apps.Where(a => a.Source == "进程").ToList())
            {
                string? runningDir = Path.GetDirectoryName(running.ExecutablePath);
                if (string.IsNullOrWhiteSpace(runningDir)) continue;

                bool sameTree = runningDir.StartsWith(launcherDir + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase);
                if (!sameTree || !string.Equals(NormalizeAppName(launcher.DisplayName),
                        NormalizeAppName(running.DisplayName), StringComparison.OrdinalIgnoreCase)) continue;

                apps.RemoveAt(i);
                break;
            }
        }
    }

    private static string NormalizeAppName(string displayName)
    {
        // Drop version numbers and the app/launcher suffixes used by Electron-style
        // installers so "WorkBuddy 5.12.2" and "WorkBuddy-app" compare equal.
        string value = Regex.Replace(displayName, @"\s*v?\d+(?:\.\d+)*", string.Empty,
            RegexOptions.IgnoreCase);
        value = Regex.Replace(value, @"[-_\s]+(app|launcher)$", string.Empty, RegexOptions.IgnoreCase);

        var normalized = new StringBuilder(value.Length);
        foreach (char c in value)
            if (char.IsLetterOrDigit(c)) normalized.Append(char.ToLowerInvariant(c));
        return normalized.ToString();
    }

    private static void Add(Dictionary<string, InstalledApplication> target, InstalledApplication app)
    {
        if (string.IsNullOrWhiteSpace(app.ExecutablePath)) return;
        string path;
        try { path = Path.GetFullPath(app.ExecutablePath); }
        catch { return; }

        // Sources are enumerated in priority order (MSIX, registry, process):
        // first entry for a path wins, so a real installation is never replaced
        // by a same-path process entry.
        if (!target.ContainsKey(path))
            target[path] = app with { ExecutablePath = path };
    }

    private static IEnumerable<InstalledApplication> ReadStorePackages()
    {
        var apps = new List<InstalledApplication>();
        try
        {
            var manager = new PackageManager();
            foreach (var package in manager.FindPackagesForUser(string.Empty))
            {
                string root;
                try { root = package.InstalledLocation.Path; }
                catch { continue; }

                string manifest = Path.Combine(root, "AppxManifest.xml");
                // Let XDocument.Load decide readability: File.Exists returns false
                // under a standard user token for WindowsApps and would skip the app.
                XDocument document;
                try { document = XDocument.Load(manifest); }
                catch { continue; }

                foreach (var application in document.Descendants()
                             .Where(element => element.Name.LocalName == "Application"))
                {
                    string? aumid = ResolvePackagedApplicationId(package.Id.FamilyName, application);
                    if (aumid == null) continue;

                    string? executable = application.Attribute("Executable")?.Value;
                    // AppListEntry="none" marks helpers/services that should not appear in a launcher.
                    var visualElements = application.Descendants()
                        .Where(element => element.Name.LocalName == "VisualElements" &&
                            !string.Equals(element.Attribute("AppListEntry")?.Value, "none", StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    if (string.IsNullOrWhiteSpace(executable) || visualElements.Count == 0) continue;

                    string displayName = visualElements
                        .Select(element => element.Attribute("DisplayName")?.Value)
                        .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))
                        ?? package.Id.Name;
                    if (displayName.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
                        displayName = package.Id.Name;

                    string path;
                    try
                    {
                        string relative = executable.Replace('\\', Path.DirectorySeparatorChar)
                            .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        path = Path.GetFullPath(Path.Combine(root, relative));
                        // A manifest executable must stay inside the package root.
                        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                            continue;
                    }
                    catch { continue; }

                    apps.Add(new InstalledApplication(displayName, path, "MSIX", package.Id.FamilyName, aumid));
                }
            }
        }
        catch
        {
            // PackageManager can be unavailable in some restricted environments.
        }

        foreach (var app in apps) yield return app;
    }

    internal static string? ResolvePackagedApplicationId(string packageFamilyName, XElement application)
    {
        string? applicationId = application.Attribute("Id")?.Value;
        if (string.IsNullOrWhiteSpace(applicationId)) return null;

        string aumid = $"{packageFamilyName}!{applicationId}";
        return WindowsApplicationLauncher.IsValidPackagedApplicationId(aumid) ? aumid : null;
    }

    private static IEnumerable<InstalledApplication> ReadRegistryApplications()
    {
        var views = new[] { RegistryView.Registry64, RegistryView.Registry32 };
        string[] uninstallRoots =
        [
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
        ];

        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            foreach (var view in views)
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                foreach (string root in uninstallRoots)
                {
                    using var key = baseKey.OpenSubKey(root);
                    if (key == null) continue;

                    foreach (string name in key.GetSubKeyNames())
                    {
                        using var subKey = key.OpenSubKey(name);
                        if (subKey == null) continue;

                        string? displayName = subKey.GetValue("DisplayName") as string;
                        string? icon = subKey.GetValue("DisplayIcon") as string;
                        string? path = NormalizeExecutable(icon);
                        if (string.IsNullOrWhiteSpace(displayName) || path == null) continue;

                        yield return new InstalledApplication(displayName.Trim(), path, "注册表");
                    }
                }

                using var appPaths = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
                if (appPaths == null) continue;
                foreach (string name in appPaths.GetSubKeyNames())
                {
                    using var subKey = appPaths.OpenSubKey(name);
                    string? path = NormalizeExecutable(subKey?.GetValue(null) as string);
                    if (path == null) continue;

                    string displayName = Path.GetFileNameWithoutExtension(path);
                    yield return new InstalledApplication(displayName, path, "注册表");
                }
            }
        }
    }

    /// <summary>
    /// Resolves a stable MSIX identity for a manually selected executable.
    /// Handles both packaged paths (which contain the family name as a folder)
    /// and already-running processes.
    /// </summary>
    public static string? TryGetPackageFamilyName(string executablePath)
    {
        // Do not gate on File.Exists: a standard user cannot stat files under
        // WindowsApps even though the packaged app is perfectly launchable.
        if (string.IsNullOrWhiteSpace(executablePath)) return null;

        string normalized;
        try { normalized = Path.GetFullPath(executablePath); }
        catch { return null; }

        string windowsAppsRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps")
            + Path.DirectorySeparatorChar;
        if (normalized.StartsWith(windowsAppsRoot, StringComparison.OrdinalIgnoreCase))
        {
            string folderName = normalized[windowsAppsRoot.Length..]
                .Split(Path.DirectorySeparatorChar)[0];
            return ApplicationButtonProfile.ParseWindowsAppsFolderName(folderName);
        }

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (!string.Equals(process.MainModule?.FileName, normalized, StringComparison.OrdinalIgnoreCase))
                        continue;
                    return ForegroundApplication.TryReadPackageFamilyName((uint)process.Id);
                }
                catch
                {
                    // Ignore inaccessible processes.
                }
            }
        }

        return null;
    }

    private static string? NormalizeExecutable(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        string value = raw.Trim().Trim('"');
        int comma = value.IndexOf(',');
        if (comma >= 0) value = value[..comma].Trim().Trim('"');

        if (!value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(value)) return null;
        try { return Path.GetFullPath(value); }
        catch { return null; }
    }

    private static IEnumerable<InstalledApplication> ReadRunningApplications()
    {
        var apps = new List<InstalledApplication>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.MainWindowHandle == IntPtr.Zero) continue;
                    // A live process is itself proof the executable exists; do not
                    // stat it (WindowsApps paths are unreadable to standard users).
                    string? path = process.MainModule?.FileName;
                    if (string.IsNullOrWhiteSpace(path)) continue;

                    uint processId = (uint)process.Id;
                    string? familyName = ForegroundApplication.TryReadPackageFamilyName(processId);
                    string? aumid = familyName == null ? null : ForegroundApplication.TryReadApplicationUserModelId(processId);
                    apps.Add(new InstalledApplication(process.ProcessName, path, "进程", familyName, aumid));
                }
                catch
                {
                    // Protected/64-bit-32-bit mismatched processes cannot be inspected.
                }
            }
        }

        foreach (var app in apps) yield return app;
    }
}
