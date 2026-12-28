// Fetches the audio packs listed in audio-packs/packs.json into audio-packs/<tier>/<pack>/<set>/ as 16-bit mono WAV files named for AMPLE
// (drums: kick.wav, snare.wav ...; pitched sets: c4.wav, f#3.wav ...; extra layers and round robins: kick_v2_r1.wav), with the licence text,
// a SOURCE file and a set.json next to them. Only the files a set needs are downloaded (a partial git clone), so a pack costs megabytes, not gigabytes.
// Usage: node tools/fetch-audio-packs.mjs [--dry-run] [--no-sizes] [--into] [pack-id ...]   (no ids: every pack of the manifest)
//   --dry-run   prints the number of files and the estimated size per pack and writes nothing (see audio-packs/README.md)
//   --no-sizes  with --dry-run: only count files (reading sizes can make git download the matched files into the cache)
//   --into      install into the repository audio-packs folder (the default is the user-level AMPLE home)
// Environment: AMPLE_PACK_CACHE (clone cache; choose a folder on a drive with enough space), AMPLE_FFMPEG, AMPLE_PACK_BASE (default https://github.com/).
// Needs git and ffmpeg. The audio itself is not committed (audio-packs/.gitignore); the manifest, licences and sources are.

import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { execFileSync } from 'node:child_process';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
/**
 * The folder of the user's packs, where AMPLE looks for them (AmpleHome.DefaultPath in C#): AMPLE_HOME, or `ample` in the local application data of the
 * platform as .NET names it: %LOCALAPPDATA% on Windows, ~/Library/Application Support on a Mac, $XDG_DATA_HOME or ~/.local/share elsewhere.
 */
export function defaultPacksFolder(env, platform = process.platform) {
  if (env.AMPLE_HOME) return path.join(env.AMPLE_HOME, 'audio-packs');
  const home = env.HOME || env.USERPROFILE || '.';
  let data = path.isAbsolute(env.XDG_DATA_HOME ?? '') ? env.XDG_DATA_HOME : path.join(home, '.local', 'share');
  if (platform === 'win32') data = env.LOCALAPPDATA || path.join(env.USERPROFILE || home, 'AppData', 'Local');
  else if (platform === 'darwin') data = path.join(home, 'Library', 'Application Support');
  return path.join(data, 'ample', 'audio-packs');
}

