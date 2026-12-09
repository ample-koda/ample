import { renderSynth2Channels, renderSynth2Chains } from './clientside-synth2.mjs';

// The synth 2.0 render of the build preview off the main thread (#2018 review): a range with its pre-roll can take seconds, and a newer preview ends this one.
// With data.part it renders the voice chains of one part (renderSynth2InParts adds them up).
self.onmessage = ({ data }) => {
  try {
    if (data.part) {
      const { chains } = renderSynth2Chains(data);
      self.postMessage({ chains: chains.map((c) => ({ index: c.index, from: c.from, left: c.left.buffer, right: c.right.buffer })) }, chains.flatMap((c) => [c.left.buffer, c.right.buffer]));
      return;
    }
    const { left, right } = renderSynth2Channels(data);
    self.postMessage({ left: left.buffer, right: right.buffer }, [left.buffer, right.buffer]);
  } catch (error) { self.postMessage({ error: error.message || 'Local synth preview failed.' }); }
};
