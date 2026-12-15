// The tight inlining gate (worklet-gates-tight.mjs) of the effects and the rooms.
import { tightGates } from './worklet-gates-tight.mjs';

await tightGates('effects', 'rooms');
