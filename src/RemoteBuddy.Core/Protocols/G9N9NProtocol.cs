// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using RemoteBuddy.Core.Models;

namespace RemoteBuddy.Core.Protocols;

public static class G9N9NProtocol
{
    public const ushort VendorId = 0x18D1;
    public const ushort ProductId = 0x9450;

    public static readonly Dictionary<ushort, RemoteButton> ConsumerButtons = new()
    {
        [0x0042] = RemoteButton.Up,
        [0x0043] = RemoteButton.Down,
        [0x0044] = RemoteButton.Left,
        [0x0045] = RemoteButton.Right,
        [0x0041] = RemoteButton.Ok,
        [0x0224] = RemoteButton.Back,
        [0x0223] = RemoteButton.Home,
        [0x00E9] = RemoteButton.VolumeUp,
        [0x00EA] = RemoteButton.VolumeDown,
        [0x00E2] = RemoteButton.Mute,
        [0x00CD] = RemoteButton.PlayPause,
        [0x0077] = RemoteButton.YouTube,
        [0x0078] = RemoteButton.Netflix,
        [0x0079] = RemoteButton.Custom,
        [0x0189] = RemoteButton.Input,
        [0x0089] = RemoteButton.Input,
        [0x019E] = RemoteButton.Power,
        [0x0221] = RemoteButton.Menu
    };

    public static readonly ushort[] IndexedConsumerUsages =
    [
        0x019E, // 1: Power
        0x00CD, // 2: Play/Pause
        0x0042, // 3: Up
        0x0043, // 4: Down
        0x0044, // 5: Left
        0x0045, // 6: Right
        0x0041, // 7: Ok
        0x00E2, // 8: Mute
        0x0221, // 9: App
        0x0223, // 10: Home
        0x0224, // 11: Back
        0x00E9, // 12: VolUp
        0x00EA, // 13: VolDown
        0x0077, // 14: YouTube
        0x0078, // 15: Netflix
        0x0079, // 16: Custom
        0x0089  // 17: Input
    ];

    public static bool IsCandidate(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        string clean = name.Trim().ToLowerInvariant().Replace("_", " ").Replace("-", " ");

        // 「谷歌遥控器」是本程序自己起的显示名（见 RemoteDevice.NormalizeDisplayName）。
        // 存量配置里设备名已经是这个中文名，这里必须认得它，否则一连上就被判成
        // 「不是这台遥控器」，语音和保活整条链路直接断掉。
        return clean.Contains("chromecast") || clean.Contains("g9n9n") || clean.Contains("gy3le")
            || clean.Contains("google tv") || clean.Contains(RemoteDevice.GoogleRemoteDisplayName);
    }

    public static bool TryParseReport1(ReadOnlySpan<byte> data, out List<RemoteButton> buttons)
    {
        buttons = new();
        if (data.IsEmpty) return false;

        ReadOnlySpan<byte> slice = data;
        if (slice.Length >= 3 && slice[0] == 1)
        {
            slice = slice[1..];
        }

        if (slice.IsEmpty) return false;

        bool hasValidIndex = false;
        for (int i = 0; i < slice.Length && i < 2; i++)
        {
            byte index = slice[i];
            if (index == 0) continue;
            if (index <= IndexedConsumerUsages.Length)
            {
                hasValidIndex = true;
                ushort usage = IndexedConsumerUsages[index - 1];
                if (ConsumerButtons.TryGetValue(usage, out var btn))
                {
                    buttons.Add(btn);
                }
            }
            else
            {
                return false;
            }
        }

        return buttons.Count > 0 || hasValidIndex || (slice.Length >= 1 && slice[0] == 0);
    }

    public static bool TryParseReport2(ReadOnlySpan<byte> data, out List<RemoteButton> buttons)
    {
        buttons = new();
        if (data.IsEmpty) return false;

        ReadOnlySpan<byte> slice = data;
        if (slice.Length >= 3 && slice[0] == 2 && (slice.Length % 2 != 0 || (slice.Length == 4 && slice[3] == 0)))
        {
            slice = slice[1..];
        }

        if (slice.Length < 2) return false;

        int usableLength = slice.Length - (slice.Length % 2);
        bool hasNonZero = false;
        for (int i = 0; i < usableLength; i += 2)
        {
            ushort usage = (ushort)(slice[i] | (slice[i + 1] << 8));
            if (usage != 0)
            {
                hasNonZero = true;
                if (ConsumerButtons.TryGetValue(usage, out var btn))
                {
                    buttons.Add(btn);
                }
            }
        }

        return buttons.Count > 0 || !hasNonZero;
    }

    public static bool TryParseReport(ReadOnlySpan<byte> data, out List<RemoteButton> buttons)
    {
        buttons = new();
        if (data.IsEmpty) return false;

        // Case: 1 byte (short report payload or release)
        if (data.Length == 1)
        {
            byte val = data[0];
            if (val == 0)
            {
                return true; // release
            }
            if (val <= IndexedConsumerUsages.Length)
            {
                ushort usage = IndexedConsumerUsages[val - 1];
                if (ConsumerButtons.TryGetValue(usage, out var btn))
                {
                    buttons.Add(btn);
                    return true;
                }
            }
            return false;
        }

        // With Report ID 1 (Report 1 is 1 byte ID + 2 bytes indexed slots)
        if (data.Length == 3 && data[0] == 1)
        {
            return TryParseReport1(data, out buttons);
        }

        // With Report ID 2 (odd length = 1 byte ID + 16-bit usages, or padded 4-byte [0x02, lo, hi, 0x00])
        if (data.Length >= 3 && data[0] == 2 && (data.Length % 2 != 0 || (data.Length == 4 && data[3] == 0)))
        {
            return TryParseReport2(data, out buttons);
        }

        // Without Report ID:
        // Case A: 2 bytes
        if (data.Length == 2)
        {
            // All-zero is the universal release report for 2-byte reports
            if (data[0] == 0 && data[1] == 0)
            {
                buttons = new();
                return true;
            }

            // Check Report 1 (indices <= 17)
            if (TryParseReport1(data, out buttons) && buttons.Count > 0)
            {
                return true;
            }

            // Check Report 2 (16-bit usage)
            if (TryParseReport2(data, out buttons) && buttons.Count > 0)
            {
                return true;
            }

            return false;
        }

        // Case B: Even length >= 4 without Report ID
        if (data.Length >= 4 && data.Length % 2 == 0)
        {
            bool allZero = true;
            for (int i = 0; i < data.Length; i++)
            {
                if (data[i] != 0) { allZero = false; break; }
            }
            if (allZero)
            {
                buttons = new();
                return true;
            }

            if (TryParseReport2(data, out buttons) && buttons.Count > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 按设备名判断遥控器型号。本版本只支持 Chromecast 语音遥控器（G9N9N），
    /// 认不出来的一律返回「未知型号」，由调用方决定是否忽略。
    /// </summary>
    public static RemoteModelType DetectModelType(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return RemoteModelType.Unknown;
        return IsCandidate(name) ? RemoteModelType.GoogleG9N9N : RemoteModelType.Unknown;
    }
}

