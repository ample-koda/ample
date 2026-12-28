// What the pads, encoders, buttons and the display of a Launchkey do in AMPLE (M25, LK8), without ports, page or clock of its own: events go in
// (readLaunchkey), messages come out (send), and everything of the song goes through `studio` and `transport`.
// The twin of LaunchkeySurface (src/Ample.Serendipity/MidiLive/LaunchkeySurface.cs); both are held to spec-tests/twins/launchkey-surface.json.
import { drumLook } from './drum-looks.mjs';
import { restingLines } from './screen-director.mjs';
import { KNOB_MODE, KNOBS, PADS, PAD_MODE, SCREEN, drumNote, nearestColour, scaleNumber, send as message } from './launchkey.mjs';

const MIDDLE = 64, EDGE = 8;   // where the encoder of a list stands, and how near to its end it goes back there
export const REST_MS = 400;   // a turn is one change of the song, written when the encoder rests
const MODE_MS = 500;   // how long the device may still say the mode it had before one was set
const REPAINT_MS = 300, REFRESH_MS = 200;   // the lights go once more after the device said its new mode; one light goes again this often, so each of them every few seconds
const VOLUME_STEP = 0.5, NOTCH_STEPS = 2, NOTCH_MS = 1000;   // dB; at 0 dB a volume takes two steps to go on, after a rest it goes on at once
/** How long Up or Down is held before it goes on by itself, the time between its steps, that time after a while, and the most steps of one press (a key up can get lost). */
export const HOLD_MS = 500, STEP_MS = 250, FAST_AFTER_MS = 2000, FAST_MS = 100, MOST_STEPS = 256;
const SETTLE_MS = 2000;   // how long a written value may take to come back from the song
const DIM = 16, LIT = 127, WAIT_COLOUR = 1, SCENE_COLOUR = 3, LOW_TEMPO = 20, HIGH_TEMPO = 300;
const PAGES = { [KNOB_MODE.plugin]: 'plugin', [KNOB_MODE.mixer]: 'mixer', [KNOB_MODE.sends]: 'sends' };
/** The name in the song at the end of a key ("parameter", the block and the name, a line each). */
const nameOf = (key) => key.slice(key.lastIndexOf('\n') + 1);
const LIGHTS = ['play', 'record', 'up', 'down', 'scene', 'func'];

/**
 * send(bytes): a message to the DAW port; now(): milliseconds; mini: the model; display: what the display does ('off', 'text', 'mixed', 'graphics'; all but off need system exclusive messages);
 * screens: a screen director that hears what turns, is hit and is moved, or null. The drawings are not sent here (launchkey.js).
 * studio: { block(), beatsPerBar(), knobs(page) -> [{ key, title, name, norm, text, steps }] (steps: the choices of a list)
 *   with the pages plugin, mixer and sends, turn(key, norm, final) -> text,
 *   volume(keys) -> null | { name, db, low, high } (of the keys, or of the page), setVolume(keys, db) (the lowest level is silent),
 *   scale() -> null | { root, scaleId } (of the song; may be left out),
 *   take() -> null | { bars, playing } (a take that waits in the review: Play of the device plays it), toggleTake() -> false when there is nothing to hear,
 *   clips() -> null (the pads are drums) | { lanes: [{ name, clips: [{ id, colour (0xRRGGBB), state }] }], scenes: [{ id, name, state }] } (state: idle, queued, playing, wait, off),
 *   playsOwn() -> whether the keys play their own sound, null without an instrument in the song, swapSound() -> the name of what they play now,
 *   chosen() -> { name, from, list, place, count } | null (what they play now, in the list the buttons go through; may be left out),
 *   launch(lane, clip), scene(id), stopClips(), chooseBlock(step), moveLoop(edge, steps) -> text | null, setTempo(bpm),
 *   lookOf(note) -> { cell, name, lit, dim } of a pad with a sound or a colour of its own, or null for that of its drum,
 *   mapped(encoder) -> the parameter it has there ({ key, title, name, norm, text }) or null,
 *   given(encoder) -> whether MIDI Learn or a mapping has it, drumOf(note) -> the drum a pad was given (its own note without one), zoom(steps) -> text | null, sections() -> [{ name, beat }] }
 * transport: { playing(), recording(), tempo(), position() in beats, play(), stop(), record(), seek(beats) }
 */
