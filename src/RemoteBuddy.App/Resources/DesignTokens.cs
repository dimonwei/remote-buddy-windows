// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace RemoteBuddy.App.Resources;

/// <summary>
/// 设计规范常量。集中管理字体与字号阶梯，避免各页面各写各的。
/// </summary>
public static class DesignTokens
{
    /// <summary>
    /// 界面字体。阿里普惠体 3.0，字节跳动出品、免费商用，
    /// 汉字与拉丁字符同源设计，中英混排比微软雅黑更协调。
    ///
    /// 字体族名取自字体文件的排版族名（nameID 16）：Alibaba PuHuiTi 3.0。
    /// 全部 10 个字重共享同一族名，靠 FontWeight 选具体字重，
    /// 所以这里只需要写族名，字重交给各层级样式指定。
    /// 后面的备选是给没装这套字体的机器兜底。
    /// </summary>
    public const string UiFontFamily = "Alibaba PuHuiTi 3.0, Microsoft YaHei UI, Microsoft YaHei, Segoe UI";

    /// <summary>等宽字体。用于地址、报文、十六进制等需要对齐的技术数据。</summary>
    public const string MonoFontFamily = "Consolas, Alibaba PuHuiTi 3.0";

    // ── 字号阶梯（4px 基准，只允许用这几档）──
    /// <summary>页面主标题。每页只出现一次。</summary>
    internal const double PageTitle = 20;
    /// <summary>卡片/区块标题。</summary>
    internal const double SectionTitle = 15;
    /// <summary>列表项标题、浮层标题。介于正文与区块标题之间。</summary>
    internal const double ItemTitle = 14;
    /// <summary>正文、按钮文字。界面默认字号。</summary>
    internal const double Body = 13;
    /// <summary>次要说明文字。</summary>
    internal const double Caption = 12;
    /// <summary>徽标、脚注等最小文字。</summary>
    internal const double Badge = 11;

    // ── 图标尺寸 ──
    /// <summary>导航图标。</summary>
    internal const double IconNav = 16;
    /// <summary>行内图标。</summary>
    internal const double IconInline = 14;
    /// <summary>状态图标。</summary>
    internal const double IconStatus = 12;

    // ── 圆角阶梯 ──
    /// <summary>按钮、输入框等控件。</summary>
    internal const double RadiusControl = 6;
    /// <summary>卡片、面板。</summary>
    internal const double RadiusCard = 10;
    /// <summary>浮层、弹窗。</summary>
    internal const double RadiusOverlay = 14;

    // ── 控件尺寸 ──
    /// <summary>标准按钮高度。</summary>
    internal const double ButtonHeight = 32;
    /// <summary>紧凑按钮高度。行内操作用。</summary>
    internal const double ButtonHeightCompact = 24;
    /// <summary>导航项高度。</summary>
    internal const double NavItemHeight = 36;

    // ── 间距阶梯（4px 基准）──
    /// <summary>紧凑间距。图标与文字之间。</summary>
    internal const double SpaceXs = 4;
    /// <summary>小间距。行内元素之间。</summary>
    internal const double SpaceSm = 8;
    /// <summary>标准间距。卡片之间。</summary>
    internal const double SpaceMd = 12;
    /// <summary>大间距。区块之间。</summary>
    internal const double SpaceLg = 16;
    /// <summary>超大间距。页面分节。</summary>
    internal const double SpaceXl = 24;
}
