// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.IO;

namespace RemoteBuddy.Core.Models;

public sealed class ApplicationButtonProfile
{
    public string ExecutablePath { get; set; } = string.Empty;

    /// <summary>
    /// Stable identity for MSIX/Store apps. Unlike the executable path it does
    /// not contain a version directory, so mappings survive app updates.
    /// </summary>
    public string? PackageFamilyName { get; set; }

    public List<ButtonMapping> Overrides { get; set; } = [];

    /// <summary>
    /// Extracts the package family name (PFN) from a packaged app path.
    /// WindowsApps folder names are {Name}_{Version}_{Arch}__{PublisherId} (e.g.
    /// OpenAI.Codex_26.1123.12889.0_x64__2p2nqsd0c76g0), while the PFN is
    /// {Name}_{PublisherId} (OpenAI.Codex_2p2nqsd0c76g0). Used to upgrade
    /// path-based profiles saved by older versions and to repair stale PFNs.
    /// </summary>
    public static string? GetPackageFamilyNameFromPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        string root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps")
            + Path.DirectorySeparatorChar;
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;

        string folderName = path[root.Length..].Split(Path.DirectorySeparatorChar)[0];
        return ParseWindowsAppsFolderName(folderName);
    }

    /// <summary>
    /// Converts a WindowsApps package folder name to its PFN:
    /// {Name}_{Version}_{Arch}__{PublisherId} -> {Name}_{PublisherId}.
    /// </summary>
    public static string? ParseWindowsAppsFolderName(string? folderName)
    {
        if (string.IsNullOrWhiteSpace(folderName)) return null;

        // The double underscore separates the versioned identity from the publisher.
        int separator = folderName.IndexOf("__", StringComparison.Ordinal);
        if (separator <= 0) return null;

        string publisherId = folderName[(separator + 2)..];
        if (string.IsNullOrWhiteSpace(publisherId)) return null;

        // Everything before the version/architecture suffix is the package name.
        string identity = folderName[..separator];
        int firstUnderscore = identity.IndexOf('_');
        if (firstUnderscore <= 0) return null;

        string name = identity[..firstUnderscore];
        return $"{name}_{publisherId}";
    }

    /// <summary>
    /// Matches by PFN first, then falls back to the executable path.
    /// All launchable applications of one package intentionally share a single
    /// profile: helpers (AppListEntry="none") are filtered out of the catalog,
    /// so a PFN effectively identifies one user-facing app.
    /// </summary>
    public bool Matches(string? path, string? packageFamilyName = null) => GetMatchReason(path, packageFamilyName) != null;

    /// <summary>
    /// Returns why this profile matched a foreground application, for diagnostics.
    /// "PFN" = stable package identity; "path" = legacy/unpackaged fallback;
    /// null = no match.
    /// </summary>
    public string? GetMatchReason(string? path, string? packageFamilyName)
    {
        if (!string.IsNullOrEmpty(PackageFamilyName) && !string.IsNullOrEmpty(packageFamilyName) &&
            string.Equals(PackageFamilyName, packageFamilyName, StringComparison.OrdinalIgnoreCase))
            return "PFN";

        // Keep old profiles (and non-packaged apps) working by path.
        return !string.IsNullOrEmpty(path) &&
            string.Equals(ExecutablePath, path, StringComparison.OrdinalIgnoreCase)
            ? "path"
            : null;
    }

    public ButtonMapping Resolve(ButtonMapping inherited) => Resolve(inherited, out _);

    internal ButtonMapping Resolve(ButtonMapping inherited, out bool usesOverride)
    {
        var overrides = Overrides.FirstOrDefault(mapping => mapping.Button == inherited.Button);
        if (overrides == null || (overrides.SingleClick == null && overrides.DoubleClick == null && overrides.LongPress == null))
        {
            usesOverride = false;
            return inherited;
        }

        usesOverride = true;
        return new ButtonMapping
        {
            Button = inherited.Button,
            SingleClick = overrides.SingleClick ?? inherited.SingleClick,
            DoubleClick = overrides.DoubleClick ?? inherited.DoubleClick,
            LongPress = overrides.LongPress ?? inherited.LongPress
        };
    }

    public void SaveButton(ButtonMapping inherited, ButtonMapping edited)
    {
        var overrides = new ButtonMapping
        {
            Button = edited.Button,
            SingleClick = Difference(ButtonTrigger.SingleClick),
            DoubleClick = Difference(ButtonTrigger.DoubleClick),
            LongPress = Difference(ButtonTrigger.LongPress)
        };
        var updated = Overrides.Where(mapping => mapping.Button != edited.Button).ToList();
        if (overrides.SingleClick != null || overrides.DoubleClick != null || overrides.LongPress != null)
            updated.Add(overrides);
        Overrides = updated;

        ConfiguredButtonAction? Difference(ButtonTrigger trigger)
        {
            var action = edited.GetConfiguredAction(trigger);
            return action.Equals(inherited.GetConfiguredAction(trigger)) ? null : action.Clone();
        }
    }

    public bool OverridesTrigger(RemoteButton button, ButtonTrigger trigger)
    {
        var mapping = Overrides.FirstOrDefault(mapping => mapping.Button == button);
        return trigger switch
        {
            ButtonTrigger.SingleClick => mapping?.SingleClick != null,
            ButtonTrigger.DoubleClick => mapping?.DoubleClick != null,
            ButtonTrigger.LongPress => mapping?.LongPress != null,
            _ => false
        };
    }

    public ApplicationButtonProfile Clone() => new()
    {
        ExecutablePath = ExecutablePath,
        PackageFamilyName = PackageFamilyName,
        Overrides = Overrides.Select(mapping => new ButtonMapping
        {
            Button = mapping.Button,
            SingleClick = mapping.SingleClick?.Clone(),
            DoubleClick = mapping.DoubleClick?.Clone(),
            LongPress = mapping.LongPress?.Clone()
        }).ToList()
    };
}
