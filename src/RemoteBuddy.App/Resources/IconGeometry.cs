// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Generic;
using System.Windows.Media;

namespace RemoteBuddy.App.Resources;

/// <summary>
/// 图标的矢量路径表。
///
/// 统一画在 24×24 的网格里，只描边、不填充 —— 这样任何尺寸下都是同一套
/// 线条语言（跟 macOS 的 SF Symbols 一个思路），缩放时按当前 DPI 重新
/// 栅格化，不会像字体图标那样被位图拉伸。
///
/// 线宽不写在这里，由 Icon 控件的 Thickness 统一给（默认 1.8 个网格单位，
/// 也就是 24px 下 1.8px 的笔画）。所有路径都做了 Freeze，避免运行时改不了
/// 却反复做校验开销。
/// </summary>
public static class IconGeometry
{
    /// <summary>路径所在的网格边长。Icon 控件按这个数字做缩放基准。</summary>
    public const double Grid = 24;

    private static readonly Dictionary<IconKind, Geometry> Table = Build();

    /// <summary>取某个图标对应的矢量路径。未定义的种类返回 null。</summary>
    public static Geometry? For(IconKind kind) =>
        Table.TryGetValue(kind, out var geometry) ? geometry : null;

    /// <summary>全部图标。给测试与自检脚本对账用。</summary>
    public static IReadOnlyDictionary<IconKind, Geometry> All => Table;

