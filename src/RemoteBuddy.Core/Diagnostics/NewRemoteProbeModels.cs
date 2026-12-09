// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Globalization;
using System.Text;
using RemoteBuddy.Core.Protocols;

namespace RemoteBuddy.Core.Diagnostics;

public enum NewRemoteProbeStep
{
    SelectDevice = 0,
    ProbeBluetooth = 1,
    CaptureStandardButtons = 2,
    CaptureCustomButtons = 3,
    CaptureVoice = 4,
    ReviewAndExport = 5
}

public static class NewRemoteProbeStepExtensions
{
    public static string GetTitle(this NewRemoteProbeStep step) => step switch
    {
        NewRemoteProbeStep.SelectDevice => "选择设备",
        NewRemoteProbeStep.ProbeBluetooth => "蓝牙探测",
        NewRemoteProbeStep.CaptureStandardButtons => "标配按键",
        NewRemoteProbeStep.CaptureCustomButtons => "其他按键",
        NewRemoteProbeStep.CaptureVoice => "语音协议",
        NewRemoteProbeStep.ReviewAndExport => "导出日志",
        _ => step.ToString()
    };
}

public enum NewRemoteProbeButtonSlot
{
    Ok,
    Up,
    Down,
    Left,
    Right,
    Back,
    Home,
    Menu,
    VolumeUp,
    VolumeDown,
    Mute,
    Power
}

public static class NewRemoteProbeButtonSlotExtensions
{
    public static string GetLogId(this NewRemoteProbeButtonSlot slot) => slot switch
    {
        NewRemoteProbeButtonSlot.Ok => "ok",
        NewRemoteProbeButtonSlot.Up => "up",
        NewRemoteProbeButtonSlot.Down => "down",
        NewRemoteProbeButtonSlot.Left => "left",
        NewRemoteProbeButtonSlot.Right => "right",
        NewRemoteProbeButtonSlot.Back => "back",
        NewRemoteProbeButtonSlot.Home => "home",
        NewRemoteProbeButtonSlot.Menu => "menu",
        NewRemoteProbeButtonSlot.VolumeUp => "volume_up",
        NewRemoteProbeButtonSlot.VolumeDown => "volume_down",
        NewRemoteProbeButtonSlot.Mute => "mute",
        NewRemoteProbeButtonSlot.Power => "power",
        _ => slot.ToString().ToLowerInvariant()
    };

    public static string GetDisplayName(this NewRemoteProbeButtonSlot slot) => slot switch
    {
        NewRemoteProbeButtonSlot.Ok => "确认 / OK",
        NewRemoteProbeButtonSlot.Up => "上",
        NewRemoteProbeButtonSlot.Down => "下",
        NewRemoteProbeButtonSlot.Left => "左",
        NewRemoteProbeButtonSlot.Right => "右",
        NewRemoteProbeButtonSlot.Back => "返回",
        NewRemoteProbeButtonSlot.Home => "主页",
        NewRemoteProbeButtonSlot.Menu => "菜单",
        NewRemoteProbeButtonSlot.VolumeUp => "音量 +",
        NewRemoteProbeButtonSlot.VolumeDown => "音量 -",
        NewRemoteProbeButtonSlot.Mute => "静音",
        NewRemoteProbeButtonSlot.Power => "电源",
        _ => slot.ToString()
    };
}

public enum NewRemoteProbeButtonStatus
{
    Pending,
    Captured,
    NoEvent,
    NotPresent
}

public static class NewRemoteProbeButtonStatusExtensions
{
    public static string ToLogValue(this NewRemoteProbeButtonStatus status) => status switch
    {
        NewRemoteProbeButtonStatus.Pending => "pending",
        NewRemoteProbeButtonStatus.Captured => "captured",
        NewRemoteProbeButtonStatus.NoEvent => "no_hid_event",
        NewRemoteProbeButtonStatus.NotPresent => "not_present",
        _ => "pending"
    };
}

public sealed record NewRemoteProbeBleCandidate(
    string Id,
    ulong BluetoothAddress,
    string Name,
    bool IsConnected,
    Guid? ContainerId,
    IReadOnlyList<string> MatchedServiceUuids)
{
    public string FormattedAddress => FormatBluetoothAddress(BluetoothAddress);

    public static string FormatBluetoothAddress(ulong address)
    {
        if (address == 0) return "unknown";
        Span<byte> bytes = stackalloc byte[6];
        for (int i = 0; i < 6; i++)
        {
            bytes[5 - i] = (byte)((address >> (i * 8)) & 0xFF);
        }
        return $"{bytes[0]:X2}:{bytes[1]:X2}:{bytes[2]:X2}:{bytes[3]:X2}:{bytes[4]:X2}:{bytes[5]:X2}";
    }
}

public sealed record NewRemoteProbeHidCollection(
    string Path,
    ushort UsagePage,
    ushort Usage,
    int InputReportByteLength,
    ushort OutputReportByteLength,
    ushort FeatureReportByteLength,
    bool IsKeyboardCollection,
    bool IsMouseCollection);

public sealed record NewRemoteProbeHidCandidate(
    string Id,
    string Name,
    ushort VendorId,
    ushort ProductId,
    ushort? VersionNumber,
    ulong BluetoothAddress,
    Guid? ContainerId,
    string? Transport,
    IReadOnlyList<NewRemoteProbeHidCollection> Collections,
    string? ReportDescriptorHex = null)
{
    public string VidPidLabel => $"{VendorId:X4}:{ProductId:X4}";

    public string CollectionsSummary => Collections.Count == 0
        ? "none"
        : string.Join(", ", Collections.Select(c => $"0x{c.UsagePage:X4}/0x{c.Usage:X4}({c.InputReportByteLength}B)"));
}

