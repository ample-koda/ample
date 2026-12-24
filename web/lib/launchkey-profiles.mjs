// Which device a port belongs to (M25, LK8): what its name says, or what the person chose for it. A choice for one port of a device counts for its other port too, so a port with a name nobody
// knows works. The twin of LaunchkeyProfiles (src/Ample.Serendipity/MidiLive/LaunchkeyProfiles.cs); both are held to spec-tests/twins/launchkey.json.
import { SCREEN_HEIGHT, SCREEN_WIDTH, launchkeyPort, portPart } from './launchkey.mjs';

/** The choices of a person, the default first: [id, name]. */
export const PROFILES = [['auto', 'Automatic'], ['launchkey-mk4', 'Launchkey MK4'], ['launchkey-mini-mk4', 'Launchkey Mini MK4'], ['plain', 'Plain keyboard']];
const known = (id) => (PROFILES.some(([one]) => one === id) ? id : 'auto');
export const profileName = (id) => PROFILES.find(([one]) => one === known(id))[1];
/** The displays that can be drawn for: those of the two models (both have the same one, p20), and a size that is of no device. */
export const SCREENS = [
  ...PROFILES.slice(1, 3).map(([id, name]) => ({ id, name, width: SCREEN_WIDTH, height: SCREEN_HEIGHT })), { id: 'generic-160x80', name: 'Generic 160 x 80', width: 160, height: 80 },
];
/** The model a name says. */
export function recognised(port) { const name = launchkeyPort(port); return profileName(!name ? 'plain' : name.mini ? 'launchkey-mini-mk4' : 'launchkey-mk4'); }

/** What the person chose for a port or for the other port of the same device. chosen: { name of a port: id }. */
export function choiceFor(chosen, port) {
  if (known(chosen[port]) !== 'auto') return chosen[port];
  const { device } = portPart(port);
  return (device && Object.entries(chosen).find(([other, id]) => known(id) !== 'auto' && portPart(other).device === device)?.[1]) || 'auto';
}
/** The part of a Launchkey that a port is ({ role, mini, device }), or null when it is none. */
export function profilePort(chosen, port) {
  const id = choiceFor(chosen, port);
  if (id === 'plain') return null;
  return id === 'auto' ? launchkeyPort(port) : { ...portPart(port), mini: id === 'launchkey-mini-mk4' };
}
/** The choices with another one for a port and its device. */
export function withChoice(chosen, port, id) {
  const { device } = portPart(port), kept = Object.entries(chosen).filter(([other]) => other !== port && portPart(other).device !== device);
  return Object.fromEntries([...kept, ...(known(id) === 'auto' ? [] : [[port, id]])].slice(-64));
}
