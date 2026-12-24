import { readLive, readMidi } from '../../midi-message.mjs';

export default { read: ({ bytes, channel }) => readMidi(bytes, channel), live: ({ bytes }) => readLive(bytes) };
