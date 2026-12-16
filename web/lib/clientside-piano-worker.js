import { renderPianoNotes } from './piano-core.mjs';
import { messageMath } from './sample-math.mjs';
import { setFloatAll } from './float-all.mjs';

// The piano render of the build preview (a worker): the notes are played by the PianoVoice of piano-core.mjs, the class the live AudioWorklet runs.
self.onmessage = ({ data }) => {
  try {
    const { notes, sampleRate, firstBar, bars, samplesPerBar } = data;
    setFloatAll(data.floatAll === true);
    const output = renderPianoNotes(notes, sampleRate, firstBar, bars, samplesPerBar, messageMath(data.exact));   // the block's maths (#2515)
    self.postMessage({ channel: output.buffer }, [output.buffer]);
  } catch (error) { self.postMessage({ error: error.message || 'Local piano rendering failed.' }); }
};
