// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace RemoteBuddy.Core.Models;

// Input edges and scheduled callbacks are delivered on the same thread.
public sealed class RemoteButtonGestures
{
    private const int DoubleClickMilliseconds = 300;
    private const int LongPressMilliseconds = 550;
    private const int RepeatStartMilliseconds = 350;
    private const int RepeatIntervalMilliseconds = 100;
    private const int MaximumRepeatMilliseconds = 60_000;

    private readonly Func<int, Action, Action> _schedule;
    private readonly Action<RemoteButton, ConfiguredButtonAction> _execute;

    public RemoteButtonGestures(Func<int, Action, Action> schedule, Action<ConfiguredButtonAction> execute)
        : this(schedule, (_, a) => execute(a)) { }

    public RemoteButtonGestures(Func<int, Action, Action> schedule, Action<RemoteButton, ConfiguredButtonAction> execute)
    {
        _schedule = schedule;
        _execute = execute;
    }

    private sealed class Press(ButtonMapping mapping, Func<bool>? stillForeground, string? applicationScope)
    {
        public RemoteButton Button => mapping.Button;
        public ConfiguredButtonAction SingleClick { get; } = mapping.GetEffectiveAction(ButtonTrigger.SingleClick);
        public ConfiguredButtonAction LongPress { get; } = mapping.GetEffectiveAction(ButtonTrigger.LongPress);
        public ConfiguredButtonAction DoubleClick { get; } = mapping.GetEffectiveAction(ButtonTrigger.DoubleClick);
        public bool IsDown { get; set; } = true;
        public bool IsSecondPress { get; set; }
        public bool FiredOnPress { get; set; }
        public Action? CancelTimer { get; set; }
        public bool CanDispatch => stillForeground?.Invoke() != false;
        public string? ApplicationScope { get; } = applicationScope;
        public bool Repeats =>
            LongPress.Action == ButtonAction.RepeatSingleClick &&
            ButtonActionCatalog.CanRepeatOnHold(SingleClick.Action);
        public bool HasLongPress => LongPress.Action is not (ButtonAction.Disabled or ButtonAction.RepeatSingleClick);
        public bool HasDoubleClick => DoubleClick.Action is not (ButtonAction.Disabled or ButtonAction.RepeatSingleClick);

        public void StopTimer()
        {
            CancelTimer?.Invoke();
            CancelTimer = null;
        }
    }

    private readonly Dictionary<RemoteButton, Press> _presses = new();

    public void HandleDown(ButtonMapping mapping, Func<bool>? stillForeground = null, string? applicationScope = null)
    {
        var single = mapping.GetEffectiveAction(ButtonTrigger.SingleClick);
        if (single.Action == ButtonAction.DirectPassthrough)
        {
            return;
        }

        var button = mapping.Button;
        if (_presses.TryGetValue(button, out var pending) && !pending.IsDown &&
            (!string.Equals(pending.ApplicationScope, applicationScope, StringComparison.OrdinalIgnoreCase) || !pending.CanDispatch))
            CancelButton(button);

        if (_presses.TryGetValue(button, out var press))
        {
            if (press.IsDown) return;
            press.StopTimer();
            press.IsDown = true;
            press.IsSecondPress = true;
        }
        else
        {
            press = new Press(mapping, stillForeground, applicationScope);
            _presses.Add(button, press);
            if (!press.HasDoubleClick && !press.HasLongPress)
            {
                press.FiredOnPress = true;
                Fire(press, press.SingleClick);
            }
        }

        if (press.Repeats)
        {
            Schedule(press, RepeatStartMilliseconds, () => Repeat(press, RepeatStartMilliseconds));
        }
        else if (press.HasLongPress)
        {
            Schedule(press, LongPressMilliseconds, () =>
            {
                press.FiredOnPress = true;
                Fire(press, press.LongPress);
            });
        }
    }

    public void HandleUp(RemoteButton button)
    {
        if (!_presses.TryGetValue(button, out var press) || !press.IsDown) return;

        press.IsDown = false;
        press.StopTimer();
        if (!press.FiredOnPress && !press.IsSecondPress && press.HasDoubleClick)
        {
            Schedule(press, DoubleClickMilliseconds, () =>
            {
                _presses.Remove(button);
                Fire(press, press.SingleClick);
            });
            return;
        }

        _presses.Remove(button);
        if (!press.FiredOnPress)
        {
            Fire(press, press.IsSecondPress ? press.DoubleClick : press.SingleClick);
        }
    }

    public void CancelButton(RemoteButton button)
    {
        if (_presses.Remove(button, out var press)) press.StopTimer();
    }

    public void Reset()
    {
        foreach (var press in _presses.Values) press.StopTimer();
        _presses.Clear();
    }

    private void Repeat(Press press, int elapsed)
    {
        if (!press.IsDown || !press.CanDispatch || !_presses.TryGetValue(press.Button, out var current) || !ReferenceEquals(current, press))
            return;

        press.FiredOnPress = true;
        Fire(press, press.SingleClick);
        int next = elapsed + RepeatIntervalMilliseconds;
        if (next <= MaximumRepeatMilliseconds &&
            press.IsDown &&
            _presses.TryGetValue(press.Button, out current) &&
            ReferenceEquals(current, press))
        {
            Schedule(press, RepeatIntervalMilliseconds, () => Repeat(press, next));
        }
    }

    private void Schedule(Press press, int delay, Action callback)
    {
        bool cancelled = false;
        Action? innerCancel = null;
        innerCancel = _schedule(delay, () =>
        {
            if (cancelled) return;
            press.CancelTimer = null;
            callback();
        });
        press.CancelTimer = () =>
        {
            cancelled = true;
            innerCancel?.Invoke();
        };
    }

    private void Fire(Press press, ConfiguredButtonAction assignment)
    {
        if (assignment.Action != ButtonAction.Disabled && press.CanDispatch) _execute(press.Button, assignment);
    }
}
