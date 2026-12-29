// The messages of a Novation Launchkey MK4 (M25, LK8): bytes out, events in. Pure: no Web MIDI, no state.
// Every number comes from the "Launchkey MK4 Programmer's Reference Guide", version 2.0; the page is behind it (p8).
// The twin of LaunchkeyProtocol (src/Ample.Serendipity/MidiLive/LaunchkeyProtocol.cs); both are held to spec-tests/twins/launchkey.json.

import { drumLook } from './drum-looks.mjs';

export const PADS = 16, KNOBS = 8;
/** The buttons (p9). The figures of the Mini give the two encoder bank buttons two numbers (55 and 56 decimal, 33h and 34h hexadecimal): both are taken. */
export const BUTTONS = { shift: 63, scene: 104, func: 105, up: 106, down: 107, play: 115, stop: 116, record: 117 };
// while Shift is held a Launchkey Mini 37 sends 102 and 103 for the two buttons left of the pads (heard from a device)
const BUTTON_OF = new Map([...Object.entries(BUTTONS).map(([name, cc]) => [cc, name]), [51, 'bankUp'], [52, 'bankDown'], [55, 'bankUp'], [56, 'bankDown'],
  [102, 'up'], [103, 'down']]);
/** The modes of the pads and of the encoders that a profile uses (p10, p11). */
export const PAD_MODE = { drum: 1, daw: 2 };
const OWN_DRUM = 15;   // what a Launchkey Mini 37 MK4 says for the Drum mode while it sends the pads to this port (heard on the device, 2026-12-24); the guide has 1
export const KNOB_MODE = { mixer: 1, plugin: 2, sends: 4, transport: 5 };
/** The targets of the display (p17). */
export const SCREEN = { still: 0x20, moment: 0x21, knob: (index) => 0x15 + index };

const clamp = (value, low, high) => Math.max(low, Math.min(high, Math.round(Number(value) || 0)));
const byte = (value) => clamp(value, 0, 127);
const LIGHT = { still: 0, flash: 1, pulse: 2 };   // channel 1, 2 and 3 (p14)
// the pads from the top left to the bottom right: their notes in DAW mode (p11) and in Drum mode (p12)
const DAW_PADS = [96, 97, 98, 99, 100, 101, 102, 103, 112, 113, 114, 115, 116, 117, 118, 119];
const DRUM_PADS = [40, 41, 42, 43, 48, 49, 50, 51, 36, 37, 38, 39, 44, 45, 46, 47];
const at = (list, index) => list[clamp(index, 0, PADS - 1)];
const sysex = (mini, ...data) => [0xf0, 0x00, 0x20, 0x29, 0x02, mini ? 0x13 : 0x14, ...data, 0xf7];   // p5

// The scales as the device lists them (user guide of the Mini 37, version 3, p34), with the names of the language. The guides print no numbers: they are the places in that list
const DEVICE_SCALES = ['major', 'minor', 'dorian', 'mixolydian', 'lydian', 'phrygian', 'locrian', 'whole-tone', 'diminished-hw', 'diminished-wh', 'blues', 'pentatonic-minor',
  'pentatonic-major', 'harmonic-minor', null, null, null, 'melodic-minor'];
/** The number of a scale on the device, or null for one that it does not have. */
export const scaleNumber = (id) => { const number = DEVICE_SCALES.indexOf(id); return number < 0 ? null : number; };

