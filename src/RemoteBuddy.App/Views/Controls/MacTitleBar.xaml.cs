// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Windows;
using System.Windows.Controls;

namespace RemoteBuddy.App.Views.Controls;

/// <summary>
/// 窗口顶栏：靠右两颗灯，顺序照 Windows —— 最右是关闭，左侧是最小化。
///
/// 这里只负责关闭和最小化。拖动窗口由 WindowChrome 声明的标题栏区域交给系统处理
/// （见 MacWindowChrome）。
///
/// 原来还有第三颗绿色的「最大化」，按用户要求去掉了：本程序不做全屏，
/// 窗口大小由各自的 MinWidth/MinHeight 限制；双击标题栏也不会再撑满 ——
/// 那个回弹在 MacWindowChrome 里统一拦掉，所以这里不需要再判断窗口能不能拉大。
/// </summary>
public partial class MacTitleBar : UserControl
{
    public MacTitleBar()
    {
        InitializeComponent();
    }

    public static readonly DependencyProperty TitleTextProperty =
        DependencyProperty.Register(
            nameof(TitleText),
            typeof(string),
            typeof(MacTitleBar),
            new PropertyMetadata(null));

    /// <summary>中间显示的标题。留空就不显示（设置类窗口有侧栏，不需要标题）。</summary>
    public string? TitleText
    {
        get => (string?)GetValue(TitleTextProperty);
        set => SetValue(TitleTextProperty, value);
    }

    private Window? HostWindow => Window.GetWindow(this);

    private void OnCloseClick(object sender, RoutedEventArgs e) => HostWindow?.Close();

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        if (HostWindow is { } window) window.WindowState = WindowState.Minimized;
    }
}
