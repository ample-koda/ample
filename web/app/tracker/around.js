// What the editor takes out of the song and gives back to it: a sample of some bars of a block, an instrument that is recorded note by note, the notes of a clip, and an
// instrument of the module that a block of the song plays. The server makes them (/api/tracker/song); the page writes them as one step for Undo.
// The twin of src/Ample.Serendipity/Tracker/TrackerView.Song.cs and of the bridges of TrackerInstrumentPanel.cs. @ample:tracker-around
import { cellCodec } from '../../lib/tracker/index.mjs';
import { ask, askValues, pick, tell } from './dialogs.js';

const field = (name, title, kind, min = null, max = null, initial = '', words = '') => ({
  name, title, kind, type: kind, optional: false, min, max, initial, words: words ? words.split(',') : [],
});
const bytesOf = (text) => Uint8Array.from(atob(text), (c) => c.charCodeAt(0));
const filesOf = (files) => (files ?? []).map((f) => ({ path: f.path, bytes: bytesOf(f.data) }));

export class TrackerAround {
  #stop = null;

  constructor(view) { this.view = view; }

  get #song() { return this.view.host.around ?? null; }
  /** Whether there is a song that can be asked. */
  get there() { return this.#song !== null; }

  close() { this.#stop?.abort(); }

  // one at a time: a second one stops the first, and so does closing the editor
  async #make(what, make) {
    this.#stop?.abort();
    const mine = new AbortController();
    this.#stop = mine;
    this.view.say(what);
    try { return await make(mine.signal); } catch (error) {
      // in a window: the status line shows the place of the cursor again before a person who waited for the song has read it
      if (!mine.signal.aborted) void tell(`${what.replace('…', '')}: that did not work`, error.message);
      return null;
    } finally { if (this.#stop === mine) this.#stop = null; }
  }

  // the tracker of this editor, as the server finds it: it has to have what is on screen
  async #target() {
    const { host } = this.view;
    await host.save?.();
    return host.kind === 'block' ? { song: this.#song.song(), block: host.block } : { path: host.path };
  }

  async #pick(title, instruments) {
    const names = await this.#make('Looking for the songs…', () => this.#song.songs());
    if (!names) return null;
    if (names.length === 0) { this.view.say('This project has no song.'); return null; }
    const song = await pick(title, names);
    if (!song) return null;
    const answer = await this.#make('Reading the song…', (signal) => this.#song.call({ action: 'blocks', song, ...(instruments ? { for: 'instrument' } : {}) }, signal));
    if (!answer) return null;
    if (answer.blocks.length === 0) { this.view.say(instruments ? `${song} has no block that plays notes.` : `${song} has no block that gives a sound.`); return null; }
    this.view.say('');
    const block = await pick(instruments ? 'The instrument' : 'The block that sounds', answer.blocks);
    return block ? { song, block } : null;
  }

  /** Asks for a song, a block and bars, and gives their sound: { name, bytes }, or null. */
  async bars() {
    const from = await this.#pick('The song to take a sample of', false);
    if (!from) return null;
    const given = await askValues({
      title: 'Sample from the song...', help: `The sound of ${from.block} in some bars, as the song plays it.`,
      fields: [field('first', 'First bar', 'int', 1, 100000, '1'), field('bars', 'Bars', 'int', 1, 256, '1')],
    });
    if (!given) return null;
    const bytes = await this.#make('Making the sample…', (signal) => this.#song.bars({ song: from.song, from: from.block, first: Number(given.first), bars: Number(given.bars) }, signal));
    return bytes ? { name: `${from.block}-${given.first}.wav`, bytes } : null;
  }

  /** Records a block of the song as an instrument of the module: a sample every few semitones. */
  async instrument() {
    const { controller, host } = this.view;
    if (!this.view.allowed()) return false;
    if (!controller.module.profile.instrumentMode) { this.view.say('This module plays samples. "Use instruments" in the Instrument panel gives it instruments first.'); return false; }
    const from = await this.#pick('The song with the instrument', true);
    if (!from) return false;
    const given = await askValues({
      title: 'Instrument from a block...', help: `${from.block} plays one note after the other and each becomes a sample; every key plays the nearest one.`,
      fields: [
        field('low', 'Lowest note', 'note', null, null, 'C-3'), field('high', 'Highest note', 'note', null, null, 'C-7'), field('step', 'Semitones from one to the next', 'int', 1, 12, '3'),
        field('hold', 'Key down (seconds)', 'number', 0.05, 30, '2'), field('tail', 'Ring after that (seconds)', 'number', 0, 30, '1'), field('velocity', 'Strength', 'int', 1, 127, '100'),
      ],
    });
    if (!given) return false;
    const key = (name) => cellCodec.noteOf(given[name].toUpperCase()) - 1;
    const made = await this.#make('Recording the notes…', async (signal) => this.#song.call({
      action: 'record', song: from.song, from: from.block, folder: host.sampleFolder, low: key('low'), high: key('high'), step: Number(given.step), hold: Number(given.hold),
      tail: Number(given.tail), velocity: Number(given.velocity), to: await this.#target(),
    }, signal));
    if (!made || !(await controller.runAll(made.commands, `Recorded ${from.block} as instrument ${made.instrument}`, filesOf(made.files)))) return false;
    controller.set((g) => ({ ...g, instrument: made.instrument }));
    return true;
  }

  /** Puts the notes of a block of a song in a pattern. */
  async notes(given = null) {
    const { controller } = this.view;
    if (!this.view.allowed()) return false;
    const from = given ?? await this.#pick('The song with the notes', true);
    if (!from) return false;
    const has = await this.#make('Reading the notes…', async (signal) => {
      const { channels } = await this.#song.call({ action: 'channels', song: from.song, from: from.block }, signal);
      return { channels };
    });
    if (!has) return false;
    const channel = has.channels.length > 1 ? await pick('The channel of the notes', ['all', ...has.channels.map(String)]) : 'all';
    if (!channel) return false;
    const question = { action: 'notes', song: from.song, from: from.block, ...(channel === 'all' ? {} : { channel }) };
    const count = await this.#make('Reading the notes…', (signal) => this.#song.call(question, signal));
    if (!count) return false;
    const { grid, module } = controller, { voices } = count;
    const help = voices > 1 ? `${count.count} notes, at most ${voices} at once: they go to ${voices} channels, the first one and free ones behind it.` : `${count.count} notes, one at a time.`;
    const values = await askValues({
      title: `Notes of ${from.block}`, help, fields: [
        field('pattern', 'Pattern', 'int', 0, Math.max(0, module.patterns.length - 1), String(grid.pattern)), field('row', 'First row', 'int', 0, 1023, String(grid.row)),
        field('channel', 'Channel', 'int', 1, module.channels.length, String(grid.channel)), field('instrument', 'Instrument', 'int', 1, 255, String(Math.max(1, grid.instrument))),
        field('as', 'Write them as', 'choice', null, null, 'cells', 'cells,notes'),
      ],
    });
    if (!values) return false;
    const at = { pattern: Number(values.pattern), row: Number(values.row), channel: Number(values.channel) };
    const plan = await this.#make('Taking the notes…', async (signal) => this.#song.call({
      ...question, to: await this.#target(), pattern: at.pattern, toChannel: at.channel, row: at.row, instrument: Number(values.instrument),
    }, signal));
    if (!plan || !(await controller.addFills(plan.lines, values.as === 'cells', `Took the notes of ${from.block}.`))) return false;
    controller.set((g) => ({ ...g, ...at }));
    if (plan.said) await tell('What does not come along', plan.said);
    return true;
  }

  // a change of the song itself: an old text of the song is refused by its own comparison, not by a version that this page may not know
  async #act(body, done) {
    const { host, controller } = this.view, before = this.#song.text(), song = this.#song.song();
    if (!host.block || !this.#song.canWrite()) { this.view.say('This song is read-only.'); return false; }
    const made = await this.#make('Changing the song…', (signal) => this.#song.call({ ...body, song, block: host.block }, signal));
    if (!made) return false;
    if (this.#song.song() !== song || this.#song.text() !== before) { this.view.say('The song was changed meanwhile, so this change was not made. Do it again.'); return false; }
    await host.writeNewFiles(filesOf(made.files));
    if (!(await this.#song.put(made.text))) return false;
    await controller.refresh();
    this.view.say(`${done}.`);
    if (made.lost?.length > 0) await tell('What does not come along', made.lost.join('\n'));
    return true;
  }

  /** The module is silent for this instrument and gives its notes to a synth or a sampler. */
  async playWith(instrument) {
    const type = await ask('Play with an AMPLE block', `What plays the notes of instrument ${instrument}?`, [
      { label: 'Synth', value: 'synth', primary: true }, { label: 'Sampler', value: 'sampler' }, { label: 'Cancel', value: null },
    ]);
    return type ? this.#act({ action: 'play-with', instrument, type }, `Instrument ${instrument} is played by a ${type}`) : false;
  }

  /** A second tracker block that plays only this instrument, for notes of the song. */
  use(instrument) { return this.#act({ action: 'use', instrument }, `Added a block that plays instrument ${instrument}`); }

  /** A sampler block with the samples of this instrument. */
  sampler(instrument) { return this.#act({ action: 'sampler', instrument, folder: this.view.host.sampleFolder }, `Made a block of instrument ${instrument}`); }
}