/** The messages to the device, each a list of bytes. `mini` chooses the header of the system exclusive ones. */
export const send = {
  daw: (on) => [0x9f, 0x0c, on ? 0x7f : 0x00],   // p8
  drums: (on) => [0xb6, 0x54, on ? 0x01 : 0x00],   // the Drum mode comes to the DAW port (p12)
  setPadMode: (mode) => [0xb6, 0x1d, byte(mode)],   // as the person does with Shift and a pad (p10)
  askPadMode: () => [0xb7, 0x1d, 0x00],   // a query is the same message on channel 8 (p21)
  askKnobMode: () => [0xb7, 0x1e, 0x00],
  scaleRoot: (root) => [0xb6, 0x3d, clamp(root, 0, 11)],   // the scale of the keys (feature controls, p21); it does not turn the scale on
  scaleType: (number) => [0xb6, 0x3e, byte(number)],
  pad: (index, colour, light = 'still') => [0x90 + LIGHT[light], at(DAW_PADS, index), byte(colour)],
  drumPad: (index, colour, light = 'still') => [0x99 + LIGHT[light], at(DRUM_PADS, index), byte(colour)],
  button: (name, brightness) => [0xb3, BUTTONS[name], byte(brightness)],   // a light of one colour: a controller on channel 4 (p14)
  knob: (index, value) => [0xbf, 21 + clamp(index, 0, KNOBS - 1), byte(value)],   // the encoder picks the position up (p12)
  padRgb: (mini, index, r, g, b) => sysex(mini, 0x01, 0x43, at(DAW_PADS, index), byte(r), byte(g), byte(b)),   // p16
  /** The arrangement of a display: 1 is two lines, 2 is three, 4 is the one the device begins with (p18); itself: whether it comes up when the control moves (bit 6) or is touched (bit 5). */
  layout: (mini, target, arrangement, itself = true) => sysex(mini, 0x04, target, (itself ? 0x60 : 0) | clamp(arrangement, 1, 30)),
  show: (mini, target) => sysex(mini, 0x04, target, 0x7f),
  hide: (mini, target) => sysex(mini, 0x04, target, 0x00),
  text: (mini, target, field, text) => sysex(mini, 0x06, target, clamp(field, 0, 8), ...cleanText(text)),   // p19
};

/** The pixels of the display (p20). */
export const SCREEN_WIDTH = 128, SCREEN_HEIGHT = 64;
/**
 * A picture for a display (p20): 64 rows of 19 bytes, 7 pixels in a byte with the leftmost in the highest bit, so the last 5 bits of a row are unused. The guide prints 7Fh as the last
 * byte. Every other system exclusive message in it ends in F7h, and a browser takes no other end, so F7h is sent: not proven on a device yet. canvas: a PixelCanvas of 128 by 64.
 */
export function bitmap(mini, target, canvas) {
  if (canvas.width !== SCREEN_WIDTH || canvas.height !== SCREEN_HEIGHT) throw new RangeError('The display is 128 by 64 pixels.');
  const data = [];
  for (let y = 0; y < SCREEN_HEIGHT; y++) {
    for (let x = 0; x < SCREEN_WIDTH; x += 7) {
      let bits = 0;
      for (let i = 0; i < 7; i++) bits = (bits << 1) | (x + i < SCREEN_WIDTH ? canvas.cells[y * SCREEN_WIDTH + x + i] : 0);
      data.push(bits);
    }
  }
  return sysex(mini, 0x09, target === SCREEN.moment ? SCREEN.moment : SCREEN.still, ...data);
}
/** Whether a message is the answer to a picture: the device takes the next one (p20). Its last byte is printed as 7Fh without an F7h; both are taken. */
export function isBitmapAnswer(message) {
  const bytes = [...message], bare = bytes.at(-1) === 0xf7 ? bytes.slice(0, -1) : bytes;
  if (bare.length !== 7 && bare.length !== 8) return false;
  const ours = [0xf0, 0x00, 0x20, 0x29, 0x02].every((byte, i) => bare[i] === byte) && (bare[5] === 0x13 || bare[5] === 0x14) && bare[6] === 0x09;
  return ours && (bare.length === 7 || bare[7] === 0x7f);   // the guide prints a 7Fh, a Launchkey Mini 37 sends none
}

