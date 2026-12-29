// The row "Mixer track" in Properties (issues 5 and 17): the strip of the mixer a sound lands on: the first 16, the others that are used, the next free one, or none. The edit is route.track (docs/song-edits.md); the Studio
// has the same row in PropertiesPanel.Track.cs. @ample:route
import { el, toast } from './ui.js';
import { S, flat, songEdits } from './store.js';
import { goesToMaster, isSound, trackOf } from '../lib/route-targets.mjs';
import { kindOf } from '../lib/playlist-model.mjs';
import { shownTracks } from '../lib/mixer-strips.mjs';
import { connectsNew, undoAction } from './new-sound.js';

/** The row for a block, or null: only for a sound of its own, and where new sounds are connected by themselves (sound.connect). */
export function mixerTrackRow(n, disabled) {
  if (!connectsNew() || S.moduleStack.length || !isSound(S.tpl[n.tpl])) return null;
  const { nodes, links } = flat(), graph = { nodes, links, isEffect: (tpl) => kindOf(tpl, S.tpl[tpl]) === 'chain' }, now = trackOf(graph, n.id);
  const straight = goesToMaster(graph, n.id);   // heard, but on no strip
  const taken = new Map(links.filter((l) => l.to === now?.mixer && !l.disabled).map((l) => [Number(/(\d+)$/.exec(l.inName ?? '')?.[1] ?? 1), l.from]));
  const title = now ? `The strip of ${now.mixer} this sound plays on. A strip that is taken changes places with it.`
    : straight ? 'This sound goes straight to the master: it is heard, and it has no strip in the mixer.' : 'This sound has no strip in the mixer.';
  const pick = el('select', { disabled, 'aria-label': 'Mixer track', title }, [
    el('option', { value: '', textContent: straight ? 'straight to the master' : 'not connected', selected: !now }),
    ...shownTracks(taken, now?.track).map((i) => el('option', { value: String(i),
      textContent: `${i + 1}${taken.has(i + 1) && now?.track !== i + 1 ? `: changes places with ${taken.get(i + 1)}` : ''}`, selected: now?.track === i + 1 })),
    el('option', { value: 'new', textContent: 'new: the first free one' }),
  ]);
  pick.onchange = async () => {
    const made = await songEdits([{ type: 'route.track', block: n.id, ...(pick.value === '' ? { off: true } : pick.value === 'new' ? {} : { to: Number(pick.value) }) }]);
    if (made?.summary) toast(made.summary, undoAction());
  };
  return el('div', { className: 'row mixer-track-row' }, [el('label', { textContent: 'Mixer track ' }), pick]);
}
