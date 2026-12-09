// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using RemoteBuddy.App.ViewModels;

namespace RemoteBuddy.App.Views;

public partial class OnboardingWindow : Window
{
    private HwndSource? _hwndSource;

    public OnboardingWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);
        if (Application.Current?.MainWindow?.DataContext is MainViewModel vm)
        {
            vm.RegisterRawInput(hwnd);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x00FF /* WM_INPUT */)
        {
            if (Application.Current?.MainWindow?.DataContext is MainViewModel vm)
            {
                vm.ProcessRawInput(lParam);
            }
        }
        else if (msg == 0x00FE /* WM_INPUT_DEVICE_CHANGE */)
        {
            if (Application.Current?.MainWindow?.DataContext is MainViewModel vm)
            {
                int change = wParam.ToInt32();
                if (change == 1 /* GIDC_ARRIVAL */)
                {
                    vm.HandleDeviceArrival(lParam);
                }
                else if (change == 2 /* GIDC_REMOVAL */)
                {
                    vm.HandleDeviceRemoval(lParam);
                }
            }
            handled = true;
            return IntPtr.Zero;
        }
        return IntPtr.Zero;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;

        if (Application.Current?.MainWindow is { } mw)
        {
            var hwnd = new WindowInteropHelper(mw).Handle;
            if (mw.DataContext is MainViewModel mainVm)
            {
                mainVm.RegisterRawInput(hwnd);
            }
        }
        if (DataContext is OnboardingViewModel vm)
        {
            vm.PropertyChanged -= OnVmPropertyChanged;
            vm.Dispose();
        }
    }

    private void OnOpenPermissionsClick(object sender, RoutedEventArgs e)
    {
        if (Application.Current?.MainWindow?.DataContext is not MainViewModel main) return;
        main.EnvironmentVm.RefreshStatus();
        var page = new Pages.EnvironmentPage { DataContext = main.EnvironmentVm, Margin = new Thickness(20) };
        var permissions = new Window
        {
            Title = "权限与驱动",
            Owner = this,
            Content = page,
            Width = 760,
            Height = 680,
            MinWidth = 500,
            MinHeight = 400,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        permissions.SetResourceReference(BackgroundProperty, "PrimaryBackgroundBrush");
        permissions.ShowDialog();
    }

    private void OnOpenNewRemoteProbeClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is OnboardingViewModel vm)
        {
            vm.StopScanIfNeeded();
        }
        if (Application.Current is App app)
        {
            app.ShowNewRemoteProbeWindow(this);
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is OnboardingViewModel vm)
        {
            vm.PropertyChanged += OnVmPropertyChanged;
            UpdatePanels(vm.CurrentWizardStep);
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OnboardingViewModel.CurrentStep) && sender is OnboardingViewModel vm)
        {
            UpdatePanels(vm.CurrentWizardStep);
        }
    }

    private void UpdatePanels(WizardStep step)
    {
        Step1Panel.Visibility = step == WizardStep.Welcome ? Visibility.Visible : Visibility.Collapsed;
        Step2Panel.Visibility = step == WizardStep.DeviceConnect ? Visibility.Visible : Visibility.Collapsed;
        Step3Panel.Visibility = step == WizardStep.ButtonTest ? Visibility.Visible : Visibility.Collapsed;
        Step4Panel.Visibility = step == WizardStep.VoiceTest ? Visibility.Visible : Visibility.Collapsed;
        Step5Panel.Visibility = step == WizardStep.Complete ? Visibility.Visible : Visibility.Collapsed;

        if (step == WizardStep.Complete) PlayCompleteIntro();
    }

    /// <summary>
    /// 播放收尾画面的入场动效。
    ///
    /// 故事板里的动画只是把元素从「隐藏/缩小」推到终态，所以每次进入这一步之前
    /// 都得先把基线值复位 —— 否则用户点了「上一步」再回来时，动画会从上一轮的
    /// 终态开始跑（看起来像是没播）。系统开了「减少动效」时直接落终态。
    /// </summary>
    private void PlayCompleteIntro()
    {
        if (SystemParameters.ClientAreaAnimation == false)
        {
            CompleteBadge.Opacity = 1;
            CompleteBadgeScale.ScaleX = 1;
            CompleteBadgeScale.ScaleY = 1;
            CompleteText.Opacity = 1;
            return;
        }

        CompleteBadge.BeginAnimation(OpacityProperty, null);
        CompleteBadgeScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        CompleteBadgeScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        CompleteText.BeginAnimation(OpacityProperty, null);
        CompleteBadge.Opacity = 0;
        CompleteBadgeScale.ScaleX = 0.72;
        CompleteBadgeScale.ScaleY = 0.72;
        CompleteText.Opacity = 0;

        if (TryFindResource("CompleteIntroStoryboard") is Storyboard storyboard)
            storyboard.Begin(this, true);
    }
}
