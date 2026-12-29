import { parseScale } from '../../scales.mjs';
import { createLaunchkeySurface } from '../../launchkey-surface.mjs';

// a Studio and a transport that write down what is asked; a parameter keeps its value until a step "song" changes it
function story({ text, studio: song, transport: start, steps }) {
  let log = [], clock = 0;
  const say = (line) => log.push(line), step127 = (norm) => Math.floor(norm * 127 + 0.5);
  const knobs = Object.fromEntries(['plugin', 'mixer', 'sends'].map((page) => [page, song[page].map(([key, title, name, norm, words, steps]) => ({ key, title, name, norm, text: words, steps }))]));
  const set = song.clips && {
    lanes: song.clips.lanes.map(([name, clips]) => ({ name, clips: clips.map(([id, colour, state]) => ({ id, colour, state })) })),
    scenes: song.clips.scenes.map(([id, name, state]) => ({ id, name, state })),
  };
  const levels = structuredClone(song.volumes ?? {});   // { keys: [name, db, low, high], studio }
  let open = song.closed !== true, take = song.take ?? null, scale = song.scale;   // take: { bars, playing } of the review
  const studio = {
    block: () => song.block, beatsPerBar: () => song.beatsPerBar, knobs: (page) => knobs[page], clips: () => (open && set) || null,
    scale: () => parseScale(scale),
    take: () => take, toggleTake() { say('take'); if (!take.bars) return false; take = { ...take, playing: !take.playing }; return true; },
    turn(key, norm, final) { say(`${final ? 'write' : 'turn'} ${key} ${step127(norm)}`); return String(step127(norm)); },
    launch: (lane, clip) => say(`launch ${lane} ${clip}`), scene: (id) => say(`scene ${id}`), stopClips: () => say('stop clips'),
    playsOwn: () => song.own ?? null, swapSound() { say('swap'); song.own = !song.own; return song.own ? 'Violin' : 'bass'; },
    chooseBlock(by) { say(`choose ${by}`); return song.block ? `${song.block}${by}` : null; },
    moveLoop(edge, by) { say(`loop ${edge} ${by}`); return song.loop ?? null; }, setTempo: (bpm) => say(`tempo ${bpm}`),
    volume: (keys) => { const one = levels[keys ? 'keys' : 'studio']; return one ? { name: one[0], db: one[1], low: one[2], high: one[3] } : null; },
    setVolume(keys, db) { levels[keys ? 'keys' : 'studio'][1] = db; say(`volume ${keys ? 'keys' : 'studio'} ${db}`); },
    given: (i) => song.given?.includes(i) === true,
    mapped: (i) => { const [title, name, norm, words] = song.mapped?.[i] ?? []; return title ? { key: name, title, name, norm, text: words } : null; },
    lookOf: (note) => song.looks?.[note] ?? null,
    drumOf: (note) => song.drums?.[note] ?? note,
    zoom(steps) { say(`zoom ${steps}`); return steps > 0 ? 'In' : 'Out'; },
    sections: () => (song.sections ?? []).map(([name, beat]) => ({ name, beat })),
  };
  const now = { ...start };
  const transport = {
    playing: () => now.playing, recording: () => now.recording, tempo: () => now.tempo, position: () => now.position,
    play() { now.playing = true; say('play'); }, stop() { now.playing = false; say('stop'); },
    record() { now.recording = !now.recording; say('record'); }, seek: (beats) => say(`seek ${beats}`),
  };
  const send = (bytes) => say(bytes.map((b) => b.toString(16).padStart(2, '0')).join(''));
  const surface = createLaunchkeySurface({ send, now: () => clock, mini: true, display: text ? 'text' : 'off', studio, transport });
  return steps.map(([what, ...a]) => {
    log = [];
    if (what === 'at') [clock] = a;
    else if (what === 'perform') [open] = a;
    else if (what === 'take') [take] = a;
    else if (what === 'scale') [scale] = a;
    else if (what === 'song') Object.values(knobs).flat().find((knob) => knob.key === a[0]).norm = a[1];
    else if (what === 'do') surface.handle({ type: a[0], value: a[2], ...(typeof a[1] === 'string' ? { name: a[1] } : { index: a[1] }) });
    else surface[what](...a);
    return log;
  });
}

export default { story };
