// What the analysis dialog shows, worked out without a page: the rows of the result table and the geometry of the spectrum. The results come from
// /api/analysis/master and hold the JSON of the analysers (spec/schema/analysis-*.schema.json).

export const ANALYSER_NAMES = { tempo: 'Tempo', key: 'Key', loudness: 'Loudness', spectrum: 'Spectrum', pitch: 'Pitch', melody: 'Melody' };

const number = (value, digits = 1) => (Number.isFinite(value) ? value.toFixed(digits) : null);
const withUnit = (value, unit, digits) => { const text = number(value, digits); return text === null ? 'not found' : `${text} ${unit}`; };
const sure = (confidence) => (Number.isFinite(confidence) ? `${Math.round(confidence * 100)}% sure` : '');
const time = (seconds) => (Number.isFinite(seconds) ? `${Math.floor(seconds / 60)}:${String(Math.floor(seconds % 60)).padStart(2, '0')}` : '');

/** Hz as people write it: 850 Hz, 2.4 kHz. */
export const hertz = (hz) => (hz >= 1000 ? `${Number((hz / 1000).toFixed(hz >= 10000 ? 0 : 1))} kHz` : `${Math.round(hz)} Hz`);

const SILENCE = -100;   // LUFS and dB: what lies under this is a rounding of digital silence

const ROWS = {
  key: (r) => [['Key', r.key ?? 'not found', r.key ? sure(r.confidence) : '']],
  // silence and steady sound have no beat: the analyser then gives a number with no confidence at all
  tempo: (r) => [['Tempo', withUnit(r.confidence > 0.005 ? r.bpm : null, 'BPM'), r.bpm && r.confidence > 0.005 ? sure(r.confidence) : '']],
  loudness: (r) => [
    ['Loudness', withUnit(r.integratedLufs, 'LUFS'), 'the whole song'],
    ['Loudest moment', withUnit(r.momentaryMaxLufs > SILENCE ? r.momentaryMaxLufs : null, 'LUFS'), 'momentary, 0.4 s'],
    ['Loudness range', withUnit(r.loudnessRange, 'LU'), 'between the quiet and the loud parts'],
    ['True peak', withUnit(r.truePeakDb > SILENCE ? r.truePeakDb : null, 'dBTP'), Number.isFinite(r.truePeakDb) && r.truePeakDb > -1 ? 'above -1 dBTP: it can clip after an export to MP3' : ''],
    ['Length', time(r.seconds) || 'not found', ''],
  ],
  spectrum: (r) => [['Spectral centre', Number.isFinite(r.centroidHz) ? hertz(r.centroidHz) : 'not found', 'higher is brighter']],
  pitch: (r) => {
    const heard = (r.frames || []).map((f) => f.midi).filter(Number.isFinite);
    if (!heard.length) return [['Pitched part', 'none', '']];
    const [low, high] = bounds(heard);
    return [['Pitched part', time(r.voicedFrames * r.hopSeconds), `${noteName(low)} to ${noteName(high)}`]];
  },
  melody: (r) => [['Melody', `${(r.notes || []).length} notes`, 'for one voice at a time; a full mix gives only a rough guess']],
};

// the lowest and highest without spreading a long list into one call
const bounds = (values) => values.reduce(([low, high], v) => [Math.min(low, v), Math.max(high, v)], [Infinity, -Infinity]);

export function noteName(midi) {
  const at = Math.round(midi);
  return `${['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B'][((at % 12) + 12) % 12]}${Math.floor(at / 12) - 1}`;
}

/** The rows of the table: [{ name, value, note }]. Key, tempo and loudness first, whatever order the analysers ran in. */
export function analysisRows(results) {
  const order = ['key', 'tempo', 'loudness', 'spectrum', 'pitch', 'melody'];
  return [...results]
    .filter((r) => ROWS[r.kind] && r.result)
    .sort((a, b) => order.indexOf(a.kind) - order.indexOf(b.kind))
    .flatMap((r) => ROWS[r.kind](r.result))
    .map(([name, value, note]) => ({ name, value, note }));
}

const LOW = 20, HIGH = 20000, FLOOR = -72;

/**
 * The spectrum as a line over a logarithmic frequency axis, 0 dB (the strongest band) at the top.
 * @returns null when there is nothing to draw, else { line, area, points: [{ x, y, hz, db }], xTicks, yTicks }.
 */
export function spectrumPlot(curve, width, height, inset = { left: 40, right: 10, top: 8, bottom: 22 }) {
  const bands = (curve || []).filter((b) => b.hz >= LOW && b.hz <= HIGH && Number.isFinite(b.db));
  if (bands.length < 2) return null;
  const innerWidth = width - inset.left - inset.right, innerHeight = height - inset.top - inset.bottom;
  // sample-math-ok: a place on the drawing, never a sample
  const x = (hz) => inset.left + (Math.log(hz / LOW) / Math.log(HIGH / LOW)) * innerWidth;
  const y = (db) => inset.top + (Math.max(FLOOR, Math.min(0, db)) / FLOOR) * innerHeight;
  const points = bands.map((b) => ({ x: x(b.hz), y: y(b.db), hz: b.hz, db: b.db }));
  const line = points.map((p, i) => `${i ? 'L' : 'M'}${p.x.toFixed(1)} ${p.y.toFixed(1)}`).join('');
  const bottom = inset.top + innerHeight;
  return {
    points,
    line,
    area: `${line}L${points.at(-1).x.toFixed(1)} ${bottom}L${points[0].x.toFixed(1)} ${bottom}Z`,
    xTicks: [50, 100, 200, 500, 1000, 2000, 5000, 10000].map((hz) => ({ at: x(hz), label: hz >= 1000 ? `${hz / 1000}k` : String(hz) })),
    yTicks: [0, -24, -48, -72].map((db) => ({ at: y(db), label: String(db) })),
    bottom,
  };
}

/** The point nearest to a place on the plot. */
export const nearestPoint = (points, x) => points.reduce((best, p) => (Math.abs(p.x - x) < Math.abs(best.x - x) ? p : best));

/** What a job says while it runs and when it ended. */
export function jobText(job) {
  if (job.state === 'stopping') return 'Stopping...';
  if (job.state === 'cancelled') return job.results?.length ? 'Stopped. What was finished is shown.' : 'Stopped.';
  if (job.state === 'failed') return job.error || 'The analysis failed.';
  if (job.state === 'done') return 'Done.';
  return job.kind ? `${ANALYSER_NAMES[job.kind] || job.kind}...` : 'Starting...';
}