public sealed record NewRemoteProbeGattCharacteristic(
    string Uuid,
    ushort? AttributeHandle,
    IReadOnlyList<string> Properties,
    string? ReadValueHex = null,
    string? ReadValueUtf8 = null);

public sealed record NewRemoteProbeGattService(
    string Uuid,
    ushort? AttributeHandle,
    IReadOnlyList<NewRemoteProbeGattCharacteristic> Characteristics);

public sealed record NewRemoteProbeHidEventSample(
    int ElapsedMilliseconds,
    string Source,
    string Kind,
    int ReportId,
    int? ByteCount = null,
    string? RawHex = null,
    ushort? UsagePage = null,
    ushort? Usage = null,
    ushort? VirtualKey = null,
    ushort? MakeCode = null,
    bool? IsKeyDown = null,
    string? KeyName = null)
{
    public string CompactSummary
    {
        get
        {
            if (Kind == "keyboard")
            {
                string state = IsKeyDown == true ? "down" : (IsKeyDown == false ? "up" : "event");
                string vk = VirtualKey.HasValue ? $"0x{VirtualKey.Value:X2}" : "?";
                string name = string.IsNullOrEmpty(KeyName) ? string.Empty : $"({KeyName})";
                return $"{Source} VK={vk}{name} {state}";
            }
            return $"{Source} id={ReportId} {RawHex ?? string.Empty}".Trim();
        }
    }
}

public sealed record NewRemoteProbeWindowsKeyEvent(
    int ElapsedMilliseconds,
    string Kind,
    int? VirtualKey = null,
    string? KeyName = null,
    string? Modifiers = null,
    int? AppCommandId = null)
{
    public string CompactSummary
    {
        get
        {
            if (Kind == "appCommand")
            {
                string name = string.IsNullOrEmpty(KeyName) ? string.Empty : $"({KeyName})";
                return $"AppCmd={AppCommandId?.ToString(CultureInfo.InvariantCulture) ?? "?"}{name}";
            }
            string vk = VirtualKey.HasValue ? $"0x{VirtualKey.Value:X2}" : "?";
            string keyLabel = string.IsNullOrEmpty(KeyName) ? string.Empty : $" ({KeyName})";
            return $"{Kind} vk={vk}{keyLabel}";
        }
    }
}

public sealed record NewRemoteProbeEtwEvent(
    int ElapsedMilliseconds,
    ushort AttributeHandle,
    byte Opcode,
    int? ByteCount,
    int? ExpectedByteCount,
    string? RawHex,
    bool IsRedacted)
{
    public bool IsAllZeroRelease
    {
        get
        {
            if (IsRedacted || string.IsNullOrWhiteSpace(RawHex)) return false;
            var tokens = RawHex.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return tokens.Length > 0 && tokens.All(static t => t == "00");
        }
    }

    public bool ShouldMarkButtonCaptured =>
        !IsRedacted &&
        !IsAllZeroRelease &&
        !string.Equals(RawHex, "<omitted>", StringComparison.Ordinal);

    public string CompactSummary => IsRedacted
        ? $"ETW 0x{AttributeHandle:X4} <redacted>"
        : $"ETW 0x{AttributeHandle:X4} {RawHex ?? string.Empty}".Trim();
}

public sealed class NewRemoteProbeButtonRecord
{
    public string Id { get; }
    public NewRemoteProbeButtonSlot? Slot { get; }
    public string? CustomLabel { get; set; }
    public NewRemoteProbeButtonStatus Status { get; set; }
    public List<NewRemoteProbeHidEventSample> HidEvents { get; }
    public List<NewRemoteProbeWindowsKeyEvent> WindowsKeyEvents { get; }
    public List<NewRemoteProbeEtwEvent> EtwEvents { get; }
    public string UserNote { get; set; }

    public NewRemoteProbeButtonRecord(
        NewRemoteProbeButtonSlot slot,
        NewRemoteProbeButtonStatus status = NewRemoteProbeButtonStatus.Pending,
        IEnumerable<NewRemoteProbeHidEventSample>? hidEvents = null,
        IEnumerable<NewRemoteProbeWindowsKeyEvent>? windowsKeyEvents = null,
        IEnumerable<NewRemoteProbeEtwEvent>? etwEvents = null,
        string userNote = "")
    {
        Slot = slot;
        Id = slot.GetLogId();
        CustomLabel = null;
        Status = status;
        HidEvents = hidEvents?.ToList() ?? [];
        WindowsKeyEvents = windowsKeyEvents?.ToList() ?? [];
        EtwEvents = etwEvents?.ToList() ?? [];
        UserNote = userNote;
    }

    public NewRemoteProbeButtonRecord(
        string customId,
        string customLabel,
        NewRemoteProbeButtonStatus status = NewRemoteProbeButtonStatus.Pending,
        IEnumerable<NewRemoteProbeHidEventSample>? hidEvents = null,
        IEnumerable<NewRemoteProbeWindowsKeyEvent>? windowsKeyEvents = null,
        IEnumerable<NewRemoteProbeEtwEvent>? etwEvents = null,
        string userNote = "")
    {
        Id = customId;
        Slot = null;
        CustomLabel = customLabel;
        Status = status;
        HidEvents = hidEvents?.ToList() ?? [];
        WindowsKeyEvents = windowsKeyEvents?.ToList() ?? [];
        EtwEvents = etwEvents?.ToList() ?? [];
        UserNote = userNote;
    }

