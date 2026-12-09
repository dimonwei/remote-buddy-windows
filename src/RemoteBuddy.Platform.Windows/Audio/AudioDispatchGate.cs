// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace RemoteBuddy.Platform.Windows.Audio;

/// <summary>
/// 音频代次闸门。
///
/// 本地识别模式下不再有任何声卡播放环节，本类只剩一个职责：
/// 用「代次」防止上一段语音的残留音频串进下一段。代次机制是并发正确性的基础。
///
/// 这里的实现只保留代次与放行语义，不碰任何音频设备。
/// </summary>
public sealed class AudioDispatchGate : IDisposable
{
    private readonly object _lock = new();
    private long _generation;
    private bool _dispatchAllowed = true;
    private volatile bool _disposed;

    /// <summary>当前代次。每次开麦自增，旧代次的写入一律被拒。</summary>
    internal long Generation => Volatile.Read(ref _generation);

    public bool IsActive
    {
        get
        {
            lock (_lock)
            {
                return !_disposed && _dispatchAllowed;
            }
        }
    }

    /// <summary>开麦。总是成功——本地识别不依赖任何外部设备就绪。</summary>
    public bool Start(bool waitForShortcut = false)
    {
        lock (_lock)
        {
            if (_disposed) return false;
            Interlocked.Increment(ref _generation);
            _dispatchAllowed = !waitForShortcut;
            return true;
        }
    }

    /// <summary>放行指定代次的音频。代次不符说明这段音频已过期，直接丢弃。</summary>
    internal void AllowDispatch(long generation)
    {
        lock (_lock)
        {
            if (_disposed || generation != Generation) return;
            _dispatchAllowed = true;
        }
    }

    /// <summary>
    /// 接收一段音频。本地识别模式下没有播放缓冲，
    /// 只做代次校验：过期音频返回 false，让上层丢弃。
    /// </summary>
    internal bool TryWriteSamples(long generation, ReadOnlySpan<short> samples)
    {
        lock (_lock)
        {
            return !_disposed && generation == Generation;
        }
    }

    /// <summary>收尾排空。本地识别没有播放缓冲，无需等待，立即返回。</summary>
    internal Task DrainAsync(long generation, int maxTimeoutMs = 450, CancellationToken ct = default)
    {
        return Task.CompletedTask;
    }

    /// <summary>停止并作废当前代次。</summary>
    public void Stop()
    {
        lock (_lock)
        {
            Interlocked.Increment(ref _generation);
            _dispatchAllowed = false;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        lock (_lock)
        {
            Interlocked.Increment(ref _generation);
        }
    }
}
