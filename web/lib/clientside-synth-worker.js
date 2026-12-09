import { renderSynthNotes } from './synth-core.mjs';

// The synth render of the build preview (a worker): the notes are played by the integer voice of synth-one.mjs, the server's SynthVoice, as the live AudioWorklet does.
self.onmessage = ({ data }) => {
  try {
    const { notes, params, sampleRate: rate, firstBar, bars, samplesPerBar, beatsPerBar } = data;
    const [left, right] = renderSynthNotes(notes, params, rate, firstBar, bars, samplesPerBar, beatsPerBar);
    self.postMessage({ channels: [left.buffer, right.buffer] }, [left.buffer, right.buffer]);
  } catch (error) { self.postMessage({ error: error.message || 'Local synth rendering failed.' }); }
};
