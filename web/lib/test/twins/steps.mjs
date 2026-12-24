import * as steps from '../../stepseq-model.js';
import { setBarBeats, barBeats, stepsPerBar } from '../../meter.mjs';

const CYCLES = { drum: steps.DRUM_CYCLE, velocity: steps.VELOCITY_CYCLE, strum: steps.STRUM_CYCLE };
const inMeter = (beats, run) => { const before = barBeats(); setBarBeats(beats); try { return run(); } finally { setBarBeats(before); } };
const voice = (v) => ({ mute: false, level: 0, pan: 0, swing: -1, tune: 0, ...v });
const shown = ({ name, steps: cells, length, mute, level, pan, swing, tune }) => ({ name, steps: cells, length, mute, level, pan, swing, tune });

export default {
  constants: () => ({ named: steps.NAMED, ...CYCLES }),
  stepsOfBlock: ({ text, beatsPerBar }) => inMeter(beatsPerBar, () => steps.stepsOfBlock(text)),
  stepsPerBar: ({ beatsPerBar }) => inMeter(beatsPerBar, () => stepsPerBar()),
  full: ({ steps: cells, width }) => steps.full(cells, width),
  drums: ({ text, width, version }) => {
    const { voices, named, error } = steps.parseDrums(text, width, version);
    return { voices: voices.map((v) => ({ ...shown(v), tokens: v.tokens })), named, error, written: error ? null : steps.formatDrums(voices, width, version) };
  },
  formatDrums: ({ voices, version }) => steps.formatDrums(voices.map(voice), 16, version),
  solo: ({ voices, index }) => steps.toggleSolo(voices.map(voice), index).map((v) => v.mute),
  cycleCell: ({ steps: cells, index, cycle, width }) => steps.cycleCell(cells, index, CYCLES[cycle], width),
  strum: ({ text, width }) => { const { bars, error } = steps.parseStrum(text, width); return { bars, error, written: steps.formatStrum(bars) }; },
  velocityOf: ({ cell }) => steps.velocityOf(cell),
  withVelocity: ({ steps: cells, index, level, width }) => steps.withVelocity(cells, index, level, width),
  withLength: ({ voice: v, length, width }) => shown(steps.withLength(voice(v), length, width)),
  nameOf: ({ text, width }) => steps.nameOf(steps.parseDrums(text, width).voices, width),
  missing: ({ names, files }) => steps.missingVoices(names.map((name) => ({ name })), files),
  map: ({ text }) => Object.fromEntries(steps.parseVoiceMap(text)),
  samplePath: ({ voice: name, map, kit }) => steps.voiceSamplePath(name, steps.parseVoiceMap(map), kit),
  choke: ({ text }) => Object.fromEntries(steps.parseChoke(text)),
  formatChoke: ({ rules }) => steps.formatChoke(new Map(Object.entries(rules))),
};
