// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using RemoteBuddy.Core.Diagnostics;

namespace RemoteBuddy.App.Services;

internal enum ActionFeedbackKind
{
    Success,
    Status,
    Failure
}

internal sealed record ActionFeedbackEvent(
    ActionFeedbackKind Kind,
    string ActionId,
    string ActionName,
    string? Message = null,
    string? RecoveryActionText = null,
    Action? RecoveryAction = null);

internal sealed record ActionFeedbackPresentation(
    Guid Id,
    ActionFeedbackKind Kind,
    string ActionId,
    string Title,
    string? Message,
    int Count,
    TimeSpan Duration,
    string? RecoveryActionText = null,
    Action? RecoveryAction = null);

/// <summary>
/// Coordinates action execution HUD presentations: visibility gates, repeat/multi-action
/// merging, failure priority over successes, hover pause/resume, and recovery actions.
/// </summary>
internal sealed class ActionFeedbackCenter
{
    public static readonly TimeSpan DefaultSuccessDuration = TimeSpan.FromSeconds(1.3);
    public static readonly TimeSpan DefaultStatusDuration = TimeSpan.FromSeconds(3.5);
    public static readonly TimeSpan DefaultFailureDuration = TimeSpan.FromSeconds(8);
    public static readonly TimeSpan DefaultMergeWindow = TimeSpan.FromSeconds(2);

    private sealed record LastPresented(
        ActionFeedbackKind Kind,
        string ActionId,
        string ActionName,
        string? Message,
        bool MultipleActions,
        int Count,
        DateTimeOffset At);

    private readonly object _sync = new();
    private readonly Func<bool> _hideAllFeedback;
    private readonly Func<bool> _hideSuccessFeedback;
    private readonly Func<DateTimeOffset> _now;
    private readonly TimeSpan _successDuration;
    private readonly TimeSpan _statusDuration;
    private readonly TimeSpan _failureDuration;
    private readonly TimeSpan _mergeWindow;
    private readonly Action<string> _log;

    private ActionFeedbackPresentation? _current;
    private LastPresented? _lastPresented;
    private DateTimeOffset? _expiresAt;
    private bool _isHovering;
    private TimeSpan? _remainingOnHover;

    public event Action<ActionFeedbackPresentation?>? PresentationChanged;

    public ActionFeedbackPresentation? CurrentPresentation
    {
        get
        {
            lock (_sync)
            {
                return _current;
            }
        }
    }

    public ActionFeedbackCenter(
        Func<bool>? hideAllFeedback = null,
        Func<bool>? hideSuccessFeedback = null,
        Func<DateTimeOffset>? now = null,
        TimeSpan? successDuration = null,
        TimeSpan? statusDuration = null,
        TimeSpan? failureDuration = null,
        TimeSpan? mergeWindow = null,
        Action<string>? log = null)
    {
        _hideAllFeedback = hideAllFeedback ?? (() => false);
        _hideSuccessFeedback = hideSuccessFeedback ?? (() => false);
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _successDuration = successDuration ?? DefaultSuccessDuration;
        _statusDuration = statusDuration ?? DefaultStatusDuration;
        _failureDuration = failureDuration ?? DefaultFailureDuration;
        _mergeWindow = mergeWindow ?? DefaultMergeWindow;
        _log = log ?? (line => AppLogger.Info(line, nameof(ActionFeedbackCenter)));
    }

    public ActionFeedbackPresentation? RecordSuccess(string actionId, string actionName) =>
        Record(new ActionFeedbackEvent(ActionFeedbackKind.Success, actionId, actionName));

    public ActionFeedbackPresentation? RecordStatus(string actionId, string actionName, string message) =>
        Record(new ActionFeedbackEvent(ActionFeedbackKind.Status, actionId, actionName, message));

    public ActionFeedbackPresentation? RecordFailure(
        string actionId,
        string actionName,
        string reason,
        string? recoveryActionText = null,
        Action? recoveryAction = null) =>
        Record(new ActionFeedbackEvent(ActionFeedbackKind.Failure, actionId, actionName, reason, recoveryActionText, recoveryAction));

    public ActionFeedbackPresentation? Record(ActionFeedbackEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);

        DateTimeOffset timestamp = _now();
        bool hideAll = _hideAllFeedback();
        bool hideSuccess = _hideSuccessFeedback();

        ActionFeedbackPresentation? presented = null;
        bool shouldNotify = false;
        int count = 0;
        string state;