/** The most characters of one text (the guide gives no limit). */
export const MOST_TEXT = 32;
const OWN = { '□': 0x1b, '■': 0x1c, '♭': 0x1d, '♥': 0x1e, '❤': 0x1e };   // p19
const ALIKE = {
  '♯': '#', '–': '-', '—': '-', [String.fromCharCode(0x2212)]: '-', '·': '-', '•': '-', '’': '\'', '‘': '\'', '“': '"', '”': '"', '…': '...', '×': 'x', '±': '+/-', 'µ': 'u', 'μ': 'u',
  'ø': 'o', 'Ø': 'O', 'æ': 'ae', 'Æ': 'AE', 'œ': 'oe', 'Œ': 'OE', 'ß': 'ss', 'ł': 'l', 'Ł': 'L', 'đ': 'd', 'Đ': 'D', '\t': ' ', '\u00a0': ' ', '\ufe0f': '',
};
/** A text as the display knows it: ASCII 20h to 7Eh and four signs (p19). Accents are left out, any other character becomes "?". */
export function cleanText(text) {
  const out = [];
  for (const sign of String(text ?? '').normalize('NFD')) {
    const code = sign.codePointAt(0);
    if (code >= 0x300 && code <= 0x36f) continue;   // the accent of the letter before it
    if (OWN[sign]) out.push(OWN[sign]);
    else if (code >= 0x20 && code <= 0x7e) out.push(code);
    else out.push(...[...(ALIKE[sign] ?? '?')].map((c) => c.charCodeAt(0)));
    if (out.length >= MOST_TEXT) break;
  }
  return out.slice(0, MOST_TEXT);
}

/**
 * What a message of the DAW port says, or null. The message is as readLive (midi-message.mjs) gives it: { kind: 'on' | 'off' | 'pressure' | 'control', channel, number, value }.
 * { type: 'pad' | 'drum' | 'press' | 'drumPress', index, value } (value 0: let go), { type: 'knob', index, value } (0 to 127),
 * { type: 'turn', index, value } (steps, clockwise is positive), { type: 'button', name, value: 1 | 0 }, { type: 'padMode' | 'knobMode', value }.
 */
export function readLaunchkey({ kind, channel, number, value }) {
  const note = kind === 'on' || kind === 'off', velocity = kind === 'on' ? value : 0;
  if (note || kind === 'pressure') {
    // Drum mode: the guide writes "channel 10" and "9Ah" (which is channel 11) in one sentence (p12): both are taken
    const drums = channel === 10 || channel === 11, index = (drums ? DRUM_PADS : DAW_PADS).indexOf(number);
    if (index < 0 || !(drums || channel === 1)) return null;
    if (note) return { type: drums ? 'drum' : 'pad', index, value: velocity };
    return { type: drums ? 'drumPress' : 'press', index, value };
  }
  if (kind !== 'control') return null;
  if (channel === 7 && number === 0x1d) return { type: 'padMode', value: value === OWN_DRUM ? PAD_MODE.drum : value };
  if (channel === 7 && number === 0x1e) return { type: 'knobMode', value };
  if (channel === 16 && number >= 21 && number <= 28) return { type: 'knob', index: number - 21, value };
  if (channel === 16 && number >= 85 && number <= 92) return { type: 'turn', index: number - 85, value: value - 64 };   // 64 is no movement (p13)
  // the buttons are "Control Change events" without a channel (p8); on channel 16 they are in the other mode (p6), Shift is a feature control of channel 7 (p22)
  const name = BUTTON_OF.get(number);
  return name && (channel === 16 || channel === 1 || (channel === 7 && name === 'shift')) ? { type: 'button', name, value: value > 0 ? 1 : 0 } : null;
}

/** The note of a pad in Drum mode (p12). */
export const drumNote = (index) => at(DRUM_PADS, index);

/**
 * The part of a port name: { role: 'keyboard' | 'control', mini, device } or null when it is no Launchkey MK4.
 * Windows names the second port MIDIIN2 (...) and MIDIOUT2 (...); other systems write DAW in it.
 */
