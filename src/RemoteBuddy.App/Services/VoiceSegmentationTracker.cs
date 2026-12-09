// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace RemoteBuddy.App.Services;

/// <summary>
/// 连续语音的停顿判定：看着电平时间序列，判断刚才那一段是不是说完了。
/// 用能量阈值而不是模型做 VAD —— 电平对「响/不响」说得很清楚，也不用等识别引擎。
/// </summary>
public sealed class VoiceSegmentationTracker
{
    /// <summary>低于这个电平算没声音。电平已归一化到 0..1。</summary>
    public const float DefaultSpeechThreshold = 0.05f;

    /// <summary>安静多久算说完。太短会切断换气，太长上屏滞后。</summary>
    public const double DefaultPauseMilliseconds = 700;

    /// <summary>一段至少持续多久才算真说话，用来滤掉按键杂音。</summary>
    public const double DefaultMinSpeechMilliseconds = 350;

    private readonly float _speechThreshold;
    private readonly long _pauseMs;
    private readonly long _minSpeechMs;

    private bool _speechStarted;
    private long _speechStartMs;
    private long _lastVoiceMs;

    public VoiceSegmentationTracker(
        float speechThreshold = DefaultSpeechThreshold,
        double pauseMilliseconds = DefaultPauseMilliseconds,
        double minSpeechMilliseconds = DefaultMinSpeechMilliseconds)
    {
        _speechThreshold = speechThreshold;
        _pauseMs = (long)pauseMilliseconds;
        _minSpeechMs = (long)minSpeechMilliseconds;
    }

    public bool IsSpeaking => _speechStarted;

    public void Reset()
    {
        _speechStarted = false;
        _speechStartMs = 0;
        _lastVoiceMs = 0;
    }

    /// <summary>喂一个电平采样。返回 true 表示这一段说完了，可以切出去识别。</summary>
    /// <param name="level">归一化电平，0..1。</param>
    /// <param name="tickMs">单调递增毫秒（Environment.TickCount64）。</param>
    public bool Observe(float level, long tickMs)
    {
        if (level >= _speechThreshold)
        {
            if (!_speechStarted)
            {
                _speechStarted = true;
                _speechStartMs = tickMs;
            }
            _lastVoiceMs = tickMs;
            return false;
        }

        if (!_speechStarted) return false;

        if (tickMs - _lastVoiceMs < _pauseMs) return false;

        bool longEnough = _lastVoiceMs - _speechStartMs >= _minSpeechMs;
        // 太短的一段不切段，但一定要复位，否则下一段永远等不到结束。
        Reset();
        return longEnough;
    }
}