        lock (_sync)
        {
            if (!_isHovering && _current != null && _expiresAt.HasValue && timestamp >= _expiresAt.Value)
            {
                _current = null;
                _expiresAt = null;
            }

            if (hideAll)
            {
                state = "disabled_all";
            }
            else if (evt.Kind == ActionFeedbackKind.Success && hideSuccess)
            {
                state = "disabled_success";
            }
            else if (evt.Kind == ActionFeedbackKind.Success && _current?.Kind == ActionFeedbackKind.Failure)
            {
                state = "suppressed_by_failure";
            }
            else
            {
                switch (evt.Kind)
                {
                    case ActionFeedbackKind.Success:
                    {
                        var (mergedCount, multipleActions) = MergeSuccessLocked(evt, timestamp);
                        count = mergedCount;
                        string title = multipleActions
                            ? $"已执行 {count} 个动作"
                            : count > 1
                                ? $"已执行「{evt.ActionName}」×{count}"
                                : $"已执行「{evt.ActionName}」";
                        presented = new ActionFeedbackPresentation(
                            Guid.NewGuid(),
                            ActionFeedbackKind.Success,
                            evt.ActionId,
                            title,
                            null,
                            count,
                            _successDuration);
                        InstallLocked(presented, timestamp);
                        _lastPresented = new LastPresented(
                            ActionFeedbackKind.Success,
                            evt.ActionId,
                            evt.ActionName,
                            null,
                            multipleActions,
                            count,
                            timestamp);
                        state = count > 1 ? "merged" : "shown";
                        shouldNotify = true;
                        break;
                    }

                    case ActionFeedbackKind.Status:
                    {
                        count = 1;
                        presented = new ActionFeedbackPresentation(
                            Guid.NewGuid(),
                            ActionFeedbackKind.Status,
                            evt.ActionId,
                            evt.ActionName,
                            evt.Message,
                            1,
                            _statusDuration);
                        InstallLocked(presented, timestamp);
                        _lastPresented = new LastPresented(
                            ActionFeedbackKind.Status,
                            evt.ActionId,
                            evt.ActionName,
                            evt.Message,
                            false,
                            1,
                            timestamp);
                        state = "shown";
                        shouldNotify = true;
                        break;
                    }

                    case ActionFeedbackKind.Failure:
                    {
                        count = MergeFailureLocked(evt, timestamp);
                        string baseTitle = $"「{evt.ActionName}」未执行";
                        string title = count > 1 ? $"{baseTitle} ×{count}" : baseTitle;
                        presented = new ActionFeedbackPresentation(
                            Guid.NewGuid(),
                            ActionFeedbackKind.Failure,
                            evt.ActionId,
                            title,
                            evt.Message,
                            count,
                            _failureDuration,
                            evt.RecoveryActionText,
                            evt.RecoveryAction);
                        InstallLocked(presented, timestamp);
                        _lastPresented = new LastPresented(
                            ActionFeedbackKind.Failure,
                            evt.ActionId,
                            evt.ActionName,
                            evt.Message,
                            false,
                            count,
                            timestamp);
                        state = count > 1 ? "merged" : "shown";
                        shouldNotify = true;
                        break;
                    }

                    default:
                        state = "ignored";
                        break;
                }
            }
        }

        // Privacy: never log ActionName or Message content.
        _log($"ACTION FEEDBACK action_id={evt.ActionId} kind={evt.Kind} count={count} presentation={state}");

        if (shouldNotify)
        {
            PresentationChanged?.Invoke(presented);
        }

