// The transport of the tracker editor: playing the song, a pattern or a row, the keys of the computer and of a MIDI keyboard, and what is heard now.
// The twin of src/Ample.Serendipity/Tracker/TrackerView.Transport.cs. @ample:tracker-play
import { loadedOf } from '../../lib/tracker-host/reader.mjs';
import { ticksLate, rowIndexAt } from '../../lib/tracker-host/follow.mjs';
import { endAlong, following, hasPlace, playAlong, playChord, playChordAlong, playKey } from '../../lib/tracker-host/grid-model.mjs';
import { TrackerEffect, TrackerNote, VolumeCommand } from '../../lib/tracker/model/cell.mjs';
import { prepareTrackerSound, TrackerEditorPlayer } from '../tracker-sound.js';
import { el } from './dom.js';
import { bar, fieldBox, toggle, tool } from './parts.js';
import { trackerSettings } from './settings.js';

const MIDI_KEYS = 1000;   // the keys of a MIDI keyboard, apart from those of the computer
const CHORD_WAIT = 30;    // notes that come within this time are one chord, in ms
const clamp = (n, low, high) => Math.min(high, Math.max(low, n));
const number = (name, text, min, max, initial) => ({ name, title: text, kind: 'int', type: 'int', optional: false, min, max, initial, words: [] });

export class TrackerTransport {
  #frame = 0; #chord = []; #chordTimer = 0; #ear = ''; #opening = null; #given = null; #seen = null; #lost = false; #along = null;
  // What is played before it is known which row sounds waits with the frame that was heard, and is written when that is known: "not known yet" is not "nothing plays", and the
  // cursor is never the place of a note that was played along.
  #waiting = [];

  /** context(): gives the audio context of the page, resumed by the click or key that asks for it. */
  constructor(view, context) {
    this.view = view;
    this.context = context;
    this.player = null;
    const { controller, host } = view, set = (name) => (text) => controller.set((g) => ({ ...g, [name]: Number(text) }));
    this.record = toggle('● Record', 'Record', 'While it is on, the keys write in the pattern (Ctrl+Space)', (on) => { controller.set((g) => ({ ...g, record: on })); });
    this.follow = toggle('Follow', 'Follow', 'The pattern goes along with the row that sounds', (on) => controller.set((g) => ({ ...g, follow: on })));
    this.octave = fieldBox(number('octave', 'Octave', 0, 9, '4'), 'Octave', '4', set('octave'));
    this.step = fieldBox(number('step', 'Step', 0, 64, '1'), 'Step', '1', set('editStep'));
    this.instrument = fieldBox(number('ins', 'Instrument', 0, 3999, '1'), 'Instrument', '1', set('instrument'));
    this.tempo = el('span', { className: 'tktempo' });
    this.meter = [el('i'), el('i')];
    this.silence = el('span', { className: 'tksilence', role: 'status' });
    const small = (text, box) => el('span', { className: 'tksmall' }, [el('span', { className: 'tklabel', textContent: text }), box]);
    // After a click with the mouse the note keys go to the pattern again; whoever walks the bar with the keyboard (detail 0) stays where they are.
    const thenPattern = (button) => { button.addEventListener('click', (e) => { if (e.detail > 0) view.focus(); }); return button; };
    this.element = bar(
      thenPattern(tool('▶ Song', 'Play song', 'Plays the song from its start', () => this.play('song'))),
      thenPattern(tool('▶ Pattern', 'Play pattern', 'Plays this pattern again and again (Shift+F6)', () => this.play('pattern'))),
      thenPattern(tool('▶ Here', 'Play from here', 'Plays the song from the cursor (F7)', () => this.play('here'))),
      thenPattern(tool('■ Stop', 'Stop', 'Stops the sound (F8)', () => this.stop())), thenPattern(this.record), thenPattern(this.follow),
      small('Octave', this.octave), small('Step', this.step), small('Instrument', this.instrument), this.tempo,
      el('span', { className: 'tkmeter', role: 'img', 'aria-label': 'Level' }, this.meter),
      ...(view.page.playInSong && host.block ? [tool('In the song', 'Play in the song', 'Plays the whole song that this block is in', () => view.page.playInSong(host.block))] : []),
      ...(host.showSource ? [tool('Text', 'Show the text', 'Shows the text of the row under the cursor', () => host.showSource(view.lineOfCursor()))] : []),
      ...(view.page.openExport ? [tool('Export…', 'Export', 'Saves the module for another tracker, or its sound as WAV, FLAC or MP3, whole or in parts', () => view.page.openExport(view))] : []),
      tool('⚙', 'Tracker settings', 'Keys, text size, and how typing behaves', () => view.settings()), this.silence,
    );
    this.element.classList.add('tktransport');
    this.element.setAttribute('role', 'toolbar');
    this.element.setAttribute('aria-label', 'Playing and recording');
  }

