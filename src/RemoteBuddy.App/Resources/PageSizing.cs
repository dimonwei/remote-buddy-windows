// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RemoteBuddy.App.Resources;

/// <summary>
/// 量一张页面「完全不滚动时需要多高」。
///
/// 页面主体都在纵向滚动条自动出现的 ScrollViewer 里。滚动条一出现就吃掉十几像素
/// 宽度，内容因此换行、整页变高，滚动条状态又跟着变 —— 边量边改会来回振荡。
/// 所以量之前先把纵向滚动条关掉：Disabled 状态下 ScrollViewer 按不限高去量内容，
/// 报出来的是自然高度，也不预留滚动条宽度，同一份内容每次量到的值都一样。
/// </summary>
public static class PageSizing
{
    public static double MeasureNaturalHeight(FrameworkElement page, double availableWidth)
    {
        if (page is null || double.IsNaN(availableWidth) || availableWidth <= 0) return double.NaN;

        ScrollViewer? scroll = FindScrollViewer(page);
        ScrollBarVisibility? previous = scroll?.VerticalScrollBarVisibility;
        if (scroll != null) scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;

        try
        {
            // 约束变了要先把布局标记为脏，否则 Measure 会直接返回上一次的缓存值。
            page.InvalidateMeasure();
            page.Measure(new Size(availableWidth, double.PositiveInfinity));
            return page.DesiredSize.Height;
        }
        finally
        {
            if (scroll != null && previous.HasValue) scroll.VerticalScrollBarVisibility = previous.Value;
            page.InvalidateMeasure();
        }
    }

    /// <summary>
    /// 页面里滚动区的两个真实数字：内容总高、当前可视高。
    /// 前者大于后者就说明还有内容没露出来，窗口矮了这么多。
    /// 这是核对窗口高度的唯一可信依据 —— 它由布局系统算出来，不经过估算。
    /// </summary>
    public static (double Extent, double Viewport) DescribeScroll(FrameworkElement page)
    {
        ScrollViewer? scroll = FindScrollViewer(page);
        return scroll is null ? (0, 0) : (scroll.ExtentHeight, scroll.ViewportHeight);
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject node)
    {
        if (node is ScrollViewer viewer) return viewer;

        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
        {
            if (FindScrollViewer(VisualTreeHelper.GetChild(node, i)) is { } found) return found;
        }
        return null;
    }
}
