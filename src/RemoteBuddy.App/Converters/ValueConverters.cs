// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using RemoteBuddy.App.Resources;
using RemoteBuddy.Core.Models;

namespace RemoteBuddy.App.Converters;

public sealed class BoolToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is true ? UiTheme.Brush("#00CC66") : UiTheme.Brush("#666666");
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public sealed class BoolToConfiguredBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is true ? UiTheme.Brush("#4DA6FF") : UiTheme.Brush("#888888");
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class StringToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return string.IsNullOrWhiteSpace(value as string) ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
public sealed class BoolToScanTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is true ? "停止扫描" : "扫描设备";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool b = value is true;
        if (parameter is string s && s.Equals("Inverse", StringComparison.OrdinalIgnoreCase))
        {
            b = !b;
        }
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool notNull = value != null;
        if (parameter is string s && s.Equals("Inverse", StringComparison.OrdinalIgnoreCase))
        {
            notNull = !notNull;
        }
        return notNull ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
public sealed class EqualValueToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string? valStr = value?.ToString();
        string? paramStr = parameter?.ToString();
        bool match = string.Equals(valStr, paramStr, StringComparison.OrdinalIgnoreCase);
        return match ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
public sealed class EqualValueToBrushConverter : IValueConverter
{
    public string? ActiveColor { get; set; }
    public string? InactiveColor { get; set; }

    /// <summary>
    /// 直接给一个主题资源键名（例如 AccentColorBrush）。给了这个就不看 ActiveColor。
    ///
    /// 为什么要走资源键而不是写死颜色：这套界面会随系统在浅色/深色之间切换，
    /// 写死的十六进制在另一套外观里就瞎了（白字压白底）。资源里那把刷子是
    /// 活的——切主题时它的颜色被就地改掉，绑在上面的属性会自己跟着变，
    /// 不需要重新绑定。
    /// </summary>
    public string? ActiveResource { get; set; }

    /// <summary>同上，未选中态用的主题资源键名。</summary>
    public string? InactiveResource { get; set; }

    public Brush ActiveBrush { get; set; } = UiTheme.Brush("#1B3C5E");
    public Brush InactiveBrush { get; set; } = UiTheme.Brush("#3E3E42");

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string? valStr = value?.ToString();
        string? paramStr = parameter?.ToString();
        bool active = string.Equals(valStr, paramStr, StringComparison.OrdinalIgnoreCase);

        // 资源键优先：拿到的是主题里那把活刷子，换主题时颜色会自己更新。
        string? resourceKey = active ? ActiveResource : InactiveResource;
        if (resourceKey != null)
        {
            if (System.Windows.Application.Current?.TryFindResource(resourceKey) is Brush themed)
                return themed;

            // 万一资源还没注入（窗体早于主题创建），退回保守的写死颜色，
            // 至少不会把文字涂成看不见的颜色。
            return active ? ActiveBrush : InactiveBrush;
        }

        string? color = active ? ActiveColor : InactiveColor;
        return color != null ? UiTheme.Brush(color) : active ? ActiveBrush : InactiveBrush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class EqualValueToBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string? valStr = value?.ToString();
        string? paramStr = parameter?.ToString();
        return string.Equals(valStr, paramStr, StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramStr)
        {
            var enumType = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (enumType.IsEnum && Enum.TryParse(enumType, paramStr, true, out var result))
            {
                return result;
            }
        }
        return Binding.DoNothing;
    }
}

public sealed class BatteryLevelDisplayConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is int level && level >= 0 ? $"{level.ToString(culture)}%" : "未读取";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class EnumToDisplayNameConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            MediaCommand.None => "无",
            MediaCommand.PlayPause => "播放 / 暂停",
            MediaCommand.VolumeUp => "音量加 (+)",
            MediaCommand.VolumeDown => "音量减 (-)",
            MediaCommand.Mute => "静音",
            MediaCommand.NextTrack => "下一首",
            MediaCommand.PreviousTrack => "上一首",
            VoiceTriggerMode.HoldToTalk => "按住说话 (Hold to Talk)",
            VoiceTriggerMode.ClickToToggle => "点按切换 (Click to Toggle)",
            _ => value?.ToString() ?? string.Empty
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class GainToDbTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is float gain && gain > 0.001f)
        {
            double db = Math.Round(20.0 * Math.Log10(gain));
            return db >= 0 ? $"+{db:0} dB" : $"{db:0} dB";
        }
        if (value is double dGain && dGain > 0.001)
        {
            double db = Math.Round(20.0 * Math.Log10(dGain));
            return db >= 0 ? $"+{db:0} dB" : $"{db:0} dB";
        }
        return "0 dB";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public sealed class BoolToConnectionTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isConnected = value is bool b && b;
        return isConnected ? "已连接" : "未连接";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
