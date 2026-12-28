// An import-audio block and an ambience block in a song with later tempos or meters, on the clock of the song. Both place a recording of the project on the frames of the song:
// the block is made from the bar where it starts (ImportAudio.cs, ExtraAmbience.cs: `offset = -BarStart(startBar)` on the clock of the block, which starts at
// that bar, so the file begins at the block, over all its bars), and what counts beats (the offset
// "2 beats", the crossfade) counts them at the first bar of the block (RenderRequest.BaseBar and BaseBeats). Node-safe: the audio is given decoded, at the rate of the song.
import { placeImportedPorts, importedPort } from './clientside-import-audio.mjs';
import { processAmbienceBuffer } from './clientside-ambience.mjs';

/** Whether the block plays on the clock: a file, one placement (the block's own clock starts at its bar: the file starts there). */
export function fileSourcePlays(node) {
  const file = String(node?.params?.file ?? '').replace(/^"|"$/g, '').trim();
  return Boolean(file) && (node.parts ?? []).length === 1 && !node.hasSections;
}

/** The sound of an import-audio block: port `audio`, `body` or `region`. `clock` is the clock of the whole song, `origin` the bar where the block starts, `bars` its bars. */
export function importOnClock(audio, params, clock, bars, rate, port = 'audio', origin = 1, startFrames = 0) {
  const frames = clock.barStart(origin + bars) - clock.barStart(origin), base = clock.barStart(origin + 1) - clock.barStart(origin);
  const placed = placeImportedPorts(audio, params, base, bars, null, 1, rate, clock.beatsInBar(origin), { startFrames, frames });
  return importedPort(placed, port);
}

/** The sound of an ambience block. */
export function ambienceOnClock(audio, params, seed, clock, bars, rate, origin = 1, startFrames = 0) {
  const frames = clock.barStart(origin + bars) - clock.barStart(origin);
  return { sampleRate: rate, channels: processAmbienceBuffer(audio.channels, params, seed, rate, frames, -startFrames) };
}
