using Ample.Tracker.Playing;

namespace Ample.Tracker;

public static partial class TrackerTimeline
{
    public static partial IReadOnlyList<TrackerRowTime> Rows(TrackerPlan plan, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return RowWalk.All(plan.Score ?? new Score(plan.Module, plan.Options, TrackerLimits.Default), plan, token);
    }
}
