// The twin of src/Ample.Tracker/Contract/TrackerPlan.cs,
// src/Ample.Tracker/Playing/TrackerPlan.Parts.cs,
// src/Ample.Tracker/Playing/TrackerTimeline.cs: the same names, the same order of work, the same bits.
import { TrackerLimitsK } from '../model/limits.mjs';
import { rowWalkAll } from './row-walk.mjs';
import { Score } from './score.mjs';

// How a song ends.
export const TrackerEnd = Object.freeze({
  // The order list ends.
  Finished: 0,
  // It jumps back to a place it has played.
  LoopsBack: 1,
  // An effect stops it.
  StopEffect: 2,
  // It was cut at a limit.
  LimitReached: 3,
});

// Where a state can be saved.
export const TrackerCheckpoints = Object.freeze({
  // At every frame.
  Anywhere: 0,
  // Nowhere: a plugin gives no state, so a seek plays from the start.
  FromStart: 1,
});

// What a plan needs and can do.
export function trackerCapabilities(checkpoints, exact, mostVoices, voiceLimitHit, usesOpl, usesPaula, usesBuiltInPlugins,
  usesHostPlugins, latencyFrames) {
  return { checkpoints, exact, mostVoices, voiceLimitHit, usesOpl, usesPaula, usesBuiltInPlugins, usesHostPlugins, latencyFrames };
}

// A module, how it is played, and what a walk through it gave: lengths, end, loop. Immutable; shared by any number of players.
export function trackerPlan(module, options, lengthFrames, songFrames, loopStartFrame, end, issues, capabilities, init = {}) {
  return {
    module, options, lengthFrames, songFrames, loopStartFrame, end, issues, capabilities,
    // The module and the options as the engine reads them, or null in a plan that a person made.
    score: null,
    // The frames where the song starts again.
    passes: [],
    // The first frames of all ticks, as far as they were kept.
    ticks: Int32Array.of(),
    ...init,
  };
}

// A place in the song. Channels, instruments and samples count from 1, the rest from 0.
export function trackerPosition(frame, sequence, order, pattern, row, tick, pass, speed, tempoTenThousandths) {
  return { frame, sequence, order, pattern, row, tick, pass, speed, tempoTenThousandths };
}

// The start of one played row.
export function trackerRowTime(frame, order, pattern, row, pass, speed, tempoTenThousandths) {
  return { frame, order, pattern, row, pass, speed, tempoTenThousandths };
}

export function trackerTimelineRows(plan, token) {
  return rowWalkAll(plan.score ?? new Score(plan.module, plan.options, TrackerLimitsK.Default), plan, token);
}
