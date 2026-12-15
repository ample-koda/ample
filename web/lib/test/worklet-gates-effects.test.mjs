// The garbage gate of the live effect worklets (#2744): once warm, each plays a second of a tone through its block with no young collection and less than
// BOUND bytes of heap growth, under exact and platform maths where the block has a math word, and again with an input that nothing feeds. A young
// collection on the audio thread is a click. What it plays is the catalogue of worklet-gate-specs.mjs, which the tight gate plays too. Its own process
// (node --test runs each file alone), so the globals of worklet-gate.mjs are its own.
import { gateTests, unconnectedTest } from './worklet-gate-specs.mjs';

gateTests(['effects']);
unconnectedTest('effects');