    public string LogIdentifier
    {
        get
        {
            if (Slot is { } slot) return slot.GetLogId();
            string trimmed = (CustomLabel ?? Id).Trim();
            return string.IsNullOrEmpty(trimmed) ? Id : trimmed.Replace(' ', '_');
        }
    }
}

public enum NewRemoteProbeVoiceTestMode
{
    TapMode,
    HoldMode,
    HostInitiatedMicOpen
}

public static class NewRemoteProbeVoiceTestModeExtensions
{
    public static string ToLogValue(this NewRemoteProbeVoiceTestMode mode) => mode switch
    {
        NewRemoteProbeVoiceTestMode.TapMode => "tap_mode",
        NewRemoteProbeVoiceTestMode.HoldMode => "hold_mode",
        NewRemoteProbeVoiceTestMode.HostInitiatedMicOpen => "host_initiated_mic_open",
        _ => mode.ToString()
    };
}

public enum NewRemoteProbeVoiceModeResult
{
    NotTested,
    Supported,
    StopsImmediately,
    ControlOnlyNoAudio,
    NoSignal
}

public static class NewRemoteProbeVoiceModeResultExtensions
{
    public static string ToLogValue(this NewRemoteProbeVoiceModeResult result) => result switch
    {
        NewRemoteProbeVoiceModeResult.NotTested => "not_tested",
        NewRemoteProbeVoiceModeResult.Supported => "supported",
        NewRemoteProbeVoiceModeResult.StopsImmediately => "stops_immediately_on_release",
        NewRemoteProbeVoiceModeResult.ControlOnlyNoAudio => "control_only_no_audio",
        NewRemoteProbeVoiceModeResult.NoSignal => "no_signal",
        _ => "not_tested"
    };
}

public enum NewRemoteProbeVoiceNotificationClassification
{
    AtvvControl,
    AtvvAudio,
    UnknownCharacteristicNotify
}

public static class NewRemoteProbeVoiceNotificationClassifier
{
    public static string ToLogValue(this NewRemoteProbeVoiceNotificationClassification classification) => classification switch
    {
        NewRemoteProbeVoiceNotificationClassification.AtvvControl => "atvv_control",
        NewRemoteProbeVoiceNotificationClassification.AtvvAudio => "atvv_audio",
        NewRemoteProbeVoiceNotificationClassification.UnknownCharacteristicNotify => "unknown_characteristic_notify",
        _ => "unknown_characteristic_notify"
    };

    public static NewRemoteProbeVoiceNotificationClassification Classify(
        string characteristicUuid,
        string? atvvControlUuid = null,
        string? atvvAudioUuid = null)
    {
        string normalized = characteristicUuid.Trim().ToUpperInvariant();
        string control = (atvvControlUuid ?? ATVVProtocol.ControlUuid.ToString()).Trim().ToUpperInvariant();
        string audio = (atvvAudioUuid ?? ATVVProtocol.AudioUuid.ToString()).Trim().ToUpperInvariant();
        if (normalized == control) return NewRemoteProbeVoiceNotificationClassification.AtvvControl;
        if (normalized == audio) return NewRemoteProbeVoiceNotificationClassification.AtvvAudio;
        return NewRemoteProbeVoiceNotificationClassification.UnknownCharacteristicNotify;
    }
}

public sealed record NewRemoteProbeVoicePacketEvent(
    int ElapsedMilliseconds,
    string Direction,
    string CharacteristicUuid,
    int ByteCount,
    string? PayloadHex,
    string? Classification = null);

/// <summary>
/// Privacy-safe metadata summary of BLE audio stream packets.
/// Stores packet counts, byte lengths, and timestamps, plus at most two 4-byte framing prefixes.
/// </summary>
public sealed class NewRemoteProbeAudioStreamStats
{
    public const int MaxSampleHeaderCount = 2;
    public const int MaxHeaderPrefixBytes = 4;
    public const int MaxContinuousPacketGapMilliseconds = 500;

    private int? _currentBurstStartMs;
    private int? _currentBurstEndMs;

    public List<string> CharacteristicUuids { get; } = [];
    public int PacketCount { get; private set; }
    public int TotalBytes { get; private set; }
    public int? MinPacketBytes { get; private set; }
    public int? MaxPacketBytes { get; private set; }
    public int? FirstPacketElapsedMilliseconds { get; private set; }
    public int? LastPacketElapsedMilliseconds { get; private set; }
    public int MaxContinuousStreamDurationMilliseconds { get; private set; }
    public List<string> SampleHeaderPrefixesHex { get; } = [];

    public int StreamDurationMilliseconds =>
        FirstPacketElapsedMilliseconds is { } first && LastPacketElapsedMilliseconds is { } last
            ? Math.Max(0, last - first)
            : 0;

    public void EndCurrentBurst()
    {
        _currentBurstStartMs = null;
        _currentBurstEndMs = null;
    }

