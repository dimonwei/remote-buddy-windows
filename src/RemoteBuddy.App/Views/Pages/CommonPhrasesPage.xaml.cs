// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using RemoteBuddy.App.ViewModels;
using RemoteBuddy.Core.Diagnostics;
using RemoteBuddy.Core.Models;

namespace RemoteBuddy.App.Views.Pages;

public partial class CommonPhrasesPage : UserControl
{
    public CommonPhrasesPage()
    {
        InitializeComponent();
    }

    private void OnPadButtonClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is CommonPhrasesViewModel vm && sender is Button { Tag: RemoteButton button })
        {
            vm.SelectPosition(button);
        }
    }

    private void OnPhraseRowClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is CommonPhrasesViewModel vm && sender is Button { Tag: string id })
        {
            vm.ChoosePhrase(id);
        }
    }

    private async void OnImportClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not CommonPhrasesViewModel vm) return;
        var dialog = new OpenFileDialog
        {
            Title = "导入常用语备份",
            Filter = "JSON 文件 (*.json)|*.json",
            CheckFileExists = true,
            Multiselect = false
        };
        var owner = Window.GetWindow(this);
        bool? picked = owner != null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        if (picked != true || string.IsNullOrWhiteSpace(dialog.FileName)) return;

        ((Button)sender).IsEnabled = false;
        try
        {
            await vm.ImportFileAsync(dialog.FileName);
        }
        catch (Exception ex)
        {
            // 落到全局处理器只会弹一句「出现未知错误」，这里给能对上动作的话。
            AppLogger.Warn($"导入常用语失败：{ex.Message}", nameof(CommonPhrasesPage));
            vm.SetStatus("导入失败。文件可能损坏或没有读取权限。", isError: true);
        }
        finally
        {
            ((Button)sender).IsEnabled = true;
        }
    }

    private async void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not CommonPhrasesViewModel vm) return;
        var dialog = new SaveFileDialog
        {
            Title = "导出常用语备份",
            Filter = "JSON 文件 (*.json)|*.json",
            FileName = "common-phrases.json"
        };
        var owner = Window.GetWindow(this);
        bool? picked = owner != null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        if (picked != true || string.IsNullOrWhiteSpace(dialog.FileName)) return;

        ((Button)sender).IsEnabled = false;
        try
        {
            await vm.ExportFileAsync(dialog.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"导出常用语失败：{ex.Message}", nameof(CommonPhrasesPage));
            vm.SetStatus("导出失败。换个位置或检查写入权限。", isError: true);
        }
        finally
        {
            ((Button)sender).IsEnabled = true;
        }
    }
}
