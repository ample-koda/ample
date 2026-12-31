// Conformance vectors (local-preview chunk 6.5): renders the deterministic test signal through each block with the real server engine (the CLI, no server process) and stores the result in
// web/lib/dsp-vectors/. The offline JS port and the live graph are then checked against it (web/lib/test/dsp-conformance.test.mjs, spec-tests/parity/dsp-conformance.spec.ts), and
// tools/dsp-deviations.mjs lists the distance per block. The three implementations stay separate on purpose (owner decision, 2026-11-12); this is how they are kept in sync.
//   node tools/gen-dsp-vectors.mjs [type ...]     regenerate all (or some) vectors; needs a built CLI (AMPLE_CLI_DLL, or the newest of the Debug and Release builds)
//   Each case runs in a project folder of its own, AMPLE_VECTORS_JOBS CLI processes at once (default cores - 2); --only <prefix,...> is a dev mode that
//   never makes the vectors current (see HELP below, or --help).
import { spawn } from 'node:child_process';
import { mkdtempSync, mkdirSync, readFileSync, writeFileSync, existsSync, rmSync, cpSync } from 'node:fs';
import { availableParallelism, freemem, tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { cliBuild, describeBuild } from './cli-build.mjs';
import { readVectors, writeVectors } from '../web/lib/dsp-vectors-store.mjs';
import { testSignal, impulseFixture, IMPULSE_FILE, SEEDED_OFFLINE, CONFORMANCE_PARAMS, ENGINE_ONLY_PARAMS, ENGINE_ONLY_SOURCES, CONFORMANCE_SECONDS, CONFORMANCE_TEMPO, CASE_INPUTS,
  ODD_CONTEXTS, ODD_CASES, ODD_SECONDS, oddRate, AMPLE_TWO_CASES } from '../web/lib/dsp-references.mjs';
import { roundSample } from '../web/lib/float-take.mjs';
import { CURRENT_AMPLE } from '../web/lib/drum-kit-names.mjs';

const root = fileURLToPath(new URL('..', import.meta.url)), target = root + 'web/lib/dsp-vectors/';

/** The signal as the 16-bit values the server reads (also what the JS side is checked on, so the input is identical bit for bit). */
export function quantizedSignal(seconds = CONFORMANCE_SECONDS, rate = undefined) {
  const signal = testSignal(seconds, rate);
  const ints = signal.channels.map((channel) => Int16Array.from(channel, (v) => Math.max(-32768, Math.min(32767, Math.round(v * 32768)))));
  return { sampleRate: signal.sampleRate, ints, channels: ints.map((c) => Float32Array.from(c, (v) => v / 32768)) };
}

const wavOf = (signal) => {
  const frames = signal.ints[0].length, bytes = Buffer.alloc(44 + frames * 4);
  bytes.write('RIFF', 0); bytes.writeUInt32LE(bytes.length - 8, 4); bytes.write('WAVE', 8); bytes.write('fmt ', 12); bytes.writeUInt32LE(16, 16); bytes.writeUInt16LE(1, 20); bytes.writeUInt16LE(2, 22);
  bytes.writeUInt32LE(signal.sampleRate, 24); bytes.writeUInt32LE(signal.sampleRate * 4, 28); bytes.writeUInt16LE(4, 32); bytes.writeUInt16LE(16, 34); bytes.write('data', 36); bytes.writeUInt32LE(frames * 4, 40);
  for (let i = 0; i < frames; i++) { bytes.writeInt16LE(signal.ints[0][i], 44 + i * 4); bytes.writeInt16LE(signal.ints[1][i], 46 + i * 4); }
  return bytes;
};

const monoWav = (ints, rate) => {
  const bytes = Buffer.alloc(44 + ints.length * 2);
  bytes.write('RIFF', 0); bytes.writeUInt32LE(bytes.length - 8, 4); bytes.write('WAVE', 8); bytes.write('fmt ', 12);
  bytes.writeUInt32LE(16, 16); bytes.writeUInt16LE(1, 20); bytes.writeUInt16LE(1, 22);
  bytes.writeUInt32LE(rate, 24); bytes.writeUInt32LE(rate * 2, 28); bytes.writeUInt16LE(2, 32); bytes.writeUInt16LE(16, 34); bytes.write('data', 36); bytes.writeUInt32LE(ints.length * 2, 40);
  ints.forEach((v, i) => bytes.writeInt16LE(v, 44 + i * 2));
  return bytes;
};

/** Source blocks (no input): the built-in drums, rendered by the server for two bars. The hits of web/lib/drum-core.mjs must add up to exactly these samples. */
export const DRUM_CASES = {
  'beat-A': { pattern: 'beat-A', song: '', bars: 2 },
  'beat-B': { pattern: 'beat-B', song: '', bars: 2 },
  'song': { pattern: 'beat-A', song: 'beat-A beat-B beat-B', bars: 3 },
};

/** The built-in kits made of voices that the browser plays. */
export const DRUM_KITS = ['ample-circuit', '808', '909', 'chip'];

/**
 * One case per feature of a drums block played with a kit made of voices (web/lib/drum-kit-play.mjs): the block's lines besides the kit and the bars. The browser plays
 * each of them sample for sample as the server does. The keys are `drumkit:<kit>:<feature>`. ample: the version of the song, when it is not the current one.
 */
export const DRUM_KIT_FEATURES = {
  grid: { kit: 'ample-circuit', bars: 1, lines: ['pattern "kick:x...x...x..oX... snare:....x.......x..5 hat:xoxoxoxoxoxoxoxo clap:..1.....3......."'] },
  'long-grid': { kit: 'ample-circuit', bars: 2, lines: ['pattern "kick:x...x...x...x...x...x.......x... hat:x.x.x.x."'] },
  steps: { kit: '808', bars: 1, lines: ['steps 12', 'pattern "kick:x..x..x..x.. snare:...x.....x.. hat:xxxxxxxxxxxx"'] },
  patterns: { kit: 'ample-circuit', bars: 3, lines: ['pattern "kick:x...x..."', 'patterns "verse=kick:x.......x....... hat:x.x.x.x. / fill=kick:xxxxxxxx snare:....xxxx"', 'song "verse*2 fill"'] },
  swing: { kit: '909', bars: 1, lines: ['swing 30%', 'pattern "kick:x...x...x...x... hat:xxxxxxxxxxxxxxxx snare:....x.......x...@s45"'] },
  nudge: { kit: 'ample-circuit', bars: 1, lines: ['nudge 25%', 'pattern "kick:x<..x>..x<<.x>>. snare:....x.......x..."'] },
  humanize: { kit: 'chip', bars: 2, lines: ['humanize 60', 'pattern beat-B'] },
  chance: { kit: 'ample-circuit', bars: 2, lines: ['seed 7', 'pattern "hat:x?50%x?50%x?50%x?50%x?50%x?50%x?50%x?50% kick:x...x?30%...x...x?"'] },
  'chance-block-seed': { kit: '909', bars: 2, lines: ['pattern "hat:x?40%x?40%x?40%x?40%x?40%x?40%x?40%x?40%"'] },
  'flam-roll': { kit: 'ample-circuit', bars: 1, lines: ['pattern "snare:f...r4..r3-10..f5 kick:x......."'] },
  'level-pan-tune-mute': { kit: 'ample-circuit', bars: 1, lines: ['pattern "kick:x...x...@l-3,p-20 hat:x.x.x.x.x.x.x.x.@p25,t-2 snare:....x.......x...@m clap:x.......@l6,t150"'] },
  choke: { kit: 'ample-circuit', bars: 1, lines: ['choke open:hat,kick', 'pattern "open:..x...x...x...x. hat:x.x.x.x.x.x.x.x. kick:x......."'] },
  // a voice that names itself is cut by its own next hit (L6); two lanes of one voice that start together do not cut each other
  'choke-self': { kit: 'ample-circuit', bars: 1, lines: ['choke "open:open,hat; crash:crash"', 'pattern "open:x.x...x.x..x... crash:x...x... crash:x... hat:.....x.."'] },
  // the name and version of a kit and of one voice (spec/drum-kits.json names): classic cymbals, a modern ride, version 1 alone, a name in map
  'kit-names': { kit: '808 classic { ride modern }', bars: 1, lines: ['pattern "kick:x...x... crash:x....... ride:..x...x."'] },
  'kit-version': { kit: '909 { version 1 }', bars: 1, lines: ['map ride:ample-circuit classic/ride', 'pattern "kick:x...x... crash:x....... ride:..x...x."'] },
  'choke-self-folder': { kit: 'samples/kit', bars: 2, lines: ['choke open:open', 'pattern "open:x.x...x..x.x.... tom:x..x...."'] },
  // the fade of a cut: written (half a frame rounds to even), and a hard cut
  'choke-fade': { kit: 'samples/kit', bars: 1, lines: ['choke open:hat', 'choke-fade 12.5 ms', 'pattern "open:x...x...x...x... hat:..x...x...x...x."'] },
  'choke-fade-hard': { kit: 'ample-circuit', bars: 1, lines: ['choke open:hat,open', 'choke-fade 0 ms', 'pattern "open:x.x.x...x..x.... hat:.....x......x.."'] },
  map: { kit: 'ample-circuit', bars: 1, lines: ['map snare:808/clap;hat:chip/hat', 'pattern beat-A'] },
  fallback: { kit: 'ample-circuit', bars: 1, lines: ['fallback 909', 'pattern "kick:x...x... clap:..x...x. cowbell:x......."'] },
  // sample folders (spec-tests/drum-kit-folders): the installed pack kit, a project kit with a set.json, and folders in map and fallback
  'pack-rusty': { kit: 'pack:big-rusty', bars: 2, lines: ['pattern "kick:x...x...x..x.... snare:....x...3...X... hat:x.x.x.x.x.x.x.x. open:......x....... tom:x......."'] },
  folder: { kit: 'samples/kit', bars: 3, lines: ['humanize 40', 'pattern "kick:x...x... snare:o...x...X..3.5.. hat:xoxoxoxo open:..x..... tom:x..x...."'] },
  'folder-map': { kit: 'ample-circuit', bars: 1, lines: ['map snare:samples/kit/tom;kick:pack:free/big-rusty-drums/kit/kick', 'pattern "kick:x...x... snare:....x... hat:x.x.x.x."'] },
  'folder-fallback': { kit: 'samples/kit', bars: 1, lines: ['fallback 808', 'pattern "kick:x...x... clap:..x...x. cowbell:x..."'] },
  // a folder of map or fallback that is not found: warning AMP1129 and silence for those lanes
  'missing-map': { kit: 'samples/kit', bars: 1, lines: ['map snare:samples/gone/snare', 'pattern "kick:x...x... snare:....x... hat:x.x.x.x."'] },
  'missing-fallback': { kit: 'samples/kit', bars: 1, lines: ['fallback samples/gone', 'pattern "kick:x...x... clap:..x...x. hat:x.x.x.x."'] },
  // stereo sample folders (two passes), a .ampledrum file as the kit, in map and in fallback, and one that is not there (warning and silence)
  'stereo-folder': { kit: 'samples/stereo', bars: 1, lines: ['pattern "kick:x...x... snare:....x... hat:x.x.x.x."'] },
  'stereo-pan': { kit: 'samples/stereo', bars: 1, lines: ['pattern "kick:x...x...@p-40 snare:....x...@p30 hat:x.x.x.x."'] },
  'ampledrum-kit': { kit: 'drums/mine.ampledrum', bars: 1, lines: ['pattern "kick:x...x... snare:....x... cowbell:..x. hat:x.x.x.x."'] },
  'ampledrum-map': { kit: 'ample-circuit', bars: 1, lines: ['map cowbell:drums/mine.ampledrum/cowbell;snare:drums/mine.ampledrum/snare',
    'pattern "kick:x...x... snare:....x... cowbell:..x. hat:x.x.x.x."'] },
  'ampledrum-fallback': { kit: 'samples/kit', bars: 1, lines: ['fallback drums/mine.ampledrum', 'pattern "kick:x...x... cowbell:..x. hat:....x..."'] },
  'synth-file': { kit: 'synth:drums/mine.ampledrum', bars: 1, lines: ['pattern "kick:x...x... snare:....x... cowbell:..x. hat:x.x.x.x."'] },
  'synth-file-map': { kit: 'ample-circuit', bars: 1, lines: ['map cowbell:synth:drums/mine.ampledrum/cowbell', 'pattern "kick:x...x... cowbell:..x. hat:x.x.x.x."'] },
  // an .sfz file as the kit (spec-tests/drum-kit-folders/project/samples/sfzkit): General MIDI names, layers, round robins, envelope, polyphony, off_by and off_time
  'sfz-kit': { kit: 'samples/sfzkit/kit.sfz', bars: 2, lines: ['humanize 20',
    'pattern "kick:x...X...o...X... snare:....x.......x.x. hat-open:..x...x...x..... hat:....x.......x.. crash:x.x............. tom:......x......... key60:x.......x......."'] },
  'sfz-kit-map': { kit: 'samples/sfzkit/kit.sfz', bars: 1, lines: ['map tom:samples/kit/tom', 'fallback 808',
    'pattern "kick:x...x...x...x... tom:..x.......x..... clap:....x.......x... hat-open:x.......x....... hat:....x..........."'] },
  'missing-ampledrum': { kit: 'drums/gone.ampledrum', bars: 1, lines: ['pattern "kick:x...x... hat:x.x.x.x."'] },
  'voice-line': { kit: 'ample-circuit', bars: 1, lines: ['pattern "kick:x...x...x...x..."', 'hat = every(1/8)'] },
  // blocks: more blocks of the song before the drums block; sections: the voice sections inside it (voice sections, kit inheritance)
  'voice-sections-pack': { kit: 'ample-circuit', bars: 1, lines: ['pattern "kick:x...x... snare:....x... hat:x.x.x.x."'],
    sections: ['voice snare { source pack:big-rusty.snare  gain -3 dB  pan -20 % }', 'voice kick { gain 2 dB }'] },
  'voice-sections-kit': { kit: 'ample-circuit', bars: 1, lines: ['pattern "kick:x...x... snare:....x... hat:x.x.x.x. clap:..x.....@p10"'],
    sections: ['voice snare { source 808.snare }', 'voice hat { source chip.hat  pan 30 % }', 'voice clap { source drums/mine.ampledrum.cowbell  gain -4 dB }'] },
  'voice-sections-synth-at-note': { kit: 'ample-circuit', bars: 1, lines: ['pattern "kick:x...x... cowbell:..x...x. hat:x.x.x.x."'],
    blocks: ['synth bell {\n  gain -9 dB\n  voice { mode poly  voices 4 }\n  osc 1 { wave sine  level 0 dB }\n  amp { attack 2 ms  decay 200 ms  sustain 0 %  release 80 ms }\n}'],
    sections: ['voice cowbell { source synth:bell  note C5  length 300 ms  pan -15 % }'] },
  // the plain synth (no sections) at one note: wave, envelope, filter and gain of the block
  'voice-sections-synth-plain': { kit: 'ample-circuit', bars: 1, lines: ['pattern "cowbell:x.......x......."'],
    blocks: ['synth bell {\n  wave saw\n  attack 5 ms\n  decay 150 ms\n  sustain 40\n  release 120 ms\n  cutoff 3000 Hz\n  gain -9 dB\n}'],
    sections: ['voice cowbell { source synth:bell  note A4  length 300 ms }'] },
  'voice-sections-synth-plain-waves': { kit: 'ample-circuit', bars: 1, lines: ['pattern "a:x....... b:..x..... c:....x... d:......x. kick:x......."'],
    blocks: ['synth sa {\n  wave sine\n  detune 15\n  release 40 ms\n  cutoff 12000 Hz\n  gain -4 dB\n}', 'synth sb {\n  wave square\n  sustain 100\n  attack 1 ms\n  gain -12.5 dB\n}',
      'synth sc {\n  wave noise\n  decay 60 ms\n  sustain 0\n  cutoff 20000 Hz\n}', 'synth sd {\n  wave triangle\n  detune 4.5\n  attack 30 ms\n  release 500 ms\n  cutoff 900 Hz\n}'],
    sections: ['voice a { source synth:sa  note C3  length 1200 ms }', 'voice b { source synth:sb  note 84  length 90 ms  gain -2 dB }',
      'voice c { source synth:sc  note F#4  length 77 ms }', 'voice d { source synth:sd  note E4  length 333 ms  pan 20 % }'] },
  'voice-sections-drum-voice': { kit: 'ample-circuit', bars: 1, lines: ['pattern "kick:x...x... bell:..x...x. hat:x.x.x.x."'],
    blocks: ['drum-voice mine {\n  voice bell { preset 808-cowbell }\n}'], sections: ['voice bell { source synth:mine.bell  gain -2 dB }'] },
  'kit-inherit': { kit: 'synth:base', bars: 1, lines: ['pattern "kick:x...x... snare:....x... hat:x.x.x.x. open:......x."'],
    blocks: ['drum-voice base {\n  kit 808\n}'] },
  'kit-inherit-circuit': { kit: 'synth:base', bars: 1, lines: ['pattern "kick:x...x... snare:....x... hat:x.x.x.x."'],
    blocks: ['drum-voice base {\n  kit ample-circuit\n}'] },
  'kit-inherit-override': { kit: 'synth:base', bars: 1, lines: ['pattern "kick:x...x... snare:....x... hat:x.x.x.x. bell:..x....."'],
    blocks: ['drum-voice base {\n  kit 909\n  voice snare { preset 808-snare  decay 300 ms }\n  voice bell { preset 808-cowbell }\n}'] },
  'kit-inherit-chain': { kit: 'synth:top', bars: 1, lines: ['pattern "kick:x...x... snare:....x... hat:x.x.x.x. bell:..x....."'],
    blocks: ['drum-voice mid {\n  kit chip\n  voice bell { preset 808-cowbell }\n}', 'drum-voice top {\n  kit synth:mid\n  voice kick { preset 909-kick }\n}'] },
  'kit-inherit-file': { kit: 'synth:base', bars: 1, lines: ['pattern "kick:x...x... snare:....x... cowbell:..x. hat:x.x.x.x."'],
    blocks: ['drum-voice base {\n  kit drums/mine.ampledrum\n  voice hat { preset 808-hat }\n}'] },
  // a song of ample 3 that names the 909 without a name: the kit of its own version (KitDefaults), wherever it names it
  'before-balanced': { ample: 3, kit: '909', bars: 1, lines: ['map rim:909/rim', 'pattern "kick:x...x... snare:....x... clap:..x..... hat:x.x.x.x. rim:.x.....x bell:...x..x."'],
    blocks: ['drum-voice mine {\n  kit 909\n  voice bell { preset 808-cowbell }\n}'],
    sections: ['voice clap { source 909.clap  gain -2 dB }', 'voice bell { source synth:mine.bell }', 'voice hat { source synth:mine.hat }'] },
  'choke-across-sources': { kit: 'ample-circuit', bars: 1, lines: ['choke open:hat,kick', 'pattern "open:..x...x...x...x. hat:x.x.x.x.x.x.x.x. kick:x......."'],
    sections: ['voice open { source 808.open }', 'voice hat { source chip.hat }'] },
  'kit-inherit-missing': { kit: 'synth:base', bars: 1, lines: ['pattern "kick:x...x...x...x..."'],
    blocks: ['drum-voice base {\n  kit synth:gone\n  voice kick { preset 808-kick }\n}'] },
};

/** Reads a PCM or float WAV into Int16 channels (the first `frames` frames). */
export function readWav(buffer, frames) {
  let at = 12, format = null, data = null;
  while (at + 8 <= buffer.length) {
    const id = buffer.toString('ascii', at, at + 4), size = buffer.readUInt32LE(at + 4);
    if (id === 'fmt ') format = { tag: buffer.readUInt16LE(at + 8), channels: buffer.readUInt16LE(at + 10), rate: buffer.readUInt32LE(at + 12), bits: buffer.readUInt16LE(at + 22) };
    if (id === 'data') { data = buffer.subarray(at + 8, at + 8 + size); break; }
    at += 8 + size + (size % 2);
  }
  if (!format || !data) throw new Error('not a WAV');
  const bytes = format.bits / 8, total = Math.floor(data.length / bytes / format.channels), count = Math.min(frames, total);
  const channels = Array.from({ length: format.channels }, () => new Int16Array(count));
  for (let i = 0; i < count; i++) for (let c = 0; c < format.channels; c++) {
    const offset = (i * format.channels + c) * bytes;
    // a float take (an ample 2 block) as the 16-bit step a block reads (FloatTake.Round: x 32768, halves away from zero)
    channels[c][i] = format.tag === 3 && bytes === 4 ? roundSample(data.readFloatLE(offset))
      : bytes === 2 ? data.readInt16LE(offset) : bytes === 3 ? data.readIntLE(offset, 3) >> 8 : data.readInt32LE(offset) >> 16;
  }
  return { sampleRate: format.rate, channels };
}

/** The CLI processes still running, so a run that stops early can end them before their folders are removed. */
const running = new Set();

/** The CLI without blocking: resolves with its output, rejects as execFileSync does on a non-zero exit (the error carries stdout and stderr). */
function run(file, args, options) {
  return new Promise((resolveRun, reject) => {
    const child = spawn(file, args, { ...options, stdio: ['ignore', 'pipe', 'pipe'], windowsHide: true });
    running.add(child);
    child.on('exit', () => running.delete(child));
    let stdout = '', stderr = '';
    child.stdout.setEncoding('utf8').on('data', (d) => { stdout += d; });
    child.stderr.setEncoding('utf8').on('data', (d) => { stderr += d; });
    child.on('error', (error) => reject(Object.assign(error, { stdout, stderr })));
    child.on('close', (status) => (status === 0 ? resolveRun({ stdout, stderr, status })
      : reject(Object.assign(new Error(`Command failed: ${file} ${args.join(' ')}\n${stderr}`), { status, stdout, stderr }))));
  });
}

/** Waits while another CLI runs and the free memory would drop below the reserve with one more (other programs on the PC take memory too). */
export async function roomForAnother(free = () => freemem() / 2 ** 30, busy = () => running.size > 0, pause = (ms) => new Promise((r) => setTimeout(r, ms))) {
  while (busy() && free() < RESERVE_GB + GB_PER_WORKER) await pause(250);
}

// the vectors compare the twins on 16-bit takes (the JS ports run 16-bit here); from ample 3 a song says takes 16 for that, the float paths have their own tests
const takes16 = (ample) => (ample >= 3 ? '  takes 16' : '');

async function render(cli, type, params, signal, work, context = null, ample = CURRENT_AMPLE) {
  // '$sections' is the text of the sections of a 2.0 block, written as it stands (see ENGINE_ONLY_PARAMS in dsp-references.mjs)
  const lines = Object.entries(params).map(([k, v]) => (k === '$sections' ? v : `  ${k} ${v}`)).join(String.fromCharCode(10));
  mkdirSync(join(work, 'recordings'), { recursive: true });
  writeFileSync(join(work, 'recordings', 'in.wav'), wavOf(signal));
  // the impulse response of the convolution cases (mono): one channel of a WAV made like the input
  if (Object.values(params).includes(IMPULSE_FILE)) writeFileSync(join(work, IMPULSE_FILE), monoWav(impulseFixture(signal.sampleRate), signal.sampleRate));
  // an odd context (#2517): its tempo, meter and start bar in the song, and the preview rate for the build
  const head = context ? `tempo ${context.tempo}  meter ${context.meter.join('/')}` : `tempo ${CONFORMANCE_TEMPO}`;
  const at = context?.firstBar ?? 1;
  writeFileSync(join(work, 'vec.amplet'), `composition "vec" { ample ${ample}${takes16(ample)}  ${head}  master-seed 17 }\n\nimport-audio src at ${at} for 1 {\n  file recordings/in.wav\n}\n\n`
    + `${type} fx {\n${lines}\n  from src.audio -> ${CASE_INPUTS[type] ?? 'audio'}\n}\n\nmaster master {\n  tail off\n  from fx.audio -> audio\n}\n`);
  const out = join(work, 'out.wav');
  await cli(['build', 'vec.amplet', '--block', 'fx', ...(context?.preview ? ['--preview', 'all'] : []), '--out', out, '--spec', join(root, 'spec'), '--docs', join(root, 'docs')], work);
  return readWav(readFileSync(out), signal.ints[0].length);
}

const base64 = (ch) => Buffer.from(ch.buffer, ch.byteOffset, ch.byteLength).toString('base64');

const drumsSong = (body, ample = CURRENT_AMPLE) => `composition "vec" { ample ${ample}${takes16(ample)}  tempo ${CONFORMANCE_TEMPO}  master-seed 17 }

${body}
master master {
  tail off
  from fx.audio -> audio
}
`;

/**
 * Every case as a job: its key in the JSON, the part of the JSON it is stored in, whether the old positional arguments pick it, and how it is made in a
 * project folder of its own. The list is in the order of a sequential run; results are put into the JSON in this order, so the file does not depend on
 * which worker finished first.
 */
function jobs(only) {
  const list = [], onlyFeatures = only.filter((n) => n.startsWith('drumkit:')).map((n) => n.slice(8));
  const drums = !only.length || only.includes('drums') || onlyFeatures.length > 0;
  const signal = quantizedSignal();
  for (const [type, params] of Object.entries({ ...CONFORMANCE_PARAMS, ...ENGINE_ONLY_PARAMS })) {
    if (params.song !== undefined) continue;   // a whole song: below
    list.push({
      key: type, store: type in ENGINE_ONLY_PARAMS ? 'engineOnly' : 'cases', picked: !only.length || only.includes(type),
      async make({ cli, seedOf }, work) {
        // an ample 2 case (#2517): the song writes what an ample 2 song writes; the vector keeps what the twin reads (params, after stepParams)
        const two = AMPLE_TWO_CASES[type];
        const out = two ? await render(cli, type.split('~')[0], two, signal, work, null, 2) : await render(cli, type.split('~')[0], params, signal, work);
        const entry = { params, tempo: CONFORMANCE_TEMPO, sampleRate: out.sampleRate, frames: out.channels[0].length, channels: out.channels.map(base64) };
        // a block that draws from its seed (granular): the seed the build gave it, for the twin
        if (SEEDED_OFFLINE.has(type.split('~')[0])) entry.seed = await seedOf('vec.amplet', work);
        return { entry, line: `${type}: ${out.channels.length} channel(s), ${out.channels[0].length} frames` };
      },
    });
  }
  // the odd contexts (#2517): a case per tempo/meter/bar family in another meter and tempo, with the source at a later bar, and at the preview rate;
  // "odd" as a type picks them all; --only odd- picks them too
  for (const [name, context] of Object.entries(ODD_CONTEXTS)) {
    const input = quantizedSignal(ODD_SECONDS, oddRate(context));
    for (const [type, base] of Object.entries(ODD_CASES)) {
      const params = base;
      list.push({
        key: `${name}:${type}`, store: 'oddContext', picked: !only.length || only.includes('odd'),
        async make({ cli, seedOf }, work) {
          const out = await render(cli, type.split('~')[0], params, input, work, context);
          const entry = { params, context, tempo: context.tempo, sampleRate: out.sampleRate, frames: out.channels[0].length, channels: out.channels.map(base64) };
          if (SEEDED_OFFLINE.has(type.split('~')[0])) entry.seed = await seedOf('vec.amplet', work);
          return { entry, line: `${name}:${type}: ${out.channels.length} channel(s), ${out.channels[0].length} frames` };
        },
      });
    }
  }
  // instruments of the 2.0 blocks: a song of its own, the block 'fx' is rendered (stored under engineOnly until the browser twin exists)
  const songCases = Object.fromEntries(Object.entries(CONFORMANCE_PARAMS).filter(([, p]) => p.song !== undefined));
  for (const [name, c] of Object.entries({ ...songCases, ...ENGINE_ONLY_SOURCES })) {
    const checked = name in songCases;
    list.push({
      key: name, store: checked ? 'cases' : 'engineOnly', picked: !only.length || only.includes(name), fullError: true,
      async make({ cli }, work) {
        for (const [file, bytes] of Object.entries(c.files || {})) { mkdirSync(join(work, file, '..'), { recursive: true }); writeFileSync(join(work, file), bytes); }
        for (const [file, from] of Object.entries(c.copyFiles || {})) { mkdirSync(join(work, file, '..'), { recursive: true }); writeFileSync(join(work, file), readFileSync(join(root, from))); }
        writeFileSync(join(work, 'src.amplet'), c.song);
        const out = join(work, 'src.wav');
        await cli(['build', 'src.amplet', '--block', 'fx', '--out', out, '--spec', join(root, 'spec'), '--docs', join(root, 'docs')], work);
        const wav = readWav(readFileSync(out), 1e9);
        const entry = { params: checked ? c : { song: c.song }, tempo: CONFORMANCE_TEMPO, sampleRate: wav.sampleRate, frames: wav.channels[0].length, channels: wav.channels.map(base64) };
        return { entry, line: `${name}: ${wav.channels.length} channel(s), ${wav.channels[0].length} frames` };
      },
    });
  }
  // the drums: the built-in patterns, the kits made of voices (the browser renders the song of beat-A and beat-B with them, sample for sample,
  // web/lib/drum-kits.mjs) and one case per feature of a drums block (node tools/gen-dsp-vectors.mjs drumkit:kit-inherit makes that feature only)
  const drumsCase = (key, picked, body, extra, setup, ample = CURRENT_AMPLE) => ({
    key, store: 'sources', picked,
    async make({ cli, seedOf }, work) {
      writeFileSync(join(work, 'drums.amplet'), drumsSong(body, ample));
      if (setup) cpSync(join(root, 'spec-tests/drum-kit-folders/project'), work, { recursive: true });
      const out = join(work, 'drums.wav');
      await cli(['build', 'drums.amplet', '--block', 'fx', '--out', out, '--spec', join(root, 'spec'), '--docs', join(root, 'docs')], work);
      const printed = await seedOf('drums.amplet', work);
      const wav = readWav(readFileSync(out), 1e9);
      const { entry, seed } = extra(printed, wav);
      return { entry, line: `${key}: ${wav.channels.length} channel(s), ${wav.channels[0].length} frames, seed ${seed}` };
    },
  });
  for (const [name, c] of Object.entries(DRUM_CASES)) {
    list.push(drumsCase('drums:' + name, drums && !onlyFeatures.length,
      `drums fx {\n  kit builtin\n  pattern ${c.pattern}\n  bars ${c.bars}\n${c.song ? `  song "${c.song}"\n` : ''}}\n`, (seed, wav) => ({
        seed, entry: { params: { tempo: CONFORMANCE_TEMPO, pattern: c.pattern, song: c.song }, bars: c.bars, seed, sampleRate: wav.sampleRate, frames: wav.channels[0].length,
          channels: wav.channels.map(base64) } })));
  }
  for (const kit of DRUM_KITS) {
    const c = DRUM_CASES.song;
    list.push(drumsCase(`drumkit:${kit}:song`, drums && !onlyFeatures.length,
      `drums fx {\n  kit ${kit}\n  pattern ${c.pattern}\n  bars ${c.bars}\n  song "${c.song}"\n}\n`, (seed, wav) => ({
        seed, entry: { kit, params: { tempo: CONFORMANCE_TEMPO, pattern: c.pattern, song: c.song }, bars: c.bars, seed, sampleRate: wav.sampleRate,
          frames: wav.channels[0].length, channels: wav.channels.map(base64) } })));
  }
  for (const [feature, c] of Object.entries(DRUM_KIT_FEATURES)) {
    const body = `${(c.blocks ?? []).map((b) => b + '\n\n').join('')}drums fx {\n  kit ${c.kit}\n  bars ${c.bars}\n`
      + `${[...c.lines, ...(c.sections ?? [])].map((l) => '  ' + l).join('\n')}\n}\n`;
    list.push(drumsCase(`drumkit:${c.kit}:${feature}`, drums && (!onlyFeatures.length || onlyFeatures.includes(feature)), body, (printed, wav) => {
      const seed = c.lines.find((l) => /^seed [0-9]+$/.test(l))?.slice(5) ?? printed;   // a typed whole seed is the seed of the block
      const params = { tempo: CONFORMANCE_TEMPO };
      for (const line of c.lines) { const at = line.indexOf(' '); params[line.slice(0, at)] = line.slice(at + 1); }
      return { seed, entry: { kit: c.kit, feature, ...(c.ample ? { ample: c.ample } : {}), params, blocks: c.blocks, sections: c.sections, bars: c.bars, seed, sampleRate: wav.sampleRate,
        frames: wav.channels[0].length, channels: wav.channels.map(base64) } };
    }, true, c.ample));
  }
  return list;
}

/** Memory of one worker at its peak and what the run leaves free for the rest of the PC. Measured 2026-12-07 on the full run (262 cases):
 * a case runs one dotnet CLI (largest working set 139 MB, private bytes at most 94 MB) and the CLI one node process (180 MB), plus their
 * console hosts (11 MB each); 14 workers then take about 4.6 GB and two runs at once about 9 GB. */
export const GB_PER_WORKER = 0.35;
export const RESERVE_GB = 2;

/** The number of CLI processes at once: AMPLE_VECTORS_JOBS (at most the number of cores), else all cores but two, and no more than the free
 * memory holds above the reserve (at least one). */
export function workerCount(env = process.env, cores = availableParallelism(), freeGB = freemem() / 2 ** 30) {
  if (env.AMPLE_VECTORS_JOBS === undefined || env.AMPLE_VECTORS_JOBS === '') {
    return Math.max(1, Math.min(cores - 2, Math.floor((freeGB - RESERVE_GB) / GB_PER_WORKER)));
  }
  const n = Number(env.AMPLE_VECTORS_JOBS);
  if (!Number.isInteger(n) || n < 1) throw new Error(`AMPLE_VECTORS_JOBS must be a whole number of at least 1, not "${env.AMPLE_VECTORS_JOBS}"`);
  return Math.min(n, Math.max(1, cores));
}

/** --only a,b: the cases whose key starts with one of the prefixes; null without --only. */
export function onlyPrefixes(argv) {
  const at = argv.findIndex((a) => a === '--only' || a.startsWith('--only='));
  if (at < 0) return null;
  const value = argv[at].startsWith('--only=') ? argv[at].slice(7) : argv[at + 1];
  const prefixes = (value ?? '').split(',').map((p) => p.trim()).filter(Boolean);
  if (!prefixes.length) throw new Error('--only needs a list of case keys or prefixes, e.g. --only eq,drumkit:808:');
  return prefixes;
}

export const HELP = `node tools/gen-dsp-vectors.mjs [type ...] [--only <prefix,...>]
  Renders every conformance case with the CLI into web/lib/dsp-vectors/; needs a built CLI (AMPLE_CLI_DLL, or the newest of the Debug
  and Release builds). Cases run in parallel, AMPLE_VECTORS_JOBS processes at once (default: cores - 2, and no more than the free memory
  holds above a reserve, at least 1); a new process waits while the free memory is low; the file is the same byte for byte as with
  AMPLE_VECTORS_JOBS=1.
  type ...          only these types (a song case by name, "drums", drumkit:<feature>, or "odd" for the odd contexts of #2517)
  --only a,b        DEV MODE: only the cases whose key starts with a or b (e.g. eq,synth~fm,drumkit:808:); the other cases keep their
                    stored output. This script never writes the engine hash: after an engine change tools/vectors-sync.mjs --check
                    still says stale, and the full node tools/vectors-sync.mjs is still needed before a merge.`;

if (process.argv[1] && resolve(process.argv[1]) === resolve(fileURLToPath(import.meta.url))) {
  if (process.argv.includes('--help') || process.argv.includes('-h')) { console.log(HELP); process.exit(0); }
  let prefixes, workers;
  try { prefixes = onlyPrefixes(process.argv.slice(2)); workers = workerCount(); } catch (error) { console.error(error.message); process.exit(1); }
  const only = process.argv.slice(2).filter((a, i, all) => !a.startsWith('--') && all[i - 1] !== '--only');
  // the newest Debug or Release build (or AMPLE_CLI_DLL), refused when it is missing or older than its sources (tools/cli-build.mjs, #1817)
  let build;
  try { build = cliBuild(); } catch (error) { console.error(error.message); process.exit(1); }
  const dll = build.dll;
  console.log(describeBuild(build));
  console.log(`${workers} worker(s): ${availableParallelism()} cores, ${(freemem() / 2 ** 30).toFixed(1)} GB free`
    + `${process.env.AMPLE_VECTORS_JOBS ? ' (AMPLE_VECTORS_JOBS)' : `, ${GB_PER_WORKER} GB per worker above a reserve of ${RESERVE_GB} GB`}`);
  // the sections switch is on for the vectors: the filter 2.0 (model) is behind it, and a plain block sounds the same with it
  const env = { ...process.env, AMPLE_EXPERIMENTAL: [process.env.AMPLE_EXPERIMENTAL, 'sections'].filter(Boolean).join(',') };
  const packs = join(root, 'spec-tests/drum-kit-folders/audio-packs');
  const tools = {
    cli: (args, cwd) => run('dotnet', [dll, ...args], { cwd, env: { ...env, AMPLE_PACKS: packs } }),
    // the seed the build gave the block 'fx' (printed by the CLI); a failed run gives no seed, as before
    seedOf: async (song, cwd) => /seed of fx: ([0-9]+)/.exec(((r) => r.stdout + r.stderr)(await run('dotnet', [dll, 'seed', song, 'fx'], { cwd }).catch((e) => e)))?.[1],
  };
  const todo = jobs(only).filter((j) => j.picked && (!prefixes || prefixes.some((p) => j.key.startsWith(p))));
  if (prefixes && !todo.length) { console.error(`--only ${prefixes.join(',')}: no case key starts with that`); process.exit(1); }
  if (prefixes) console.log(`DEV MODE (--only): ${todo.length} case(s); the others keep their stored output. The engine hash is not written: `
    + 'after an engine change tools/vectors-sync.mjs --check stays stale until a full run.');
  const existing = readVectors(target) ?? { cases: {} };
  const base = mkdtempSync(join(tmpdir(), 'ample-vec-')), started = Date.now();
  const results = new Array(todo.length);
  let printed = 0;
  const flush = () => {   // the lines in the order of the list, as soon as every case before them is done
    for (; printed < todo.length && results[printed]; printed++) {
      const r = results[printed];
      if (r.error) console.error(r.error); else console.log(r.line);
    }
  };
  try {
    await tools.cli(['new', 'p'], base);
    const template = join(base, 'p');
    let next = 0, stopped = null;
    const worker = async () => {
      for (let i = next++; i < todo.length && !stopped; i = next++) {
        const job = todo[i], work = join(base, `case-${i}`);
        await roomForAnother();
        cpSync(template, work, { recursive: true });
        try { results[i] = await job.make(tools, work); } catch (error) {
          results[i] = { error: job.fullError ? `${job.key}: FAILED ${String(error.stdout || error.stderr || error.message).slice(-500)}`
            : `${job.key}: FAILED ${String(error.stderr || error.message).split('\n')[0]}` };
        } finally { rmSync(work, { recursive: true, force: true }); }
        flush();
      }
    };
    // a worker that fails outside a case (a folder that cannot be copied or removed) stops the others: no new cases, the running CLI processes
    // are ended, and every worker has returned before the finally removes the folders
    const stop = (error) => { stopped ??= error; for (const child of running) child.kill(); throw error; };
    await Promise.allSettled(Array.from({ length: Math.min(workers, todo.length) }, () => worker().catch(stop)));
    if (stopped) throw stopped;
  } finally { rmSync(base, { recursive: true, force: true }); }
  // into the JSON in the order of the list (the order of a sequential run); a failed case keeps what was stored
  todo.forEach((job, i) => { if (results[i]?.entry) (existing[job.store] ||= {})[job.key] = results[i].entry; });
  // an odd case that is no longer in the list goes (the store is generated from ODD_CONTEXTS and ODD_CASES only)
  const oddKeys = new Set(jobs([]).filter((j) => j.store === 'oddContext').map((j) => j.key));
  for (const key of Object.keys(existing.oddContext || {})) if (!oddKeys.has(key)) delete existing.oddContext[key];
  existing.signal = { seconds: CONFORMANCE_SECONDS, note: 'testSignal() of web/lib/dsp-references.mjs, quantized to 16 bit (the server input)' };
  existing.generator = 'node tools/gen-dsp-vectors.mjs';
  writeVectors(existing, target);   // throws, naming the shard, when one is over 50 MB (#2483)
  const seconds = (Date.now() - started) / 1000, failed = results.filter((r) => r?.error).length;
  console.log(`${todo.length} case(s) in ${seconds.toFixed(1)} s with ${Math.min(workers, todo.length)} worker(s) (${(seconds / Math.max(1, todo.length)).toFixed(2)} s per case)`
    + `${failed ? `, ${failed} FAILED` : ''}`);
  console.log(`wrote ${target}`);
  // a failed case keeps an old vector: the run is not a success, so tools/vectors-sync.mjs does not mark the file current
  if (failed) { console.error(`${failed} case(s) FAILED: the file keeps their old vectors`); process.exit(1); }
}
