// The own sounds and the colours of the pads (pad-sounds.mjs), twin of PadSoundEdits, PadSoundFile and PadLooks.
import { PAD_COLOURS, cleanColours, folderOf, freePitch, isOwnOnly, isPlayed, olderKey, padLook, padSounds, plainName, soundName } from '../../pad-sounds.mjs';

const kit = ({ map = '', kit: name }) => ({ id: 'beat', tpl: 'drums', params: { map: `"${map}"`, ...(name ? { kit: name } : {}) } });
const rgb = (colour) => parseInt(colour.slice(1), 16);
export default {
  sounds: (a) => padSounds(kit(a)).map((one) => [one.pitch, one.folder, one.sample]),
  free: ({ used, given }) => freePitch(kit({ map: used.map((pitch) => `note-${pitch}:samples/a/b`).join(';') }), given),
  ownonly: (a) => isOwnOnly(kit(a)),
  older: ({ key }) => olderKey(key),
  played: ({ pattern, pitch }) => isPlayed({ id: 'beat', tpl: 'drums', params: { pattern } }, pitch),
  name: (a) => soundName(kit(a), a.pitch),
  plain: ({ text }) => plainName(text, 'sound'),
  folder: ({ block }) => folderOf(block),
  look: (a) => { const look = padLook(kit(a), a.drum, a.colour ?? null); return [look.cell, look.name, rgb(look.colour), look.lit, look.dim]; },
  colours: () => PAD_COLOURS.map(([id, name, colour, lit, dim]) => [id, name, rgb(colour), lit, dim]),
  clean: ({ saved }) => cleanColours(saved),
};