    public void RecordPacket(string characteristicUuid, int byteCount, int elapsedMilliseconds)
    {
        if (!CharacteristicUuids.Contains(characteristicUuid, StringComparer.OrdinalIgnoreCase))
        {
            CharacteristicUuids.Add(characteristicUuid);
        }
        PacketCount++;
        TotalBytes += byteCount;
        MinPacketBytes = MinPacketBytes.HasValue ? Math.Min(MinPacketBytes.Value, byteCount) : byteCount;
        MaxPacketBytes = MaxPacketBytes.HasValue ? Math.Max(MaxPacketBytes.Value, byteCount) : byteCount;
        FirstPacketElapsedMilliseconds ??= elapsedMilliseconds;
        LastPacketElapsedMilliseconds = elapsedMilliseconds;

        if (_currentBurstStartMs == null ||
            _currentBurstEndMs == null ||
            elapsedMilliseconds < _currentBurstEndMs.Value ||
            (elapsedMilliseconds - _currentBurstEndMs.Value) > MaxContinuousPacketGapMilliseconds)
        {
            _currentBurstStartMs = elapsedMilliseconds;
            _currentBurstEndMs = elapsedMilliseconds;
        }
        else
        {
            _currentBurstEndMs = elapsedMilliseconds;
        }

        int burstDuration = Math.Max(0, _currentBurstEndMs.Value - _currentBurstStartMs.Value);
        if (burstDuration > MaxContinuousStreamDurationMilliseconds)
        {
            MaxContinuousStreamDurationMilliseconds = burstDuration;
        }
    }

    public void RecordPacket(string characteristicUuid, ReadOnlySpan<byte> data, int elapsedMilliseconds)
    {
        RecordPacket(characteristicUuid, data.Length, elapsedMilliseconds);
        if (SampleHeaderPrefixesHex.Count < MaxSampleHeaderCount)
        {
            var prefix = data.Slice(0, Math.Min(MaxHeaderPrefixBytes, data.Length));
            string hex = FormatHexSpaced(prefix);
            SampleHeaderPrefixesHex.Add($"{data.Length}B: {hex}");
        }
    }

