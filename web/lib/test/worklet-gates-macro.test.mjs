// The garbage gate of the live macro block (macro-worklet.mjs, Plaits, #2744): once warm, four held notes play with no young collection and less than
// BOUND bytes of heap growth in a second, in each of the 24 engines, with the knobs left alone and in a drone with three voices and the envelopes on.
// A young collection on the audio thread is a click. All engines in one process, one after another, as a page plays its blocks in one worklet scope
// (#2774). What it plays is the catalogue of worklet-gate-specs.mjs, which the tight gate plays too; node --test runs each file alone, so the globals
// of worklet-gate.mjs are its own.
import { gateTests } from './worklet-gate-specs.mjs';

gateTests(['macro']);
