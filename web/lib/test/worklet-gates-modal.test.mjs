// The garbage gate of the live modal block (modal-worklet.mjs, #2744): once warm, four held notes play with no young collection and less than BOUND
// bytes of heap growth in a second, in each model and each exciter. A young collection on the audio thread is a click. What it plays is the catalogue
// of worklet-gate-specs.mjs, which the tight gate plays too. Its own process (node --test runs each file alone), so the globals of worklet-gate.mjs
// are its own.
import { gateTests } from './worklet-gate-specs.mjs';

gateTests(['modal']);
