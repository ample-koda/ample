// AMPLE Tracker in JavaScript: the public surface of the core, the twin of the public types of src/Ample.Tracker. Everything here works without a page:
// no files, no network, no clock and no audio node. Values (cells, enums, options) come from the files in model/ and playing/options.mjs.
import { TempoMeterMap, meterEntry, tempoEntry } from './foundations/tempo-meter-map.mjs';
import { DualLoopCursor, loopSpec } from './foundations/dual-loop-cursor.mjs';
import { OplPatches, oplPatch, oplPatchesGet, oplPatchesParse, oplPatchesToHex, oplPatchesWith } from './foundations/opl-patch.mjs';
import { Opl3Chip, OplVoice } from './foundations/opl3-chip.mjs';
import { ScalaScale, TuningTable } from './foundations/tuning-table.mjs';
import { voiceLifecycleOnDuplicate, voiceLifecycleOnNewNote, voiceLifecycleSteal } from './foundations/voice-lifecycle.mjs';
import { ModelLimits, TrackerLimitsK, trackerLimits } from './model/limits.mjs';
import { moduleFactsContentHash } from './model/module.mjs';
import { TrackerOutsideSamples } from './playing/outside-samples.mjs';
import { trackerDependenciesPlugins, trackerDependenciesSamples, trackerDependenciesWithSample } from './playing/dependencies.mjs';
import { trackerTimelineRows } from './playing/plan.mjs';
import { pluginStatesOf, pluginStatesWith } from './playing/plugin-states.mjs';
import { samenessUntil } from './playing/sameness.mjs';

export { trackerFormats } from './formats/facade.mjs';
export { trackerText, trackerImport, cellCodec, trackerEffects } from './text/facade.mjs';
export { trackerEdit } from './edit/facade.mjs';
export { trackerNotes } from './notes/facade.mjs';
export { TrackerPlayer } from './playing/player.mjs';

// The sha-256 of everything that is played or kept (ContentHash of a module in C#). It is no promise: the core has its own sha-256.
export { moduleFactsContentHash as contentHash };

export const trackerTimeline = Object.freeze({
  // The rows of a plan with their frames.
  rows: (plan, signal = null) => trackerTimelineRows(plan, signal),
  // Until which frame two versions of a song are the same; a number past every frame when nothing differs.
  sameUntil: samenessUntil,
});

export const trackerDependencies = Object.freeze({
  // The samples that the module keeps outside itself: { sample, path, safeName }.
  samples: trackerDependenciesSamples,
  // The plugins that it asks for.
  plugins: trackerDependenciesPlugins,
  // The module with the WAV file of an outside sample in it: (module, sample, a Uint8Array or { wav, sha256 }).
  withSample: trackerDependenciesWithSample,
  // The same for all outside samples of a module, under one limit: { module, put(sample, name, bytes) }.
  outside: (module, most) => new TrackerOutsideSamples(module, most),
});

export const trackerPluginState = Object.freeze({
  // { bytes, why }: the state as a backend takes it, or null and the reason.
  toHostState: pluginStatesOf,
  withHostState: pluginStatesWith,
});

export const limits = Object.freeze({
  of: trackerLimits, default: TrackerLimitsK.Default, server: TrackerLimitsK.Server, model: ModelLimits,
});

export const foundations = Object.freeze({
  TempoMeterMap, tempoEntry, meterEntry, DualLoopCursor, loopSpec, TuningTable, ScalaScale, Opl3Chip, OplVoice, OplPatches, oplPatch,
  oplPatchesGet, oplPatchesParse, oplPatchesToHex, oplPatchesWith, voiceLifecycleOnNewNote, voiceLifecycleOnDuplicate, voiceLifecycleSteal,
});
