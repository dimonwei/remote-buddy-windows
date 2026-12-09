// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using RemoteBuddy.App.Services;
using RemoteBuddy.Core.Diagnostics;
using RemoteBuddy.Core.Protocols;
using RemoteBuddy.App.Resources;

namespace RemoteBuddy.App.ViewModels;

public sealed partial class ProbeButtonItemViewModel : ObservableObject
{
    public NewRemoteProbeButtonRecord Record { get; }
    public string Id => Record.Id;
    public NewRemoteProbeButtonSlot? Slot => Record.Slot;
    public string Title => Record.Slot is { } slot ? slot.GetDisplayName() : (Record.CustomLabel ?? Record.Id);
    public bool IsStandard => Record.Slot.HasValue;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusKind))]
    [NotifyPropertyChangedFor(nameof(StatusColorHex))]
    [NotifyPropertyChangedFor(nameof(CompactBadge))]
    [NotifyPropertyChangedFor(nameof(HasCompactBadge))]
    private NewRemoteProbeButtonStatus _status;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompactBadge))]
    [NotifyPropertyChangedFor(nameof(HasCompactBadge))]
    private int _eventRevision;

    /// <summary>
    /// 按键格右侧的状态标记。
    ///
    /// 直接给出矢量图标种类，由 XAML 里的 Icon 控件画出来 ——
    /// 不再拼图标字体的私有区码位（那套做法在非 100% 缩放下笔画会发毛，
    /// 缺码位时还是个空方框）。
    /// </summary>
    public IconKind StatusKind => Status switch
    {
        NewRemoteProbeButtonStatus.Captured => IconKind.Check,
        NewRemoteProbeButtonStatus.NoEvent => IconKind.Warning,
        NewRemoteProbeButtonStatus.NotPresent => IconKind.Remove,
        _ => IconKind.Circle
    };

    /// <summary>
    /// 状态色。⚠️ 用主题映射表里认得的色值（成功绿 / 警告琥珀 / 次要灰），
    /// 这样 <c>ThemeBrushConverter</c> 会把它换成浅色主题该用的深一档颜色；
    /// 写死 #44FF88 这种荧光色在白底上根本看不清。
    /// </summary>
    public string StatusColorHex => Status switch
    {
        NewRemoteProbeButtonStatus.Captured => "#30D158",
        NewRemoteProbeButtonStatus.NoEvent => "#FF9F0A",
        NewRemoteProbeButtonStatus.NotPresent => "#8E8E93",
        _ => "#8E8E93"
    };

    public string CompactBadge
    {
        get
        {
            var firstReport = Record.HidEvents.FirstOrDefault(e => e.Kind == "report" && !string.IsNullOrEmpty(e.RawHex));
            if (firstReport != null) return $"HID {firstReport.RawHex}";

            var firstEtw = Record.EtwEvents.FirstOrDefault(e => !e.IsRedacted);
            if (firstEtw != null) return firstEtw.CompactSummary;

            var firstHidKey = Record.HidEvents.FirstOrDefault(e => e.Kind == "keyboard");
            if (firstHidKey != null) return firstHidKey.CompactSummary;

            var firstWinKey = Record.WindowsKeyEvents.FirstOrDefault();
            if (firstWinKey != null) return firstWinKey.CompactSummary;

            return Status switch
            {
                NewRemoteProbeButtonStatus.NotPresent => "无此按钮",
                NewRemoteProbeButtonStatus.NoEvent => "按了无反应",
                _ => string.Empty
            };
        }
    }

    public bool HasCompactBadge => !string.IsNullOrEmpty(CompactBadge);

    public ProbeButtonItemViewModel(NewRemoteProbeButtonRecord record)
    {
        Record = record;
        _status = record.Status;
    }

    public void SyncFromRecord()
    {
        Status = Record.Status;
        EventRevision++;
    }
}

public sealed partial class ProbeStepIndicatorViewModel : ObservableObject
{
    public NewRemoteProbeStep Step { get; }
    public int Number => (int)Step + 1;
    public string Title => Step.GetTitle();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BadgeColorHex))]
    [NotifyPropertyChangedFor(nameof(TitleColorHex))]
    private bool _isCurrent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BadgeColorHex))]
    [NotifyPropertyChangedFor(nameof(TitleColorHex))]
    private bool _isCompleted;

    public string BadgeColorHex => IsCurrent ? "#007ACC" : (IsCompleted ? "#00CC66" : "#666666");
    public string TitleColorHex => IsCurrent ? "#FFFFFF" : "#AAAAAA";

    public ProbeStepIndicatorViewModel(NewRemoteProbeStep step)
    {
        Step = step;
    }
}

public partial class NewRemoteProbeViewModel : ObservableObject, IDisposable
{
    private const int MaxButtonEventsPerSlot = 20;
    private const int MaxVoiceControlEvents = 80;
    private const int MaxVoiceHidEvents = 40;
    private const int MaxVoiceKeyEvents = 20;

    private readonly INewRemoteProbeBackend _backend;
    private readonly string _appVersion;
    private readonly string _architecture;
    private readonly Func<string, bool> _clipboardWriter;
    private readonly Func<string, string, string?> _saveFileDialogAction;
    private readonly long _sessionStartTickMs = Environment.TickCount64;

    private long _buttonCaptureStartTickMs = Environment.TickCount64;
    private long _voiceCaptureStartTickMs = Environment.TickCount64;
    private nint _windowHandle;
    private CancellationTokenSource? _bleProbeCts;
    private string? _discoveredReportDescriptorHex;
    private ushort? _atvvAudioAttributeHandle;
    private bool _suppressEtwToggleHandler;
    private bool _etwUsedInSession;
    private bool _disposed;

    public ObservableCollection<ProbeStepIndicatorViewModel> StepIndicators { get; } =
        new(Enum.GetValues<NewRemoteProbeStep>().Select(s => new ProbeStepIndicatorViewModel(s)));

    public ObservableCollection<NewRemoteProbeBleCandidate> BleCandidates { get; } = new();
    public ObservableCollection<NewRemoteProbeHidCandidate> HidCandidates { get; } = new();
    public ObservableCollection<ProbeButtonItemViewModel> StandardButtonItems { get; } = new();
    public ObservableCollection<ProbeButtonItemViewModel> CustomButtonItems { get; } = new();
    public ObservableCollection<string> RecentCapturedEventLines { get; } = new();

