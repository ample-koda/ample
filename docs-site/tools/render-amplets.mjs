// Renders the songs of `{{amplet+ ...}}` blocks in content/ to audio/am-<hash>.mp3 with the real command line, about -16 LUFS.
//   node tools/render-amplets.mjs [--check]   (--check only runs `ample check`)
// Needs a built src/Ample.Cli (Debug) and ffmpeg on the PATH.
import fs from 'node:fs'; import path from 'node:path'; import os from 'node:os'; import { execFileSync } from 'node:child_process'; import { fileURLToPath } from 'node:url';
import { amId } from '../lib/md.mjs';
const here = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..'), repo = path.resolve(here, '..');
const cli = path.join(repo, 'src/Ample.Cli/bin/Debug/net9.0/Ample.Cli.exe'), checkOnly = process.argv.includes('--check');
const files = (d) => fs.readdirSync(d, { withFileTypes: true }).flatMap((e) => e.isDirectory() ? files(path.join(d, e.name)) : e.name.endsWith('.md') ? [path.join(d, e.name)] : []);
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'amplets-')); let n = 0;
for (const f of files(path.join(here, 'content'))) {
  for (const m of fs.readFileSync(f, 'utf8').replace(/\r\n/g, '\n').matchAll(/\{\{amplet\+[^\n}]*\}\}\n([\s\S]*?)\n\{\{\/amplet\}\}/g)) {
    const code = m[1], id = amId(code), song = path.join(tmp, id + '.amplet');
    fs.writeFileSync(song, code + '\n');
    const out = execFileSync(cli, ['check', song, '--app', repo], { encoding: 'utf8' });
    if (!/no problems/.test(out)) throw new Error(path.basename(f) + ' ' + id + ': ' + out.trim());
    if (checkOnly) { console.log('ok', id); continue; }
    const wav = path.join(tmp, id + '.wav'), mp3 = path.join(here, 'audio', 'am-' + id + '.mp3');
    const log = execFileSync(cli, ['build', song, '--app', repo, '--out', wav], { encoding: 'utf8', stdio: 'pipe' });
    execFileSync('ffmpeg', ['-y', '-hide_banner', '-loglevel', 'error', '-i', wav, '-af', 'loudnorm=I=-16:TP=-1.5:LRA=11', '-b:a', '128k', mp3]);
    console.log('rendered', path.relative(here, mp3), (log.match(/peak [^,]+/) || [''])[0]); n++;
  }
}
console.log(n + ' rendered');
