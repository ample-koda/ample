// The values that a side panel shows, as the words that a person would type: field to text. The twin of src/Ample.Serendipity/Tracker/TrackerPanelValues.cs.
import { cellCodec } from '../tracker/text/facade.mjs';
import { PitchLaw } from '../tracker/model/profile.mjs';
import { panelOf } from './command-table.mjs';

const optional = (n) => (n === null || n === undefined ? '' : String(n));
const flag = (on) => (on ? 'true' : 'false');
const word = (place, name, at) => panelOf(place).fields.find((f) => f.name === name).words[at];
// tempos are kept in 1/10000 beats per minute
const tempo = (tenThousandths) => String(tenThousandths / 10000);
const color = (rgb) => (rgb === null || rgb === undefined ? '' : `#${rgb.toString(16).toUpperCase().padStart(6, '0')}`);

function songValues(m) {
  const p = m.profile, first = m.sequences[0] ?? null, w = (name, at) => word('song', name, at);
  return {
    title: m.title, artist: m.artist, tempo: tempo(first?.tempo ?? 1250000), speed: String(first?.speed ?? 6), volume: String(p.globalVolume),
    'sample-gain': String(p.samplePreAmp), 'synth-gain': String(p.synthPreAmp), separation: String(p.panSeparation), 'rows-per-beat': String(p.rowsPerBeat),
    'rows-per-measure': String(p.rowsPerMeasure), 'tempo-mode': w('tempo-mode', p.tempo), 'mix-levels': w('mix-levels', p.mix),
    resampling: w('resampling', p.resampling), swing: p.swing.join(','), 'pitch-wheel': String(p.pitchWheelDepth),
    'linear-slides': flag(p.pitch === PitchLaw.ItLinear || p.pitch === PitchLaw.Ft2Linear), 'amiga-limits': flag(p.amigaLimits),
    'pitch-law': w('pitch-law', p.pitch), ramp: w('ramp', p.ramp),
    'fast-volume-slides': flag(p.fastVolumeSlides), 'old-effects': flag(p.oldEffects), 'compatible-gxx': flag(p.compatibleGxx),
    'extended-filter': flag(p.extendedFilterRange), vblank: flag(p.vBlank), instruments: flag(p.instrumentMode), 'silent-notes': flag(p.playZeroVolume),
    stereo: flag(p.stereo),
  };
}

function instrumentValues(i) {
  const w = (name, at) => word('instrument', name, at);
  return {
    name: i.name, nna: w('nna', i.nna), dct: w('dct', i.dct), dca: w('dca', i.dca), fadeout: String(i.fadeout), volume: String(i.globalVolume),
    pan: optional(i.pan), cutoff: optional(i.cutoff), resonance: optional(i.resonance), filter: w('filter', i.filter),
    'random-volume': String(i.randomVolume), 'random-pan': String(i.randomPan), 'random-cutoff': String(i.randomCutoff),
    'random-resonance': String(i.randomResonance), 'pitch-pan': String(i.pitchPanSeparation), center: cellCodec.noteName(i.pitchPanCenter),
    ramp: String(i.volumeRamp), resampling: w('resampling', i.resampling), tuning: optional(i.tuning), 'lock-tempo': tempo(i.lockTempo),
    plugin: String(i.plugin), velocity: w('velocity', i.velocityStyle), 'plugin-volume': w('plugin-volume', i.volumeStyle),
    'midi-channel': String(i.midiChannel), 'midi-program': String(i.midiProgram), 'midi-bank': String(i.midiBank), 'midi-bend': String(i.pitchWheelDepth),
  };
}

const sampleValues = (s) => ({
  name: s.name, rate: String(s.c5Rate), transpose: String(s.relativeNote), finetune: String(s.finetune), volume: String(s.volume), global: String(s.globalVolume),
  pan: optional(s.pan), 'vibrato-speed': String(s.vibrato.speed), 'vibrato-depth': String(s.vibrato.depth), 'vibrato-sweep': String(s.vibrato.sweep),
  'vibrato-wave': word('sample', 'vibrato-wave', s.vibrato.wave), stored: word('sample', 'stored', s.source.storage),
});

// a tuning is set with the steps above its first note and the ratio of the group behind them, so it is shown that way: 1 in front can stay away
const ratiosOf = (t) => [...t.ratios, ...(t.groupRatio > 0 ? [t.groupRatio] : [])].map(String).join(' ');

/** The values of a thing; patterns and sequences count from 0, the rest from 1. Empty when there is no such thing. */
export function panelValues(module, place, number) {
  const at = { pattern: module.patterns, sequence: module.sequences }[place]?.[number]
    ?? { channel: module.channels, instrument: module.instruments, sample: module.samples, tuning: module.tunings }[place]?.[number - 1] ?? null;
  if (place === 'song') return songValues(module);
  if (place === 'plugin') {
    const g = module.plugins.find((p) => p.slot === number);
    return !g ? {} : {
      name: g.name, library: g.library, mix: String(g.mixMode), gain: String(g.gain), dry: String(Math.round(g.dryWet * 10000) / 10000), to: String(g.output),
      program: String(g.program),
    };
  }
  if (!at) return {};
  switch (place) {
    case 'channel': return {
      name: at.name, volume: String(at.volume), pan: String(at.pan), surround: flag(at.surround), muted: flag(at.muted), plugin: String(at.plugin),
      color: color(at.color),
    };
    case 'pattern': return {
      name: at.name, color: color(at.color), rowsPerBeat: String(at.rowsPerBeat), rowsPerMeasure: String(at.rowsPerMeasure), swing: at.swing.join(' '),
    };
    case 'sequence': return { name: at.name, tempo: tempo(at.tempo), speed: String(at.speed), restart: String(at.restart) };
    case 'instrument': return instrumentValues(at);
    case 'sample': return sampleValues(at);
    default: return { name: at.name, firstNote: String(at.firstNote), fineSteps: String(at.fineSteps), ratios: ratiosOf(at) };
  }
}