    private readonly List<string> _probeLogLines = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoBack))]
    [NotifyPropertyChangedFor(nameof(CanProceed))]
    [NotifyPropertyChangedFor(nameof(NextButtonLabel))]
    [NotifyPropertyChangedFor(nameof(IsSelectDeviceStep))]
    [NotifyPropertyChangedFor(nameof(IsProbeBluetoothStep))]
    [NotifyPropertyChangedFor(nameof(IsStandardButtonsStep))]
    [NotifyPropertyChangedFor(nameof(IsCustomButtonsStep))]
    [NotifyPropertyChangedFor(nameof(IsCaptureVoiceStep))]
    [NotifyPropertyChangedFor(nameof(IsReviewAndExportStep))]
    [NotifyPropertyChangedFor(nameof(ShouldInterceptWindowKeys))]
    [NotifyPropertyChangedFor(nameof(ShowRemainingStandardHint))]
    private NewRemoteProbeStep _currentStep = NewRemoteProbeStep.SelectDevice;

    public bool IsSelectDeviceStep => CurrentStep == NewRemoteProbeStep.SelectDevice;
    public bool IsProbeBluetoothStep => CurrentStep == NewRemoteProbeStep.ProbeBluetooth;
    public bool IsStandardButtonsStep => CurrentStep == NewRemoteProbeStep.CaptureStandardButtons;
    public bool IsCustomButtonsStep => CurrentStep == NewRemoteProbeStep.CaptureCustomButtons;
    public bool IsCaptureVoiceStep => CurrentStep == NewRemoteProbeStep.CaptureVoice;
    public bool IsReviewAndExportStep => CurrentStep == NewRemoteProbeStep.ReviewAndExport;
    public bool ShouldInterceptWindowKeys =>
        IsStandardButtonsStep || (IsCustomButtonsStep && IsCapturingFreeformButton) || (IsCaptureVoiceStep && ActiveVoiceTestMode != null);

    [ObservableProperty]
    private bool _isBluetoothAvailable;

    [ObservableProperty]
    private bool _isAdministrator;

    [ObservableProperty]
    private bool _isBthPortRegistryConfigured;

    [ObservableProperty]
    private string _userBrandName = string.Empty;

    [ObservableProperty]
    private string _userModelLabel = string.Empty;

    [ObservableProperty]
    private string _userNotes = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProceed))]
    [NotifyPropertyChangedFor(nameof(CanQuickButtonTest))]
    private NewRemoteProbeBleCandidate? _selectedBleCandidate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProceed))]
    [NotifyPropertyChangedFor(nameof(CanQuickButtonTest))]
    private NewRemoteProbeHidCandidate? _selectedHidCandidate;

    [ObservableProperty]
    private bool _isRefreshingDevices;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProceed))]
    [NotifyPropertyChangedFor(nameof(BleStatusText))]
    [NotifyPropertyChangedFor(nameof(BleStatusColorHex))]
    private bool _isProbingBluetooth;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BleStatusText))]
    [NotifyPropertyChangedFor(nameof(BleStatusColorHex))]
    private string? _bleProbeError;

    [ObservableProperty]
    private NewRemoteProbeDeviceMetadata _bleMetadata = new();

    [ObservableProperty]
    private IReadOnlyList<NewRemoteProbeGattService> _gattServices = [];

    [ObservableProperty]
    private NewRemoteProbeAtvvSummary _atvvSummary = new();

    [ObservableProperty]
    private string? _hidCaptureError;

    [ObservableProperty]
    private string _activeButtonId = NewRemoteProbeButtonSlot.Ok.GetLogId();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveButtonDisplayName))]
    [NotifyPropertyChangedFor(nameof(ActiveButtonIsStandard))]
    private ProbeButtonItemViewModel? _activeButtonItem;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompletedStandardButtonCount))]
    [NotifyPropertyChangedFor(nameof(RemainingStandardButtonCount))]
    [NotifyPropertyChangedFor(nameof(AllStandardButtonsResolved))]
    [NotifyPropertyChangedFor(nameof(StandardProgressText))]
    [NotifyPropertyChangedFor(nameof(RemainingStandardHintText))]
    [NotifyPropertyChangedFor(nameof(ShowRemainingStandardHint))]
    [NotifyPropertyChangedFor(nameof(CanProceed))]
    [NotifyPropertyChangedFor(nameof(NoResponseStandardButtonCount))]
    [NotifyPropertyChangedFor(nameof(ShouldSuggestEtwRecovery))]
    [NotifyPropertyChangedFor(nameof(EtwDisclosureHeader))]
    private int _standardResolutionRevision;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProceed))]
    [NotifyPropertyChangedFor(nameof(CanSaveFreeformButton))]
    [NotifyPropertyChangedFor(nameof(ShouldInterceptWindowKeys))]
    private bool _isCapturingFreeformButton;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProceed))]
    [NotifyPropertyChangedFor(nameof(CanSaveFreeformButton))]
    private string _freeformButtonLabel = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProceed))]
    private int _freeformEventCount;

    private readonly List<NewRemoteProbeHidEventSample> _freeformHidEvents = [];
    private readonly List<NewRemoteProbeWindowsKeyEvent> _freeformWinKeyEvents = [];
    private readonly List<NewRemoteProbeEtwEvent> _freeformEtwEvents = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShouldSuggestEtwRecovery))]
    [NotifyPropertyChangedFor(nameof(EtwDisclosureHeader))]
    private bool _etwCaptureEnabled;

    [ObservableProperty]
    private bool _isEtwRecoveryExpanded;

    [ObservableProperty]
    private bool _etwRedactedObserved;

    [ObservableProperty]
    private ushort? _etwBoundAclHandle;

    [ObservableProperty]
    private string _etwStatusText = "未启用";

    [ObservableProperty]
    private string _etwActionStatusMessage = string.Empty;

    [ObservableProperty]
    private bool _isRestartingBluetoothAdapter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTapVoiceActive))]
    [NotifyPropertyChangedFor(nameof(IsHoldVoiceActive))]
    [NotifyPropertyChangedFor(nameof(IsHostOpenVoiceActive))]
    [NotifyPropertyChangedFor(nameof(ShouldInterceptWindowKeys))]
    private NewRemoteProbeVoiceTestMode? _activeVoiceTestMode;

    public bool IsTapVoiceActive => ActiveVoiceTestMode == NewRemoteProbeVoiceTestMode.TapMode;
    public bool IsHoldVoiceActive => ActiveVoiceTestMode == NewRemoteProbeVoiceTestMode.HoldMode;
    public bool IsHostOpenVoiceActive => ActiveVoiceTestMode == NewRemoteProbeVoiceTestMode.HostInitiatedMicOpen;

    public NewRemoteProbeVoiceModeAttempt TapVoiceAttempt { get; private set; } = new(NewRemoteProbeVoiceTestMode.TapMode);
    public NewRemoteProbeVoiceModeAttempt HoldVoiceAttempt { get; private set; } = new(NewRemoteProbeVoiceTestMode.HoldMode);
    public NewRemoteProbeVoiceModeAttempt HostInitiatedVoiceAttempt { get; private set; } = new(NewRemoteProbeVoiceTestMode.HostInitiatedMicOpen);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TapVoiceResultText))]
    [NotifyPropertyChangedFor(nameof(TapVoiceResultColorHex))]
    [NotifyPropertyChangedFor(nameof(TapVoiceStatsText))]
    [NotifyPropertyChangedFor(nameof(HoldVoiceResultText))]
    [NotifyPropertyChangedFor(nameof(HoldVoiceResultColorHex))]
    [NotifyPropertyChangedFor(nameof(HoldVoiceStatsText))]
    [NotifyPropertyChangedFor(nameof(HostOpenVoiceResultText))]
    [NotifyPropertyChangedFor(nameof(HostOpenVoiceResultColorHex))]
    [NotifyPropertyChangedFor(nameof(HostOpenVoiceStatsText))]
    private int _voiceUiRevision;

    [ObservableProperty]
    private string _renderedReportText = string.Empty;

    [ObservableProperty]
    private string _exportFeedback = string.Empty;

    [ObservableProperty]
    private bool _didCopyReport;

    public event Action? RequestClose;

    public NewRemoteProbeViewModel(
        INewRemoteProbeBackend backend,
        string appVersion,
        string architecture,
        Func<string, bool>? clipboardWriter = null,
        Func<string, string, string?>? saveFileDialogAction = null)
    {
        _backend = backend;
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? "unknown" : appVersion;
        _architecture = string.IsNullOrWhiteSpace(architecture) ? "unknown" : architecture;
        _clipboardWriter = clipboardWriter ?? DefaultWriteClipboard;
        _saveFileDialogAction = saveFileDialogAction ?? DefaultSaveFileDialog;

        foreach (var slot in Enum.GetValues<NewRemoteProbeButtonSlot>())
        {
            var item = new ProbeButtonItemViewModel(new NewRemoteProbeButtonRecord(slot));
            StandardButtonItems.Add(item);
        }
        SelectButtonItem(StandardButtonItems[0]);
        UpdateStepIndicators();
        IsAdministrator = _backend.IsAdministrator;
        IsBthPortRegistryConfigured = _backend.IsBthPortRegistryConfigured;
    }

    public bool HasBleCandidates => BleCandidates.Count > 0;
    public bool HasHidCandidates => HidCandidates.Count > 0;
    public bool HasCustomButtonItems => CustomButtonItems.Count > 0;
    public bool HasRecentEvents => RecentCapturedEventLines.Count > 0;

    public int CompletedStandardButtonCount => StandardButtonItems.Count(b => b.Status != NewRemoteProbeButtonStatus.Pending);
    public int RemainingStandardButtonCount => StandardButtonItems.Count - CompletedStandardButtonCount;
    public bool AllStandardButtonsResolved => StandardButtonItems.Count > 0 && RemainingStandardButtonCount == 0;
    public int NoResponseStandardButtonCount => StandardButtonItems.Count(b => b.Status == NewRemoteProbeButtonStatus.NoEvent);
    public bool ShouldSuggestEtwRecovery => NoResponseStandardButtonCount > 0 && !EtwCaptureEnabled;
    public bool ShowRemainingStandardHint => IsStandardButtonsStep && !AllStandardButtonsResolved;

    public string StandardProgressText => $"已完成 {CompletedStandardButtonCount} / {StandardButtonItems.Count}";
    public string RemainingStandardHintText => $"还有 {RemainingStandardButtonCount} 个标配按键未测试或标记无此按钮";
    public string ActiveButtonDisplayName => ActiveButtonItem?.Title ?? string.Empty;
    public bool ActiveButtonIsStandard => ActiveButtonItem?.IsStandard == true;

    public bool HasUnsavedFreeformDraft =>
        IsCapturingFreeformButton &&
        (!string.IsNullOrWhiteSpace(FreeformButtonLabel) ||
         _freeformHidEvents.Count > 0 ||
         _freeformWinKeyEvents.Count > 0 ||
         _freeformEtwEvents.Count > 0);

    public bool CanSaveFreeformButton =>
        IsCapturingFreeformButton && !string.IsNullOrWhiteSpace(FreeformButtonLabel);

    public string EtwDisclosureHeader => ShouldSuggestEtwRecovery
        ? "检测到有按键无响应：建议开启 BthPort ETW 蓝牙底层捕获以读取被 Windows 拦截的原始报文"
        : "按键检测不到？开启 BthPort ETW 蓝牙底层捕获（可选）";

    public string BleStatusText => IsProbingBluetooth
        ? "正在连接并读取 GATT 服务、设备信息 (DIS) 与 ATVV 语音能力…"
        : (BleProbeError == null ? "蓝牙与语音协议基础信息探测完成" : $"蓝牙探测遇到问题：{BleProbeError}");

    public string BleStatusColorHex => IsProbingBluetooth
        ? "#88CCFF"
        : (BleProbeError == null ? "#44FF88" : "#FFB347");

    public string BleSummaryName => BleMetadata.BleName ?? "-";
    public string BleSummaryAddress => BleMetadata.BluetoothAddress != 0
        ? NewRemoteProbeBleCandidate.FormatBluetoothAddress(BleMetadata.BluetoothAddress)
        : "-";
    public string BleSummaryPnpId => !string.IsNullOrEmpty(BleMetadata.PnpVid) && !string.IsNullOrEmpty(BleMetadata.PnpPid)
        ? $"{BleMetadata.PnpVid}:{BleMetadata.PnpPid}"
        : (BleMetadata.PnpIdRawHex ?? "-");
    public string BleSummaryFirmware => BleMetadata.FirmwareRevision ?? "-";
    public string BleSummaryManufacturer => BleMetadata.ManufacturerName ?? "-";
    public string BleSummaryServiceCount => GattServices.Count.ToString(CultureInfo.InvariantCulture);
    public string BleSummaryAtvv => AtvvSummary.ServiceDetected
        ? (!string.IsNullOrEmpty(AtvvSummary.ParsedVersion)
            ? $"ATVV {AtvvSummary.ParsedVersion} ({AtvvSummary.ParsedSampleRateHz ?? 0} Hz · interaction={AtvvSummary.ParsedInteractionHex ?? "?"})"
            : "已检测到 ATVV 服务")
        : "未检测到";

    public string TapVoiceResultText => FormatVoiceResult(TapVoiceAttempt.Result);
    public string TapVoiceResultColorHex => FormatVoiceResultColor(TapVoiceAttempt.Result);
    public string TapVoiceStatsText => FormatVoiceStats(TapVoiceAttempt);

    public string HoldVoiceResultText => FormatVoiceResult(HoldVoiceAttempt.Result);
    public string HoldVoiceResultColorHex => FormatVoiceResultColor(HoldVoiceAttempt.Result);
    public string HoldVoiceStatsText => FormatVoiceStats(HoldVoiceAttempt);

    public string HostOpenVoiceResultText => FormatVoiceResult(HostInitiatedVoiceAttempt.Result);
    public string HostOpenVoiceResultColorHex => FormatVoiceResultColor(HostInitiatedVoiceAttempt.Result);
    public string HostOpenVoiceStatsText => FormatVoiceStats(HostInitiatedVoiceAttempt);

    public bool CanGoBack => CurrentStep != NewRemoteProbeStep.SelectDevice;

    public bool CanProceed => CurrentStep switch
    {
        NewRemoteProbeStep.SelectDevice => SelectedBleCandidate != null || SelectedHidCandidate != null,
        NewRemoteProbeStep.ProbeBluetooth => !IsProbingBluetooth,
        NewRemoteProbeStep.CaptureStandardButtons => AllStandardButtonsResolved,
        NewRemoteProbeStep.CaptureCustomButtons => !HasUnsavedFreeformDraft,
        NewRemoteProbeStep.CaptureVoice => true,
        NewRemoteProbeStep.ReviewAndExport => true,
        _ => false
    };

    public string NextButtonLabel => CurrentStep switch
    {
        NewRemoteProbeStep.CaptureVoice => "生成文本日志",
        NewRemoteProbeStep.ReviewAndExport => "完成",
        _ => "继续"
    };

    /// <summary>
    /// 精简版入口：选好设备后直接开始「按一下试试」。
    ///
    /// 原来要依次走「蓝牙探测 → 12 颗标配键逐个标记 → 自定义键 → 语音协议 → 导出」五步，
    /// 那是给多型号适配用的采集流程。现在只服务 Chromecast 一款遥控器，键位固定，
    /// 这些信息本来就知道，用户只需要确认「按下去有反应」。所以跳过中间步骤，
    /// 直接进按键采集。
    /// </summary>
    public bool CanQuickButtonTest => SelectedBleCandidate != null || SelectedHidCandidate != null;

    [RelayCommand]
    public async Task QuickButtonTestAsync()
    {
        if (!CanQuickButtonTest || IsStandardButtonsStep) return;

        _bleProbeCts?.Cancel();
        IsProbingBluetooth = false;
        _buttonCaptureStartTickMs = Environment.TickCount64;
        CurrentStep = NewRemoteProbeStep.CaptureStandardButtons;
        await StartHidCaptureInternalAsync();
    }

    partial void OnSelectedBleCandidateChanged(NewRemoteProbeBleCandidate? value)
    {
        if (value != null && SelectedHidCandidate == null)
        {
            var match = NewRemoteProbeCandidateMatcher.BestHidMatch(value, HidCandidates.ToList());
            if (match != null)
            {
                SelectedHidCandidate = match;
            }
        }
    }

    partial void OnCurrentStepChanged(NewRemoteProbeStep value)
    {
        UpdateStepIndicators();
        RefreshRecentEventsPreview();
    }

    partial void OnEtwCaptureEnabledChanged(bool value)
    {
        if (_suppressEtwToggleHandler) return;
        if (value)
        {
            _ = StartEtwCaptureInternalAsync();
        }
        else
        {
            StopEtwCaptureInternal();
        }
    }

    public void AttachWindowHandle(nint hwnd)
    {
        _windowHandle = hwnd;
    }

    public async Task StartSessionAsync()
    {
        await RefreshDevicesAsync();
    }

    [RelayCommand]
    public async Task RefreshDevicesAsync()
    {
        if (IsRefreshingDevices) return;
        IsRefreshingDevices = true;
        try
        {
            IsBluetoothAvailable = await _backend.IsBluetoothAvailableAsync();
            IsAdministrator = _backend.IsAdministrator;
            IsBthPortRegistryConfigured = _backend.IsBthPortRegistryConfigured;

            var bleList = await _backend.DiscoverBleCandidatesAsync();
            var prevBleId = SelectedBleCandidate?.Id;
            BleCandidates.Clear();
            foreach (var c in bleList) BleCandidates.Add(c);
            OnPropertyChanged(nameof(HasBleCandidates));

            if (prevBleId != null)
            {
                SelectedBleCandidate = BleCandidates.FirstOrDefault(c => c.Id == prevBleId);
            }
            if (SelectedBleCandidate == null && BleCandidates.Count == 1)
            {
                SelectedBleCandidate = BleCandidates[0];
            }

            var hidList = _backend.DiscoverHidCandidates();
            var prevHidId = SelectedHidCandidate?.Id;
            HidCandidates.Clear();
            foreach (var h in hidList) HidCandidates.Add(h);
            OnPropertyChanged(nameof(HasHidCandidates));

            if (prevHidId != null)
            {
                SelectedHidCandidate = HidCandidates.FirstOrDefault(h => h.Id == prevHidId);
            }
            if (SelectedHidCandidate == null && SelectedBleCandidate != null)
            {
                SelectedHidCandidate = NewRemoteProbeCandidateMatcher.BestHidMatch(SelectedBleCandidate, hidList);
            }
            if (SelectedHidCandidate == null && HidCandidates.Count == 1)
            {
                SelectedHidCandidate = HidCandidates[0];
            }
        }
        finally
        {
            IsRefreshingDevices = false;
        }
    }

    [RelayCommand]
    public void OpenBluetoothSettings() => _backend.OpenBluetoothSettings();

    [RelayCommand]
    public async Task NextStepAsync()
    {
        if (!CanProceed) return;

        switch (CurrentStep)
        {
            case NewRemoteProbeStep.SelectDevice:
                CurrentStep = NewRemoteProbeStep.ProbeBluetooth;
                await RunBluetoothProbeAsync();
                break;

            case NewRemoteProbeStep.ProbeBluetooth:
                _bleProbeCts?.Cancel();
                IsProbingBluetooth = false;
                _buttonCaptureStartTickMs = Environment.TickCount64;
                CurrentStep = NewRemoteProbeStep.CaptureStandardButtons;
                await StartHidCaptureInternalAsync();
                break;

            case NewRemoteProbeStep.CaptureStandardButtons:
                CancelFreeformCapture();
                _buttonCaptureStartTickMs = Environment.TickCount64;
                CurrentStep = NewRemoteProbeStep.CaptureCustomButtons;
                if (SelectedHidCandidate != null)
                {
                    await EnsureHidCaptureActiveAsync();
                }
                break;

            case NewRemoteProbeStep.CaptureCustomButtons:
                CancelFreeformCapture();
                StopEtwCaptureInternal();
                CurrentStep = NewRemoteProbeStep.CaptureVoice;
                if (SelectedHidCandidate != null)
                {
                    await EnsureHidCaptureActiveAsync();
                }
                break;

            case NewRemoteProbeStep.CaptureVoice:
                await StopVoiceTestAsync();
                StopEtwCaptureInternal();
                _backend.StopHidCapture(_windowHandle);
                _hidCaptureStarted = false;
                RebuildRenderedReport();
                CurrentStep = NewRemoteProbeStep.ReviewAndExport;
                break;

            case NewRemoteProbeStep.ReviewAndExport:
                StopAll();
                RequestClose?.Invoke();
                break;
        }
    }

    [RelayCommand]
    public async Task PreviousStepAsync()
    {
        switch (CurrentStep)
        {
            case NewRemoteProbeStep.SelectDevice:
                break;

            case NewRemoteProbeStep.ProbeBluetooth:
                _bleProbeCts?.Cancel();
                IsProbingBluetooth = false;
                CurrentStep = NewRemoteProbeStep.SelectDevice;
                break;

            case NewRemoteProbeStep.CaptureStandardButtons:
                StopEtwCaptureInternal();
                _backend.StopHidCapture(_windowHandle);
                _hidCaptureStarted = false;
                CurrentStep = NewRemoteProbeStep.ProbeBluetooth;
                break;

            case NewRemoteProbeStep.CaptureCustomButtons:
                CancelFreeformCapture();
                _buttonCaptureStartTickMs = Environment.TickCount64;
                CurrentStep = NewRemoteProbeStep.CaptureStandardButtons;
                await EnsureHidCaptureActiveAsync();
                break;

            case NewRemoteProbeStep.CaptureVoice:
                await StopVoiceTestAsync();
                _buttonCaptureStartTickMs = Environment.TickCount64;
                CurrentStep = NewRemoteProbeStep.CaptureCustomButtons;
                await EnsureHidCaptureActiveAsync();
                break;

            case NewRemoteProbeStep.ReviewAndExport:
                CurrentStep = NewRemoteProbeStep.CaptureVoice;
                await EnsureHidCaptureActiveAsync();
                break;
        }
    }

    [RelayCommand]
    public async Task RetryBleProbeAsync()
    {
        if (IsProbingBluetooth) return;
        await RunBluetoothProbeAsync();
    }

    private async Task RunBluetoothProbeAsync()
    {
        _bleProbeCts?.Cancel();
        _bleProbeCts?.Dispose();
        _bleProbeCts = new CancellationTokenSource();
        var ct = _bleProbeCts.Token;

        BleProbeError = null;
        BleMetadata = new NewRemoteProbeDeviceMetadata();
        GattServices = [];
        AtvvSummary = new NewRemoteProbeAtvvSummary();
        _discoveredReportDescriptorHex = null;
        _atvvAudioAttributeHandle = null;
        _etwUsedInSession = false;
        EtwBoundAclHandle = null;
        EtwRedactedObserved = false;

        if (SelectedBleCandidate == null)
        {
            Log("BLE probe skipped: no BLE candidate selected");
            NotifyBleSummaryChanged();
            return;
        }

        IsProbingBluetooth = true;
        try
        {
            var result = await _backend.ProbeBluetoothAsync(SelectedBleCandidate, Log, ct);
            BleMetadata = result.Metadata;
            GattServices = result.GattServices;
            AtvvSummary = result.AtvvSummary;
            _discoveredReportDescriptorHex = result.ReportDescriptorHex;
            _atvvAudioAttributeHandle = result.AtvvAudioAttributeHandle;
            if (!result.Success)
            {
                BleProbeError = result.ErrorMessage ?? "蓝牙探测失败";
            }
            else if (!string.IsNullOrEmpty(result.ErrorMessage))
            {
                BleProbeError = result.ErrorMessage;
            }
            NotifyBleSummaryChanged();
        }
        catch (OperationCanceledException)
        {
            Log("BLE probe cancelled");
        }
        catch (Exception ex)
        {
            BleProbeError = ex.Message;
            Log($"BLE probe exception error={ex.Message}");
        }
        finally
        {
            IsProbingBluetooth = false;
            NotifyBleSummaryChanged();
        }
    }

    private void NotifyBleSummaryChanged()
    {
        OnPropertyChanged(nameof(BleSummaryName));
        OnPropertyChanged(nameof(BleSummaryAddress));
        OnPropertyChanged(nameof(BleSummaryPnpId));
        OnPropertyChanged(nameof(BleSummaryFirmware));
        OnPropertyChanged(nameof(BleSummaryManufacturer));
        OnPropertyChanged(nameof(BleSummaryServiceCount));
        OnPropertyChanged(nameof(BleSummaryAtvv));
    }

    private bool _hidCaptureStarted;

    private async Task StartHidCaptureInternalAsync()
    {
        HidCaptureError = null;
        _hidCaptureStarted = false;
        if (SelectedHidCandidate == null)
        {
            HidCaptureError = "未选择 HID 设备（仍可捕获窗口键盘事件或启用 ETW）";
            Log("HID capture skipped: no HID candidate selected");
            return;
        }

        var (started, error) = await _backend.StartHidCaptureAsync(
            SelectedHidCandidate,
            _windowHandle,
            sample => RunOnUi(() => HandleHidSample(sample)),
            Log);
        _hidCaptureStarted = started;
        if (!started)
        {
            HidCaptureError = error ?? "未能打开 HID 输入通道";
        }
    }

    private async Task EnsureHidCaptureActiveAsync()
    {
        if (SelectedHidCandidate != null && !_hidCaptureStarted)
        {
            await StartHidCaptureInternalAsync();
        }
    }

    public void ProcessRawInput(nint lParam)
    {
        if (IsStandardButtonsStep || IsCustomButtonsStep || (IsCaptureVoiceStep && ActiveVoiceTestMode != null))
        {
            _backend.ProcessRawInput(lParam);
        }
    }

    internal void HandleHidSample(NewRemoteProbeHidEventSample sample)
    {
        if (CurrentStep == NewRemoteProbeStep.CaptureVoice && ActiveVoiceTestMode is { } voiceMode)
        {
            var voiceAttempt = GetVoiceAttempt(voiceMode);
            if (voiceAttempt.HidEvents.Count < MaxVoiceHidEvents)
            {
                voiceAttempt.HidEvents.Add(sample);
                VoiceUiRevision++;
            }
            return;
        }

        if (!IsStandardButtonsStep && !IsCustomButtonsStep) return;

        if (IsCustomButtonsStep)
        {
            if (IsCapturingFreeformButton && _freeformHidEvents.Count < MaxButtonEventsPerSlot)
            {
                _freeformHidEvents.Add(sample);
                FreeformEventCount++;
                RefreshRecentEventsPreview();
            }
            return;
        }

        if (ActiveButtonItem is { IsStandard: true } item)
        {
            if (item.Record.HidEvents.Count < MaxButtonEventsPerSlot)
            {
                item.Record.HidEvents.Add(sample);
                if (sample.Kind != "keyboard" || sample.IsKeyDown != false || item.Record.HidEvents.Count == 1)
                {
                    item.Record.Status = NewRemoteProbeButtonStatus.Captured;
                }
                item.SyncFromRecord();
                StandardResolutionRevision++;
                RefreshRecentEventsPreview();
            }
        }
    }

    internal void HandleWindowsKeyEvent(NewRemoteProbeWindowsKeyEvent keyEvent)
    {
        if (CurrentStep == NewRemoteProbeStep.CaptureVoice && ActiveVoiceTestMode is { } voiceMode)
        {
            var attempt = GetVoiceAttempt(voiceMode);
            if (attempt.WindowsKeyEvents.Count < MaxVoiceKeyEvents)
            {
                attempt.WindowsKeyEvents.Add(keyEvent);
                VoiceUiRevision++;
            }
            return;
        }

        if (IsCustomButtonsStep)
        {
            if (IsCapturingFreeformButton && _freeformWinKeyEvents.Count < MaxButtonEventsPerSlot)
            {
                _freeformWinKeyEvents.Add(keyEvent);
                FreeformEventCount++;
                RefreshRecentEventsPreview();
            }
            return;
        }

        if (IsStandardButtonsStep && ActiveButtonItem is { IsStandard: true } item)
        {
            if (item.Record.WindowsKeyEvents.Count < MaxButtonEventsPerSlot)
            {
                item.Record.WindowsKeyEvents.Add(keyEvent);
                if (keyEvent.Kind != "keyUp" || item.Record.WindowsKeyEvents.Count == 1)
                {
                    item.Record.Status = NewRemoteProbeButtonStatus.Captured;
                }
                item.SyncFromRecord();
                StandardResolutionRevision++;
                RefreshRecentEventsPreview();
            }
        }
    }

    public void HandlePreviewKey(Key key, Key systemKey, ModifierKeys modifiers, bool isDown)
    {
        if (!ShouldInterceptWindowKeys) return;
        Key effectiveKey = key == Key.System ? systemKey : key;
        int vk = KeyInterop.VirtualKeyFromKey(effectiveKey);
        int elapsed = ElapsedSince(IsCaptureVoiceStep ? _voiceCaptureStartTickMs : _buttonCaptureStartTickMs);
        string? mods = modifiers == ModifierKeys.None ? null : modifiers.ToString();
        HandleWindowsKeyEvent(new NewRemoteProbeWindowsKeyEvent(
            ElapsedMilliseconds: elapsed,
            Kind: isDown ? "keyDown" : "keyUp",
            VirtualKey: vk,
            KeyName: effectiveKey.ToString(),
            Modifiers: mods));
    }

    public bool HandleAppCommand(int appCommandId)
    {
        if (!ShouldInterceptWindowKeys) return false;
        int elapsed = ElapsedSince(IsCaptureVoiceStep ? _voiceCaptureStartTickMs : _buttonCaptureStartTickMs);
        HandleWindowsKeyEvent(new NewRemoteProbeWindowsKeyEvent(
            ElapsedMilliseconds: elapsed,
            Kind: "appCommand",
            KeyName: DescribeAppCommand(appCommandId),
            AppCommandId: appCommandId));
        return true;
    }

    internal void HandleEtwEvent(NewRemoteProbeEtwEvent evt)
    {
        if (!IsStandardButtonsStep && !IsCustomButtonsStep) return;
        if (evt.IsRedacted) EtwRedactedObserved = true;

        if (IsCustomButtonsStep)
        {
            if (IsCapturingFreeformButton && _freeformEtwEvents.Count < MaxButtonEventsPerSlot)
            {
                _freeformEtwEvents.Add(evt);
                FreeformEventCount++;
                RefreshRecentEventsPreview();
            }
            return;
        }

        if (ActiveButtonItem is { IsStandard: true } item)
        {
            if (item.Record.EtwEvents.Count < MaxButtonEventsPerSlot)
            {
                item.Record.EtwEvents.Add(evt);
                if (evt.ShouldMarkButtonCaptured)
                {
                    item.Record.Status = NewRemoteProbeButtonStatus.Captured;
                }
                item.SyncFromRecord();
                StandardResolutionRevision++;
                RefreshRecentEventsPreview();
            }
        }
    }

    [RelayCommand]
    public void SelectButton(ProbeButtonItemViewModel? item)
    {
        if (item == null) return;
        CancelFreeformCapture();
        SelectButtonItem(item);
    }

    private void SelectButtonItem(ProbeButtonItemViewModel item)
    {
        foreach (var b in StandardButtonItems) b.IsSelected = ReferenceEquals(b, item);
        foreach (var b in CustomButtonItems) b.IsSelected = ReferenceEquals(b, item);
        ActiveButtonItem = item;
        ActiveButtonId = item.Id;
        _buttonCaptureStartTickMs = Environment.TickCount64;
        RefreshRecentEventsPreview();
    }

    [RelayCommand]
    public void MarkActiveButtonNoResponse()
    {
        if (ActiveButtonItem is not { IsStandard: true } item) return;
        item.Record.Status = NewRemoteProbeButtonStatus.NoEvent;
        item.SyncFromRecord();
        Log($"BUTTON id={item.Record.LogIdentifier} marked=no_hid_event");
        StandardResolutionRevision++;
        if (NoResponseStandardButtonCount > 0 && !EtwCaptureEnabled)
        {
            IsEtwRecoveryExpanded = true;
        }
        AdvanceToNextPendingStandardButton();
    }

    [RelayCommand]
    public void MarkActiveButtonNotPresent()
    {
        if (ActiveButtonItem is not { IsStandard: true } item) return;
        item.Record.Status = NewRemoteProbeButtonStatus.NotPresent;
        item.SyncFromRecord();
        Log($"BUTTON id={item.Record.LogIdentifier} marked=not_present");
        StandardResolutionRevision++;
        AdvanceToNextPendingStandardButton();
    }

    [RelayCommand]
    public void ClearActiveButton()
    {
        if (ActiveButtonItem is not { } item) return;
        item.Record.Status = NewRemoteProbeButtonStatus.Pending;
        item.Record.HidEvents.Clear();
        item.Record.WindowsKeyEvents.Clear();
        item.Record.EtwEvents.Clear();
        item.SyncFromRecord();
        _buttonCaptureStartTickMs = Environment.TickCount64;
        StandardResolutionRevision++;
        RefreshRecentEventsPreview();
    }

    private void AdvanceToNextPendingStandardButton()
    {
        if (StandardButtonItems.Count == 0) return;
        int currentIndex = -1;
        for (int i = 0; i < StandardButtonItems.Count; i++)
        {
            if (StandardButtonItems[i].Id == ActiveButtonId)
            {
                currentIndex = i;
                break;
            }
        }
        for (int offset = 1; offset <= StandardButtonItems.Count; offset++)
        {
            var candidate = StandardButtonItems[(currentIndex + offset) % StandardButtonItems.Count];
            if (candidate.Status == NewRemoteProbeButtonStatus.Pending)
            {
                SelectButtonItem(candidate);
                return;
            }
        }
    }

    [RelayCommand]
    public void BeginFreeformCapture()
    {
        IsCapturingFreeformButton = true;
        FreeformButtonLabel = string.Empty;
        _freeformHidEvents.Clear();
        _freeformWinKeyEvents.Clear();
        _freeformEtwEvents.Clear();
        FreeformEventCount = 0;
        _buttonCaptureStartTickMs = Environment.TickCount64;
        RefreshRecentEventsPreview();
    }

    [RelayCommand]
    public void ClearFreeformCapture()
    {
        _freeformHidEvents.Clear();
        _freeformWinKeyEvents.Clear();
        _freeformEtwEvents.Clear();
        FreeformEventCount = 0;
        _buttonCaptureStartTickMs = Environment.TickCount64;
        RefreshRecentEventsPreview();
    }

    [RelayCommand]
    public void CommitFreeformButton()
    {
        string trimmed = FreeformButtonLabel.Trim();
        if (string.IsNullOrEmpty(trimmed)) return;

        string customId = $"custom-{Guid.NewGuid().ToString("N")[..8]}";
        bool hasEvents = _freeformHidEvents.Count > 0 || _freeformWinKeyEvents.Count > 0 || _freeformEtwEvents.Count > 0;
        var record = new NewRemoteProbeButtonRecord(
            customId: customId,
            customLabel: trimmed,
            status: hasEvents ? NewRemoteProbeButtonStatus.Captured : NewRemoteProbeButtonStatus.NoEvent,
            hidEvents: _freeformHidEvents,
            windowsKeyEvents: _freeformWinKeyEvents,
            etwEvents: _freeformEtwEvents);
        var item = new ProbeButtonItemViewModel(record);
        CustomButtonItems.Add(item);
        OnPropertyChanged(nameof(HasCustomButtonItems));
        Log($"BUTTON recorded custom={record.LogIdentifier} hid_events={record.HidEvents.Count} win_key_events={record.WindowsKeyEvents.Count} etw_events={record.EtwEvents.Count}");

        IsCapturingFreeformButton = false;
        FreeformButtonLabel = string.Empty;
        _freeformHidEvents.Clear();
        _freeformWinKeyEvents.Clear();
        _freeformEtwEvents.Clear();
        FreeformEventCount = 0;
        SelectButtonItem(item);
    }

    [RelayCommand]
    public void CancelFreeformCapture()
    {
        IsCapturingFreeformButton = false;
        FreeformButtonLabel = string.Empty;
        _freeformHidEvents.Clear();
        _freeformWinKeyEvents.Clear();
        _freeformEtwEvents.Clear();
        FreeformEventCount = 0;
        RefreshRecentEventsPreview();
    }

    [RelayCommand]
    public void RemoveCustomButton(ProbeButtonItemViewModel? item)
    {
        if (item == null || item.IsStandard) return;
        CustomButtonItems.Remove(item);
        OnPropertyChanged(nameof(HasCustomButtonItems));
        if (ActiveButtonId == item.Id && StandardButtonItems.Count > 0)
        {
            SelectButtonItem(StandardButtonItems[0]);
        }
        RefreshRecentEventsPreview();
    }

    [RelayCommand]
    public void ToggleEtwRecoveryDisclosure()
    {
        IsEtwRecoveryExpanded = !IsEtwRecoveryExpanded;
    }

    private async Task StartEtwCaptureInternalAsync()
    {
        EtwActionStatusMessage = string.Empty;
        EtwStatusText = "正在启动 ETW 捕获…";
        IsAdministrator = _backend.IsAdministrator;
        IsBthPortRegistryConfigured = _backend.IsBthPortRegistryConfigured;

        var res = await _backend.StartEtwCaptureAsync(
            SelectedBleCandidate,
            _atvvAudioAttributeHandle,
            evt => RunOnUi(() => HandleEtwEvent(evt)),
            Log);

        if (!res.Started)
        {
            EtwStatusText = res.ErrorMessage ?? "ETW 启动失败";
            if (EtwCaptureEnabled)
            {
                _suppressEtwToggleHandler = true;
                try
                {
                    EtwCaptureEnabled = false;
                }
                finally
                {
                    _suppressEtwToggleHandler = false;
                }
            }
            return;
        }

        _etwUsedInSession = true;
        EtwBoundAclHandle = res.BoundAclHandle;
        EtwStatusText = res.BoundAclHandle is { } handle
            ? $"ETW 运行中 · 已绑定 ACL 0x{handle:X4}"
            : "ETW 运行中 · 等待绑定连接句柄";
    }

    private void StopEtwCaptureInternal()
    {
        _backend.StopEtwCapture();
        if (EtwCaptureEnabled)
        {
            _suppressEtwToggleHandler = true;
            try
            {
                EtwCaptureEnabled = false;
            }
            finally
            {
                _suppressEtwToggleHandler = false;
            }
        }
        EtwStatusText = "未启用";
    }

    [RelayCommand]
    public void ConfigureBthPortRegistry()
    {
        bool ok = _backend.TryConfigureBthPortRegistry();
        IsBthPortRegistryConfigured = _backend.IsBthPortRegistryConfigured;
        EtwActionStatusMessage = ok
            ? "已写入 BthPort 注册表参数。请重启蓝牙适配器或重启 Windows 后再测试。"
            : "写入注册表失败，需要以管理员身份运行。";
    }

    [RelayCommand]
    public async Task RestartBluetoothAdapterAsync()
    {
        if (IsRestartingBluetoothAdapter) return;
        IsRestartingBluetoothAdapter = true;
        EtwActionStatusMessage = "正在重启蓝牙适配器…";
        try
        {
            var (_, message) = await _backend.RestartBluetoothAdapterAsync();
            EtwActionStatusMessage = message;
        }
        finally
        {
            IsRestartingBluetoothAdapter = false;
        }
    }

    [RelayCommand]
    public void RestartAsAdministrator()
    {
        if (!_backend.RestartAsAdministrator())
        {
            EtwActionStatusMessage = "已取消以管理员身份重启。";
        }
    }

    [RelayCommand]
    public void RefreshEtwStatus()
    {
        IsAdministrator = _backend.IsAdministrator;
        IsBthPortRegistryConfigured = _backend.IsBthPortRegistryConfigured;
    }

    [RelayCommand]
    public async Task StartVoiceTestAsync(NewRemoteProbeVoiceTestMode mode)
    {
        if (ActiveVoiceTestMode != null)
        {
            await StopVoiceTestAsync();
        }

        _voiceCaptureStartTickMs = Environment.TickCount64;
        var attempt = new NewRemoteProbeVoiceModeAttempt(mode, tested: true);
        SetVoiceAttempt(mode, attempt);
        ActiveVoiceTestMode = mode;
        Log($"VOICE trace started mode={mode.ToLogValue()}");

        await _backend.StartVoiceCaptureAsync(
            mode,
            onControlPacket: pkt => RunOnUi(() =>
            {
                if (ActiveVoiceTestMode != mode) return;
                var a = GetVoiceAttempt(mode);
                if (a.ControlEvents.Count < MaxVoiceControlEvents)
                {
                    a.ControlEvents.Add(pkt);
                    VoiceUiRevision++;
                }
            }),
            onAudioPacket: (uuid, data) => RunOnUi(() =>
            {
                if (ActiveVoiceTestMode != mode) return;
                var a = GetVoiceAttempt(mode);
                a.AudioStreamStats.RecordPacket(uuid, data, ElapsedSince(_voiceCaptureStartTickMs));
                VoiceUiRevision++;
            }),
            onHostMicOpenSent: trigger => RunOnUi(() =>
            {
                var a = GetVoiceAttempt(mode);
                a.HostSentMicOpen = true;
                a.HostMicOpenTrigger = trigger;
                VoiceUiRevision++;
            }),
            onObservedControlFrame: frame => RunOnUi(() =>
            {
                var a = GetVoiceAttempt(mode);
                a.RecordObservedControlFrame(frame);
                VoiceUiRevision++;
            }),
            log: Log);
    }

    [RelayCommand]
    public async Task StopVoiceTestAsync()
    {
        if (ActiveVoiceTestMode is not { } mode) return;
        var attempt = GetVoiceAttempt(mode);
        byte sessionId = attempt.LatestObservedSessionId ?? 0;

        await _backend.StopVoiceCaptureAsync(
            attempt.ShouldSendMicrophoneClose,
            sessionId,
            pkt =>
            {
                if (attempt.ControlEvents.Count < MaxVoiceControlEvents)
                {
                    attempt.ControlEvents.Add(pkt);
                }
            },
            Log);

        attempt.EvaluateResult();
        Log($"VOICE trace stopped mode={mode.ToLogValue()} result={attempt.Result.ToLogValue()} audio_packets={attempt.AudioStreamStats.PacketCount}");
        ActiveVoiceTestMode = null;
        VoiceUiRevision++;
    }

    public NewRemoteProbeReport BuildReport()
    {
        var allRecords = new List<NewRemoteProbeButtonRecord>(StandardButtonItems.Count + CustomButtonItems.Count);
        foreach (var item in StandardButtonItems) allRecords.Add(item.Record);
        foreach (var item in CustomButtonItems) allRecords.Add(item.Record);

        var hidWithDescriptor = SelectedHidCandidate != null && !string.IsNullOrEmpty(_discoveredReportDescriptorHex)
            ? SelectedHidCandidate with { ReportDescriptorHex = _discoveredReportDescriptorHex }
            : SelectedHidCandidate;

        return new NewRemoteProbeReport
        {
            GeneratedAt = DateTimeOffset.UtcNow,
            AppVersion = _appVersion,
            WindowsVersion = Environment.OSVersion.VersionString,
            Architecture = _architecture,
            IsAdministrator = IsAdministrator,
            UserBrandName = UserBrandName,
            UserModelLabel = UserModelLabel,
            UserNotes = UserNotes,
            BleMetadata = BleMetadata,
            GattServices = GattServices,
            Atvv = AtvvSummary,
            HidCandidate = hidWithDescriptor,
            EtwCaptureEnabled = EtwCaptureEnabled || _etwUsedInSession,
            BthPortRegistryConfigured = IsBthPortRegistryConfigured,
            EtwRedactedObserved = EtwRedactedObserved,
            EtwBoundAclHandle = EtwBoundAclHandle,
            ButtonRecords = allRecords,
            TapVoiceAttempt = TapVoiceAttempt,
            HoldVoiceAttempt = HoldVoiceAttempt,
            HostInitiatedVoiceAttempt = HostInitiatedVoiceAttempt,
            ProbeLogLines = _probeLogLines.ToList()
        };
    }

    public void RebuildRenderedReport()
    {
        RenderedReportText = BuildReport().RenderLogText();
        DidCopyReport = false;
        ExportFeedback = string.Empty;
    }

    [RelayCommand]
    public void CopyLog()
    {
        if (string.IsNullOrEmpty(RenderedReportText)) RebuildRenderedReport();
        if (_clipboardWriter(RenderedReportText))
        {
            DidCopyReport = true;
            ExportFeedback = "已复制完整诊断日志到剪贴板。";
        }
        else
        {
            ExportFeedback = "复制到剪贴板失败，请尝试保存为 .log 文件。";
        }
    }

    [RelayCommand]
    public void SaveLogFile()
    {
        if (string.IsNullOrEmpty(RenderedReportText)) RebuildRenderedReport();
        var report = BuildReport();
        string? targetPath = _saveFileDialogAction(report.SuggestedFilename, RenderedReportText);
        if (!string.IsNullOrEmpty(targetPath))
        {
            ExportFeedback = $"已保存日志到 {Path.GetFileName(targetPath)}";
        }
    }

    public void StopAll()
    {
        _bleProbeCts?.Cancel();
        if (ActiveVoiceTestMode is { } mode)
        {
            // 收尾要写 GATT，await 之后默认回 UI 线程；这方法常在 UI 线程上被调用（关窗），
            // 就地同步等会把自己的续体一起锁死。丢到线程池跑，UI 线程只在外面等这一件事。
            var attempt = GetVoiceAttempt(mode);
            byte sessionId = attempt.LatestObservedSessionId ?? 0;
            try
            {
                Task.Run(() => _backend.StopVoiceCaptureAsync(
                    attempt.ShouldSendMicrophoneClose,
                    sessionId,
                    pkt =>
                    {
                        if (attempt.ControlEvents.Count < MaxVoiceControlEvents)
                        {
                            attempt.ControlEvents.Add(pkt);
                        }
                    },
                    Log)).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                AppLogger.Warn($"停止语音采集失败：{ex.Message}", nameof(NewRemoteProbeViewModel));
            }

            attempt.EvaluateResult();
            ActiveVoiceTestMode = null;
            VoiceUiRevision++;
        }
        StopEtwCaptureInternal();
        _backend.StopHidCapture(_windowHandle);
        _hidCaptureStarted = false;
        _backend.StopAll();
        IsProbingBluetooth = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopAll();
        _bleProbeCts?.Dispose();
        _backend.Dispose();
    }

    private void RefreshRecentEventsPreview()
    {
        RecentCapturedEventLines.Clear();
        IReadOnlyList<NewRemoteProbeHidEventSample> hid;
        IReadOnlyList<NewRemoteProbeEtwEvent> etw;
        IReadOnlyList<NewRemoteProbeWindowsKeyEvent> winKeys;

        if (IsCustomButtonsStep && IsCapturingFreeformButton)
        {
            hid = _freeformHidEvents;
            etw = _freeformEtwEvents;
            winKeys = _freeformWinKeyEvents;
        }
        else if (ActiveButtonItem != null)
        {
            hid = ActiveButtonItem.Record.HidEvents;
            etw = ActiveButtonItem.Record.EtwEvents;
            winKeys = ActiveButtonItem.Record.WindowsKeyEvents;
        }
        else
        {
            OnPropertyChanged(nameof(HasRecentEvents));
            return;
        }

        foreach (var e in hid.TakeLast(4))
        {
            RecentCapturedEventLines.Add($"HID +{e.ElapsedMilliseconds}ms {e.CompactSummary}");
        }
        foreach (var e in etw.TakeLast(4))
        {
            RecentCapturedEventLines.Add($"ETW +{e.ElapsedMilliseconds}ms {e.CompactSummary}");
        }
        foreach (var e in winKeys.TakeLast(4))
        {
            RecentCapturedEventLines.Add($"WIN_KEY +{e.ElapsedMilliseconds}ms {e.CompactSummary}");
        }
        OnPropertyChanged(nameof(HasRecentEvents));
    }

    private void UpdateStepIndicators()
    {
        foreach (var indicator in StepIndicators)
        {
            indicator.IsCurrent = indicator.Step == CurrentStep;
            indicator.IsCompleted = (int)indicator.Step < (int)CurrentStep;
        }
    }

    private NewRemoteProbeVoiceModeAttempt GetVoiceAttempt(NewRemoteProbeVoiceTestMode mode) => mode switch
    {
        NewRemoteProbeVoiceTestMode.TapMode => TapVoiceAttempt,
        NewRemoteProbeVoiceTestMode.HoldMode => HoldVoiceAttempt,
        NewRemoteProbeVoiceTestMode.HostInitiatedMicOpen => HostInitiatedVoiceAttempt,
        _ => TapVoiceAttempt
    };

    private void SetVoiceAttempt(NewRemoteProbeVoiceTestMode mode, NewRemoteProbeVoiceModeAttempt attempt)
    {
        switch (mode)
        {
            case NewRemoteProbeVoiceTestMode.TapMode: TapVoiceAttempt = attempt; break;
            case NewRemoteProbeVoiceTestMode.HoldMode: HoldVoiceAttempt = attempt; break;
            case NewRemoteProbeVoiceTestMode.HostInitiatedMicOpen: HostInitiatedVoiceAttempt = attempt; break;
        }
        VoiceUiRevision++;
    }

    private static string FormatVoiceResult(NewRemoteProbeVoiceModeResult result) => result switch
    {
        NewRemoteProbeVoiceModeResult.NotTested => "尚未测试",
        NewRemoteProbeVoiceModeResult.Supported => "已检测到音频流（支持）",
        NewRemoteProbeVoiceModeResult.StopsImmediately => "松手后立即断流（疑似仅支持长按）",
        NewRemoteProbeVoiceModeResult.ControlOnlyNoAudio => "仅收到控制响应，未收到音频包",
        NewRemoteProbeVoiceModeResult.NoSignal => "未收到控制或音频响应",
        _ => "尚未测试"
    };

    private static string FormatVoiceResultColor(NewRemoteProbeVoiceModeResult result) => result switch
    {
        NewRemoteProbeVoiceModeResult.Supported => "#44FF88",
        NewRemoteProbeVoiceModeResult.NotTested => "#AAAAAA",
        _ => "#FFB347"
    };

    private static string FormatVoiceStats(NewRemoteProbeVoiceModeAttempt attempt) =>
        $"音频: {attempt.AudioStreamStats.PacketCount} 包 ({attempt.AudioStreamStats.StreamDurationMilliseconds} ms) · 控制帧: {attempt.ControlEvents.Count}";

    private int ElapsedSince(long startTickMs) =>
        (int)Math.Max(0, Environment.TickCount64 - startTickMs);

    private void Log(string message)
    {
        int ms = ElapsedSince(_sessionStartTickMs);
        RunOnUi(() => _probeLogLines.Add($"+{ms}ms {message}"));
    }

    private static void RunOnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(action);
        }
        else
        {
            action();
        }
    }

    private static bool DefaultWriteClipboard(string text)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, true);
                return true;
            }
            catch
            {
                Thread.Sleep(20);
            }
        }
        return false;
    }

    private static string? DefaultSaveFileDialog(string suggestedFilename, string content)
    {
        var dialog = new SaveFileDialog
        {
            FileName = suggestedFilename,
            Filter = "Log files (*.log)|*.log|Text files (*.txt)|*.txt|All files (*.*)|*.*",
            DefaultExt = ".log"
        };
        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FileName))
        {
            File.WriteAllText(dialog.FileName, content);
            return dialog.FileName;
        }
        return null;
    }

    private static string DescribeAppCommand(int cmd) => cmd switch
    {
        8 => "BrowserBack",
        9 => "BrowserForward",
        10 => "BrowserRefresh",
        11 => "BrowserStop",
        12 => "BrowserSearch",
        13 => "BrowserFavorites",
        14 => "BrowserHome",
        15 => "VolumeMute",
        16 => "VolumeDown",
        17 => "VolumeUp",
        18 => "MediaNextTrack",
        19 => "MediaPreviousTrack",
        20 => "MediaStop",
        21 => "MediaPlayPause",
        24 => "MicrophoneVolumeMute",
        46 => "MediaPlay",
        47 => "MediaPause",
        _ => $"AppCommand_{cmd}"
    };
}