export function launchkeyPort(name) {
  const text = String(name ?? '');
  return /launchkey/i.test(text) && /\bmk4\b/i.test(text) ? portPart(text) : null;
}
/** What a port name says, whatever the device is called: for a port the person gave a profile to. */
export function portPart(text) {
  const control = /^MIDI(IN|OUT)2\b/i.test(text) || /\bDAW\b/i.test(text);
  const inner = /^MIDI(?:IN|OUT)\d+\s*\((.*?)\)?$/i.exec(text)?.[1] ?? text;
  const device = inner.replace(/[()]|\b(MIDI|DAW)\b/gi, ' ').replace(/\b(in|out)\b/gi, ' ').replace(/\s+/g, ' ').trim();
  return { role: control ? 'control' : 'keyboard', mini: /\bmini\b/i.test(text), device };
}

// The palette as the guide draws it (p15). The drawing is lightened: its darkest is 61h, so a colour is brought to the same scale before it is compared.
// long-lines-ok: a table, sixteen colours a row
const PALETTE = ('616161 B3B3B3 DDDDDD FFFFFF FFB3B3 FF6161 DD6161 B36161 FFF3D5 FFB361 DD8C61 B37661 FFEEA1 FFFF61 DDDD61 B3B361 '
  + 'DDFFA1 C2FF61 A1DD61 81B361 C2FFB3 61FF61 61DD61 61B361 C2FFC2 61FF8C 61DD76 61B36B C2FFCC 61FFCC 61DDA1 61B381 '
  + 'C2FFF3 61FFE9 61DDC2 61B396 C2F3FF 61EEFF 61C7DD 61A1B3 C2DDFF 61C7FF 61A1DD 6181B3 A18CFF 6161FF 6161DD 6161B3 '
  + 'CCB3FF A161FF 8161DD 7661B3 FFB3FF FF61FF DD61DD B361B3 FFB3D5 FF61C2 DD61A1 B3618C FF7661 E9B361 DDC261 A1A161 '
  + '61B361 61B38C 618CD5 6161FF 61B3B3 8C61F3 CCB3C2 8C7681 FF6161 F3FFA1 EEFC61 CCFF61 76DD61 61FFCC 61E9FF 61A1FF '
  + '8C61FF CC61FC EE8CDD A17661 FFA161 DDF961 D5FF8C 61FF61 B3FFA1 CCFCD5 B3FFF6 CCE4FF A1C2F6 D5C2F9 F98CFF FF61CC '
  + 'FFC261 F3EE61 E4FF61 DDCC61 B3A161 61BA76 76C28C 8181A1 818CCC CCAA81 DD6161 F9B3A1 F9BA76 FFF38C E9F9A1 D5EE76 '
  + '8181A1 F9F9D5 DDFCE4 E9E9FF E4D5FF B3B3B3 D5D5D5 F9FFFF E96161 AA6161 81F661 61B361 F3EE61 B3A161 EEC261 C27661').split(' ').map((c) => Number.parseInt(c, 16));

/** The palette number that looks most like a colour (0xRRGGBB); never 0, which is off. */
export function nearestColour(rgb) {
  const scale = (shift) => 0x61 + Math.floor((((rgb >> shift) & 0xff) * 158) / 255), want = [scale(16), scale(8), scale(0)];
  let best = 1, least = Infinity;
  for (let i = 1; i < 128; i++) {
    const r = want[0] - (PALETTE[i] >> 16), g = want[1] - ((PALETTE[i] >> 8) & 0xff), b = want[2] - (PALETTE[i] & 0xff);
    const far = 2 * r * r + 4 * g * g + 3 * b * b;
    if (far < least) { least = far; best = i; }
  }
  return best;
}

/** The colour of a pad in Drum mode, by the drum it plays: bright while it is hit, the same colour two steps darker otherwise (p15). */
export const drumColour = (drum, hit) => drumLook(drum)[hit ? 'lit' : 'dim'];
