import { createScreenDirector } from '../../screen-director.mjs';
import { createSplashChooser } from '../../splash-chooser.mjs';
import { createFramePump } from '../../frame-pump.mjs';
import { PixelCanvas } from '../../pixel-canvas.mjs';
import { drawScreen, screenModel } from '../../device-screens.mjs';

function director({ off, eggs, look, steps }) {
  let clock = 0;
  const of = { block: 'bass', tempo: 120, playing: false, recording: false, countIn: 0, waiting: null, plays: [] };
  const feed = {
    stage: () => of.stage ?? 'none',
    block: () => of.block, song: () => of.song ?? null, sound: () => of.sound ?? null,
    beatsPerBar: () => 4, tempo: () => of.tempo, beat: () => 0, playing: () => of.playing, recording: () => of.recording, countIn: () => of.countIn, level: () => [0, 0],
    waiting: () => of.waiting, isPlaying: (id) => of.plays.includes(id),
  };
  const made = createScreenDirector({ feed, now: () => clock });
  made.on = !off; made.eggs = Boolean(eggs);
  if (look) made.splashes = () => ({ look, count: 0 });
  return steps.map(([what, ...a]) => {
    if (what === 'set') { of[a[0]] = a[1]; return ''; }
    if (what === 'held') { [made.held] = a; return `${made.model.kind} ${made.model.fresh} ${made.model.over}`; }
    if (what === 'scrolls') { [made.scrolls] = a; return ''; }
    if (what === 'since') { const m = made.model; return `${m.titleSince} ${m.nameSince} ${m.valueSince} ${m.stage}${m.place ? ` ${m.place}` : ''}`; }
    if (what === 'at') { [clock] = a; made.poll(); } else if (what === 'knob') made.knob(...a, [], ''); else made[what](...a);
    const { model: m, text } = made, more = m.kind === 'count' ? ` ${m.count}` : m.kind === 'record' ? ` ${Math.round(m.length * 100) / 100}`
      : m.kind === 'drums' ? ` ${m.name} ${m.lit}` : m.kind === 'perform' ? ` ${m.name} ${m.playing ? 'playing' : 'waiting'}` : '';
    return `${m.kind}${m.kind === 'splash' && m.look !== 'logo' ? ` ${m.look}` : ''}${more}|${text.title}/${text.name}/${text.value}`;
  });
}

function pump({ answers, refresh = 0, steps }) {
  let clock = 0, gone = false, cleared = 0, last = null, over = 0;
  const named = (name) => screenModel({ kind: 'rest', name }), names = [];
  const output = { width: 128, height: 64, answers, refreshMs: refresh,
    send(canvas) { if (gone) return false; last = new PixelCanvas(128, 64); last.copyFrom(canvas); return true; }, clear() { cleared++; }, over() { over++; } };
  const made = createFramePump({ output, now: () => clock });
  return steps.map(([what, value, fresh = 0, tries = 0]) => {
    if (what === 'show') { names.push(value); made.show({ ...named(value), fresh, over: tries }, 'picture', null); return ''; }
    if (what === 'scroll') { made.show(screenModel({ kind: 'choice', name: value, scrolls: true }), 'picture', null); return ''; }
    if (what === 'none') { made.show(named(''), 'none', null); return ''; }
    if (what === 'ready') { made.ready(); return ''; }
    if (what === 'gone') { gone = true; return ''; }
    if (what === 'close') { made.close(); return ''; }
    if (what === 'last') return names.find((name) => { const canvas = new PixelCanvas(128, 64); drawScreen(canvas, named(name)); return canvas.same(last); }) ?? '';
    clock = value;
    const wait = made.tick();
    return `${made.sent} ${wait}${made.silent ? ' silent' : ''}${cleared ? ` cleared ${cleared}` : ''}${over ? ` over ${over}` : ''}`;
  });
}
function splashes({ settings, steps }) {
  let clock = null, dice = 0;
  const of = { splash: 'random', easterEggs: true, starts: 0, lastSplash: '', lastNight: '', ...settings }, chooser = createSplashChooser({ settings: of, clock: () => clock, random: () => dice });
  return steps.map(([what, value, busy, roll = 0]) => {
    if (what === 'start') chooser.countStart(); else if (what === 'at') clock = new Date(value); else dice = roll;
    const next = what === 'next' ? chooser.next(value, busy) : null;
    return `${next ? `${next.look} ${next.count} ` : ''}${of.starts} ${of.lastSplash}|${of.lastNight}`;
  });
}
export default { director, pump, splashes };