    private static Dictionary<IconKind, Geometry> Build()
    {
        var table = new Dictionary<IconKind, Geometry>();

        void Add(IconKind kind, string path)
        {
            var geometry = Geometry.Parse(path);
            geometry.Freeze();
            table[kind] = geometry;
        }

        // ── 导航 ──
        // 通用：三条滑杆 + 三个旋钮。比齿轮更好认，也比齿轮更容易画干净。
        Add(IconKind.Settings, "M3.6 7.4 L20.4 7.4 M3.6 12 L20.4 12 M3.6 16.6 L20.4 16.6 " +
                               "M8.6 5.4 A2 2 0 1 0 8.6 9.4 A2 2 0 1 0 8.6 5.4 Z " +
                               "M15.2 10 A2 2 0 1 0 15.2 14 A2 2 0 1 0 15.2 10 Z " +
                               "M10.6 14.6 A2 2 0 1 0 10.6 18.6 A2 2 0 1 0 10.6 14.6 Z");
        // 权限：盾牌轮廓
        Add(IconKind.Shield, "M12 3.4 L19.4 6.3 L19.4 11.8 C19.4 16.2 16.2 19.3 12 20.8 " +
                             "C7.8 19.3 4.6 16.2 4.6 11.8 L4.6 6.3 Z");
        // 遥控器：竖着的胶囊 + 顶部麦克风孔 + 中间圆键
        Add(IconKind.Device, "M9.6 3.8 L14.4 3.8 A2.6 2.6 0 0 1 17 6.4 L17 17.6 " +
                             "A2.6 2.6 0 0 1 14.4 20.2 L9.6 20.2 A2.6 2.6 0 0 1 7 17.6 L7 6.4 " +
                             "A2.6 2.6 0 0 1 9.6 3.8 Z M12 7 L12 9 " +
                             "M12 13.6 A1.5 1.5 0 1 0 12 16.6 A1.5 1.5 0 1 0 12 13.6 Z");
        // 按键映射：键盘
        Add(IconKind.Keyboard, "M4.2 7.6 L19.8 7.6 A1.8 1.8 0 0 1 21.6 9.4 L21.6 14.6 " +
                               "A1.8 1.8 0 0 1 19.8 16.4 L4.2 16.4 A1.8 1.8 0 0 1 2.4 14.6 L2.4 9.4 " +
                               "A1.8 1.8 0 0 1 4.2 7.6 Z " +
                               "M6.4 10.6 L6.5 10.6 M9.4 10.6 L9.5 10.6 M12.4 10.6 L12.5 10.6 " +
                               "M15.4 10.6 L15.5 10.6 M18.4 10.6 L18.5 10.6 M7.6 13.4 L16.4 13.4");
        // 关于：圆圈 + 小写 i
        Add(IconKind.Info, "M12 3.2 A8.8 8.8 0 1 0 12 20.8 A8.8 8.8 0 1 0 12 3.2 Z " +
                           "M12 10.8 L12 16.4 M12 7.6 L12 8");

        // ── 状态 ──
        Add(IconKind.Check, "M4.6 12.6 L9.6 17.4 L19.4 6.6");
        Add(IconKind.Warning, "M12 3.8 L21.2 19.6 L2.8 19.6 Z M12 9.6 L12 14.4 M12 17.2 L12 17.6");
        Add(IconKind.Error, "M12 3.2 A8.8 8.8 0 1 0 12 20.8 A8.8 8.8 0 1 0 12 3.2 Z " +
                            "M8.8 8.8 L15.2 15.2 M15.2 8.8 L8.8 15.2");
        Add(IconKind.Clock, "M12 3.2 A8.8 8.8 0 1 0 12 20.8 A8.8 8.8 0 1 0 12 3.2 Z " +
                            "M12 6.8 L12 12.4 L15.8 14.6");
        Add(IconKind.Circle, "M12 6.2 A5.8 5.8 0 1 0 12 17.8 A5.8 5.8 0 1 0 12 6.2 Z");
        Add(IconKind.Remove, "M5.6 12 L18.4 12");

        // ── 操作 ──
        Add(IconKind.Refresh, "M19.6 8.4 A8 8 0 1 0 20 12.6 M15.9 8.8 L19.6 8.4 L20.6 4.9");
        Add(IconKind.Add, "M12 5.4 L12 18.6 M5.4 12 L18.6 12");
        Add(IconKind.Delete, "M4.6 7.4 L19.4 7.4 M9.2 4.8 L9.2 7.4 M14.8 4.8 L14.8 7.4 " +
                             "M6.6 7.4 L7.4 19.2 A1.6 1.6 0 0 0 9 20.6 L15 20.6 A1.6 1.6 0 0 0 16.6 19.2 L17.4 7.4 " +
                             "M10.4 10.8 L10.8 17.2 M13.6 10.8 L13.2 17.2");
        Add(IconKind.Close, "M6.2 6.2 L17.8 17.8 M17.8 6.2 L6.2 17.8");
        Add(IconKind.Copy, "M4.6 15.6 L4.6 5.6 A1.8 1.8 0 0 1 6.4 3.8 L16.4 3.8 " +
                           "M10 8.4 L18.6 8.4 A1.8 1.8 0 0 1 20.4 10.2 L20.4 18.8 " +
                           "A1.8 1.8 0 0 1 18.6 20.6 L10 20.6 A1.8 1.8 0 0 1 8.2 18.8 L8.2 10.2 " +
                           "A1.8 1.8 0 0 1 10 8.4 Z");
        Add(IconKind.Folder, "M3.6 7.8 A1.8 1.8 0 0 1 5.4 6 L9.2 6 L11.4 8.4 L18.6 8.4 " +
                             "A1.8 1.8 0 0 1 20.4 10.2 L20.4 17.4 A1.8 1.8 0 0 1 18.6 19.2 " +
                             "L5.4 19.2 A1.8 1.8 0 0 1 3.6 17.4 Z");
        Add(IconKind.Document, "M7 3.8 L14 3.8 L18.6 8.4 L18.6 19 A1.6 1.6 0 0 1 17 20.6 " +
                               "L7 20.6 A1.6 1.6 0 0 1 5.4 19 L5.4 5.4 A1.6 1.6 0 0 1 7 3.8 Z " +
                               "M14 3.8 L14 8.4 L18.6 8.4 M8.4 12.8 L15.6 12.8 M8.4 16 L13.4 16");
        // 编辑：斜置铅笔，笔尖落到左下角
        Add(IconKind.Edit, "M4.2 19.8 L6.6 12.6 L15 4.2 A1.6 1.6 0 0 1 19.8 9 L11.4 17.4 Z " +
                           "M6.6 12.6 L11.4 17.4");

        // ── 语音与音频 ──
        Add(IconKind.Microphone, "M12 3.8 A2.6 2.6 0 0 1 14.6 6.4 L14.6 11.6 " +
                                 "A2.6 2.6 0 0 1 9.4 11.6 L9.4 6.4 A2.6 2.6 0 0 1 12 3.8 Z " +
                                 "M6.6 11.4 A5.4 5.4 0 0 0 17.4 11.4 M12 16.8 L12 20.2 M9 20.2 L15 20.2");
        Add(IconKind.Volume, "M3.8 9.8 L7 9.8 L11.4 6.2 L11.4 17.8 L7 14.2 L3.8 14.2 Z " +
                             "M14.6 9.2 A4 4 0 0 1 14.6 14.8 M17.2 6.6 A8 8 0 0 1 17.2 17.4");
        Add(IconKind.VolumeLow, "M3.8 9.8 L7 9.8 L11.4 6.2 L11.4 17.8 L7 14.2 L3.8 14.2 Z " +
                                "M14.6 9.2 A4 4 0 0 1 14.6 14.8");
        Add(IconKind.Mute, "M3.8 9.8 L7 9.8 L11.4 6.2 L11.4 17.8 L7 14.2 L3.8 14.2 Z " +
                           "M15.4 9.6 L20 14.2 M20 9.6 L15.4 14.2");

        // ── 方向与遥控器 ──
        // 四个箭头用同一套几何：一条贯穿的杆，加一对对称的翼。
        // 同一批箭头出现在按键映射卡片上，形状不统一会显得杂乱。
        Add(IconKind.ArrowUp, "M12 19.8 L12 4.6 M6.3 10.3 L12 4.6 L17.7 10.3");
        Add(IconKind.ArrowDown, "M12 4.2 L12 19.4 M6.3 13.7 L12 19.4 L17.7 13.7");
        Add(IconKind.ArrowLeft, "M19.8 12 L4.6 12 M10.3 6.3 L4.6 12 L10.3 17.7");
        Add(IconKind.ArrowRight, "M4.2 12 L19.4 12 M13.7 6.3 L19.4 12 L13.7 17.7");
        // 主页：屋顶 + 屋身 + 门
        Add(IconKind.Home, "M3.8 11.6 L12 3.8 L20.2 11.6 " +
                           "M6.4 10.2 L6.4 19.8 L17.6 19.8 L17.6 10.2 " +
                           "M9.8 19.8 L9.8 14.2 L14.2 14.2 L14.2 19.8");
        // 菜单：三条等长横线
        Add(IconKind.Menu, "M4.4 7.4 L19.6 7.4 M4.4 12 L19.6 12 M4.4 16.6 L19.6 16.6");
        // 电源：上方留口的圆环 + 竖杆
        Add(IconKind.Power, "M12 3.4 L12 11.6 M8.3 7.2 A6.4 6.4 0 1 0 15.7 7.2");
        // 电视：方屏 + 底座支脚（LiveTv / 投屏一类的通用形状）
        Add(IconKind.Tv, "M3.8 8.4 L20.2 8.4 L20.2 17.6 L3.8 17.6 Z " +
                         "M8.8 17.6 L8.8 20.2 M15.2 17.6 L15.2 20.2 M7.6 20.2 L16.4 20.2");
        // 播放：实心三角形（视频类服务的通用标记，具体是哪家由旁边的文字说明）
        Add(IconKind.Play, "M8.8 5.4 L18.4 12 L8.8 18.6 Z");

        // ── 硬件与其他 ──
        Add(IconKind.Gamepad, "M8.6 9.2 L15.4 9.2 A5.4 5.4 0 0 1 20.8 14.6 L20.8 15.6 " +
                              "A2.4 2.4 0 0 1 17 17.4 L15 15.4 L9 15.4 L7 17.4 A2.4 2.4 0 0 1 3.2 15.6 " +
                              "L3.2 14.6 A5.4 5.4 0 0 1 8.6 9.2 Z " +
                              "M6.6 11.8 L9.2 11.8 M7.9 10.6 L7.9 13 " +
                              "M16 11.6 L16.1 11.6 M18 13.4 L18.1 13.4");
        Add(IconKind.Radar, "M12 3.4 A8.6 8.6 0 1 1 6 7.2 M12 7.2 A4.8 4.8 0 1 0 16.8 12 " +
                            "M12 12.4 L17.6 6.4 M11 12.4 A1.4 1.4 0 1 0 13.8 12.4 A1.4 1.4 0 1 0 11 12.4 Z");
        Add(IconKind.Lightning, "M13.6 3.4 L6.4 13.6 L11.2 13.6 L10.4 20.6 L17.6 10.4 L12.8 10.4 Z");
        Add(IconKind.Unplug, "M7.4 9.4 L13.4 9.4 A4 4 0 0 1 13.4 17.4 L7.4 17.4 Z " +
                             "M9.4 4.8 L9.4 9.4 M12 4.8 L12 9.4 M14.6 18.8 L6.2 5.8");
        Add(IconKind.Star, "M12 3.6 L14.8 9.3 L21.1 10.2 L16.5 14.7 L17.6 20.9 " +
                           "L12 18 L6.4 20.9 L7.5 14.7 L2.9 10.2 L9.2 9.3 Z");

        return table;
    }
}
