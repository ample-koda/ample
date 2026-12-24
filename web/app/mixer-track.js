// The row "Mixer track" in Properties (issues 5 and 17): the strip of the mixer a sound lands on, 1 to 16, the next free one, or none. The edit is route.track (docs/song-edits.md); the Studio
// has the same row in PropertiesPanel.Track.cs. @ample:route
import { el, toast } from './ui.js';
import { S, flat, songEdits } from './store.js';
import { isSound, trackOf } from '../lib/route-targets.mjs';
import { kindOf } from '../lib/playlist-model.mjs';
import { connectsNew, undoAction } from './new-sound.js';

/** The row for a block, or null: only for a sound of its own, and where new sounds are connected by themselves (sound.connect). */
export function mixerTrackRow(n, disabled) {
  if (!connectsNew() || S.moduleStack.length || !isSound(S.tpl[n.tpl])) return null;
  const { nodes, links } = flat(), now = trackOf({ nodes, links, isEffect: (tpl) => kindOf(tpl, S.tpl[tpl]) === 'chain' }, n.id);
  const taken = new Map(links.filter((l) => l.to === now?.mixer && !l.disabled).map((l) => [Number(/(\d+)$/.exec(l.inName ?? '')?.[1] ?? 1), l.from]));
  const pick = el('select', { disabled, 'aria-label': 'Mixer track', title: now
    ? `The strip of ${now.mixer} this sound plays on. A strip that is taken changes places with it.` : 'This sound has no strip in the mixer.' }, [
    el('option', { value: '', textContent: 'not connected', selected: !now }),
    ...Array.from({ length: 16 }, (_, i) => el('option', { value: String(i),
      textContent: `${i + 1}${taken.has(i + 1) && now?.track !== i + 1 ? `: changes places with ${taken.get(i + 1)}` : ''}`, selected: now?.track === i + 1 })),
    el('option', { value: 'new', textContent: 'new: the first free one' }),
  ]);
  pick.onchange = async () => {
    const made = await songEdits([{ type: 'route.track', block: n.id, ...(pick.value === '' ? { off: true } : pick.value === 'new' ? {} : { to: Number(pick.value) }) }]);
    if (made?.summary) toast(made.summary, undoAction());
  };
  return el('div', { className: 'row mixer-track-row' }, [el('label', { textContent: 'Mixer track ' }), pick]);
}