        return presented;
    }

    public TimeSpan? SetHovering(bool hovering)
    {
        bool shouldDismiss = false;
        TimeSpan? resumedRemaining = null;
        DateTimeOffset timestamp = _now();

        lock (_sync)
        {
            if (_current?.Kind != ActionFeedbackKind.Failure || hovering == _isHovering)
            {
                return null;
            }

            if (hovering)
            {
                _isHovering = true;
                if (_expiresAt.HasValue)
                {
                    TimeSpan remaining = _expiresAt.Value - timestamp;
                    _remainingOnHover = remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
                }
                _expiresAt = null;
                return null;
            }

            _isHovering = false;
            TimeSpan toResume = _remainingOnHover ?? _failureDuration;
            _remainingOnHover = null;
            if (toResume <= TimeSpan.FromMilliseconds(10))
            {
                ClearCurrentLocked();
                shouldDismiss = true;
                resumedRemaining = TimeSpan.Zero;
            }
            else
            {
                _expiresAt = timestamp + toResume;
                resumedRemaining = toResume;
                // Hover pauses the failure card's lifetime, so the merge window must
                // not elapse while the card is held on screen. Restart it at resume.
                if (_lastPresented is { Kind: ActionFeedbackKind.Failure } last)
                    _lastPresented = last with { At = timestamp };
            }
        }

        if (shouldDismiss)
        {
            PresentationChanged?.Invoke(null);
        }

        return resumedRemaining;
    }

    public void Dismiss()
    {
        bool hadPresentation;
        lock (_sync)
        {
            hadPresentation = _current != null;
            ClearCurrentLocked();
        }

        if (hadPresentation)
        {
            PresentationChanged?.Invoke(null);
        }
    }

    public void DismissIfSuccess()
    {
        bool dismissed = false;
        lock (_sync)
        {
            if (_current?.Kind == ActionFeedbackKind.Success)
            {
                ClearCurrentLocked();
                dismissed = true;
            }
        }

        if (dismissed)
        {
            PresentationChanged?.Invoke(null);
        }
    }

    public void TriggerRecoveryAction()
    {
        Action? recovery;
        bool hadPresentation;
        lock (_sync)
        {
            recovery = _current?.RecoveryAction;
            hadPresentation = _current != null;
            ClearCurrentLocked();
        }

        if (hadPresentation)
        {
            PresentationChanged?.Invoke(null);
        }

        recovery?.Invoke();
    }

    private (int Count, bool MultipleActions) MergeSuccessLocked(ActionFeedbackEvent evt, DateTimeOffset timestamp)
    {
        TimeSpan window = _mergeWindow <= _successDuration ? _mergeWindow : _successDuration;
        if (_lastPresented is not { Kind: ActionFeedbackKind.Success } last ||
            (timestamp - last.At) > window)
        {
            return (1, false);
        }

        bool sameAction = string.Equals(last.ActionId, evt.ActionId, StringComparison.Ordinal) &&
                          string.Equals(last.ActionName, evt.ActionName, StringComparison.Ordinal);
        return (last.Count + 1, last.MultipleActions || !sameAction);
    }

    private int MergeFailureLocked(ActionFeedbackEvent evt, DateTimeOffset timestamp)
    {
        if (_lastPresented is not { Kind: ActionFeedbackKind.Failure } last ||
            (timestamp - last.At) > _mergeWindow ||
            !string.Equals(last.ActionId, evt.ActionId, StringComparison.Ordinal) ||
            !string.Equals(last.ActionName, evt.ActionName, StringComparison.Ordinal) ||
            !string.Equals(last.Message, evt.Message, StringComparison.Ordinal))
        {
            return 1;
        }

        return last.Count + 1;
    }

    private void InstallLocked(ActionFeedbackPresentation presentation, DateTimeOffset timestamp)
    {
        _current = presentation;
        if (_isHovering && presentation.Kind == ActionFeedbackKind.Failure)
        {
            _expiresAt = null;
            _remainingOnHover = presentation.Duration;
        }
        else
        {
            _isHovering = false;
            _remainingOnHover = null;
            _expiresAt = timestamp + presentation.Duration;
        }
    }

    private void ClearCurrentLocked()
    {
        _current = null;
        _expiresAt = null;
        _isHovering = false;
        _remainingOnHover = null;
        // A dismissed card starts fresh: do not merge the next event into it.
        _lastPresented = null;
    }
}

internal static class ActionFeedback
{
    public static event Action<ActionFeedbackEvent>? Reported;

    public static void ReportFailure(
        string action,
        string reason,
        string? actionId = null,
        string? recoveryActionText = null,
        Action? recoveryAction = null) =>
        Reported?.Invoke(new ActionFeedbackEvent(
            ActionFeedbackKind.Failure,
            string.IsNullOrWhiteSpace(actionId) ? action : actionId,
            action,
            reason,
            recoveryActionText,
            recoveryAction));

    public static void ReportStatus(string action, string message, string? actionId = null) =>
        Reported?.Invoke(new ActionFeedbackEvent(
            ActionFeedbackKind.Status,
            string.IsNullOrWhiteSpace(actionId) ? action : actionId,
            action,
            message));

    public static void ReportSuccess(string actionId, string actionName) =>
        Reported?.Invoke(new ActionFeedbackEvent(
            ActionFeedbackKind.Success,
            actionId,
            actionName));
}
