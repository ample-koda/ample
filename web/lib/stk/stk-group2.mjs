// The models of group 2 of the physical block for the live twin: the JS of src/Ample.Audio/Engine/PhysicalModels.Group2.cs (the same options sent as the
// same STK controls, in the same order). An option left out or written auto sends nothing, so the voice is STK's own. @ample:physical
import { isAutomation } from '../automation-model.mjs';
import { numberOf, exactOf } from './stk-core.mjs';
import { FM_MODELS, FmVoices } from './stk-fm.mjs';
import { ModalBar, BandedWG, VoicForm, Mesh2D, Resonate } from './stk-modal.mjs';

/** The presets of modalbar (STK control 16: 0 to 8) and of bandedwg (0 to 3), by the word of the preset option. */
export const MODALBAR_PRESETS = ['marimba', 'vibraphone', 'agogo', 'wood1', 'reso', 'wood2', 'beats', 'two-fixed', 'clump'];
export const BANDED_PRESETS = ['bar', 'tuned-bar', 'glass', 'bowl'];

/** A percent option as 0..1, or null when it is left out or auto (the model's own). */
export function written(text, name) {
  const t = text(name);
  if (t === '' || t === 'auto') return null;
  return Math.min(1.0, Math.max(0.0, numberOf(t, 0) / 100.0));
}

// the vibrato rate in Hz, or null for auto
function vibratoRate(text) {
  const rate = text('vibrato-rate');
  return rate && rate.length > 0 && rate !== 'auto' ? Math.min(20, Math.max(0, numberOf(rate, 6))) : null;
}

// Automation.Is: a curve or a bound control, not a number
const isCurve = (t) => isAutomation(t) || String(t).trimStart().startsWith('ctl:');

// the FM controls of STK under plain names: modulation (control 2), crossfade (4; fmvoices: vowel), vibrato depth (1), vibrato rate (Hz)
function fm(voice, text) {
  let v;
  voice.exact = exactOf(text);   // PercFlut reads it (PhysicalTuning)
  if ((v = written(text, 'modulation')) !== null) voice.controlChange(2, v * 128);
  if ((v = written(text, voice instanceof FmVoices ? 'vowel' : 'crossfade')) !== null) voice.controlChange(4, v * 128);
  if ((v = written(text, 'vibrato')) !== null) voice.controlChange(1, v * 128);
  if ((v = vibratoRate(text)) !== null) voice.setModulationSpeed(v);
  return voice;
}

// modalbar: preset (16), then stick hardness (2), position (4), stick mix (8), vibrato depth (1) and rate
function modalBar(bar, text) {
  let v;
  const preset = MODALBAR_PRESETS.indexOf(text('preset'));
  if (preset >= 0) bar.setPreset(preset);
  if ((v = written(text, 'hardness')) !== null) bar.controlChange(2, v * 128);
  if ((v = written(text, 'position')) !== null) bar.controlChange(4, v * 128);
  if ((v = written(text, 'stick')) !== null) bar.controlChange(8, v * 128);
  if ((v = written(text, 'vibrato')) !== null) bar.controlChange(1, v * 128);
  if ((v = vibratoRate(text)) !== null) bar.setVibratoRate(v);
  return bar;
}

// bandedwg: preset (16); a pressure in percent bows (2; 0 % plucks), velocity plucks
function bandedWG(banded, text) {
  let v;
  const preset = BANDED_PRESETS.indexOf(text('preset'));
  if (preset >= 0) banded.setPreset(preset);
  const pressure = text('pressure');
  if (pressure !== '' && pressure !== 'velocity' && !isCurve(pressure) && (v = written(text, 'pressure')) !== null) banded.controlChange(2, v * 128);
  return banded;
}

// voicform: vowel (4), noise (2: voiced 1 - value, unvoiced 0.01 x value), vibrato depth (1) and rate
function voicForm(voice, text) {
  let v;
  if ((v = written(text, 'vowel')) !== null) voice.controlChange(4, v * 128);
  if ((v = written(text, 'noise')) !== null) voice.controlChange(2, v * 128);
  if ((v = written(text, 'vibrato')) !== null) voice.controlChange(1, v * 128);
  if ((v = vibratoRate(text)) !== null) voice.setVibratoRate(v);
  return voice;
}

// mesh2d: size (2 and 4: 2 to 12 junctions a side), position (1: where it is struck, along the diagonal)
function mesh2D(mesh, text) {
  let v;
  if ((v = written(text, 'size')) !== null) { mesh.controlChange(2, v * 128); mesh.controlChange(4, v * 128); }
  if ((v = written(text, 'position')) !== null) mesh.controlChange(1, v * 128);
  return mesh;
}

// resonate: the pole radius (4: 0.9999 x value)
function resonate(r, text) {
  const v = written(text, 'resonance');
  if (v !== null) r.controlChange(4, v * 128);
  return r;
}

/** Adds the 12 models of group 2 to the registry: { name: { make(text, rate, random) } }. */
export function addGroup2(models) {
  for (const [name, Make] of Object.entries(FM_MODELS)) models[name] = { make: (text, rate) => fm(new Make(rate), text) };
  models.modalbar = { make: (text, rate) => modalBar(new ModalBar(rate), text) };
  models.bandedwg = { make: (text, rate) => bandedWG(new BandedWG(rate), text) };
  models.voicform = { make: (text, rate, random) => voicForm(new VoicForm(rate, random), text) };
  models.mesh2d = { make: (text) => mesh2D(new Mesh2D(10, 10), text) };
  models.resonate = { make: (text, rate, random) => resonate(new Resonate(rate, random), text) };
  return models;
}
