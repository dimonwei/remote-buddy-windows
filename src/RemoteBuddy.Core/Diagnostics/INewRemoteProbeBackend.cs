// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using RemoteBuddy.Core.Protocols;

namespace RemoteBuddy.Core.Diagnostics;

public sealed record NewRemoteProbeBleResult(
    bool Success,
    string? ErrorMessage,
    NewRemoteProbeDeviceMetadata Metadata,
    IReadOnlyList<NewRemoteProbeGattService> GattServices,
    NewRemoteProbeAtvvSummary AtvvSummary,
    ATVVCapabilities? ParsedAtvvCapabilities,
    ushort? AtvvAudioAttributeHandle,
    string? ReportDescriptorHex);

public sealed record NewRemoteProbeEtwStartResult(
    bool Started,
    ushort? BoundAclHandle,
    string? ErrorMessage);

public interface INewRemoteProbeBackend : IDisposable
{
    bool IsAdministrator { get; }
    bool IsBthPortRegistryConfigured { get; }

    Task<bool> IsBluetoothAvailableAsync(CancellationToken ct = default);
    Task<IReadOnlyList<NewRemoteProbeBleCandidate>> DiscoverBleCandidatesAsync(CancellationToken ct = default);
    IReadOnlyList<NewRemoteProbeHidCandidate> DiscoverHidCandidates();

    Task<NewRemoteProbeBleResult> ProbeBluetoothAsync(
        NewRemoteProbeBleCandidate candidate,
        Action<string> log,
        CancellationToken ct = default);

    Task<(bool Started, string? ErrorMessage)> StartHidCaptureAsync(
        NewRemoteProbeHidCandidate candidate,
        nint windowHandle,
        Action<NewRemoteProbeHidEventSample> onHidEvent,
        Action<string> log);

    void ProcessRawInput(nint lParam);
    void StopHidCapture(nint windowHandle);

    Task<NewRemoteProbeEtwStartResult> StartEtwCaptureAsync(
        NewRemoteProbeBleCandidate? bleCandidate,
        ushort? excludedAudioAttributeHandle,
        Action<NewRemoteProbeEtwEvent> onEtwEvent,
        Action<string> log,
        CancellationToken ct = default);

    void StopEtwCapture();
    bool TryConfigureBthPortRegistry();
    Task<(bool Success, string Message)> RestartBluetoothAdapterAsync();
    bool RestartAsAdministrator();
    void OpenBluetoothSettings();

    Task StartVoiceCaptureAsync(
        NewRemoteProbeVoiceTestMode mode,
        Action<NewRemoteProbeVoicePacketEvent> onControlPacket,
        Action<string, byte[]> onAudioPacket,
        Action<string> onHostMicOpenSent,
        Action<byte[]> onObservedControlFrame,
        Action<string> log,
        CancellationToken ct = default);

    Task StopVoiceCaptureAsync(
        bool shouldSendMicClose,
        byte sessionId,
        Action<NewRemoteProbeVoicePacketEvent> onControlPacket,
        Action<string> log);

    void StopAll();
}
