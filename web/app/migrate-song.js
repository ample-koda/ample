// "Bring a song from another program" (issue 65): one MIDI file with the notes and a WAV per track become a new song with a line per track, connected to a mixer and a master.
// It reads no project file of another program. Nothing goes into the project before "Make the song", and when that does not work what was copied is taken away again.
import { api } from './api.js';
import { el, toast } from './ui.js';
import { chosenRow, safeFileName, songNameOf, sortFiles, stemOf } from '../lib/migrate-files.mjs';

export function openMigration(dropped = []) {
  document.querySelector('#migrate')?.close();
  let midi = null, audio = [], info = null, busy = false, asked = 0;
  const chosen = new Map();   // row -> { bring, becomes }: what the person set; the list is drawn from it, so a file that comes later or a failure changes no choice
  const choose = (key, change) => chosen.set(key, { ...chosen.get(key), ...change });
  const problems = el('div', { id: 'migrate-problems', role: 'status', 'aria-live': 'polite' });
  const list = el('div', { id: 'migrate-list' });
  const about = el('p', { className: 'note', id: 'migrate-about' });
  const picker = el('input', { type: 'file', multiple: true, accept: '.mid,.midi,.wav', hidden: true, 'aria-label': 'Choose the files' });
  const drop = el('button', { type: 'button', id: 'migrate-drop', onclick: () => picker.click() });
  const name = el('input', { id: 'migrate-name', type: 'text', value: '', 'aria-label': 'Name of the song' });
  const make = el('button', { type: 'button', id: 'migrate-make', className: 'primary', textContent: 'Make the song', disabled: true });
  const cancel = el('button', { type: 'button', textContent: 'Cancel', onclick: () => box.close() });
  const box = el('dialog', { id: 'migrate', className: 'tx-dialog wf-dialog', 'aria-label': 'Bring a song from another program' }, [
    el('div', { className: 'tx-head' }, [el('h2', { textContent: 'Bring a song from another program' })]),
    el('div', { className: 'tx-body wf-body' }, [
      el('p', { textContent: '1. In the other program, export the notes as one MIDI file, and every track as a WAV of its own that starts at the beginning of the song.' }),
      el('p', { textContent: '2. Drop the files here. Only the MIDI file or only the WAV files works too.' }), drop, picker, problems,
      el('p', { textContent: '3. This is what each track becomes.' }), list, about,
      el('p', { className: 'note', textContent: 'Effects, automation and plugins are not copied. You still hear them in the WAV files.' }),
    ]),
    el('div', { className: 'tx-foot' }, [el('label', {}, ['Name ', name]), el('span', { className: 'sp' }), cancel, make]),
  ]);

  async function take(files) {
    const sorted = sortFiles(files, midi), newMidi = sorted.midi !== midi;
    if (newMidi) for (const key of [...chosen.keys()]) if (key.startsWith('track:')) chosen.delete(key);   // other tracks
    midi = sorted.midi;
    audio = [...audio.filter((a) => !sorted.audio.some((b) => b.name === a.name)), ...sorted.audio];
    problems.replaceChildren(...sorted.refused.map(({ file, why }) => el('p', { className: 'note keyconflict', textContent: `${file.name}: ${why}.` })));
    if (!name.value && (midi || audio.length)) name.value = songNameOf((midi ?? audio[0]).name);
    if (midi && (newMidi || sorted.audio.length)) await readMidi();
    paint();
  }
  async function readMidi() {
    const mine = ++asked, query = audio.map((a) => `audio=${encodeURIComponent(stemOf(a.name))}`).join('&');
    try {
      const answer = await api.postBinary(`/api/migrate/midi?${query}`, midi);
      if (mine === asked) info = answer;
    } catch (error) {
      if (mine !== asked) return;
      problems.append(el('p', { className: 'note keyconflict', textContent: `${midi.name}: ${error.message}` }));
      midi = null; info = null;
    }
  }
  function paint() {
    const count = `${audio.length} WAV file${audio.length === 1 ? '' : 's'}`;
    drop.textContent = midi || audio.length ? [midi?.name, audio.length ? count : null].filter(Boolean).join(' · ') : 'Drop the files here, or click to choose them';
    const rows = audio.map((file) => row(`audio:${file.name}`, stemOf(file.name), 'WAV, one line'));
    for (const track of info?.tracks ?? []) {
      const kinds = [...info.instruments, { id: 'notes', label: 'Notes only, no sound' }];
      const key = `track:${track.index}`, now = chosenRow(chosen, key, track.becomes).becomes;
      const choice = el('select', { 'data-track': String(track.index), 'aria-label': `Instrument of ${track.name}`, disabled: busy, onchange: () => choose(key, { becomes: choice.value }) },
        kinds.map((kind) => el('option', { value: kind.id, textContent: kind.label, selected: kind.id === now })));
      rows.push(row(`track:${track.index}`, track.name, `${track.notes} note${track.notes === 1 ? '' : 's'}`, choice));
    }
    list.replaceChildren(...rows);
    const more = info?.changes ? `, ${info.changes} change${info.changes === 1 ? '' : 's'} later` : '';
    about.textContent = info ? `${Math.round(info.tempo * 100) / 100} BPM, ${info.meter}${more}` : audio.length ? 'Without a MIDI file the song starts at 120 BPM.' : '';
    make.disabled = busy || !(midi || audio.length);
  }
  function row(key, title, text, control = null) {
    const check = el('input', { type: 'checkbox', checked: chosenRow(chosen, key).bring, disabled: busy, 'data-row': key, 'aria-label': `Bring ${title}`,
      onchange: () => choose(key, { bring: check.checked }) });
    const beside = control ? [control, el('span', { className: 'note', textContent: text })] : [el('span', { textContent: text })];
    return el('div', { className: 'wf-row' }, [el('label', {}, [check, ` ${title}`]), ...beside]);
  }
  const wanted = (key) => chosenRow(chosen, key).bring;

  make.onclick = async () => {
    const song = songNameOf(name.value), copied = [], taken = new Set();
    busy = true; paint(); cancel.disabled = true;
    const folder = `assets/${song}`;
    const copy = async (file) => {
      about.textContent = `Copying ${file.name}...`;
      const made = await api.uploadProject(new File([file], safeFileName(file.name, taken), { type: file.type }), folder, 'rename', () => {});
      copied.push(made.path);
      return made.path;
    };
    try {
      const choices = (info?.tracks ?? []).filter((t) => wanted(`track:${t.index}`))
        .map((t) => ({ track: t.index, instrument: chosenRow(chosen, `track:${t.index}`, t.becomes).becomes }));
      const midiPath = choices.length ? await copy(midi) : null;
      const sounds = [];
      for (const file of audio) if (wanted(`audio:${file.name}`)) sounds.push({ name: stemOf(file.name), path: await copy(file) });
      const made = await api.post('/api/migrate/song', { name: song, midi: midiPath, choices, audio: sounds });
      box.close();
      document.dispatchEvent(new CustomEvent('ample:open', { detail: made.path }));
      toast([`Made ${made.path}: ${made.lines.length} line${made.lines.length === 1 ? '' : 's'} in the mixer.`, ...made.notes].join(' '));
    } catch (error) {
      for (const path of copied) await api.deleteProjectFile(path).catch(() => {});   // nothing stays behind of a song that was not made
      if (copied.length) await api.deleteProjectFolder(folder).catch(() => {});
      problems.replaceChildren(el('p', { className: 'note keyconflict', textContent: error.message || String(error) }));
    } finally { busy = false; cancel.disabled = false; paint(); }
  };
  picker.onchange = () => { take([...picker.files]); picker.value = ''; };
  box.addEventListener('dragover', (event) => { event.preventDefault(); event.dataTransfer.dropEffect = 'copy'; drop.classList.add('over'); });
  box.addEventListener('dragleave', () => drop.classList.remove('over'));
  box.addEventListener('drop', (event) => { event.preventDefault(); event.stopPropagation(); drop.classList.remove('over'); if (!busy) take([...event.dataTransfer.files]); });
  box.addEventListener('cancel', (event) => { if (busy) event.preventDefault(); });
  box.addEventListener('close', () => box.remove());
  document.body.append(box);
  paint();
  box.showModal();
  drop.focus();
  if (dropped.length) take([...dropped]);
}
