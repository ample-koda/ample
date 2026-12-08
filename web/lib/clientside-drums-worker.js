import { assembleDrums, drumHits, hitAudio } from './drum-core.mjs';
import { renderKitChannels } from './drum-kits.mjs';
import { kitOf } from './clientside-drums.mjs';

self.onmessage = ({ data }) => {
  try {
    // the worker has its own module state: the beats of the bar come in the message
    const { params, seed, sampleRate, firstBar, bars, activeBars, beatsPerBar = 4, folders = [], context = {} } = data;
    const kit = kitOf(params);
    if (kit !== 'legacy') {
      const folderSets = new Map(folders.map((d) => [d.folder, d]));
      const channels = renderKitChannels({ kit, params, seed, sampleRate, firstBar, bars, activeBars, beatsPerBar, folderSets, context });
      const audio = channels.map((c) => hitAudio(c));
      self.postMessage({ channels: audio.map((c) => c.buffer), warnings: channels.warnings }, audio.map((c) => c.buffer));
      return;
    }
    const channel = hitAudio(assembleDrums(drumHits({ params, sampleRate, firstBar, bars, activeBars, beatsPerBar }), seed));
    self.postMessage({ channels: [channel.buffer] }, [channel.buffer]);
  } catch (error) { self.postMessage({ error: error.message || 'The built-in drum preview failed.' }); }
};
