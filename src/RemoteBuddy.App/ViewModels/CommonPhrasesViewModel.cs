// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteBuddy.Core.Config;
using RemoteBuddy.Core.Models;
using RemoteBuddy.App.Resources;

namespace RemoteBuddy.App.ViewModels;

/// <summary>
/// 短语列表里的小徽标：哪个按键绑了这句短语，就挂一个。
/// 文字与矢量图标二选一 —— 音量键这类没有可读缩写，用图标更清楚。
/// </summary>
public sealed record CommonPhraseButtonBadge(
    RemoteButton Button, string ShortText, IconKind Icon = IconKind.None)
{
    public bool HasIcon => Icon != IconKind.None;
}

public sealed class CommonPhraseItemViewModel
{
    public string Id { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;
    public bool IsSelected { get; init; }
    public IReadOnlyList<CommonPhraseButtonBadge> AssignedBadges { get; init; } = [];
}

public sealed class CommonPhrasePositionItem
{
    public RemoteButton Button { get; init; }
    /// <summary>文字标记。用矢量图标时留空，由 <see cref="ShortIcon"/> 顶上。</summary>
    public string ShortTitle { get; init; } = string.Empty;

    /// <summary>矢量图标标记；不需要图标时为 None。</summary>
    public IconKind ShortIcon { get; init; } = IconKind.None;

