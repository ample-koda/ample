import { assembleDrums, assembleDrumsFloat, drumHits, hitAudio } from './drum-core.mjs';
import { renderKitChannels } from './drum-kits.mjs';
import { kitOf } from './clientside-drums.mjs';

self.onmessage = ({ data }) => {
  try {
    // the worker has its own module state: the beats of the bar come in the message
    const { params, seed, sampleRate, firstBar, bars, activeBars, beatsPerBar = 4, folders = [], context = {}, floatAll = false } = data;
    const kit = kitOf(params);
    if (kit !== 'legacy') {
      const folderSets = new Map(folders.map((d) => [d.folder, d]));
      const channels = renderKitChannels({ kit, params, seed, sampleRate, firstBar, bars, activeBars, beatsPerBar, folderSets, context, float: floatAll === true });
      const audio = channels.map((c) => (floatAll === true ? c : hitAudio(c)));   // ample 3: the kit gives floats already
      self.postMessage({ channels: audio.map((c) => c.buffer), warnings: channels.warnings }, audio.map((c) => c.buffer));
      return;
    }
    const plan = drumHits({ params, sampleRate, firstBar, bars, activeBars, beatsPerBar, placement: context.placement ?? null });
    const channel = floatAll === true ? assembleDrumsFloat(plan, seed) : hitAudio(assembleDrums(plan, seed));
    self.postMessage({ channels: [channel.buffer] }, [channel.buffer]);
  } catch (error) { self.postMessage({ error: error.message || 'The built-in drum preview failed.' }); }
};
