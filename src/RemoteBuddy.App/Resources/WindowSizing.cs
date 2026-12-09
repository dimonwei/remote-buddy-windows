// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System;

namespace RemoteBuddy.App.Resources;

/// <summary>
/// 固定的窗口尺寸怎么算。
///
/// 用户要求：宽度固定、不许用鼠标拉；高度以「按键映射页把所有内容全部展开」
/// 所需的高度为准。这里只放纯计算，量页面高度那一步在 MainWindow 里做，
/// 这样尺寸规则能单独测，不用起真窗口。
/// </summary>
public static class WindowSizing
{
    /// <summary>
    /// 窗口高度下限。没有遥控器时映射页只有一张空状态卡，按它的高度定窗口
    /// 会缩成一张小纸条；其他页面又都是长表单。所以再矮也不能低于这个值。
    /// </summary>
    public const double MinimumHeight = 620;

    /// <summary>屏幕再高也要留出来的余量：任务栏、屏幕边缘、以及将来可能有的边框。</summary>
    public const double WorkAreaSlack = 24;

    /// <summary>工作区窄到这个程度（远程桌面、小屏）时也不再往上顶，防止算出负数。</summary>
    private const double AbsoluteFloor = 320;

    /// <summary>
    /// 把「页面需要的总高度」折算成最终的窗口高度：先抬起下限，再压进工作区。
    ///
    /// 压进工作区那一步是唯一的例外 —— 屏幕实在放不下时，窗口就停在工作区高度上，
    /// 由映射页自己出滚动条，而不是让窗口长出屏幕外面去。
    /// </summary>
    public static double FitHeight(double desiredHeight, double workAreaHeight)
    {
        if (double.IsNaN(desiredHeight) || double.IsInfinity(desiredHeight)) desiredHeight = MinimumHeight;

        double target = Math.Max(desiredHeight, MinimumHeight);
        double ceiling = Math.Max(AbsoluteFloor, workAreaHeight - WorkAreaSlack);

        return Math.Ceiling(Math.Min(target, ceiling));
    }
}