    public bool HasShortIcon => ShortIcon != IconKind.None;
    public string AssignedLabel { get; init; } = string.Empty;
    public bool IsSelected { get; init; }
}

public sealed class CommonPhrasePositionRow
{
    public CommonPhrasePositionItem? Left { get; init; }
    public CommonPhrasePositionItem? Right { get; init; }
    public bool HasLeft => Left != null;
    public bool HasRight => Right != null;
}

public partial class CommonPhrasesViewModel : ObservableObject
{
    private readonly CommonPhraseStore _store;
    private readonly Func<RemoteModelType?> _getRemoteModel;
    private readonly Action _returnToMapping;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AssignInstructionText))]
    private RemoteButton? _selectedButton;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDelete))]
    [NotifyPropertyChangedFor(nameof(CanMoveSelected))]
    private string? _selectedPhraseId;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private string _editLabel = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    [NotifyPropertyChangedFor(nameof(CharacterCountText))]
    [NotifyPropertyChangedFor(nameof(IsOverCharacterLimit))]
    [NotifyPropertyChangedFor(nameof(WhitespaceHint))]
    [NotifyPropertyChangedFor(nameof(HasWhitespaceHint))]
    private string _editText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isStatusError;

    public ObservableCollection<CommonPhraseItemViewModel> FilteredPhrases { get; } = new();
    public ObservableCollection<CommonPhrasePositionRow> ExtraButtonRows { get; } = new();

    public CommonPhrasePositionItem? PadOk { get; private set; }
    public CommonPhrasePositionItem? PadUp { get; private set; }
    public CommonPhrasePositionItem? PadDown { get; private set; }
    public CommonPhrasePositionItem? PadLeft { get; private set; }
    public CommonPhrasePositionItem? PadRight { get; private set; }

    public bool HasStatusMessage => !string.IsNullOrEmpty(StatusMessage);
    public bool ShowBasePadButtons => CommonPhraseStore.SupportsBaseButtons(_getRemoteModel());
    public bool IsArchiveReadBlocked => _store.IsReadBlocked;
    public bool CanUseArchive => !IsArchiveReadBlocked;
    public string ArchiveNotice => IsArchiveReadBlocked
        ? "暂时无法读取常用语文件。请检查是否被其他程序占用，或确认文件权限后重新读取。"
        : _store.DamagedArchiveBackupPath is { } backup
            ? $"已保留原始常用语文件：{Path.GetFileName(backup)}"
            : _store.HasDamagedArchive
                ? "常用语文件无法解析，当前显示默认短语。保存前会保留原始文件，供恢复使用。"
                : string.Empty;
    public bool HasArchiveNotice => !string.IsNullOrEmpty(ArchiveNotice);
    public bool CanDelete => CanUseArchive && !string.IsNullOrEmpty(SelectedPhraseId);
    public bool CanMoveSelected => CanDelete;
    public bool IsOverCharacterLimit => EditText.Length > CommonPhrase.MaximumTextLength;
    public string CharacterCountText => $"{EditText.Length}/{CommonPhrase.MaximumTextLength} 个字符";

    public string WhitespaceHint => CommonPhrase.GetBoundaryWhitespaceState(EditText) switch
    {
        CommonPhraseBoundaryWhitespace.TrailingOnly => "末尾包含不可见字符（空格或制表符等，已保留原样输入）",
        CommonPhraseBoundaryWhitespace.LeadingOnly => "开头包含不可见字符（空格或制表符等，已保留原样输入）",
        CommonPhraseBoundaryWhitespace.Both => "首尾均包含不可见字符（空格或制表符等，已保留原样输入）",
        _ => string.Empty
    };

    public bool HasWhitespaceHint => !string.IsNullOrEmpty(WhitespaceHint);

    public bool CanSave =>
        CanUseArchive &&
        !string.IsNullOrWhiteSpace(EditText) &&
        !string.IsNullOrWhiteSpace(EditLabel) &&
        EditText.Length <= CommonPhrase.MaximumTextLength &&
        EditLabel.Length <= CommonPhrase.MaximumLabelLength;

    public string AssignInstructionText => SelectedButton == null
        ? "请先选择一个键位。"
        : "从常用语库选择内容，立即保存分配。";

    public CommonPhrasesViewModel(CommonPhraseStore store, Func<RemoteModelType?> getRemoteModel, Action returnToMapping)
    {
        _store = store;
        _getRemoteModel = getRemoteModel;
        _returnToMapping = returnToMapping;
        _store.Changed += Refresh;

        var first = _store.Archive.Entries.FirstOrDefault();
        if (first != null)
        {
            SelectedPhraseId = first.Id;
            EditLabel = first.Label;
            EditText = first.Text;
        }
        Refresh();
    }

    partial void OnSearchTextChanged(string value) => RebuildLibrary();

    public void Refresh()
    {
        OnPropertyChanged(nameof(IsArchiveReadBlocked));
        OnPropertyChanged(nameof(CanUseArchive));
        OnPropertyChanged(nameof(ArchiveNotice));
        OnPropertyChanged(nameof(HasArchiveNotice));
        OnPropertyChanged(nameof(CanDelete));
        OnPropertyChanged(nameof(CanMoveSelected));
        OnPropertyChanged(nameof(CanSave));

        var model = _getRemoteModel();
        if (SelectedButton is { } btn && !CommonPhraseStore.GetButtons(model).Contains(btn))
        {
            SelectedButton = null;
        }

        PadOk = BuildPositionItem(RemoteButton.Ok);
        PadUp = BuildPositionItem(RemoteButton.Up);
        PadDown = BuildPositionItem(RemoteButton.Down);
        PadLeft = BuildPositionItem(RemoteButton.Left);
        PadRight = BuildPositionItem(RemoteButton.Right);
        OnPropertyChanged(nameof(ShowBasePadButtons));
        OnPropertyChanged(nameof(PadOk));
        OnPropertyChanged(nameof(PadUp));
        OnPropertyChanged(nameof(PadDown));
        OnPropertyChanged(nameof(PadLeft));
        OnPropertyChanged(nameof(PadRight));

        ExtraButtonRows.Clear();
        foreach (var row in CommonPhraseStore.GetExtraButtonRows(model))
        {
            var left = row.Length > 0 && row[0] is { } leftButton ? BuildPositionItem(leftButton) : null;
            var right = row.Length > 1 && row[1] is { } rightButton ? BuildPositionItem(rightButton) : null;
            ExtraButtonRows.Add(new CommonPhrasePositionRow
            {
                Left = left,
                Right = right
            });
        }

        RebuildLibrary();
    }

    [RelayCommand]
    public void SelectPosition(RemoteButton button)
    {
        var model = _getRemoteModel();
        if (!CommonPhraseStore.GetButtons(model).Contains(button))
        {
            SelectedButton = null;
            Refresh();
            return;
        }

        SelectedButton = button;
        var assigned = _store.GetPhrase(button);
        LoadIntoEditor(assigned);
        StatusMessage = string.Empty;
        Refresh();
    }

    [RelayCommand]
    public void ChoosePhrase(string phraseId)
    {
        var phrase = _store.Archive.Entries.FirstOrDefault(e => string.Equals(e.Id, phraseId, StringComparison.Ordinal));
        if (phrase == null) return;

        LoadIntoEditor(phrase);
        if (CanUseArchive && SelectedButton is { } button &&
            CommonPhraseStore.GetButtons(_getRemoteModel()).Contains(button))
        {
            try
            {
                _store.Assign(button, phrase.Id);
                SetStatus("已保存。", isError: false);
            }
            catch
            {
                SetStatus("无法保存分配，请检查常用语内容。", isError: true);
            }
        }
        else
        {
            StatusMessage = string.Empty;
        }
        Refresh();
    }

    [RelayCommand]
    public void NewPhrase()
    {
        SelectedButton = null;
        LoadIntoEditor(null);
        StatusMessage = string.Empty;
        Refresh();
    }

    [RelayCommand]
    public void SavePhrase()
    {
        if (!CanSave) return;
        try
        {
            var phrase = new CommonPhrase
            {
                Id = SelectedPhraseId ?? ("user-" + Guid.NewGuid().ToString("N")),
                Label = EditLabel.Trim(),
                Text = EditText
            };
            string savedId = _store.SavePhrase(phrase, SelectedPhraseId);
            var saved = _store.Archive.Entries.FirstOrDefault(e => e.Id == savedId);
            LoadIntoEditor(saved);
            SetStatus("已保存。", isError: false);
            Refresh();
        }
        catch
        {
            SetStatus("无法保存。请检查短语内容长度。", isError: true);
        }
    }

    [RelayCommand]
    public void DeletePhrase()
    {
        if (!CanDelete) return;
        try
        {
            _store.Delete(SelectedPhraseId!);
            LoadIntoEditor(_store.Archive.Entries.FirstOrDefault());
            SetStatus("已删除。", isError: false);
            Refresh();
        }
        catch
        {
            SetStatus("删除失败。", isError: true);
        }
    }

    [RelayCommand]
    public void MoveUp() => MoveSelectedPhrase(-1);

    [RelayCommand]
    public void MoveDown() => MoveSelectedPhrase(1);

    private void MoveSelectedPhrase(int offset)
    {
        if (!CanUseArchive || string.IsNullOrEmpty(SelectedPhraseId)) return;
        try
        {
            _store.Move(SelectedPhraseId, offset);
            SetStatus("已保存。", isError: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus("无法保存常用语顺序，请检查文件位置和写入权限后重试。", isError: true);
        }
    }

    public bool TryImportJson(string json)
    {
        try
        {
            _store.ImportJson(json);
            SelectedButton = null;
            LoadIntoEditor(_store.Archive.Entries.FirstOrDefault());
            SetStatus("已导入常用语备份。", isError: false);
            Refresh();
            return true;
        }
        catch
        {
            SetStatus("无法导入。请检查 JSON 文件格式；原有数据未被修改。", isError: true);
            return false;
        }
    }

    public async Task ImportFileAsync(string path)
    {
        try
        {
            string? json = await Task.Run(() =>
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                long length = file.Length;
                if (length > CommonPhraseStore.MaximumImportBytes) return null;

                var content = new byte[(int)length];
                file.ReadExactly(content);
                using var reader = new StreamReader(new MemoryStream(content));
                return reader.ReadToEnd();
            });

            if (json == null)
                SetStatus("无法导入。常用语备份超过可导入的大小。", isError: true);
            else
                TryImportJson(json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus("无法读取常用语备份文件。", isError: true);
        }
    }

    public async Task ExportFileAsync(string path)
    {
        try
        {
            string json = _store.ExportJson();
            await Task.Run(() => File.WriteAllText(path, json));
            SetStatus("已导出常用语备份。", isError: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus("无法写入常用语备份文件。请检查目标位置和写入权限。", isError: true);
        }
    }

    [RelayCommand]
    public void RetryArchiveRead()
    {
        if (!IsArchiveReadBlocked || !_store.RetryRead()) return;

        SelectedButton = null;
        LoadIntoEditor(_store.Archive.Entries.FirstOrDefault());
        StatusMessage = string.Empty;
        Refresh();
    }

    [RelayCommand]
    public void Return() => _returnToMapping();

    /// <summary>
    /// 小按键块上的标记。能用矢量图标画的（静音 / 音量 / 自定义）走图标，
    /// 其余用一两个字符的符号。
    ///
    /// 不再从图标字体里取码位 —— 那套私有区字符在不同字号下会糊成一团，
    /// 换台没装该字体的机器就是空方框，而矢量图标没有这两个问题。
    /// </summary>
    internal static (string Title, IconKind Icon) GetShortButtonMark(RemoteButton button) => button switch
    {
        RemoteButton.Ok => ("OK", IconKind.None),
        RemoteButton.Up => ("▲", IconKind.None),
        RemoteButton.Down => ("▼", IconKind.None),
        RemoteButton.Left => ("◀", IconKind.None),
        RemoteButton.Right => ("▶", IconKind.None),
        RemoteButton.Home => ("⌂", IconKind.None),
        RemoteButton.Mute => (string.Empty, IconKind.Mute),
        RemoteButton.VolumeUp => (string.Empty, IconKind.Volume),
        RemoteButton.VolumeDown => (string.Empty, IconKind.VolumeLow),
        RemoteButton.Menu => ("≡", IconKind.None),
        RemoteButton.LiveTv => ("TV", IconKind.None),
        RemoteButton.YouTube => ("YT", IconKind.None),
        RemoteButton.Netflix => ("NF", IconKind.None),
        RemoteButton.Power => ("⏻", IconKind.None),
        RemoteButton.Input => ("⏏", IconKind.None),
        RemoteButton.Custom => (string.Empty, IconKind.Star),
        _ => (button.ToString(), IconKind.None)
    };

    private CommonPhrasePositionItem BuildPositionItem(RemoteButton button)
    {
        var phrase = _store.GetPhrase(button);
        var (title, icon) = GetShortButtonMark(button);
        return new CommonPhrasePositionItem
        {
            Button = button,
            ShortTitle = title,
            ShortIcon = icon,
            AssignedLabel = phrase?.Label ?? "未分配",
            IsSelected = SelectedButton == button
        };
    }

    private void RebuildLibrary()
    {
        var buttons = CommonPhraseStore.GetButtons(_getRemoteModel());
        string query = SearchText.Trim();
        FilteredPhrases.Clear();

        foreach (var entry in _store.Archive.Entries)
        {
            if (!string.IsNullOrEmpty(query) &&
                !entry.Label.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !entry.Text.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var badges = buttons
                .Where(btn => _store.GetPhrase(btn)?.Id == entry.Id)
                .Select(btn =>
                {
                    var (title, icon) = GetShortButtonMark(btn);
                    return new CommonPhraseButtonBadge(btn, title, icon);
                })
                .ToArray();

            FilteredPhrases.Add(new CommonPhraseItemViewModel
            {
                Id = entry.Id,
                Label = entry.Label,
                Text = entry.Text,
                IsSelected = string.Equals(SelectedPhraseId, entry.Id, StringComparison.Ordinal),
                AssignedBadges = badges
            });
        }
    }

    private void LoadIntoEditor(CommonPhrase? phrase)
    {
        SelectedPhraseId = phrase?.Id;
        EditLabel = phrase?.Label ?? string.Empty;
        EditText = phrase?.Text ?? string.Empty;
    }

    internal void SetStatus(string message, bool isError)
    {
        StatusMessage = message;
        IsStatusError = isError;
    }
}
