import * as model from '../../launchkey.mjs';
import { choiceFor, profilePort, recognised } from '../../launchkey-profiles.mjs';
import { drumLook } from '../../drum-looks.mjs';
import { PixelCanvas } from '../../pixel-canvas.mjs';

export default {
  send: ({ what, args }) => model.send[what](...args),
  text: ({ text }) => model.cleanText(text),
  read: (message) => model.readLaunchkey(message),
  port: ({ name }) => model.launchkeyPort(name),
  colour: ({ rgb }) => model.nearestColour(rgb),
  drumColour: ({ note, hit }) => model.drumColour(note, hit),
  drumLook: ({ drum }) => { const { lit, dim, ...look } = drumLook(drum); return look; },
  drumNote: ({ index }) => model.drumNote(index),
  // a picture with a few pixels lit: its length, its ends and the bytes of the picture that are not 0
  bitmap({ mini, target, lit }) {
    const canvas = new PixelCanvas(128, 64);
    for (const [x, y] of lit) canvas.set(x, y);
    const message = model.bitmap(mini, target, canvas);
    return { length: message.length, head: message.slice(0, 8), end: message.at(-1), bytes: message.slice(0, -1).map((byte, i) => [i, byte]).filter(([i, byte]) => i >= 8 && byte) };
  },
  answer: ({ bytes }) => model.isBitmapAnswer(bytes),
  profile({ chosen, port }) {
    const part = profilePort(chosen, port);
    return { choice: choiceFor(chosen, port), name: recognised(port), ...(part ? { role: part.role, mini: part.mini } : {}) };
  },
};