    public static string FormatHexSpaced(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return string.Empty;
        var sb = new StringBuilder(data.Length * 3 - 1);
        for (int i = 0; i < data.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(data[i].ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }
}

public sealed class NewRemoteProbeVoiceModeAttempt
{
    public NewRemoteProbeVoiceTestMode Mode { get; }
    public bool Tested { get; set; }
    public NewRemoteProbeVoiceModeResult Result { get; set; } = NewRemoteProbeVoiceModeResult.NotTested;
    public string EvaluationReason { get; set; } = "not_tested";
    public bool HostSentMicOpen { get; set; }
    public string HostMicOpenTrigger { get; set; } = "none";
    public List<byte> ObservedSessionIds { get; } = [];
    public bool DeviceSentAudioStop { get; set; }
    public List<NewRemoteProbeVoicePacketEvent> ControlEvents { get; } = [];
    public List<NewRemoteProbeHidEventSample> HidEvents { get; } = [];
    public List<NewRemoteProbeWindowsKeyEvent> WindowsKeyEvents { get; } = [];
    public NewRemoteProbeAudioStreamStats AudioStreamStats { get; } = new();

    public NewRemoteProbeVoiceModeAttempt(NewRemoteProbeVoiceTestMode mode, bool tested = false)
    {
        Mode = mode;
        Tested = tested;
    }

    public byte? LatestObservedSessionId => ObservedSessionIds.Count > 0 ? ObservedSessionIds[^1] : null;

    public bool ShouldSendMicrophoneClose =>
        (HostSentMicOpen || AudioStreamStats.PacketCount > 0 || ObservedSessionIds.Count > 0) && !DeviceSentAudioStop;

    public void RecordObservedControlFrame(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return;
        byte opcode = data[0];
        switch (opcode)
        {
            case ATVVProtocol.OpcodeAudioStart:
                AudioStreamStats.EndCurrentBurst();
                if (data.Length >= 4)
                {
                    byte sessionId = data[3];
                    if (ObservedSessionIds.Count == 0 || ObservedSessionIds[^1] != sessionId)
                    {
                        ObservedSessionIds.Add(sessionId);
                    }
                }
                break;
            case ATVVProtocol.OpcodeAudioStop:
                AudioStreamStats.EndCurrentBurst();
                DeviceSentAudioStop = true;
                break;
        }
    }

    public void EvaluateResult()
    {
        if (!Tested)
        {
            Result = NewRemoteProbeVoiceModeResult.NotTested;
            EvaluationReason = "not_tested";
            return;
        }

        bool hasAudio = AudioStreamStats.PacketCount > 0;
        bool hasInboundControlOrHid = ControlEvents.Any(e => e.Direction == "rx")
            || HidEvents.Count > 0
            || WindowsKeyEvents.Count > 0;

        if (Mode == NewRemoteProbeVoiceTestMode.HostInitiatedMicOpen && !HostSentMicOpen)
        {
            Result = NewRemoteProbeVoiceModeResult.NoSignal;
            EvaluationReason = hasAudio
                ? "host_mic_open_sent=false_unexpected_audio_ignored"
                : "host_mic_open_sent=false";
            return;
        }

        if (!hasAudio)
        {
            if (hasInboundControlOrHid)
            {
                Result = NewRemoteProbeVoiceModeResult.ControlOnlyNoAudio;
                EvaluationReason = "inbound_control_or_hid_without_audio";
            }
            else
            {
                Result = NewRemoteProbeVoiceModeResult.NoSignal;
                EvaluationReason = "no_inbound_signal";
            }
            return;
        }

        switch (Mode)
        {
            case NewRemoteProbeVoiceTestMode.TapMode:
                if (AudioStreamStats.MaxContinuousStreamDurationMilliseconds >= 900)
                {
                    Result = NewRemoteProbeVoiceModeResult.Supported;
                    EvaluationReason = DeviceSentAudioStop
                        ? "tap_stream_ge_900ms_then_device_sent_audio_stop"
                        : "tap_stream_ge_900ms_no_device_audio_stop";
                }
                else
                {
                    Result = NewRemoteProbeVoiceModeResult.StopsImmediately;
                    EvaluationReason = DeviceSentAudioStop
                        ? "tap_stream_lt_900ms_device_sent_audio_stop"
                        : "tap_stream_lt_900ms";
                }
                break;
            case NewRemoteProbeVoiceTestMode.HoldMode:
                Result = NewRemoteProbeVoiceModeResult.Supported;
                EvaluationReason = DeviceSentAudioStop
                    ? "hold_audio_received_device_sent_audio_stop"
                    : "hold_audio_received_no_device_audio_stop";
                break;
            case NewRemoteProbeVoiceTestMode.HostInitiatedMicOpen:
                Result = NewRemoteProbeVoiceModeResult.Supported;
                EvaluationReason = DeviceSentAudioStop
                    ? "host_mic_open_audio_received_device_sent_audio_stop"
                    : "host_mic_open_audio_received_no_device_audio_stop";
                break;
        }
    }
}

public sealed record NewRemoteProbeDeviceMetadata
{
    public string? BleName { get; set; }
    public ulong BluetoothAddress { get; set; }
    public string? ManufacturerName { get; set; }
    public string? ModelNumber { get; set; }
    public string? FirmwareRevision { get; set; }
    public string? HardwareRevision { get; set; }
    public string? SoftwareRevision { get; set; }
    public string? PnpIdRawHex { get; set; }
    public string? PnpVid { get; set; }
    public string? PnpPid { get; set; }
    public string? PnpProductVersion { get; set; }
    public int? BatteryLevelPercent { get; set; }
    public int? GattMaxPduBytes { get; set; }
}

public sealed record NewRemoteProbeAtvvSummary
{
    public bool ServiceDetected { get; set; }
    public bool TransmitCharacteristicFound { get; set; }
    public bool AudioCharacteristicFound { get; set; }
    public bool ControlCharacteristicFound { get; set; }
    public string? GetCapsRequestHex { get; set; }
    public string? GetCapsResponseHex { get; set; }
    public string? ParsedVersion { get; set; }
    public string? ParsedCodecsHex { get; set; }
    public string? ParsedInteractionHex { get; set; }
    public int? ParsedFrameSize { get; set; }
    public int? ParsedSampleRateHz { get; set; }
    public string? ErrorDescription { get; set; }
}

public static class NewRemoteProbeCandidateMatcher
{
    public static NewRemoteProbeHidCandidate? BestHidMatch(
        NewRemoteProbeBleCandidate bleCandidate,
        IReadOnlyList<NewRemoteProbeHidCandidate> hidCandidates)
    {
        if (hidCandidates.Count == 0) return null;

        if (bleCandidate.BluetoothAddress != 0)
        {
            var byAddress = hidCandidates.FirstOrDefault(h => h.BluetoothAddress == bleCandidate.BluetoothAddress);
            if (byAddress != null) return byAddress;
        }

        if (bleCandidate.ContainerId is { } containerId && containerId != Guid.Empty)
        {
            var byContainer = hidCandidates.FirstOrDefault(h => h.ContainerId == containerId);
            if (byContainer != null) return byContainer;
        }

        string normalizedBle = bleCandidate.Name.Trim();
        if (!string.IsNullOrEmpty(normalizedBle))
        {
            var exact = hidCandidates.FirstOrDefault(h =>
                string.Equals(h.Name.Trim(), normalizedBle, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;

            var partial = hidCandidates.FirstOrDefault(h =>
            {
                string hidName = h.Name.Trim();
                return !string.IsNullOrEmpty(hidName) &&
                       (hidName.Contains(normalizedBle, StringComparison.OrdinalIgnoreCase) ||
                        normalizedBle.Contains(hidName, StringComparison.OrdinalIgnoreCase));
            });
            if (partial != null) return partial;
        }

        return hidCandidates.Count == 1 ? hidCandidates[0] : null;
    }
}

public sealed record NewRemoteProbeReport
{
    public DateTimeOffset GeneratedAt { get; init; } = DateTimeOffset.UtcNow;
    public string AppVersion { get; init; } = "unknown";
    public string WindowsVersion { get; init; } = "unknown";
    public string Architecture { get; init; } = "unknown";
    public bool IsAdministrator { get; init; }
    public string UserBrandName { get; init; } = string.Empty;
    public string UserModelLabel { get; init; } = string.Empty;
    public string UserNotes { get; init; } = string.Empty;
    public NewRemoteProbeDeviceMetadata BleMetadata { get; init; } = new();
    public IReadOnlyList<NewRemoteProbeGattService> GattServices { get; init; } = [];
    public NewRemoteProbeAtvvSummary Atvv { get; init; } = new();
    public NewRemoteProbeHidCandidate? HidCandidate { get; init; }
    public bool EtwCaptureEnabled { get; init; }
    public bool BthPortRegistryConfigured { get; init; }
    public bool EtwRedactedObserved { get; init; }
    public ushort? EtwBoundAclHandle { get; init; }
    public IReadOnlyList<NewRemoteProbeButtonRecord> ButtonRecords { get; init; } = [];
    public NewRemoteProbeVoiceModeAttempt TapVoiceAttempt { get; init; } = new(NewRemoteProbeVoiceTestMode.TapMode);
    public NewRemoteProbeVoiceModeAttempt HoldVoiceAttempt { get; init; } = new(NewRemoteProbeVoiceTestMode.HoldMode);
    public NewRemoteProbeVoiceModeAttempt HostInitiatedVoiceAttempt { get; init; } = new(NewRemoteProbeVoiceTestMode.HostInitiatedMicOpen);
    public IReadOnlyList<string> ProbeLogLines { get; init; } = [];

    public string? ResolvedVidPid
    {
        get
        {
            if (!string.IsNullOrEmpty(BleMetadata.PnpVid) && !string.IsNullOrEmpty(BleMetadata.PnpPid))
                return $"{BleMetadata.PnpVid}:{BleMetadata.PnpPid}";
            return HidCandidate?.VidPidLabel;
        }
    }

    public string SuggestedFilename
    {
        get
        {
            string rawToken = (ResolvedVidPid ?? BleMetadata.BleName ?? "unknown")
                .Replace(':', '_')
                .Replace(' ', '-');
            var sb = new StringBuilder(rawToken.Length);
            foreach (char ch in rawToken)
            {
                if (char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-')
                    sb.Append(ch);
            }
            string safeToken = sb.Length == 0 ? "unknown" : sb.ToString();
            string stamp = GeneratedAt.ToUniversalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            return $"remote-buddy-probe-{safeToken}-{stamp}.log";
        }
    }

    public string RenderLogText()
    {
        var lines = new List<string>
        {
            "RemoteBuddy New Remote Probe Log",
            "probe_schema=2",
            "platform=windows",
            "privacy_note=gatt_hid_keycode_protocol_metadata_only_no_audio_or_transcripts",
            $"generated_at={GeneratedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)}",
            $"app_version={AppVersion}",
            $"windows_version={WindowsVersion}",
            $"architecture={Architecture}",
            $"is_administrator={IsAdministrator.ToString().ToLowerInvariant()}"
        };

        string trimmedBrand = UserBrandName.Trim();
        lines.Add($"user_brand_name={(string.IsNullOrEmpty(trimmedBrand) ? "not_provided" : FormatLogValue(trimmedBrand))}");
        string trimmedModel = UserModelLabel.Trim();
        lines.Add($"user_model_label={(string.IsNullOrEmpty(trimmedModel) ? "not_provided" : FormatLogValue(trimmedModel))}");
        string trimmedNotes = UserNotes.Trim().Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
        lines.Add($"user_notes={(string.IsNullOrEmpty(trimmedNotes) ? "none" : FormatLogValue(trimmedNotes))}");
        lines.Add(string.Empty);

        lines.Add("[BLE_IDENTITY]");
        lines.Add($"ble_name={BleMetadata.BleName ?? "none"}");
        lines.Add($"ble_address={(BleMetadata.BluetoothAddress != 0 ? $"0x{BleMetadata.BluetoothAddress:X12}" : "none")}");
        lines.Add($"manufacturer_2A29={BleMetadata.ManufacturerName ?? "unavailable"}");
        lines.Add($"model_number_2A24={BleMetadata.ModelNumber ?? "unavailable"}");
        lines.Add($"firmware_revision_2A26={BleMetadata.FirmwareRevision ?? "unavailable"}");
        lines.Add($"hardware_revision_2A27={BleMetadata.HardwareRevision ?? "unavailable"}");
        lines.Add($"software_revision_2A28={BleMetadata.SoftwareRevision ?? "unavailable"}");
        if (!string.IsNullOrEmpty(BleMetadata.PnpVid) && !string.IsNullOrEmpty(BleMetadata.PnpPid))
        {
            lines.Add($"pnp_id_2A50={BleMetadata.PnpVid}:{BleMetadata.PnpPid} version={BleMetadata.PnpProductVersion ?? "none"} raw={BleMetadata.PnpIdRawHex ?? "none"}");
        }
        else
        {
            lines.Add($"pnp_id_2A50={BleMetadata.PnpIdRawHex ?? "unavailable"}");
        }
        if (BleMetadata.BatteryLevelPercent is { } battery)
            lines.Add($"battery_2A19={battery}%");
        if (BleMetadata.GattMaxPduBytes is { } pdu)
            lines.Add($"gatt_max_pdu_bytes={pdu}");
        lines.Add(string.Empty);

        lines.Add("[GATT_SERVICES]");
        if (GattServices.Count == 0)
        {
            lines.Add("none");
        }
        else
        {
            foreach (var service in GattServices)
            {
                string serviceHandle = service.AttributeHandle is { } sh ? $" handle=0x{sh:X4}" : string.Empty;
                lines.Add($"SERVICE uuid={service.Uuid}{serviceHandle}");
                foreach (var ch in service.Characteristics)
                {
                    string props = string.Join(",", ch.Properties);
                    string handlePart = ch.AttributeHandle is { } chHandle ? $" handle=0x{chHandle:X4}" : string.Empty;
                    string detail = $"  CHAR uuid={ch.Uuid}{handlePart} props={props}";
                    if (!string.IsNullOrEmpty(ch.ReadValueUtf8))
                        detail += $" utf8={FormatLogValue(ch.ReadValueUtf8)}";
                    if (!string.IsNullOrEmpty(ch.ReadValueHex))
                        detail += $" hex={ch.ReadValueHex}";
                    lines.Add(detail);
                }
            }
        }
        lines.Add(string.Empty);

        lines.Add("[ATVV_PROBE]");
        lines.Add($"service_uuid={ATVVProtocol.ServiceUuid.ToString().ToUpperInvariant()}");
        lines.Add($"service_detected={Atvv.ServiceDetected.ToString().ToLowerInvariant()}");
        lines.Add($"tx_found={Atvv.TransmitCharacteristicFound.ToString().ToLowerInvariant()} audio_found={Atvv.AudioCharacteristicFound.ToString().ToLowerInvariant()} control_found={Atvv.ControlCharacteristicFound.ToString().ToLowerInvariant()}");
        if (!string.IsNullOrEmpty(Atvv.GetCapsRequestHex))
            lines.Add($"get_caps_tx={Atvv.GetCapsRequestHex}");
        if (!string.IsNullOrEmpty(Atvv.GetCapsResponseHex))
            lines.Add($"get_caps_rx={Atvv.GetCapsResponseHex}");
        if (!string.IsNullOrEmpty(Atvv.ParsedVersion))
        {
            lines.Add($"parsed_version={Atvv.ParsedVersion} codecs={Atvv.ParsedCodecsHex ?? "unknown"} interaction={Atvv.ParsedInteractionHex ?? "unknown"} frame_size={Atvv.ParsedFrameSize?.ToString(CultureInfo.InvariantCulture) ?? "unknown"} sample_rate_hz={Atvv.ParsedSampleRateHz?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}");
        }
        if (!string.IsNullOrEmpty(Atvv.ErrorDescription))
            lines.Add($"error={Atvv.ErrorDescription}");
        lines.Add(string.Empty);

        lines.Add("[HID_DEVICE]");
        lines.Add($"etw_capture_enabled={EtwCaptureEnabled.ToString().ToLowerInvariant()}");
        lines.Add($"bthport_registry_configured={BthPortRegistryConfigured.ToString().ToLowerInvariant()}");
        lines.Add($"etw_redacted_observed={EtwRedactedObserved.ToString().ToLowerInvariant()}");
        if (EtwBoundAclHandle is { } aclHandle)
            lines.Add($"etw_bound_acl_handle=0x{aclHandle:X4}");
        if (HidCandidate is { } hid)
        {
            lines.Add($"product_name={hid.Name}");
            lines.Add($"vid_pid={hid.VidPidLabel}");
            lines.Add($"hid_version={(hid.VersionNumber is { } ver ? $"0x{ver:X4}" : "unknown")}");
            lines.Add($"transport={hid.Transport ?? "unknown"}");
            lines.Add($"bluetooth_address={(hid.BluetoothAddress != 0 ? $"0x{hid.BluetoothAddress:X12}" : "none")}");
            lines.Add($"container_id={(hid.ContainerId?.ToString() ?? "none")}");
            lines.Add($"collections={hid.CollectionsSummary}");
            lines.Add($"report_descriptor_hex={hid.ReportDescriptorHex ?? "unavailable"}");
        }
        else
        {
            lines.Add("none");
        }
        lines.Add(string.Empty);

        lines.Add("[BUTTON_CAPTURE]");
        if (ButtonRecords.Count == 0)
        {
            lines.Add("none");
        }
        else
        {
            foreach (var record in ButtonRecords)
            {
                string noteText = record.UserNote.Trim().Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
                string header = $"BUTTON id={record.LogIdentifier} status={record.Status.ToLogValue()} hid_events={record.HidEvents.Count} win_key_events={record.WindowsKeyEvents.Count} etw_events={record.EtwEvents.Count}";
                if (!string.IsNullOrEmpty(noteText))
                    header += $" note={FormatLogValue(noteText)}";
                lines.Add(header);

                foreach (var evt in record.HidEvents.Take(12))
                {
                    if (evt.Kind == "keyboard")
                    {
                        lines.Add($"  HID +{evt.ElapsedMilliseconds}ms KEYBOARD source={evt.Source} vk=0x{evt.VirtualKey ?? 0:X2} make=0x{evt.MakeCode ?? 0:X2} down={evt.IsKeyDown?.ToString().ToLowerInvariant() ?? "unknown"} name={evt.KeyName ?? "unknown"}");
                    }
                    else
                    {
                        string page = evt.UsagePage is { } p ? $"0x{p:X4}" : "unknown";
                        string usage = evt.Usage is { } u ? $"0x{u:X4}" : "unknown";
                        lines.Add($"  HID +{evt.ElapsedMilliseconds}ms REPORT source={evt.Source} id={evt.ReportId} page={page} usage={usage} bytes={evt.ByteCount ?? 0} hex={evt.RawHex ?? ""}");
                    }
                }
                foreach (var etwEvt in record.EtwEvents.Take(12))
                {
                    if (etwEvt.IsRedacted)
                    {
                        lines.Add($"  ETW +{etwEvt.ElapsedMilliseconds}ms REDACTED opcode=0x{etwEvt.Opcode:X2} attr=0x{etwEvt.AttributeHandle:X4} expected_bytes={etwEvt.ExpectedByteCount ?? 0}");
                    }
                    else
                    {
                        lines.Add($"  ETW +{etwEvt.ElapsedMilliseconds}ms REPORT opcode=0x{etwEvt.Opcode:X2} attr=0x{etwEvt.AttributeHandle:X4} bytes={etwEvt.ByteCount ?? 0} hex={etwEvt.RawHex ?? ""}");
                    }
                }
                foreach (var keyEvt in record.WindowsKeyEvents.Take(12))
                {
                    if (keyEvt.Kind == "appCommand")
                    {
                        lines.Add($"  WIN_KEY +{keyEvt.ElapsedMilliseconds}ms appCommand cmd={keyEvt.AppCommandId?.ToString(CultureInfo.InvariantCulture) ?? "unknown"} name={keyEvt.KeyName ?? "unknown"}");
                    }
                    else
                    {
                        string line = $"  WIN_KEY +{keyEvt.ElapsedMilliseconds}ms {keyEvt.Kind} vk=0x{keyEvt.VirtualKey ?? 0:X2}";
                        if (!string.IsNullOrEmpty(keyEvt.KeyName))
                            line += $" name={keyEvt.KeyName}";
                        if (!string.IsNullOrEmpty(keyEvt.Modifiers))
                            line += $" mods={keyEvt.Modifiers}";
                        lines.Add(line);
                    }
                }
            }
        }
        lines.Add(string.Empty);

        lines.Add("[VOICE_MODE_DETECTION]");
        lines.Add($"atvv_interaction_capability={Atvv.ParsedInteractionHex ?? "unknown"}");
        lines.Add($"tap_mode_result={TapVoiceAttempt.Result.ToLogValue()}");
        lines.Add($"hold_mode_result={HoldVoiceAttempt.Result.ToLogValue()}");
        lines.Add($"host_initiated_mic_open_result={HostInitiatedVoiceAttempt.Result.ToLogValue()}");
        AppendVoiceAttemptLines(TapVoiceAttempt, lines);
        AppendVoiceAttemptLines(HoldVoiceAttempt, lines);
        AppendVoiceAttemptLines(HostInitiatedVoiceAttempt, lines);
        lines.Add(string.Empty);

        if (ProbeLogLines.Count > 0)
        {
            lines.Add("[TIMELINE]");
            int start = Math.Max(0, ProbeLogLines.Count - 100);
            for (int i = start; i < ProbeLogLines.Count; i++)
            {
                lines.Add(ProbeLogLines[i]);
            }
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static void AppendVoiceAttemptLines(NewRemoteProbeVoiceModeAttempt attempt, List<string> lines)
    {
        lines.Add($"VOICE_TEST mode={attempt.Mode.ToLogValue()} tested={attempt.Tested.ToString().ToLowerInvariant()} result={attempt.Result.ToLogValue()} result_basis={attempt.EvaluationReason} audio_packets={attempt.AudioStreamStats.PacketCount} audio_bytes={attempt.AudioStreamStats.TotalBytes} audio_duration_ms={attempt.AudioStreamStats.StreamDurationMilliseconds} audio_max_burst_ms={attempt.AudioStreamStats.MaxContinuousStreamDurationMilliseconds}");
        if (!attempt.Tested) return;

        lines.Add($"  host_sent_mic_open={attempt.HostSentMicOpen.ToString().ToLowerInvariant()} host_mic_open_trigger={attempt.HostMicOpenTrigger} device_sent_audio_stop={attempt.DeviceSentAudioStop.ToString().ToLowerInvariant()}");
        if (attempt.ObservedSessionIds.Count > 0)
        {
            string sessions = string.Join(",", attempt.ObservedSessionIds.Select(id => $"0x{id:X2}"));
            lines.Add($"  observed_session_ids={sessions}");
        }
        if (attempt.AudioStreamStats.MinPacketBytes is { } minB && attempt.AudioStreamStats.MaxPacketBytes is { } maxB)
            lines.Add($"  audio_packet_bytes_range={minB}..{maxB}");
        if (attempt.AudioStreamStats.CharacteristicUuids.Count > 0)
            lines.Add($"  audio_characteristics={string.Join(",", attempt.AudioStreamStats.CharacteristicUuids)}");
        if (attempt.AudioStreamStats.FirstPacketElapsedMilliseconds is { } firstMs &&
            attempt.AudioStreamStats.LastPacketElapsedMilliseconds is { } lastMs)
            lines.Add($"  audio_stream_span_ms={firstMs}..{lastMs}");
        if (attempt.AudioStreamStats.SampleHeaderPrefixesHex.Count > 0)
            lines.Add($"  audio_header_prefixes={string.Join(" | ", attempt.AudioStreamStats.SampleHeaderPrefixesHex)}");

        foreach (var evt in attempt.ControlEvents.Take(40))
        {
            if (evt.PayloadHex != null)
            {
                lines.Add($"  GATT +{evt.ElapsedMilliseconds}ms {evt.Direction.ToUpperInvariant()} uuid={evt.CharacteristicUuid} bytes={evt.ByteCount} hex={evt.PayloadHex}");
            }
            else
            {
                string label = evt.Classification ?? NewRemoteProbeVoiceNotificationClassification.UnknownCharacteristicNotify.ToLogValue();
                lines.Add($"  GATT +{evt.ElapsedMilliseconds}ms {evt.Direction.ToUpperInvariant()} uuid={evt.CharacteristicUuid} bytes={evt.ByteCount} classification={label} payload=redacted");
            }
        }
        foreach (var evt in attempt.HidEvents.Take(20))
        {
            if (evt.Kind == "keyboard")
            {
                lines.Add($"  HID +{evt.ElapsedMilliseconds}ms KEYBOARD source={evt.Source} vk=0x{evt.VirtualKey ?? 0:X2} down={evt.IsKeyDown?.ToString().ToLowerInvariant() ?? "unknown"}");
            }
            else
            {
                lines.Add($"  HID +{evt.ElapsedMilliseconds}ms REPORT source={evt.Source} id={evt.ReportId} bytes={evt.ByteCount ?? 0} hex={evt.RawHex ?? ""}");
            }
        }
        foreach (var keyEvt in attempt.WindowsKeyEvents.Take(12))
        {
            lines.Add($"  WIN_KEY +{keyEvt.ElapsedMilliseconds}ms {keyEvt.CompactSummary}");
        }
    }

    internal static string FormatLogValue(string value)
    {
        string escaped = value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
        return $"\"{escaped}\"";
    }
}
