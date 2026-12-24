// A short MIDI message read for the Studio: notes, the sustain pedal, the other controllers, the pitch wheel and a program change. Pure, no Web MIDI.
// The twin of MidiDecoder (src/Ample.Serendipity/MidiLive/MidiDecoder.cs); both are held to spec-tests/twins/midi-message.json.

/**
 * What the bytes `[status, data1, data2]` say, or null when the Studio has no use for it or it is on another channel.
 * `kind` is 'on', 'off', 'sustain' (value 127 or 0), 'control', 'bend' (value 0 to 16383) or 'program' (number 0 to 127, value 0); `channel` is 1 to 16.
 * `wanted` is the channel that is listened to: 0 for all, 1 to 16 for one.
 */
export function readMidi([status, first = 0, second = 0], wanted = 0) {
  if (!(status >= 0x80 && status < 0xf0)) return null;   // data bytes and system messages
  const channel = (status & 0x0f) + 1, kind = status & 0xf0, number = first & 0x7f, value = second & 0x7f;
  if (wanted >= 1 && wanted <= 16 && channel !== wanted) return null;
  if (kind === 0x90 && value > 0) return { kind: 'on', number, value, channel };
  if (kind === 0x90 || kind === 0x80) return { kind: 'off', number, value: 0, channel };
  if (kind === 0xb0 && number === 64) return { kind: 'sustain', number, value: value >= 64 ? 127 : 0, channel };
  if (kind === 0xb0) return { kind: 'control', number, value, channel };
  if (kind === 0xc0) return { kind: 'program', number, value: 0, channel };
  return kind === 0xe0 ? { kind: 'bend', number: 0, value: (value << 7) | number, channel } : null;
}

/**
 * Every message the bytes `[status, data1, data2]` can hold, or null for a data byte, system exclusive and the system messages nothing uses.
 * `kind` is 'on', 'off' (value: the release velocity, 0 for a note on with velocity 0), 'pressure' (one key), 'channel-pressure', 'control' (the pedal too,
 * with its own value), 'program', 'bend' (0 to 16383, 8192 is the middle), 'clock', 'start', 'continue', 'stop' or 'position' (sixteenth notes).
 * `channel` is 1 to 16, and 0 for a message of the whole port.
 */
export function readLive([status, first = 0, second = 0]) {
  if (!(status >= 0x80 && status <= 0xff)) return null;
  const a = first & 0x7f, b = second & 0x7f;
  if (status >= 0xf0) {
    if (status === 0xf2) return { kind: 'position', number: 0, value: (b << 7) | a, channel: 0 };
    const kind = { 0xf8: 'clock', 0xfa: 'start', 0xfb: 'continue', 0xfc: 'stop' }[status];
    return kind ? { kind, number: 0, value: 0, channel: 0 } : null;
  }
  const channel = (status & 0x0f) + 1;
  switch (status & 0xf0) {
    case 0x90: return { kind: b > 0 ? 'on' : 'off', number: a, value: b, channel };
    case 0x80: return { kind: 'off', number: a, value: b, channel };
    case 0xa0: return { kind: 'pressure', number: a, value: b, channel };
    case 0xb0: return { kind: 'control', number: a, value: b, channel };
    case 0xc0: return { kind: 'program', number: 0, value: a, channel };
    case 0xd0: return { kind: 'channel-pressure', number: 0, value: a, channel };
    default: return { kind: 'bend', number: 0, value: (b << 7) | a, channel };
  }
}
