// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using RemoteBuddy.App.ViewModels;
using RemoteBuddy.Core.Diagnostics;

namespace RemoteBuddy.App.Views;

public partial class NewRemoteProbeWindow : Window
{
    private const int WM_INPUT = 0x00FF;
    private const int WM_APPCOMMAND = 0x0319;

    private HwndSource? _hwndSource;

    public NewRemoteProbeWindow() : this(null)
    {
    }

    internal NewRemoteProbeWindow(ResourceDictionary? testResources)
    {
        if (testResources != null)
        {
            Resources.MergedDictionaries.Add(testResources);
        }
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
        if (DataContext is NewRemoteProbeViewModel vm)
        {
            vm.AttachWindowHandle(hwnd);
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not NewRemoteProbeViewModel vm) return;
        try
        {
            await vm.StartSessionAsync();
        }
        catch (Exception ex)
        {
            // 会话起不来时窗口里本来就会显示「未连接」，这里只留痕，不再弹窗。
            AppLogger.Warn($"检测会话启动失败：{ex.Message}", nameof(NewRemoteProbeWindow));
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
        if (DataContext is NewRemoteProbeViewModel vm)
        {
            vm.StopAll();
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (DataContext is not NewRemoteProbeViewModel vm) return IntPtr.Zero;

        if (msg == WM_INPUT)
        {
            vm.ProcessRawInput(lParam);
        }
        else if (msg == WM_APPCOMMAND)
        {
            int cmd = (int)((lParam.ToInt64() >> 16) & 0x0FFF);
            if (vm.HandleAppCommand(cmd))
            {
                handled = true;
                return (IntPtr)1;
            }
        }
        return IntPtr.Zero;
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBoxBase) return;
        if (DataContext is NewRemoteProbeViewModel vm && vm.ShouldInterceptWindowKeys)
        {
            vm.HandlePreviewKey(e.Key, e.SystemKey, Keyboard.Modifiers, isDown: true);
            e.Handled = true;
        }
    }

    private void OnWindowPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBoxBase) return;
        if (DataContext is NewRemoteProbeViewModel vm && vm.ShouldInterceptWindowKeys)
        {
            vm.HandlePreviewKey(e.Key, e.SystemKey, Keyboard.Modifiers, isDown: false);
            e.Handled = true;
        }
    }
}
