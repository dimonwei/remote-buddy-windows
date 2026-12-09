// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using RemoteBuddy.Core.Diagnostics;

namespace RemoteBuddy.App.Services;

/// <summary>
/// 一次语音会话的最终结局。
/// 之所以要区分这三档，是因为「识别出来了」不等于「字打进去了」——
/// 目标窗口一旦在说话期间被切走，识别照样成功，但文字无处可去。
/// 混为一谈会让提示浮层在失败时仍然报「已上屏」。
/// </summary>
public enum VoiceInputOutcome
{
    /// <summary>没识别出任何内容（静音、太短或模型没认出来）。</summary>
    NoSpeech,

    /// <summary>识别出了文字，但没能注入目标窗口（窗口已切换、剪贴板被占用等）。</summary>
    InsertFailed,

    /// <summary>识别出的文字已成功打进目标窗口。</summary>
    Inserted
}

/// <summary>
/// 一次语音会话的结果：识别出的文字、结局，以及回车是否真的发出去了。
/// </summary>
/// <param name="Text">识别出的文字；没识别出来时为空字符串。</param>
/// <param name="Outcome">会话结局。</param>
/// <param name="EnterSent">是否真的发送了回车。</param>
public readonly record struct VoiceInputResult(string Text, VoiceInputOutcome Outcome, bool EnterSent)
{
    /// <summary>是否识别出了文字。</summary>
    public bool HasText => !string.IsNullOrWhiteSpace(Text);

    /// <summary>文字是否真的打进了目标窗口。</summary>
    public bool IsInserted => Outcome == VoiceInputOutcome.Inserted;
}

/// <summary>
/// 本地语音输入服务。
///
/// 流程：会话开始时锁定目标窗口 → 说话期间累积音频 → 松手后一次性识别
/// → 注入目标窗口 → 可选发送回车。
///
/// 采用「松手后一次性上屏」而非「边说边出字」：流式上屏缺少右侧上下文，
/// 同音字判断不准，屏上文字会反复闪烁替换，且会打断口述思路。
/// </summary>
public sealed class LocalVoiceInputService
{
    private readonly ICommonPhraseInserter _inserter;
    private readonly Func<string> _recognize;
    private readonly Action _resetBuffer;
    private readonly Action _sendEnter;
    private bool _sendEnterAfterInsert;
    private CommonPhraseTarget? _capturedTarget;

    public LocalVoiceInputService(
        ICommonPhraseInserter inserter,
        Func<string> recognize,
        Action resetBuffer,
        Action sendEnter,
        bool sendEnterAfterInsert = true)
    {
        _inserter = inserter ?? throw new ArgumentNullException(nameof(inserter));
        _recognize = recognize ?? throw new ArgumentNullException(nameof(recognize));
        _resetBuffer = resetBuffer ?? throw new ArgumentNullException(nameof(resetBuffer));
        _sendEnter = sendEnter ?? throw new ArgumentNullException(nameof(sendEnter));
        _sendEnterAfterInsert = sendEnterAfterInsert;
    }

    /// <summary>
    /// 最近一次识别出的文字。用于界面展示与排查问题。
    /// </summary>
    public string LastRecognizedText { get; private set; } = string.Empty;

    /// <summary>
    /// 会话进行中被改「识别后自动回车」时只换偏好，不重建服务 ——
    /// 重建会把这次会话已经锁定的目标窗口丢掉，手上正说的这一段就打到别处去了。
    /// </summary>
    public void UpdatePreferences(bool sendEnterAfterInsert) => _sendEnterAfterInsert = sendEnterAfterInsert;

    /// <summary>
    /// 会话开始：清空识别缓冲，并锁定当前前台窗口作为注入目标。
    /// 必须在识别之前锁定，否则文字可能被打进错误的窗口。
    /// </summary>
    public void BeginSession()
    {
        _resetBuffer();
        _capturedTarget = _inserter.CaptureTarget();
        LastRecognizedText = string.Empty;

        if (_capturedTarget is null)
        {
            AppLogger.Warn("语音会话开始时未能锁定目标窗口，识别结果将无法注入", "LocalVoiceInput");
        }
        else
        {
            AppLogger.Info($"语音会话已锁定目标窗口（进程 {_capturedTarget.ProcessId}）", "LocalVoiceInput");
        }
    }

    /// <summary>
    /// 会话结束：识别本次音频，注入目标窗口，并按配置发送回车。
    /// 返回值如实区分「没识别出来」「识别出来但没打进去」「已上屏」三种结局。
    /// </summary>
    public VoiceInputResult EndSession()
    {
        // 先把目标窗口取走再识别：识别要几百毫秒，这段时间里用户可能又按了一次语音键，
        // 那会把 _capturedTarget 换成新窗口。取走之后再识别，上一段文字才不会打进新窗口。
        var target = _capturedTarget;
        _capturedTarget = null;
        return RecognizeAndInsert(target);
    }

    /// <summary>
    /// 连续模式专用：把累积的这一段识别上屏，会话继续。
    /// 与 <see cref="EndSession"/> 的唯一区别是不释放目标窗口 —— 释放了，后面每一段都无处可打。
    /// </summary>
    public VoiceInputResult RecognizeSegment() => RecognizeAndInsert(_capturedTarget);

    private VoiceInputResult RecognizeAndInsert(CommonPhraseTarget? target)
    {
        string text;
        try
        {
            text = _recognize();
        }
        catch (Exception ex)
        {
            AppLogger.Error("语音识别调用失败", ex, "LocalVoiceInput");
            LastRecognizedText = string.Empty;
            return new VoiceInputResult(string.Empty, VoiceInputOutcome.NoSpeech, false);
        }

        LastRecognizedText = text;

        if (string.IsNullOrWhiteSpace(text))
        {
            AppLogger.Info("语音识别结果为空，不执行注入", "LocalVoiceInput");
            return new VoiceInputResult(string.Empty, VoiceInputOutcome.NoSpeech, false);
        }

        AppLogger.Info($"语音识别完成，共 {text.Length} 字：{text}", "LocalVoiceInput");

        bool inserted;
        try
        {
            inserted = _inserter.InsertText(text, target);
        }
        catch (Exception ex)
        {
            AppLogger.Error($"文字注入失败（识别结果：{text}）", ex, "LocalVoiceInput");
            return new VoiceInputResult(text, VoiceInputOutcome.InsertFailed, false);
        }

        if (!inserted)
        {
            AppLogger.Warn($"文字注入未成功，可能是目标窗口已切换（识别结果：{text}）", "LocalVoiceInput");
            return new VoiceInputResult(text, VoiceInputOutcome.InsertFailed, false);
        }

        AppLogger.Info($"文字已注入目标窗口，共 {text.Length} 字", "LocalVoiceInput");

        if (!_sendEnterAfterInsert)
        {
            AppLogger.Info("按配置只上屏，不发送回车", "LocalVoiceInput");
            return new VoiceInputResult(text, VoiceInputOutcome.Inserted, false);
        }

        try
        {
            _sendEnter();
            AppLogger.Info("已发送回车", "LocalVoiceInput");
            return new VoiceInputResult(text, VoiceInputOutcome.Inserted, true);
        }
        catch (Exception ex)
        {
            // 文字已经上屏，回车失败不影响主流程，但必须让用户知道。
            AppLogger.Error("发送回车失败（文字已上屏）", ex, "LocalVoiceInput");
            return new VoiceInputResult(text, VoiceInputOutcome.Inserted, false);
        }
    }
}
