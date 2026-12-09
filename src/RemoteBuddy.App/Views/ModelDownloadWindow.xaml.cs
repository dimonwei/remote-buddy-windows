// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Windows;
using System.Windows.Input;
using RemoteBuddy.App.Services;
using RemoteBuddy.Core.Diagnostics;

namespace RemoteBuddy.App.Views;

/// <summary>
/// 首次运行时下载语音识别模型的小窗。
///
/// 只在模型缺失时出现，下完自动消失；失败就停在这一步等用户决定重试还是取消。
/// 不开模态：主界面照常能用，只是想用语音输入得等它下完。
/// </summary>
public partial class ModelDownloadWindow : Window
{
    private readonly CancellationTokenSource _cancel = new();
    private TaskCompletionSource<bool>? _decision;
    private bool _finished;

    public ModelDownloadWindow()
    {
        InitializeComponent();
    }

    /// <summary>显示窗口并把模型下完。装好了返回 true；取消或失败返回 false。</summary>
    public async Task<bool> RunAsync()
    {
        // 挂在主窗口下面：既不会被主界面盖住，切到别的程序时也不会赖在最前面。
        if (Application.Current?.MainWindow is { IsVisible: true } owner && owner != this)
            Owner = owner;

        Show();
        bool installed = await DownloadLoopAsync();
        _finished = true;

        // 用户自己关掉窗口时它已经没了，再 Close 一次会抛。
        if (IsVisible) Close();
        return installed;
    }

    private async Task<bool> DownloadLoopAsync()
    {
        while (!_cancel.IsCancellationRequested)
        {
            SetDownloadingState();

            string? error;
            try
            {
                error = await ModelProvisioner.InstallAsync(
                    new Progress<ModelDownloadProgress>(OnProgress), _cancel.Token);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                // InstallAsync 已经把能想到的失败翻成人话了，走到这儿说明是意外。
                AppLogger.Error("模型下载出现未预期的异常", ex, "Model");
                error = "下载出错了，详细信息看日志。";
            }

            if (_cancel.IsCancellationRequested) return false;

            if (error is null)
            {
                DownloadBar.Value = DownloadBar.Maximum;
                PercentText.Text = "100%";
                StatusText.Text = "模型已就位";
                return true;
            }

            // 失败停在原地等用户决定：重试还是取消。
            StatusText.Text = error;
            PercentText.Text = string.Empty;
            DownloadBar.Value = 0;
            RetryButton.Visibility = Visibility.Visible;
            _decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            bool retry = await _decision.Task;
            _decision = null;
            if (!retry) return false;
        }
        return false;
    }

    private void SetDownloadingState()
    {
        RetryButton.Visibility = Visibility.Collapsed;
        DownloadBar.Value = 0;
        PercentText.Text = "0%";
        StatusText.Text = "正在连接…";
    }

    private void OnProgress(ModelDownloadProgress progress)
    {
        if (progress.TotalBytes <= 0) return;

        double percent = Math.Clamp(progress.DownloadedBytes * 100.0 / progress.TotalBytes, 0, 100);
        DownloadBar.Value = percent;
        PercentText.Text = $"{percent:0}%";

        string speed = progress.BytesPerSecond > 0
            ? $"{progress.BytesPerSecond / 1024d / 1024d:0.0} MB/s"
            : string.Empty;
        string done = $"{progress.DownloadedBytes / 1024d / 1024d:0} / {progress.TotalBytes / 1024d / 1024d:0} MB";
        StatusText.Text = speed.Length == 0 ? done : $"{done} · {speed}";
    }

    private void OnDragAreaPressed(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // 按下到抬起之间被别的消息打断时会抛，忽略即可。
        }
    }

    private void OnRetryClick(object sender, RoutedEventArgs e)
    {
        _decision?.TrySetResult(true);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        Cancel();
    }

    private void Cancel()
    {
        _cancel.Cancel();
        _decision?.TrySetResult(false);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Alt+F4、任务栏关闭一律当成取消：必须真的停下来，不然下载会在后台空转。
        if (!_finished)
        {
            Cancel();
        }
        base.OnClosing(e);
    }
}