  get playing() { return this.player?.playing === true; }

  /** Shows what the state says. */
  read() {
    const { grid, editable } = this.view.controller;
    this.record.show(grid.record);
    this.record.disabled = !editable && !this.view.host.makeEditable;
    this.follow.show(grid.follow);
    this.octave.show(String(grid.octave));
    this.step.show(String(grid.editStep));
    this.instrument.show(String(grid.instrument));
    if (!this.playing) this.#showTempo(null);
  }

  #showTempo(row) {
    const { module, grid } = this.view.controller, s = module?.sequences[grid.sequence], tempo = (row?.tempoTenThousandths ?? s?.tempo ?? 1250000) / 10000;
    this.tempo.textContent = `tempo ${Math.round(tempo * 10000) / 10000}   speed ${row?.speed ?? s?.speed ?? 6}`;
  }

  // the player is made when something first has to sound: a view that is only read takes no thread
  async #sound() {
    if (this.#lost) return null;
    if (this.player) return this.player;
    this.#opening ??= (async () => {
      const context = await this.context();
      if (this.#lost) return null;
      if (!context) { this.view.say('There is no sound output, so this cannot be heard.'); return null; }
      await prepareTrackerSound(context);
      if (this.#lost) return null;
      this.player = new TrackerEditorPlayer(context, {
        failed: (why) => { this.view.say(why); this.stopped(); }, said: (texts) => this.view.say([texts].flat()[0]), ended: () => this.stopped(), changed: () => {},
      });
      this.player.node.connect(this.view.page.output?.(context) ?? context.destination);
      return this.player;
    })().catch((error) => { if (!this.#lost) this.view.say(`This cannot be heard: ${error.message}`); return null; }).finally(() => { this.#opening = null; });
    return this.#opening;
  }

  // the module and the settings of the block go over when one of them is another one; whoever asks while they are on their way waits for them
  #hand(player) {
    const { document } = this.view.controller;
    if (!document?.module) return false;
    const { host } = this.view, mark = `${host.block ? document.host : ''}|${this.#ear}`;
    if (this.#given?.load === document.load && this.#given.mark === mark) return this.#given.done;
    const given = this.#given = { load: document.load, mark, done: null };
    given.done = this.#send(player, document, mark, given);
    given.done.catch(() => { if (this.#given === given) this.#given = null; });   // the next one tries again
    return given.done;
  }

  // false when the view is closed; when a newer module was handed over meanwhile, that one is what the caller waits for
  async #send(player, document, mark, given) {
    const { host } = this.view;
    const state = await host.state(loadedOf(document.load), player.context.sampleRate);
    if (this.#lost) return false;
    if (this.#given !== given) return this.#given?.done ?? false;
    const block = this.#ear ? { ...(state.block ?? { params: {}, sections: [], notes: null }), params: { ...state.block?.params, profile: this.#ear } } : state.block;
    player.state({ ...state, block });
    this.view.heads.tellMutes();
    return true;
  }

  /** Plays 'song', 'pattern', 'here' or 'row'. */
  async play(what) {
    const { controller } = this.view;
    try {
      const sound = this.#sound();   // the click that asks for sound is what lets the browser start it
      await controller.idle;
      const player = await sound;
      if (!player || !controller.module || !(await this.#hand(player))) return false;
      const { grid } = controller, base = { sequence: grid.sequence, pattern: -1, start: null, near: null };
      const near = this.#near(grid.pattern);
      this.view.page.starting?.();   // one sound at a time on this page
      const lost = this.#refuseWaiting();
      player.play(what === 'song' ? base : what === 'here' ? { ...base, start: [grid.order, grid.row] }
        : what === 'row' ? { ...base, pattern: grid.pattern, near, fromRow: grid.row, rows: 1 } : { ...base, pattern: grid.pattern, near });
      if (!lost) this.view.say({ song: 'Plays the song.', here: 'Plays from here.', pattern: 'Plays the pattern, again and again.', row: '' }[what]);
      this.#tick();
      this.view.page.sounding?.();
      return true;
    } catch (error) { if (error.name !== 'AbortError') this.view.say(error.message); return false; }
  }

  // the tempo and speed where the song plays a pattern, for a pattern that is played alone
  #near(pattern) { const row = this.#seen?.pattern === -1 ? this.#seen.rows.find((r) => r.pattern === pattern) : null;
    return row ? { tempoTenThousandths: row.tempoTenThousandths, speed: row.speed } : null; }

  stop() {
    this.player?.stop();
    this.player?.keysUp();
    this.stopped();
  }

  stopped() {
    this.#refuseWaiting();
    if (this.#frame) this.view.page.sounding?.();
    cancelAnimationFrame(this.#frame);
    this.#frame = 0;
    this.view.showPlaying(null, 0, 0);
    this.view.heads.levels([]);
    for (const m of this.meter) m.style.width = '0';
    this.#showTempo(null);
  }

  /** The text is another one: what plays goes over to it, and the keys get the new sounds. */
  changed() { if (this.player) Promise.resolve(this.#hand(this.player)).catch((error) => this.view.say(error.message)); }

  /** Plays it by the rules of another program, in this editor only; an empty text goes back. */
  hearAs(profile) {
    this.#ear = profile;
    this.changed();
  }

  #tick() {
    cancelAnimationFrame(this.#frame);
    const draw = () => {
      if (!this.playing) { this.stopped(); return; }
      this.#frame = requestAnimationFrame(draw);
      this.#writeWaiting();
      const now = this.player.heard(), { controller } = this.view;
      if (!now || !controller.module) return;
      this.#seen = now;
      const levels = now.levels ?? [], [left = 0, right = 0] = now.peaks ?? [Math.max(0, ...levels), Math.max(0, ...levels)];
      this.meter[0].style.width = `${100 * clamp(left, 0, 1)}%`;
      this.meter[1].style.width = `${100 * clamp(right, 0, 1)}%`;
      this.view.heads.levels(levels);
      const at = rowIndexAt(now.rows, now.frame);
      if (at < 0) return;
      const row = this.#rowOf(now, at);
      this.view.showPlaying(row, now.frame - now.rows[at].frame, now.rate);
      this.#showTempo(row);
      if (controller.grid.follow && (now.pattern < 0 || now.pattern === controller.grid.pattern)) this.view.following(() => controller.set((g) => following(g, controller.module, row)));
    };
    this.#frame = requestAnimationFrame(draw);
  }

  // a pattern that is played alone is in no order
  #rowOf(now, at) { return now.pattern >= 0 ? { ...now.rows[at], order: this.view.controller.grid.order, pattern: now.pattern } : now.rows[at]; }

  /**
   * Writes at the row that is heard now, at once or when it is known which one that is: step(module, row, late) makes the command. False when nothing plays.
   * note: whether it is a note (the other thing is the end of one).
   */
  #writeAlong(note, step) {
    if (!this.playing) return false;
    const now = this.player.heard();
    if (now && this.player.rowsAt(now.version, now.frame)?.length === 0) return false;   // it has no rows at all
    this.#waiting.push({ at: now, order: this.view.controller.grid.order, note, step });
    this.#writeWaiting();
    return true;
  }

  // the rows of the music that was heard; when that one is not walked to its end any more, those of the version that sounds now
  #rowsFor({ version, frame }) {
    const own = this.player.rowsAt(version, frame), now = own ? null : this.player.heard();
    return own ?? (now && now.version > version ? this.player.rowsAt(now.version, frame) : null);
  }

  // in the order of playing, up to the first one whose row is not known yet: the end of a note has to find that note
  #writeWaiting() {
    while (this.#waiting.length > 0) {
      // of a sound that just began nothing was told at the key: its first news is near enough
      const first = this.#waiting[0], at = first.at ??= this.player?.heard() ?? null, rows = at ? this.#rowsFor(at) : null;
      if (rows === null) return;
      this.#waiting.shift();
      if (rows.length === 0) continue;
      const i = Math.max(0, rowIndexAt(rows, at.frame)), late = ticksLate(rows, i, at.frame, at.rate);
      const row = at.pattern >= 0 ? { ...rows[i], order: first.order, pattern: at.pattern } : rows[i];
      this.view.controller.do((g, m) => { const made = first.step(m, row, late); return made && { ...made, next: g }; });   // the cursor stays, wherever it is by now
    }
  }

  // what sounded has ended or another music begins, so nobody works out its rows any more; whether a note was refused
  #refuseWaiting() {
    this.#writeWaiting();
    const notes = this.#waiting.filter((w) => w.note).length, why = 'the music stopped before it was known which row sounded.';
    this.#waiting = [];
    if (notes > 0) this.view.say(notes === 1 ? `The note was not written: ${why}` : `${notes} notes were not written: ${why}`);
    return notes > 0;
  }

  /** A key of the piano: it sounds, and with Record on it is written; while the song plays it goes to the row that is heard. */
  piano(offset, down) {
    if (!down) { this.player?.keyUp(offset); this.#ended(offset); return; }
    const { controller } = this.view;
    if (controller.grid.record && !this.view.allowed()) return;
    this.#play([{ key: offset, offset, velocity: -1 }], (g, m) => playKey(g, m, offset), (then, m, row, late) => this.#wrote(offset, playAlong(then, m, offset, row, late)));
  }

  // the key whose note was written last while the song played: letting it go can write the end of that note, another key cannot
  #wrote(key, made) {
    if (made.command) this.#along = { key, channel: made.command.channel };
    return made;
  }

  #ended(key) {
    const { controller } = this.view, then = controller.grid, writes = trackerSettings().recordOff && then.record;
    // whether its note was written last is only known when that is done, so this is asked in its turn
    const mine = () => { const last = this.#along; if (last?.key !== key) return null; this.#along = null; return last.channel; };
    if (writes && this.#writeAlong(false, (m, row, late) => { const channel = mine(); return channel !== null && hasPlace(m, row, channel) ? endAlong(then, m, channel, row, late) : null; })) return;
    controller.do(() => { mine(); return null; });
  }

  // atCursor writes at the cursor; played writes at the row that is heard, with the state of the moment that the key was struck
  #play(keys, atCursor, played) {
    const { controller } = this.view, then = controller.grid;
    if (trackerSettings().hear) this.#down(keys).catch((error) => this.view.say(error.message));
    if (!then.record) return;
    const step = (m, row, late) => (hasPlace(m, row, then.channel) ? played(then, m, row, late)
      : { next: then, command: null, status: 'The note was not written: the row that sounded is not in the music any more.', refused: true, notes: [] });
    if (!(then.follow && this.#writeAlong(true, step))) controller.do(atCursor);
  }

  async #down(keys) {
    const { controller } = this.view, { grid } = controller, player = await this.#sound();
    if (!player || !controller.module || !(await this.#hand(player))) return;
    for (const { key, offset, velocity } of keys) {
      const note = TrackerNote.Min + grid.octave * 12 + offset;
      if (note < TrackerNote.Min || note > TrackerNote.Max) continue;
      player.keyDown(key, {
        note, instrument: clamp(grid.instrument, 0, 255), volumeCommand: velocity < 0 ? VolumeCommand.None : VolumeCommand.Volume,
        volume: velocity < 0 ? 0 : clamp(Math.floor(velocity * 64 / 127), 1, 64), effect: TrackerEffect.None, param: 0,
      });
    }
  }

  /** Lets some notes be heard for a moment: what a command wrote. */
  async hear(notes) {
    const first = TrackerNote.Min + this.view.controller.grid.octave * 12;
    const keys = notes.filter((n) => n >= TrackerNote.Min && n <= TrackerNote.Max).map((n, i) => ({ key: 2 * MIDI_KEYS + i, offset: n - first, velocity: -1 }));
    if (keys.length === 0 || !trackerSettings().hear) return;
    await this.#down(keys);
    setTimeout(() => { for (const { key } of keys) this.player?.keyUp(key); }, 250);
  }

  /** A note of a MIDI keyboard; note 60 is C-5, as in every tracker. A program change chooses the instrument, counted from 1 as on the keyboard. */
  midi(kind, pitch, velocity) {
    if (kind === 'on' && velocity > 0) {
      if (this.view.controller.grid.record && !this.view.allowed()) return;
      this.#chord.push({ pitch, velocity });
      if (this.#chord.length === 1) this.#chordTimer = setTimeout(() => this.#playedChord(), CHORD_WAIT);
    } else if (kind === 'program') {
      this.view.controller.set((g) => ({ ...g, instrument: pitch + 1 }));
    } else if (kind === 'on' || kind === 'off') {
      if (this.#chord.some((c) => c.pitch === pitch)) this.#playedChord();
      this.player?.keyUp(MIDI_KEYS + pitch);
      this.#ended(MIDI_KEYS + pitch);
    }
  }

  #playedChord() {
    clearTimeout(this.#chordTimer);
    if (this.#chord.length === 0) return;
    const { octave } = this.view.controller.grid, keys = this.#chord.sort((a, b) => a.pitch - b.pitch).map((c) => ({ key: MIDI_KEYS + c.pitch, offset: c.pitch - octave * 12, velocity: c.velocity }));
    this.#chord = [];
    const { velocity, offset } = keys[0];
    if (keys.length > 1) {
      const offsets = keys.map((k) => k.offset);
      this.#play(keys, (g, m) => playChord(g, m, offsets, velocity), (then, m, row, late) => playChordAlong(then, m, offsets, row, late, velocity));
    } else {
      this.#play(keys, (g, m) => playKey(g, m, offset, velocity), (then, m, row, late) => this.#wrote(keys[0].key, playAlong(then, m, offset, row, late, velocity)));
    }
  }

  close() {
    this.#lost = true;
    this.#waiting = [];
    clearTimeout(this.#chordTimer);
    cancelAnimationFrame(this.#frame);
    this.player?.close();
    this.player = null;
  }
}
