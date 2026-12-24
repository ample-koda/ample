// Which files the assistant "Bring a song from another program" takes, and what is wrong with the others. No DOM. The song itself is made by the server (SongMigration).

export const stemOf = (name) => String(name).replace(/^.*[\\/]/, '').replace(/\.[^.]*$/, '');
const extension = (name) => (/\.([^.\\/]+)$/.exec(String(name))?.[1] ?? '').toLowerCase();
/** The project files of other programs people try first: they get the explanation and no error. */
const PROJECTS = new Set(['flp', 'als', 'logicx', 'cpr', 'ptx', 'rpp', 'song', 'reason', 'band', 'dawproject', 'aup3']);

/** Whether a file is the project of another program: dropping one opens the assistant with its explanation. */
export const isForeignProject = (name) => PROJECTS.has(extension(name));

/** Sorts files by name: { midi, audio, refused: [{ file, why }] }. The first MIDI file counts; `have` is a MIDI file that was chosen before. */
export function sortFiles(files, have = null) {
  const out = { midi: have, audio: [], refused: [] };
  for (const file of files) {
    const ext = extension(file.name);
    if (ext === 'mid' || ext === 'midi') {
      if (out.midi && out.midi.name !== file.name) out.refused.push({ file, why: 'one MIDI file at a time: the first one is used' }); else out.midi = file;
    } else if (ext === 'wav') out.audio.push(file);
    else if (PROJECTS.has(ext)) out.refused.push({ file, why: 'a project of another program cannot be read: export MIDI and a WAV per track there, and drop those here' });
    else out.refused.push({ file, why: 'only .mid and .wav files are used' });
  }
  return out;
}

/** A name for the song that the server takes: letters, digits, - and _. */
export const songNameOf = (name) => stemOf(name).normalize('NFD').replace(/\p{M}/gu, '').replace(/[^A-Za-z0-9_-]+/g, '-').replace(/^-+|-+$/g, '').slice(0, 60) || 'imported-song';
/** A file name that is safe and free among the names taken (in any letter case). */
export function safeFileName(name, taken) {
  const ext = extension(name), stem = songNameOf(name);
  let made = `${stem}.${ext}`;
  for (let i = 2; taken.has(made.toLowerCase()); i++) made = `${stem}-${i}.${ext}`;
  taken.add(made.toLowerCase());
  return made;
}
/** What a row of the assistant is: what the person set, else it comes along as the guess says. chosen: Map(row -> { bring, becomes }). */
export const chosenRow = (chosen, key, guess = null) => ({ bring: true, becomes: guess, ...chosen.get(key) });
