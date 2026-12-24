// What a control of a MIDI device is called (M25): "Knob 1" as it is printed on a Launchkey, else its address ("CC 74 ch 2"). A key is "1:21" (channel and controller) or "n:10:36" (channel
// and note). Pure. The Studio has the same names in MidiDevice.ControlNameOf and KnobLearnState.Label.
import { ccLabel } from './midi-learn-model.mjs';
import { readLaunchkey } from './launchkey.mjs';

const BUTTONS = { play: 'Play', stop: 'Stop', record: 'Record', up: 'Up', down: 'Down', scene: 'Scene', func: 'Function', bankUp: 'Bank up', bankDown: 'Bank down', shift: 'Shift' };
/** The name that is printed on the device, or null; isLaunchkey: whether the device has that profile. */
function printed(key, isLaunchkey) {
  if (!isLaunchkey) return null;
  const [first, second, third] = String(key).split(':'), isNote = first === 'n';
  const event = readLaunchkey({ kind: isNote ? 'on' : 'control', channel: Number(isNote ? second : first), number: Number(isNote ? third : second), value: 1 });
  // the protocol counts the pads from the top left, the device and AMPLE from the bottom left
  if (event?.type === 'drum') return `Pad ${event.index < 8 ? event.index + 9 : event.index - 7}`;
  if (event?.type === 'knob' || event?.type === 'turn') return `Knob ${event.index + 1}`;
  return event?.type === 'button' ? BUTTONS[event.name] ?? null : null;
}
/** The short name: "Knob 1", "Pad 5", "CC 74 ch 2" or "note E2". */
export const controlName = (key, isLaunchkey = false) => printed(key, isLaunchkey) ?? ccLabel(key);
/** The name with its address and its device: "Knob 1 (CC 21 ch 16), Launchkey Mini MK4 37". */
export function controlLabel(key, isLaunchkey = false, device = '') {
  const own = printed(key, isLaunchkey);
  return `${own ? `${own} (${ccLabel(key)})` : ccLabel(key)}${device ? `, ${device}` : ''}`;
}