const NOTES = ['c', 'c#', 'd', 'd#', 'e', 'f', 'f#', 'g', 'g#', 'a', 'a#', 'b'];
export const noteName = (midi) => `${NOTES[midi % 12]}${Math.floor(midi / 12) - 1}`;
/** The MIDI number of a note name ("c4" is 60, "a#3" and "bb3" are 58), or null. */
export function midiOf(name) {
  const m = /^([a-g])([#b]?)(-?\d)$/.exec(String(name).toLowerCase());
  if (!m) return null;
  return NOTES.indexOf(m[1]) + (m[2] === '#' ? 1 : m[2] === 'b' ? -1 : 0) + (Number(m[3]) + 1) * 12;
}

/** A file or folder name the tool writes: letters, digits, # _ . - only, at most 64 characters, never "." or "..". */
export const safeName = (name) => typeof name === 'string' && /^[a-z0-9#_.-]{1,64}$/i.test(name) && name !== '.' && name !== '..';

/** The path of name inside folder, or null when name is not a safe name or the path would leave the folder. */
export function inside(folder, name) {
  if (!safeName(name)) return null;
  const base = path.resolve(folder);
  const full = path.resolve(base, name);
  const rel = path.relative(base, full);
  return rel && !rel.startsWith('..') && !path.isAbsolute(rel) && !rel.includes(path.sep) ? full : null;
}

/** Packs whose author only says they are free, with no licence text: the one list that lets such a pack into the free tier (licenseKind "free"). */
export const FREE_WITHOUT_LICENCE = ['tr-808'];

/** A free-tier licence must say CC0 or public domain, unless the pack is in FREE_WITHOUT_LICENCE; anything else belongs to the licensed tier (attribution) or is unverified. */
export const licenceIsFree = (text, id) => /\bCC0\b|public domain/i.test(String(text ?? '')) || FREE_WITHOUT_LICENCE.includes(id);

/** Splits paths into command lines of at most `limit` characters (the Windows limit is about 32k; stay far below it). */
export function batches(paths, limit = 6000) {
  const out = [];
  let cur = [];
  let len = 0;
  for (const p of paths) {
    if (cur.length && len + p.length + 3 > limit) { out.push(cur); cur = []; len = 0; }
    cur.push(p);
    len += p.length + 3;
  }
  if (cur.length) out.push(cur);
  return out;
}

const sortedUnique = (nums) => [...new Set(nums)].sort((a, b) => a - b);

/**
 * Turns the rules of a set into the files to take: [{ file, name, vl, rr }] and the numbers for set.json.
 * Plain rules (no `vlGroup` or `rrGroup`) behave as before: the first match of each target name wins.
 * Layered rules name the regex groups that hold the source layer (`vlGroup`) and round robin (`rrGroup`) numbers and use {vl} and {rr} in `to`:
 * {vl} becomes `_v<L>` and {rr} becomes `_r<R>` (nothing for 1), so layer 1 round robin 1 is the plain name. Source numbers are sorted and re-indexed
 * 1-based in ascending order, so output names do not depend on the source numbering or the order of the file list. `layerMap` (source layer numbers, ascending)
 * picks which source layers are taken; `rrTake` caps the round robins per layer.
 */
export function planSet(tree, set) {
  const sortedTree = [...tree].sort();
  const files = [];
  const taken = (name) => files.some((f) => f.name === name);
  let layersOffered = 1;
  let layersTaken = 1;
  let roundRobinsTaken = 1;
  for (const rule of set.files) {
    const re = new RegExp(`^${rule.from}$`);
    const layered = rule.vlGroup != null || rule.rrGroup != null;
    const hits = [];
    for (const file of sortedTree) {
      const m = re.exec(file);
      if (!m) continue;
      const baseTo = rule.to.replace(/\{vl\}|\{rr\}/g, '');
      let name = baseTo.replace(/\$(\d)/g, (_, i) => (rule.lower === false ? m[+i] : m[+i].toLowerCase()));
      if (rule.midi) name = noteName(Number(name));   // "60" becomes "c4"
      if (rule.index) name = noteName(rule.index.base + rule.index.step * Number(name));   // "003" with base 21 and step 2 becomes key 27
      if (rule.shift) {   // a source that names its notes an octave low ("A2" for the A below middle C) gets "shift": 12
        const midi = midiOf(name);
        if (midi == null) continue;
        name = noteName(midi + rule.shift);
      }
      // vlNames turns named layers ("p", "f") into numbers in the order given; a name not in the list is not taken
      const sv = rule.vlGroup == null ? 1 : rule.vlNames ? rule.vlNames.indexOf(m[rule.vlGroup].toLowerCase()) + 1 : Number(m[rule.vlGroup]);
      if (sv < 1) continue;
      hits.push({ file, name, sv, sr: rule.rrGroup != null ? Number(m[rule.rrGroup]) : 1 });
    }
    if (!layered) {
      for (const h of hits) if (!taken(h.name)) files.push({ file: h.file, name: h.name, vl: 1, rr: 1 });
      continue;
    }
    const byName = new Map();
    for (const h of hits) byName.set(h.name, [...(byName.get(h.name) ?? []), h]);
    for (const [name, list] of [...byName].sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0))) {
      const allLayers = sortedUnique(list.map((h) => h.sv));
      layersOffered = Math.max(layersOffered, allLayers.length);
      const layers = rule.layerMap ? sortedUnique(rule.layerMap).filter((n) => allLayers.includes(n)) : allLayers;
      layers.forEach((srcLayer, li) => {
        const rrs = sortedUnique(list.filter((h) => h.sv === srcLayer).map((h) => h.sr)).slice(0, rule.rrTake ?? Infinity);
        rrs.forEach((srcRr, ri) => {
          const h = list.find((x) => x.sv === srcLayer && x.sr === srcRr);
          const vl = li + 1;
          const rr = ri + 1;
          const target = withSuffix(name, vl, rr, rule.to);
          if (!taken(target)) files.push({ file: h.file, name: target, vl, rr });
          layersTaken = Math.max(layersTaken, vl);
          roundRobinsTaken = Math.max(roundRobinsTaken, rr);
        });
      });
    }
  }
  return { files, meta: { layersOffered: set.offers?.layers ?? layersOffered, layersTaken, roundRobinsTaken, ...(set.gain == null ? {} : { gain: set.gain }) } };
}

/** The note name of a taken file without its layer and round robin suffix ("a3_v2_r2" is "a3"). */
export const baseOf = (name) => name.replace(/(_v\d+)?(_r\d+)?$/, '');

/** The rate every converted file has (see convert). */
export const RATE = 44100;

/** The number of frames of a 16-bit mono or stereo WAV (its data chunk), or null when the file is not one. */
export function wavFrames(bytes) {
  if (bytes.length < 12 || bytes.toString('latin1', 0, 4) !== 'RIFF' || bytes.toString('latin1', 8, 12) !== 'WAVE') return null;
  let channels = 0;
  let bits = 0;
  for (let at = 12; at + 8 <= bytes.length;) {
    const id = bytes.toString('latin1', at, at + 4);
    const size = bytes.readUInt32LE(at + 4);
    if (id === 'fmt ' && at + 24 <= bytes.length) { channels = bytes.readUInt16LE(at + 10); bits = bytes.readUInt16LE(at + 22); }
    if (id === 'data') return (channels === 1 || channels === 2) && bits === 16 ? Math.floor(Math.min(size, bytes.length - at - 8) / (2 * channels)) : null;
    at += 8 + size + (size % 2);
  }
  return null;
}

/**
 * The text of the SFZ file of a set that has `sfz` in packs.json. One region per taken file. Key ranges are split halfway between the recorded
 * notes (a key exactly halfway goes to the higher note, which is then played lower); `keys.below` and `keys.above` stretch the lowest and the highest
 * note. `velocity` gives the MIDI velocity range per layer (a note without a layer gives its range to the nearest lower layer, or the next one up);
 * round robins become seq_length and seq_position. Per file, `regions` holds what tools/analyze-sample-loops.mjs measured on the converted file:
 * `frames`, `tune` (cents) and `loop` ([start, end, crossfade] in frames; end is exclusive, the way AMPLE reads loop_end).
 * A loop is written only when the converted file has exactly the measured number of frames and the loop fits in it; anything else goes into `problems`.
 * @param {object} set the set of packs.json
 * @param {{name: string, vl: number, rr: number}[]} files the taken files (planSet)
 * @param {(name: string) => number | null} framesOf the frame count of a converted file
 */
export function sfzText(set, files, framesOf) {
  const spec = set.sfz;
  const problems = [];
  const roots = sortedUnique(files.map((f) => midiOf(baseOf(f.name))).filter((m) => m != null));
  const range = (root) => {
    const i = roots.indexOf(root);
    const lo = i === 0 ? root - (spec.keys?.below ?? 0) : Math.ceil((roots[i - 1] + root) / 2);
    const hi = i === roots.length - 1 ? root + (spec.keys?.above ?? 0) : Math.ceil((root + roots[i + 1]) / 2) - 1;
    return [Math.max(0, lo), Math.min(127, hi)];
  };
  const lines = [`// ${spec.title ?? set.name}: written by tools/fetch-audio-packs.mjs from audio-packs/packs.json; edit there.`, '<global>'];
  for (const [k, v] of Object.entries(spec.global ?? {})) lines.push(`${k}=${v}`);
  const sorted = [...files].sort((a, b) => midiOf(baseOf(a.name)) - midiOf(baseOf(b.name)) || a.vl - b.vl || a.rr - b.rr);
  for (const f of sorted) {
    const root = midiOf(baseOf(f.name));
    if (root == null) { problems.push(`${f.name}: not a note name`); continue; }
    const same = sorted.filter((g) => baseOf(g.name) === baseOf(f.name));
    const layers = sortedUnique(same.map((g) => g.vl));
    const li = layers.indexOf(f.vl);
    const vel = (l) => spec.velocity?.[l - 1] ?? [0, 127];
    const lovel = li === 0 ? 0 : vel(f.vl)[0];
    const hivel = li === layers.length - 1 ? 127 : vel(layers[li + 1])[0] - 1;
    const rrs = same.filter((g) => g.vl === f.vl).length;
    const [lokey, hikey] = range(root);
    const r = spec.regions?.[f.name] ?? {};
    lines.push('<region>', `sample=${f.name}.wav`, `lokey=${lokey}`, `hikey=${hikey}`, `pitch_keycenter=${root}`, `lovel=${lovel}`, `hivel=${hivel}`);
    if (rrs > 1) lines.push(`seq_length=${rrs}`, `seq_position=${f.rr}`);
    if (r.tune) lines.push(`tune=${r.tune}`);
    const volume = (spec.layerVolume?.[f.vl - 1] ?? 0) + (r.volume ?? 0);
    if (volume) lines.push(`volume=${volume}`);
    if (r.loop) {
      const [start, end, crossfade] = r.loop;
      const frames = framesOf(f.name);
      if (frames == null) problems.push(`${f.name}: no converted file, loop left out`);
      else if (frames !== r.frames) problems.push(`${f.name}: ${frames} frames, the loop was measured on ${r.frames}; loop left out`);
      else if (!(crossfade > 0 && crossfade <= start && start < end && end <= frames && end - start >= 2 * crossfade)) problems.push(`${f.name}: loop ${r.loop} does not fit; left out`);
      else lines.push('loop_mode=loop_continuous', `loop_start=${start}`, `loop_end=${end}`, `loop_crossfade=${(crossfade / RATE).toFixed(6)}`);
    }
  }
  return { text: `${lines.join('\n')}\n`, problems };
}

/** The placeholders stand at the end of `to` (for example "$1{vl}{rr}"); {vl} and {rr} expand in the order they appear after the name. */
function withSuffix(name, vl, rr, template) {
  const tail = template.slice(Math.min(...['{vl}', '{rr}'].map((p) => (template.includes(p) ? template.indexOf(p) : template.length))));
  return name + tail.replace(/\{vl\}/g, vl > 1 ? `_v${vl}` : '').replace(/\{rr\}/g, rr > 1 ? `_r${rr}` : '');
}

function main() {
  const args = process.argv.slice(2);
  const dry = args.includes('--dry-run');
  const noSizes = args.includes('--no-sizes');
  const intoRepository = args.includes('--into');
  const wanted = args.filter((a) => !a.startsWith('--'));
  const packsDir = path.join(root, 'audio-packs');
  const manifest = JSON.parse(fs.readFileSync(process.env.AMPLE_PACKS_JSON || path.join(packsDir, 'packs.json'), 'utf8'));
  const cache = process.env.AMPLE_PACK_CACHE || path.join(os.tmpdir(), 'ample-pack-cache');
  const ffmpeg = process.env.AMPLE_FFMPEG || 'ffmpeg';
  const base = process.env.AMPLE_PACK_BASE || 'https://github.com/';
  const packsOut = process.env.AMPLE_PACK_OUT || (intoRepository ? packsDir : defaultPacksFolder(process.env));
  const phase = (label, action) => {
    console.log(`  ${label}: started`);
    const started = Date.now();
    try {
      const result = action();
      const elapsed = Date.now() - started;
      console.log(`  ${label}: done in ${elapsed} ms`);
      if (!dry) {
        fs.mkdirSync(packsOut, { recursive: true });
        fs.appendFileSync(path.join(packsOut, 'fetch-audio-packs-metrics.tsv'), `${new Date().toISOString()}\t${label}\t${elapsed}\tok\n`);
      }
      return result;
    } catch (error) {
      const elapsed = Date.now() - started;
      console.log(`  ${label}: failed after ${elapsed} ms`);
      if (!dry) {
        fs.mkdirSync(packsOut, { recursive: true });
        fs.appendFileSync(path.join(packsOut, 'fetch-audio-packs-metrics.tsv'), `${new Date().toISOString()}\t${label}\t${elapsed}\tfailed\n`);
      }
      throw error;
    }
  };

  const run = (cmd, a, cwd) => {
    for (let attempt = 1; ; attempt++) {
      try {
        return execFileSync(cmd, a, { cwd, stdio: ['ignore', 'pipe', 'pipe'], maxBuffer: 1 << 28 }).toString();
      } catch (e) {
        // A partial clone fetches missing files on demand; that can fail now and then, so try again.
        if (attempt >= 4) throw new Error(`${cmd} operation failed after ${attempt} attempts (exit ${e.status ?? 'unknown'}).`);
        console.log(`  ${cmd} operation failed (attempt ${attempt}/4); retrying.`);
      }
    }
  };
  const clone = (repo, label) => {
    const dir = path.join(cache, repo.replace(/[^a-z0-9.-]/gi, '_'));
    if (!fs.existsSync(dir)) {
      console.log(`${label}: cloning source repository`);
      fs.mkdirSync(cache, { recursive: true });
      run('git', ['clone', '-q', '--filter=blob:none', '--no-checkout', `${base}${repo}${base.startsWith('http') ? '.git' : ''}`, dir]);
      // A partial clone lazily fetches each missing blob on checkout; git's own auto-gc can fire mid-fetch (once enough loose objects pile up)
      // and race with that lazy fetch, failing it with "unable to read sha1 file" for objects that are perfectly fetchable on retry. Disabled here.
      run('git', ['config', 'gc.auto', '0'], dir);
    }
    return dir;
  };
  // Mono unless the set says "channels": 2 (a spaced stereo pair whose mono sum would cancel part of the sound).
  const convert = (from, to, channels = 1) => {
    fs.mkdirSync(path.dirname(to), { recursive: true });
    run(ffmpeg, ['-y', '-hide_banner', '-loglevel', 'error', '-i', from, '-ac', String(channels === 2 ? 2 : 1), '-ar', '44100', '-sample_fmt', 's16', to]);
  };
  const sizeOf = (repoDir, paths) => {
    let total = 0;
    for (const b of batches(paths)) {
      for (const line of run('git', ['ls-tree', '-r', '-l', 'HEAD', '--', ...b], repoDir).split('\n').filter(Boolean)) total += Number(line.split(/\s+/)[3]) || 0;
    }
    return total;
  };

  for (const pack of manifest.packs) {
    if (wanted.length && !wanted.includes(pack.id)) continue;
    if (pack.tier === 'free' && !licenceIsFree(pack.license, pack.id)) {
      console.error(`${pack.id}: refused, tier free needs a CC0 or public domain licence (move it to tier licensed or unverified)`);
      process.exitCode = 1;
      continue;
    }
    const out = path.join(packsOut, pack.tier, pack.id);
    const label = `${pack.tier}/${pack.id}`;
    console.log(`${label}: reading source index`);
    const repoDir = phase(`${label} source index`, () => clone(pack.repo, label));
    const tree = phase(`${label} source listing`, () => run('git', ['ls-tree', '-r', '--name-only', 'HEAD'], repoDir).split('\n').filter(Boolean));
    const plans = [];
    for (const set of pack.sets) {
      const plan = planSet(tree, set);
      if (!plan.files.length) { console.error(`${pack.id}/${set.name}: no files matched`); process.exitCode = 1; continue; }
      console.log(`  ${set.name}: ${plan.files.length} source files planned`);
      plans.push([set, plan]);
    }
    const all = plans.flatMap(([, p]) => p.files.map((f) => f.file));
    // Names come from the manifest and from the file names of the source repository: every one must stay inside its folder.
    const badName = plans.flatMap(([set, p]) => [set.name, set.sfz?.file, ...p.files.map((f) => `${f.name}.wav`)].filter((n) => n !== undefined && !inside(path.join(out, 'x'), n)));
    if (badName.length) { console.error(`${label}: refused, names that would leave the pack folder: ${badName.slice(0, 5).join(', ')}`); process.exitCode = 1; continue; }
    const maxFiles = pack.maxFiles ?? 2000;
    if (all.length > maxFiles) { console.error(`${label}: refused, ${all.length} files is over maxFiles ${maxFiles}`); process.exitCode = 1; continue; }
    const wantSizes = !noSizes && (dry || pack.maxMB != null);
    const bytes = wantSizes ? sizeOf(repoDir, all) : null;
    const mb = bytes == null ? 'size unknown' : `about ${(bytes / 1048576).toFixed(1)} MB of source files`;
    if (pack.maxMB != null && bytes != null && bytes / 1048576 > pack.maxMB) {
      console.error(`${pack.tier}/${pack.id}: refused, ${all.length} files, ${mb} is over maxMB ${pack.maxMB}`);
      process.exitCode = 1;
      continue;
    }
    if (dry) { console.log(`${label}: ${all.length} files, ${mb} (dry run, nothing written)`); continue; }

    let made = 0;
    // The bytes really written count, not what the source says: a cap on the converted output (maxOutMB, default four times maxMB, else 4 GB).
    const outCap = (pack.maxOutMB ?? (pack.maxMB != null ? pack.maxMB * 4 : 4096)) * 1048576;
    let outBytes = 0;
    for (const [set, plan] of plans) {
      console.log(`  ${set.name}: checking out ${plan.files.length} source files`);
      phase(`${label}/${set.name} checkout`, () => { for (const b of batches(plan.files.map((f) => f.file))) run('git', ['checkout', 'HEAD', '--', ...b], repoDir); });
      let setMade = 0;
      phase(`${label}/${set.name} conversion (${plan.files.length} files)`, () => {
        for (const f of plan.files) {
          const target = path.join(out, set.name, `${f.name}.wav`);
          convert(path.join(repoDir, f.file), target, set.channels);
          outBytes += fs.statSync(target).size;
          if (outBytes > outCap) throw new Error(`${label}: stopped, the converted files are over ${outCap / 1048576} MB`);
          made++;
          setMade++;
          if (setMade % 25 === 0 || setMade === plan.files.length) console.log(`  ${set.name}: converted ${setMade}/${plan.files.length}`);
        }
      });
      fs.writeFileSync(path.join(out, set.name, 'set.json'), `${JSON.stringify(plan.meta, null, 2)}\n`);
      if (set.sfz) {
        const setDir = path.join(out, set.name);
        const { text, problems } = sfzText(set, plan.files, (name) => {
          const wav = inside(setDir, `${name}.wav`);
          return wav && fs.existsSync(wav) ? wavFrames(fs.readFileSync(wav)) : null;
        });
        fs.writeFileSync(inside(setDir, set.sfz.file), text);
        for (const p of problems) console.error(`  ${set.name}: ${p}`);
        if (problems.length) process.exitCode = 1;
      }
    }
    for (const [name, text] of Object.entries(pack.documents ?? {})) fs.writeFileSync(path.join(out, name), text);
    if (!licenceIsFree(pack.license, pack.id) && !(pack.documents ?? {})['ATTRIBUTION.md']) {
      fs.writeFileSync(path.join(out, 'ATTRIBUTION.md'), `# Attribution\n\n${pack.title} by ${pack.author}, ${pack.url}\nLicence: ${pack.license}\n`);
    }
    if (pack.licenseFile) {
      run('git', ['checkout', 'HEAD', '--', pack.licenseFile], repoDir);
      fs.copyFileSync(path.join(repoDir, pack.licenseFile), path.join(out, 'LICENSE.txt'));
    }
    const stereo = plans.filter(([set]) => set.channels === 2).map(([set]) => set.name);
    const wavKind = stereo.length ? `16-bit 44.1 kHz WAV, mono (stereo: ${stereo.join(', ')})` : '16-bit mono 44.1 kHz WAV';
    const source = [`# ${pack.title}`, '', `- Source: ${pack.url}`, `- Licence: ${pack.license}`, `- Author: ${pack.author}`, `- ${pack.note}`, `- Tier: ${pack.tier}`,
      `- Fetched with tools/fetch-audio-packs.mjs: ${made} files, converted to ${wavKind}.`];
    fs.writeFileSync(path.join(out, 'SOURCE.md'), `${source.join('\n')}\n`);
    console.log(`${label}: complete, ${made} files across ${plans.length} sets`);
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) main();
