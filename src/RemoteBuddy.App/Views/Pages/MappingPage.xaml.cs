// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using RemoteBuddy.App.ViewModels;
using RemoteBuddy.Core.Models;

namespace RemoteBuddy.App.Views.Pages;

public partial class MappingPage : UserControl
{
    private MappingViewModel? _mappingViewModel;
    private readonly VoiceShortcutRecorder _shortcutRecorder = new();

    public MappingPage() : this(null)
    {
    }

    /// <summary>
    /// 测试专用入口：先把主题资源塞进来再解析 XAML。
    /// 卡片模板里引用了 <c>IconStyle</c>、<c>BoolToVisibilityConverter</c> 这类应用级资源，
    /// 测试环境没有 <c>Application</c>，不提前合并就解析不过去。
    /// </summary>
    internal MappingPage(ResourceDictionary? testResources)
    {
        if (testResources != null)
        {
            Resources.MergedDictionaries.Add(testResources);
        }

        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        DetachViewModel();
        AttachViewModel(DataContext as MappingViewModel);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AttachViewModel(DataContext as MappingViewModel);
        // 自定义程序编辑器里那个下拉框要这份列表，只在页面真正显示时才枚举。
        (DataContext as MappingViewModel)?.EnsureApplicationsLoaded();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        DetachViewModel();
    }

    private void AttachViewModel(MappingViewModel? vm)
    {
        if (vm == null || ReferenceEquals(_mappingViewModel, vm)) return;
        _mappingViewModel = vm;
        _mappingViewModel.RequestOpenShortcutPicker += OnRequestOpenShortcutPicker;
        _mappingViewModel.RequestScrollEditorIntoView += OnRequestScrollEditorIntoView;
    }

    private void DetachViewModel()
    {
        if (_mappingViewModel == null) return;
        _mappingViewModel.RequestOpenShortcutPicker -= OnRequestOpenShortcutPicker;
        _mappingViewModel.RequestScrollEditorIntoView -= OnRequestScrollEditorIntoView;
        _mappingViewModel = null;
    }

