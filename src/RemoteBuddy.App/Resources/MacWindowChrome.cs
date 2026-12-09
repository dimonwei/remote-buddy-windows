// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;

namespace RemoteBuddy.App.Resources;

/// <summary>
/// 把窗口换成 macOS 那种「没有系统标题栏」的外壳。
///
/// 用法：在 Window 上写 resources:MacWindowChrome.IsEnabled="True"，
/// 然后在窗口最顶上摆一个 MacTitleBar（靠右两颗灯：缩小、关闭）。
///
/// 关键点：WindowStyle=None 会让窗口失去系统的拖动 / 边缘缩放，
/// 所以这里同时挂上 WindowChrome，把顶部 40px 声明为「标题栏区域」——
/// 系统就会照常处理拖动，边缘 6px 照常可以拉大小。
/// 两颗灯按钮要标 WindowChrome.IsHitTestVisibleInChrome="True"，
/// 否则点不到（标题栏区域默认把鼠标消息交给系统）。
///
/// 「不许全屏」是这个程序的固定策略：MacTitleBar 里的最大化颗灯已经删掉，
/// 这里再把系统自己那几条会撑满屏幕的路也堵上 —— 双击标题栏（WM_NCLBUTTONDBLCLK）
/// 和 Win+↑（WM_SYSCOMMAND 的 SC_MAXIMIZE）。窗口能多大，就由各自的
/// Width/Height 与 MinWidth/MinHeight 决定，用户拖到哪儿是哪儿。
/// </summary>
public static class MacWindowChrome
{
    /// <summary>标题栏区域高度，和 MacTitleBar 的高度保持一致。</summary>
    public const double CaptionHeight = 40;

    // WinUser.h 里的消息号，只用到这里几条。
    private const int WM_NCLBUTTONDBLCLK = 0x00A3;   // 双击非客户区（就是标题栏）
    private const int WM_SYSCOMMAND = 0x0112;
    private const int SC_MAXIMIZE = 0xF030;          // Win+↑ / 系统菜单里的「最大化」

    // WM_SYSCOMMAND 的低 4 位被系统用来放内部标记，比对命令号前要抹掉。
    private const int ScMask = 0xFFF0;

    // Dwmapi.h：窗口圆角偏好。属性号 33，值是 2 表示圆角（DWMWCP_ROUND）。
    // 这条属性 Win11 才有，Win10 调用会返回参数错误，忽略即可。
    private const int DwmWindowCornerPreference = 33;
    private const int DwmWindowCornerRound = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(MacWindowChrome),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Window window && e.NewValue is true)
        {
            Apply(window);
        }
    }

    private static void Apply(Window window)
    {
        window.WindowStyle = WindowStyle.None;
        ApplyChrome(window);

        // 句柄要等窗口真正创建出来才有，所以挂到 Loaded 之后再拦消息。
        if (window.IsLoaded)
        {
            HookMaximizeSuppressor(window);
        }
        else
        {
            window.Loaded += (_, _) =>
            {
                // XAML 里 ResizeMode 与这个附加属性谁先被赋值不确定，
                // 所以加载完再按最终的 ResizeMode 重算一次边缘可拖拽的宽度。
                // ResizeMode=NoResize 的窗口必须真的拉不动，不能只是「拉起来没反应」。
                ApplyChrome(window);
                HookMaximizeSuppressor(window);
            };
        }

        // 圆角：WindowStyle=None 之后窗口没有系统标题栏，不可缩放的那几个
        // （向导固定 800×660）连边框都没有，Windows 就按「弹出窗口」处理，
        // 系统那套自动圆角不给它 —— 表现就是主窗口是圆的、这个窗口是方的。
        // 这里直接向桌面窗口管理器点名要圆角，四个窗口的角才一致。
        if (window.IsLoaded)
        {
            ApplyRoundedCorners(window);
        }
        else
        {
            window.SourceInitialized += (_, _) => ApplyRoundedCorners(window);
            window.Loaded += (_, _) => ApplyRoundedCorners(window);
        }

        // 消息钩子管不到 Aero Snap：把窗口拖到屏幕顶边，系统是直接算出位置再改
        // 窗口状态的，没有 WM_SYSCOMMAND 可拦。所以这里再兜一层 —— 只要发现自己
        // 变成了最大化，立刻退回普通状态。宁可闪一下，也不让窗口撑满屏幕。
        window.StateChanged += (_, _) =>
        {
            if (window.WindowState == WindowState.Maximized)
            {
                window.WindowState = WindowState.Normal;
            }
        };
    }

    /// <summary>
    /// 按窗口当前的 ResizeMode 铺 WindowChrome：能拉伸时留 6 像素边缘，
    /// 不能拉伸时收成 0，鼠标放到边上就不会变成拉伸光标。
    /// </summary>
    private static void ApplyChrome(Window window)
    {
        bool resizable = window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;

        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = CaptionHeight,
            ResizeBorderThickness = resizable ? new Thickness(6) : new Thickness(0),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        });
    }

    /// <summary>明确向系统要四角圆角。重复调用没有副作用。</summary>
    private static void ApplyRoundedCorners(Window window)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        int preference = DwmWindowCornerRound;
        _ = DwmSetWindowAttribute(handle, DwmWindowCornerPreference, ref preference, sizeof(int));
    }

    private static void HookMaximizeSuppressor(Window window)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        HwndSource.FromHwnd(handle)?.AddHook(SwallowMaximizeMessages);
    }

    private static IntPtr SwallowMaximizeMessages(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_NCLBUTTONDBLCLK:
                // 双击标题栏 = 最大化/还原。这里只吞掉双击，单击拖动照旧。
                handled = true;
                break;

            case WM_SYSCOMMAND when ((int)(long)wParam & ScMask) == SC_MAXIMIZE:
                handled = true;
                break;
        }

        return IntPtr.Zero;
    }
}