export function createLaunchkeySurface({ send, now, mini = true, display: first = 'off', screens = null, studio, transport }) {
  let display = first, connected = false, sentScale = '';
  let padMode = PAD_MODE.daw, knobMode = KNOB_MODE.plugin;   // what the device chooses when DAW mode starts (p10)
  let shift = false, scenesShown = false, row = 0, firstLane = 0, bank = 0, moment = false;
  let sentDrums = [];   // the lights of the Drum mode; those of the mode for clips are in sentPads
  let sentPads = [], sentKnobs = [], sentLights = {}, sentText = new Map(), seeked = null, tempo = null;
  const notches = [{ left: 0, at: -Infinity }, { left: 0, at: -Infinity }];
  let mappedAt = [];   // when an encoder with a mapping turned last
  let clips = false, modeSetAt = null, askAgain = false, repaintAt = null, refreshedAt = 0, refreshed = 0;
  // clips: Performance is open with a set; modeSetAt: the mode was set here and the device did not confirm it yet
  let going = null, saidInShift = false;   // going: the button that goes through the sounds, { name, since, at, steps }
  const held = new Set(), turning = new Map();   // turning: the key of a parameter -> { norm, before, at, done }

  const page = () => (PAGES[knobMode] ? studio.knobs(PAGES[knobMode]) : []);
  const stillText = () => display === 'text' || display === 'mixed';
  const line = (target, field, words) => {
    if (sentText.get(`${target}:${field}`) === words) return;
    sentText.set(`${target}:${field}`, words);
    send(message.text(mini, target, field, words));
  };
  /** Which displays there are, and which come up by themselves: a drawing has to stay when an encoder moves. */
  function arrange() {
    if (display === 'off') return;
    if (stillText()) send(message.layout(mini, SCREEN.still, 2));
    for (let i = 0; i < KNOBS; i++) send(message.layout(mini, SCREEN.knob(i), 2, display === 'text'));
  }
  /** Something for a moment: the same words as text and as a drawing. */
  function say(title, name, value) {
    screens?.place(title, name, value);
    if (display === 'text') lines(title, name, value);
  }
  function choose(name, again) {
    sayChosen(studio.chooseBlock(name === 'up' ? -1 : 1) ?? 'No instruments', again);
  }
  /** A chosen sound; the device covers it while Shift is down, so it comes once more when Shift goes up. */
  function sayChosen(name, again = false) {
    saidInShift = shift;
    const chosen = screens?.on ? studio.chosen?.() ?? null : null;
    screens?.choice('Instrument', chosen?.name ?? name, again, chosen?.from ?? '', chosen ? `${chosen.list} ${chosen.place} / ${chosen.count}` : '');
    if (display === 'text') lines('Instrument', name, '');
  }
  function goOn() {
    if (!going || now() < going.at) return;
    if (++going.steps >= MOST_STEPS) { going = null; return; }
    choose(going.name, true);
    going.at = now() + (now() - going.since >= FAST_AFTER_MS ? FAST_MS : STEP_MS);
  }
  function setShift(on) {
    shift = on;
    if (screens) screens.held = on;
    if (!on && saidInShift && display === 'text') send(message.show(mini, SCREEN.moment));
    if (!on) saidInShift = false;
  }
  function lines(title, name, value) {
    if (!moment) send(message.layout(mini, SCREEN.moment, 2));
    moment = true;
    line(SCREEN.moment, 0, title); line(SCREEN.moment, 1, name); line(SCREEN.moment, 2, value);
    send(message.show(mini, SCREEN.moment));
  }

  /** The light of every pad in DAW mode: [colour, light]. */
  function looks() {
    const set = studio.clips(), out = [];
    for (let i = 0; i < PADS; i++) {
      const clip = scenesShown ? set?.scenes[i] : set?.lanes[firstLane + (i % 8)]?.clips[row + Math.floor(i / 8)];
      const colour = !clip || clip.state === 'off' ? 0 : clip.state === 'wait' ? WAIT_COLOUR : scenesShown ? SCENE_COLOUR : nearestColour(clip.colour);
      out.push([colour, clip?.state === 'queued' ? 'flash' : clip?.state === 'playing' ? 'pulse' : 'still']);
    }
    return out;
  }
  function paintPads() {
    // the lights of both modes are kept right all the time, whatever mode the device says it has: on the second trial a pad kept its old colour after Pad Mapping, because
    // a light only went to the mode that was believed
    for (let i = 0; i < PADS; i++) paintDrum(i);
    if (!clips) return;
    looks().forEach(([colour, light], i) => {
      if (sentPads[i] === `${colour} ${light}`) return;
      sentPads[i] = `${colour} ${light}`;
      if (light === 'pulse') { send(message.pad(i, colour, 'pulse')); return; }
      send(message.pad(i, colour));
      if (light === 'flash') send(message.pad(i, 0, 'flash'));   // between its colour and off
    });
  }
  /** The drum a pad plays: the one it was given, else that of its own note. */
  const drumAt = (pad) => studio.drumOf?.(drumNote(pad)) ?? drumNote(pad);
  /** How a pad looks: as it was made to look, else as its drum. */
  const lookAt = (pad) => studio.lookOf?.(drumNote(pad)) ?? drumLook(drumAt(pad));
  /** The cells of the display follow the drums of the pads. */
  function showCells() {
    if (!screens?.on) return;
    const cells = Array.from({ length: PADS }, (_, pad) => lookAt(pad).cell);
    if (cells.some((cell, i) => cell !== screens.cells[i])) screens.cells = cells;
  }
  /** The drum of a pad in Drum mode, and without a set also in the mode for clips. */
  function paintDrum(i) {
    const look = lookAt(i), colour = held.has(i) ? look.lit : look.dim;
    if (sentDrums[i] !== colour) { sentDrums[i] = colour; send(message.drumPad(i, colour)); }
    if (clips || sentPads[i] === `${colour} still`) return;
    sentPads[i] = `${colour} still`;
    send(message.pad(i, colour));
  }
  const hasSet = (set) => Boolean(set && (set.lanes.length || set.scenes.length));
  const forgetPads = () => { sentPads = []; sentDrums = []; };
  function setPadMode(mode) { padMode = mode; modeSetAt = now(); forgetPads(); send(message.setPadMode(mode)); }
  /** Performance opened with a set: the pads are its clips. It closed: they are drums. In between the mode the person chose on the device stays. */
  function followPerform() {
    const open = hasSet(studio.clips());
    if (open === clips) return;
    clips = open; held.clear();
    setPadMode(open ? PAD_MODE.daw : PAD_MODE.drum);
    send(message.askPadMode());
  }
  function paintAgain() { forgetPads(); repaintAt = now() + REPAINT_MS; }
  /** A light that got lost on its way does not stay wrong: they all go again in turn, slowly. A light that moves by itself is left alone. */
  function refreshOne() {
    if (repaintAt !== null && now() >= repaintAt) { repaintAt = null; forgetPads(); }
    if (now() - refreshedAt < REFRESH_MS) return;
    refreshedAt = now();
    refreshed = (refreshed + 1) % (PADS + LIGHTS.length);
    if (refreshed >= PADS) { delete sentLights[LIGHTS[refreshed - PADS]]; return; }
    sentDrums[refreshed] = undefined;
    if (!/ (flash|pulse)$/.test(String(sentPads[refreshed] ?? ''))) sentPads[refreshed] = undefined;
  }
  /** The device says its mode: true when it is not the choice of the person. */
  function confirms(mode) {
    if (modeSetAt === null || now() - modeSetAt >= MODE_MS) return mode === padMode;
    if (mode !== padMode) { askAgain = true; return true; }   // most likely the mode it had before; it is asked once more
    modeSetAt = null; paintAgain();   // what was sent before the device was in this mode can be lost
    return true;
  }
  const rows = (set) => Math.max(0, ...set.lanes.map((lane) => lane.clips.length));
  function paintLights() {
    const set = studio.clips(), paged = set && !scenesShown, own = set ? null : studio.playsOwn?.() ?? null;
    const want = {
      play: transport.playing() || studio.take?.()?.playing ? LIT : DIM,
      record: transport.recording() ? LIT : DIM,
      up: paged && row > 0 ? LIT : 0,
      down: paged && row + 2 < rows(set) ? LIT : 0,
      scene: set ? (set.scenes[row] ? LIT : 0) : own === true ? LIT : own === false ? DIM : 0,
      func: !set ? 0 : scenesShown ? LIT : DIM,
    };
    for (const name of LIGHTS) if (sentLights[name] !== want[name]) { sentLights[name] = want[name]; send(message.button(name, want[name])); }
  }
  function paintKnobs() {
    if (!PAGES[knobMode]) return;
    const knobs = page();
    bank = Math.max(0, Math.min(bank, Math.ceil(knobs.length / KNOBS) - 1));
    for (let i = 0; i < KNOBS; i++) {
      if (studio.given?.(i)) { paintMapped(i); continue; }
      const knob = knobs[bank * KNOBS + i], at = !knob ? 0 : knob.steps > 1 ? MIDDLE : Math.floor(knob.norm * 127 + 0.5);
      if (!(knob && turning.has(knob.key)) && sentKnobs[i] !== at) { sentKnobs[i] = at; send(message.knob(i, at)); }
      if (display !== 'text') continue;
      line(SCREEN.knob(i), 0, knob?.title ?? 'AMPLE'); line(SCREEN.knob(i), 1, knob?.name ?? '-');
      if (!(knob && turning.has(knob.key))) line(SCREEN.knob(i), 2, knob?.text ?? '-');
    }
  }
  /** An encoder with a mapping stands where its parameter is, so the first turn does not jump and does not have to pick it up. */
  function paintMapped(i) {
    const knob = studio.mapped?.(i) ?? null, at = knob && Math.floor(knob.norm * 127 + 0.5);
    if (!knob) sentKnobs[i] = undefined;   // an action, or a block that is not in this song: its own position goes out again once it is back
    else if (!(now() - mappedAt[i] < REST_MS) && sentKnobs[i] !== at) { sentKnobs[i] = at; send(message.knob(i, at)); }
    if (display === 'text') [knob?.title ?? 'MIDI Learn', knob?.name ?? 'Mapped', knob?.text ?? '-'].forEach((words, row) => line(SCREEN.knob(i), row, words));
  }
  /** Sends what changed since the last time. */
  function refresh() {
    followPerform(); showCells(); paintPads(); paintLights(); paintKnobs();
    if (!stillText()) return;
    const { title, name } = restingLines(studio);
    line(SCREEN.still, 0, title); line(SCREEN.still, 1, name); line(SCREEN.still, 2, `${Math.round(transport.tempo())} BPM`);
  }
  const write = () => {
    for (const [key, turn] of turning) if (!turn.done) { studio.turn(key, turn.norm, true); turn.done = true; turn.at = now(); }
    if (tempo) { studio.setTempo(tempo.bpm); tempo = null; }
  };

  const placeOf = (beats) => {
    const beatsPerBar = Math.max(1, studio.beatsPerBar()), bar = Math.floor(beats / beatsPerBar);
    return `Bar ${bar + 1}.${Math.floor(beats - bar * beatsPerBar) + 1}`;
  };
  function turnTransport(index, steps) {
    if (steps === 0) return;
    if (index === 0) {
      const from = seeked && now() - seeked.at < 500 ? seeked.beats : transport.position();
      const beats = Math.max(0, (steps > 0 ? Math.floor(from) : Math.ceil(from)) + steps);
      seeked = { beats, at: now() };
      transport.seek(beats);
      say('Transport', 'Position', placeOf(beats));
    } else if (index === 1) say('Transport', 'Zoom', studio.zoom(steps) ?? '-');
    else if (index === 4) {
      const from = seeked && now() - seeked.at < 500 ? seeked.beats : transport.position(), places = studio.sections().toSorted((a, b) => a.beat - b.beat);
      const place = steps > 0 ? places.find((s) => s.beat > from + 1e-6) : places.findLast((s) => s.beat < from - 1e-6);
      if (place) { seeked = { beats: place.beat, at: now() }; transport.seek(place.beat); }
      say('Transport', 'Section', place?.name ?? (places.length ? 'No more' : 'No sections'));
    } else if (index === 5 || index === 6) turnVolume(index === 5, steps);
    else if (index === 2 || index === 3) {
      say('Transport', index === 2 ? 'Loop start' : 'Loop end', studio.moveLoop(index === 2 ? 'start' : 'end', steps) ?? 'No loop');
    } else if (index === 7) {
      const bpm = Math.max(LOW_TEMPO, Math.min(HIGH_TEMPO, Math.round(tempo?.bpm ?? transport.tempo()) + steps));
      tempo = { bpm, at: now() };
      say('Transport', 'Tempo', `${bpm} BPM`);
    }
  }
  function turnVolume(keys, steps) {
    const volume = studio.volume?.(keys);
    if (!volume) { say('Transport', keys ? 'Keys volume' : 'Studio volume', '-'); return; }
    const notch = notches[keys ? 0 : 1];
    if (now() - notch.at >= NOTCH_MS) notch.left = 0;
    let db = (Math.sign(volume.db) * Math.round(Math.abs(volume.db) * 10)) / 10;
    for (let i = Math.abs(steps); i > 0; i--) {
      if (db === 0 && notch.left > 0) { notch.left--; continue; }
      let next = Number((db + Math.sign(steps) * VOLUME_STEP).toFixed(1));   // tenths
      if (db !== 0 && next * db <= 0) { next = 0; notch.left = NOTCH_STEPS; }   // it stops at 0 dB
      db = Math.max(volume.low, Math.min(volume.high, next));
    }
    notch.at = now();
    studio.setVolume(keys, db);
    const shown = db <= volume.low ? 'Off' : `${db > 0 ? '+' : ''}${db.toFixed(1)} dB`;
    if (display === 'text') lines('Transport', volume.name, shown);
    screens?.bars('Transport', volume.name, shown, [(db - volume.low) / (volume.high - volume.low)], 0);
  }
  function turnKnob(index, value) {
    const was = sentKnobs[index] ?? MIDDLE;
    sentKnobs[index] = value;   // where the encoder is now
    let knob = page()[bank * KNOBS + index], norm = value / 127;
    if (!knob) return;
    if (knob.steps > 1) {
      // a list: one choice for each message, whichever way it turned and however fast. The encoder never comes to its end
      const step = Math.sign(value - was);
      if (value < EDGE || value > 127 - EDGE) { sentKnobs[index] = MIDDLE; send(message.knob(index, MIDDLE)); }
      if (step === 0) return;
      norm = Math.max(0, Math.min(1, normOf(knob) + step / (knob.steps - 1)));
    }
    turning.set(knob.key, { norm, before: knob.norm, at: now(), done: false });
    const shown = studio.turn(knob.key, norm, false) ?? '-';
    if (knob.steps > 1) {
      knob = page().find((one) => one.key === knob.key) ?? knob;   // the other half of the name goes along: the family with the sound
      if (display === 'text') line(SCREEN.knob(index), 0, knob.title);
    }
    if (display === 'text') line(SCREEN.knob(index), 2, shown);
    if (!screens?.on) return;
    if (knobMode !== KNOB_MODE.plugin) showBars(index, shown);
    else screens.knob(knob.title, knob.name, shown, norm, page().map((k) => ({ name: nameOf(k.key), norm: normOf(k), text: k.key === knob.key ? shown : k.text })), nameOf(knob.key));
  }
  const normOf = (knob) => turning.get(knob.key)?.norm ?? knob.norm;
  /** The eight volumes or sends that the encoders turn now. */
  function showBars(index, value) {
    if (!screens?.on || (knobMode !== KNOB_MODE.mixer && knobMode !== KNOB_MODE.sends)) return;
    const eight = page().slice(bank * KNOBS, (bank + 1) * KNOBS), moved = eight[index], title = knobMode === KNOB_MODE.mixer ? 'Volume' : 'Sends';
    screens.bars(moved?.title ?? title, moved?.name ?? title, value, eight.map(normOf), index);
  }
  function press(name) {
    const set = studio.clips();
    const take = studio.take?.();
    if (name === 'play' && !shift && take) {
      if (!take.playing && transport.playing()) transport.stop();   // the take is heard alone
      say('Transport', 'Take', !studio.toggleTake() ? 'No notes' : take.playing ? 'Stopped' : `${take.bars} bar${take.bars === 1 ? '' : 's'}`);
      return;
    }
    if (take?.playing && ['play', 'stop', 'record'].includes(name)) studio.toggleTake();
    if (name === 'play') {
      if (shift) { transport.seek(0); if (!transport.playing()) transport.play(); }
      else if (transport.playing()) transport.stop(); else transport.play();
    } else if (name === 'stop') transport.stop();
    else if (name === 'record') transport.record();
    else if (name === 'up' || name === 'down') {
      const step = name === 'up' ? -1 : 1;
      if (shift || !set) { choose(name, false); going = { name, since: now(), at: now() + HOLD_MS, steps: 0 }; }   // without clips the two buttons have no rows to go through
      else if (!scenesShown) row = Math.max(0, Math.min(row + step, Math.max(0, rows(set) - 2)));
    } else if (name === 'scene') {
      if (!set) { if ((studio.playsOwn?.() ?? null) !== null) sayChosen(studio.swapSound() ?? 'No instruments'); }
      else if (shift) firstLane = set && firstLane + 8 < set.lanes.length ? firstLane + 8 : 0;
      else if (set?.scenes[row]) studio.scene(set.scenes[row].id);
    } else if (name === 'func') { if (shift) studio.stopClips(); else scenesShown = !scenesShown; }
    else if (name === 'bankUp') { bank = Math.max(0, bank - 1); showBars(-1, ''); }
    else if (name === 'bankDown') { bank = Math.max(0, Math.min(bank + 1, Math.ceil(page().length / KNOBS) - 1)); showBars(-1, ''); }
  }
  function pressPad(index) {
    const set = studio.clips();
    if (!set) return;   // it closed a moment ago
    if (scenesShown) { if (set.scenes[index]) studio.scene(set.scenes[index].id); return; }
    const lane = set.lanes[firstLane + (index % 8)], clip = lane?.clips[row + Math.floor(index / 8)];
    if (clip) studio.launch(lane.name, clip.id);
  }

  // The scale button and the chords of the device follow the song. Only a change goes out: what the person chooses on the device stays until then, and the scale is never turned on here
  function tellScale() {
    const scale = studio.scale?.(), key = scale && `${scale.root}:${scale.scaleId}`;
    if (!key || key === sentScale) return;
    sentScale = key;
    const number = scaleNumber(scale.scaleId);
    if (number !== null) { send(message.scaleRoot(scale.root)); send(message.scaleType(number)); }
  }

  return {
    /** Takes the device over: DAW mode off and on again (it may still be on after a crash), the Drum mode to this port, and every light. */
    connect() {
      send(message.daw(false)); send(message.daw(true)); send(message.drums(true));
      padMode = PAD_MODE.daw; knobMode = KNOB_MODE.plugin; saidInShift = false; sentScale = ''; setShift(false); going = null; held.clear();
      clips = hasSet(studio.clips()); modeSetAt = null; askAgain = false; repaintAt = null; refreshedAt = now();
      if (!clips) setPadMode(PAD_MODE.drum);
      forgetPads(); sentKnobs = []; mappedAt = []; sentLights = {}; sentText = new Map(); moment = false;
      connected = true;
      arrange();
      refresh();
      if (stillText()) send(message.show(mini, SCREEN.still));
      send(message.askPadMode()); send(message.askKnobMode());   // the first answer says that the device listens
      tellScale();
    },
    /** Gives the device back as a plain keyboard; a turn that was not written yet is written. */
    close() {
      write();
      connected = false;
      if (display !== 'off') { send(message.hide(mini, SCREEN.moment)); send(message.hide(mini, SCREEN.still)); }
      send(message.drums(false)); send(message.daw(false));
    },
    /** The device answered for the first time: in Text it says so for a moment (the logo of the other modes is of `screens`). */
    welcome(version, device) { if (display === 'text') lines(`AMPLE ${version}`.trim(), 'Connected', device); },
    /** Whether every pad is a drum, also in the mode for clips: there is no set to start. */
    get padsAreDrums() { return !clips; },
    get display() { return display; },
    /** Another mode works at once: the texts and what comes up by itself follow it. */
    set display(value) {
      if (value === display) return;
      display = value;
      if (!connected) return;
      sentText = new Map(); moment = false;
      if (value === 'off') {
        send(message.hide(mini, SCREEN.moment)); send(message.hide(mini, SCREEN.still));
        for (let i = 0; i < KNOBS; i++) send(message.layout(mini, SCREEN.knob(i), 4));   // as the device begins (p18)
        return;
      }
      arrange(); refresh();
      if (stillText()) send(message.show(mini, SCREEN.still));
    },
    /** One event of readLaunchkey. */
    handle({ type, index = 0, name, value }) {
      if (type === 'pad' && !clips) type = 'drum';   // no clip to start: a hit is never dead
      const answers = (type === 'padMode' && confirms(value)) || (type === 'knobMode' && value === knobMode);   // the device says what it has: nobody touched it
      if (!answers && type !== 'drum' && (value !== 0 || type === 'knob')) screens?.touch();   // a drum says so itself, below
      if (type === 'drum') screens?.strike(index, value > 0, lookAt(index).name);
      if (type === 'drum') { if (value > 0) held.add(index); else held.delete(index); paintDrum(index); return; }
      if (type === 'padMode') { if (!answers) { padMode = value; modeSetAt = null; paintAgain(); if (value === PAD_MODE.drum) screens?.drums(); } }
      else if (type === 'knobMode') { if (value !== knobMode) { knobMode = value; bank = 0; sentKnobs = []; showBars(-1, ''); } }
      else if (type === 'button') { if (name === 'shift') { setShift(value > 0); return; } if (value > 0) press(name); else if (going?.name === name) going = null; }
      else if (type === 'pad') { if (value > 0) pressPad(index); }
      else if (type === 'knob') { turnKnob(index, value); return; }
      else if (type === 'turn') { turnTransport(index, value); return; }
      else return;
      refresh();
    },
    /** An encoder turned the parameter that MIDI Learn gave it: the display shows it, whatever the page. */
    showMapped(encoder, value) {
      sentKnobs[encoder] = value; mappedAt[encoder] = now();
      const knob = studio.mapped?.(encoder);
      if (!knob) return;
      if (display === 'text') line(SCREEN.knob(encoder), 2, knob.text);
      if (screens?.on) screens.knob(knob.title, knob.name, knob.text, knob.norm, [], nameOf(knob.key));
    },
    /** About ten times a second: writes what rests, and sends what changed. */
    poll() {
      const knobs = page();
      for (const [key, turn] of turning) {
        if (!turn.done && now() - turn.at >= REST_MS) { studio.turn(key, turn.norm, true); turn.done = true; turn.at = now(); }
        else if (turn.done) {
          const knob = knobs.find((k) => k.key === key);
          if (!knob || knob.norm !== turn.before || now() - turn.at >= SETTLE_MS) turning.delete(key);   // the song has the value now
        }
      }
      if (tempo && now() - tempo.at >= REST_MS) { studio.setTempo(tempo.bpm); tempo = null; }
      if (askAgain && now() - (modeSetAt ?? 0) >= MODE_MS) { askAgain = false; modeSetAt = null; send(message.askPadMode()); }
      tellScale();
      goOn();
      refreshOne();
      refresh();
    },
    get state() { return { padMode, knobMode, row, firstLane, bank, scenesShown }; },
  };
}