    private void OnRequestScrollEditorIntoView()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (ActionEditorCard.IsVisible)
            {
                ActionEditorCard.BringIntoView();
            }
        });
    }

    private void OnRequestOpenShortcutPicker(ButtonAction action, string? currentShortcut)
    {
        if (_mappingViewModel == null) return;
        var owner = Window.GetWindow(this);
        var mainVm = owner?.DataContext as MainViewModel;
        if (mainVm != null) mainVm.IsModalConfirmationOpen = true;
        try
        {
            var dialog = new ShortcutPickerWindow(currentShortcut) { Owner = owner };
            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.SelectedShortcut))
            {
                _mappingViewModel.ApplyCustomShortcut(dialog.SelectedShortcut, action);
            }
        }
        finally
        {
            if (mainVm != null) mainVm.IsModalConfirmationOpen = false;
        }
    }

    private void OpenShortcutPickerDialog(object sender, RoutedEventArgs e)
    {
        _mappingViewModel?.OpenShortcutPicker();
    }

    private void OnCategoryButtonClick(object sender, RoutedEventArgs e)
    {
        if (_mappingViewModel != null && sender is Button { Tag: ButtonActionCategory category })
        {
            _mappingViewModel.SelectCategory(category);
        }
    }

    private void OnActionOptionClick(object sender, RoutedEventArgs e)
    {
        if (_mappingViewModel != null && sender is Button { Tag: ButtonAction action })
        {
            _mappingViewModel.SelectAction(action);
        }
    }

    /// <summary>
    /// 卡片里点某一按法（单击/双击/长按）→ 打开卡片下方的动作编辑区。
    /// Tag 上带的是 ButtonTrigger 的名字，DataContext 是那张卡片对应的按键。
    /// </summary>
    private void OnMappingTriggerClick(object sender, RoutedEventArgs e)
    {
        if (_mappingViewModel == null) return;
        if (sender is not Button { Tag: string triggerName } button) return;
        if (!Enum.TryParse<ButtonTrigger>(triggerName, out var trigger)) return;

        // 标签按钮自己的 DataContext 是「这一个按法」的视图模型（要绑它的 IsConfigured
        // 与 DisplaySummary），所以按键信息不能从 sender 的 DataContext 取，
        // 得顺着可视树往上找最近的按键卡片上下文。
        var item = FindItemContext(button);
        if (item == null) return;

        _mappingViewModel.BeginEdit(item.Button, trigger);
    }

    private static MappingItemViewModel? FindItemContext(DependencyObject node)
    {
        for (DependencyObject? current = node; current != null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is FrameworkElement { DataContext: MappingItemViewModel item }) return item;
        }
        return null;
    }

    private void ChooseCustomApplication(object sender, RoutedEventArgs e)
    {
        if (_mappingViewModel is { } vm && PickExecutable() is { } path)
            vm.AddCustomApplication(path);
    }

    private string? PickExecutable()
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择应用程序",
            Filter = "应用程序 (*.exe)|*.exe|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        var owner = Window.GetWindow(this);
        bool? picked = owner != null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        return picked == true && !string.IsNullOrWhiteSpace(dialog.FileName) ? dialog.FileName : null;
    }

    private void OnSelectCustomAppClick(object sender, RoutedEventArgs e)
    {
        if (_mappingViewModel != null && sender is Button { Tag: string id })
        {
            _mappingViewModel.SelectCustomApplication(id);
        }
    }

    private void OnDeleteCustomAppClick(object sender, RoutedEventArgs e)
    {
        if (_mappingViewModel != null && sender is Button { Tag: string id })
        {
            _mappingViewModel.DeleteCustomApplication(id);
        }
    }

    private void OnSelectCustomAppStrategyNone(object sender, RoutedEventArgs e)
    {
        _mappingViewModel?.SetCustomAppFocusStrategy(CustomApplicationFocusStrategy.None);
    }

    private void OnSelectCustomAppStrategyShortcut(object sender, RoutedEventArgs e)
    {
        _mappingViewModel?.SetCustomAppFocusStrategy(CustomApplicationFocusStrategy.KeyboardShortcut);
    }

    private void ConfirmResetAllMappings(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MappingViewModel { SelectedDevice: { } device } vm) return;
        string message = $"此操作将把「{device.Name}」的所有按键动作恢复为出厂默认设置，已录入的自定义快捷键将被清空。此操作无法撤销。";
        if (ConfirmMappingChange(message, "确认恢复所有默认设置？") && ReferenceEquals(vm.SelectedDevice, device))
        {
            vm.ResetToDefaults();
        }
    }

    private bool ConfirmMappingChange(string message, string title)
    {
        var owner = Window.GetWindow(this);
        var mainVm = (owner?.DataContext ?? Application.Current?.MainWindow?.DataContext) as MainViewModel;
        if (mainVm != null) mainVm.IsModalConfirmationOpen = true;
        MessageBoxResult result;
        try
        {
            result = owner == null
                ? MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
                : MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        }
        finally
        {
            if (mainVm != null) mainVm.IsModalConfirmationOpen = false;
        }
        return result == MessageBoxResult.Yes;
    }

    private void OnRecordShortcutChecked(object sender, RoutedEventArgs e)
    {
        _shortcutRecorder.Reset();
        if (sender is ToggleButton recorder)
        {
            recorder.Focus();
        }
    }

    private void RecordShortcut(object sender, KeyEventArgs e)
    {
        if (sender is not ToggleButton { IsChecked: true } recorder || _mappingViewModel == null) return;
        e.Handled = true;

        if (_shortcutRecorder.OnKeyDown(e.Key, e.SystemKey, Keyboard.Modifiers, out var captured, out bool cancelled))
        {
            if (cancelled)
            {
                recorder.IsChecked = false;
            }
            else if (!string.IsNullOrEmpty(captured))
            {
                _mappingViewModel.ApplyCustomShortcut(captured);
                recorder.IsChecked = false;
            }
        }
    }

    private void RecordShortcutKeyUp(object sender, KeyEventArgs e)
    {
        if (sender is not ToggleButton { IsChecked: true } recorder || _mappingViewModel == null) return;
        e.Handled = true;

        if (_shortcutRecorder.OnKeyUp(e.Key, e.SystemKey, out var captured) && !string.IsNullOrEmpty(captured))
        {
            _mappingViewModel.ApplyCustomShortcut(captured);
            recorder.IsChecked = false;
        }
    }

    private void StopRecordingShortcut(object sender, KeyboardFocusChangedEventArgs e)
    {
        _shortcutRecorder.Reset();
        if (sender is ToggleButton recorder) recorder.IsChecked = false;
    }
}
