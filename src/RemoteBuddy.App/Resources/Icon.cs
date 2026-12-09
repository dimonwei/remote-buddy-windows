// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace RemoteBuddy.App.Resources;

/// <summary>
/// 矢量图标控件。
///
/// 用几何描边画，不用图标字体。理由有两条：
/// 1. 字体图标在非 100% 缩放下被系统当位图放大，笔画粗细不匀、圆角发毛；
///    矢量路径是每次按当前 DPI 重新栅格化的，任何缩放都干净。
/// 2. 图标字体的码位一旦在系统字体里缺失（不同 Windows 版本不一样），
///    屏幕上就是空白方框，编译期与运行期都不会报错。
///
/// 用法：
///   &lt;resources:Icon Kind="Settings" Size="16"/&gt;
/// 颜色默认继承父元素的 Foreground（导航项选中变白时图标自动跟着变）；
/// 需要单独上色就显式写 Foreground。
///
/// 线宽以 24×24 网格为单位（默认 1.8），跟着 Size 一起缩放 ——
/// 16px 时约 1.2px，40px 时约 3px，视觉粗细始终一致。
/// </summary>
public sealed class Icon : FrameworkElement
{
    public static readonly DependencyProperty KindProperty =
        DependencyProperty.Register(
            nameof(Kind),
            typeof(IconKind),
            typeof(Icon),
            new FrameworkPropertyMetadata(IconKind.None, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SizeProperty =
        DependencyProperty.Register(
            nameof(Size),
            typeof(double),
            typeof(Icon),
            new FrameworkPropertyMetadata(
                14.0,
                FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ThicknessProperty =
        DependencyProperty.Register(
            nameof(Thickness),
            typeof(double),
            typeof(Icon),
            new FrameworkPropertyMetadata(1.8, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// 与 TextElement.Foreground 是同一个依赖属性，因此颜色可以从父级
    /// 控件（按钮、列表项）继承下来 —— 这就是图标能跟着选中态自动变色的原因。
    /// </summary>
    public static readonly DependencyProperty ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner(
            typeof(Icon),
            new FrameworkPropertyMetadata(
                Brushes.Black,
                FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public Icon()
    {
        // 图标是装饰，不参与命中测试、不接受焦点：点在图标上等于点在它所在的按钮上。
        IsHitTestVisible = false;
        Focusable = false;
    }

    public IconKind Kind
    {
        get => (IconKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>渲染边长（正方形）。</summary>
    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    /// <summary>笔画粗细，单位是 24×24 网格；实际像素 = Thickness × Size ÷ 24。</summary>
    public double Thickness
    {
        get => (double)GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    public Brush? Foreground
    {
        get => (Brush?)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        Geometry? geometry = IconGeometry.For(Kind);
        if (geometry is null || geometry.Bounds.IsEmpty) return;

        Brush stroke = Foreground ?? Brushes.Transparent;
        var pen = new Pen(stroke, Thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };

        // ⚠️ 不能无脑 Freeze：主题画刷是带 Color 绑定的 SolidColorBrush（切主题时
        // 颜色就地变化），而带绑定的 Freezable 的 CanFreeze 是 false —— 直接
        // 调 Freeze() 会抛「无法冻结此 Freezable」，而 OnRender 里抛异常等于整个
        // 窗口画不出来，真机表现是双击就闪退（Measure/Arrange 阶段完全看不出来）。
        // 能冻就冻（纯色画刷走这条路，少一层校验），冻不了就照常画。
        if (pen.CanFreeze) pen.Freeze();

        // 把 24 网格缩到实际尺寸再画：Pen 的粗细也跟着这个变换走，
        // 所以 Thickness 里写的是「网格单位」，不用管 DPI 与 Size。
        double scale = Size / IconGeometry.Grid;
        drawingContext.PushTransform(new ScaleTransform(scale, scale));
        drawingContext.DrawGeometry(null, pen, geometry);
        drawingContext.Pop();
    }
}
