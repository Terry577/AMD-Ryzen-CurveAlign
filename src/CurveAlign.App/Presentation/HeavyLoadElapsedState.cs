// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;

namespace CurveAlign.App.Presentation;

internal sealed class HeavyLoadElapsedState
{
    private readonly Func<long> _getTimestamp;
    private readonly Func<long, long, TimeSpan> _getElapsed;
    private long? _steadyStartedTimestamp;

    internal HeavyLoadElapsedState(
        Func<long>? getTimestamp = null,
        Func<long, long, TimeSpan>? getElapsed = null)
    {
        _getTimestamp = getTimestamp ?? Stopwatch.GetTimestamp;
        _getElapsed = getElapsed ?? Stopwatch.GetElapsedTime;
    }

    internal TimeSpan Elapsed { get; private set; }

    internal bool IsTiming => _steadyStartedTimestamp is not null;

    internal void BeginStart()
    {
        _steadyStartedTimestamp = null;
        Elapsed = TimeSpan.Zero;
    }

    internal void EnterSteady()
    {
        _steadyStartedTimestamp ??= _getTimestamp();
    }

    internal void VerifiedApplication()
    {
        if (_steadyStartedTimestamp is null)
            return;
        Elapsed = TimeSpan.Zero;
        _steadyStartedTimestamp = _getTimestamp();
    }

    internal void Update()
    {
        if (_steadyStartedTimestamp is { } started)
            Elapsed = _getElapsed(started, _getTimestamp());
    }

    internal void Stop()
    {
        Update();
        _steadyStartedTimestamp = null;
    }
}
