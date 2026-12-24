// The freeze ladder of a block and the words around its seeds: pure rules, no DOM.
// The twin of src/Ample.Serendipity/FreezeLadder.cs; both are held to spec-tests/twins/freeze-ladder.json.

/** The levels, from nothing frozen to a stored take: `[level, label, meaning]`. */
export const FREEZE = [
  ['free', 'Free', 'Nothing is frozen: every build can come out differently.'],
  ['seeds', 'Seeds', 'Both seeds are fixed: the same take comes back only if the words, settings, tool and computer stay exactly the same.'],
  ['plan', 'Melody (plan)', 'The melody codes and the seeds are stored: the song keeps its melody and structure. You can re-sing it, restyle it or tweak the words at your own risk.'],
  ['take', 'Take', 'The rendered audio is stored (baked): final. Nothing changes until you unbake it.'],
];

const SEED_LABELS = { lm_seed: 'Melody seed (lm_seed)', seed: 'Performance seed' };
const MAX_SEED = 18446744073709551615n;
const OUTCOMES = {
  free: 'free', ignored: 'ignored', 'changes-the-result': 'changes the result', 'breaks-reproduction': 'breaks reproduction',
};

/** How a block is frozen now; `flags` and `freeze` as the document view has them. */
export function freezeLevel(flags, freeze) {
  if ((flags || []).includes('bake')) return 'take';
  return freeze === 'plan' || freeze === 'seeds' ? freeze : 'free';
}

/** The edits that freeze a block at a level: a baked block is let go first; a level it has already is no edit for a take. */
export function freezeOps(block, flags, level) {
  const baked = (flags || []).includes('bake');
  if (level === 'take') return baked ? [] : [{ type: 'addFlag', block, flag: 'bake' }];
  return [...(baked ? [{ type: 'removeFlag', block, flag: 'bake' }] : []), { type: 'setFreeze', block, level }];
}

/** The name of a seed as a person reads it. */
export const seedLabel = (name) => (Object.hasOwn(SEED_LABELS, name) ? SEED_LABELS[name] : name);

/** The words for what an edit does at this level. */
export const outcomeLabel = (outcome) => (Object.hasOwn(OUTCOMES, outcome) ? OUTCOMES[outcome] : outcome);

/** What happens to the seeds at this freeze level (shown when unlocking and after a change). */
export function seedWarnText(level) {
  if (level === 'take') return 'A baked take is stored, so the seeds are ignored until you unbake it.';
  if (level === 'plan') {
    return 'The melody is frozen: a new melody seed has no effect until you unfreeze; a new performance seed re-sings the same melody.';
  }
  return 'The current take can no longer be reproduced from the new seed. It stays in the take bank and in the seed history; baking it keeps it for good.';
}

/** A typed seed as its digits (an unsigned 64-bit whole number), or null. */
export function parseSeed(typed) {
  const text = String(typed ?? '').trim();
  if (!/^\d{1,20}$/.test(text)) return null;
  const value = BigInt(text);
  return value > MAX_SEED ? null : value.toString();
}
