// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace RemoteBuddy.App.Resources;

/// <summary>
/// 界面上会用到的图标种类。
///
/// 全部由 Resources/IconGeometry.cs 里的矢量路径绘制，不再依赖
/// Segoe Fluent Icons / Segoe MDL2 Assets 这两套字体 —— 字体图标在
/// 125%/150% 缩放的屏幕上会被系统按位图缩放，笔画粗细不匀、圆角发毛，
/// 而且缺码位时直接变成空白方框。矢量路径则是按当前 DPI 重新栅格化的。
/// </summary>
public enum IconKind
{
    /// <summary>未指定。渲染为空，不会抛异常。</summary>
    None = 0,

    // ── 导航 ──
    Settings,
    Shield,
    Device,
    Keyboard,
    Info,

    // ── 状态 ──
    Check,
    Warning,
    Error,
    Clock,
    Circle,
    Remove,

    // ── 操作 ──
    Refresh,
    Add,
    Delete,
    Close,
    Copy,
    Folder,
    Document,
    Edit,

    // ── 语音与音频 ──
    Microphone,
    Volume,
    VolumeLow,
    Mute,

    // ── 方向与遥控器 ──
    ArrowUp,
    ArrowDown,
    ArrowLeft,
    ArrowRight,
    Home,
    Menu,
    Power,
    Tv,
    Play,

    // ── 硬件与其他 ──
    Gamepad,
    Radar,
    Lightning,
    Unplug,
    Star
}
