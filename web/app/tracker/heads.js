// The heads above the channels: name, mute, solo, volume, pan, plugin and level. The twin of src/Ample.Serendipity/Tracker/TrackerView.Heads.cs. @ample:tracker-heads
import { el } from './dom.js';
import { dial, toggle } from './parts.js';
import { click } from '../../lib/tracker-host/grid-model.mjs';
import { withoutTrailing } from '../../lib/tracker-host/routing.mjs';

/** The parts of a list; a sign between quotes belongs to a name. */
export function pieces(text, sign) {
  const parts = [];
  let quoted = false, from = 0;
  for (let i = 0; i <= text.length; i++) {
    // quotes-ok: a list of a tracker block has no escape: a name with a quote in it is never written
    if (text[i] === '"') quoted = !quoted;
    if (i < text.length && (quoted || text[i] !== sign)) continue;
    const part = text.slice(from, i).trim();
    if (part) parts.push(part);
    from = i + 1;
  }
  return parts;
}

/** A part of a list of channels without one of them: a number goes, a range falls in two, the name of the channel goes. */
export function withoutChannel(part, channel, module) {
  const range = /^(\d+)\.\.(\d+)$/.exec(part), run = (a, b) => (a > b ? [] : [a === b ? String(a) : `${a}..${b}`]);
  if (range) {
    const from = Number(range[1]), to = Number(range[2]);
    return channel < from || channel > to ? [part] : [...run(from, channel - 1), ...run(channel + 1, to)];
  }
  if (part === 'all') return [...run(1, channel - 1), ...run(channel + 1, module.channels.length)];
  const { name } = module.channels[channel - 1];
  return part === String(channel) || (name !== '' && part.replace(/^"(.*)"$/, '$1') === name) ? [] : [part];
}

/** Whether a list of channels names one. */
export const listHas = (text, channel, module) => pieces(text, '+').some((part) => { const left = withoutChannel(part, channel, module); return left.length !== 1 || left[0] !== part; });

const written = (host, name) => withoutTrailing(String(host.params?.()[name] ?? '')).trim().replace(/^'(.*)'$/s, '$1');
const numberOf = (text) => { const n = parseFloat(String(text ?? '0')); return Number.isFinite(n) ? Math.round(Math.min(9999, Math.max(-9999, n))) : 0; };

export class TrackerHeads {
  #heads = new Map(); #drag = null;

  constructor(view) {
    this.view = view;
    this.muted = new Set();
    this.solo = new Set();
    this.inSong = toggle('Also in the song', 'Mute in song', 'Off: mute and solo are only for your ears. On: M writes the mute into the song.', () => this.read());
    this.strip = el('div', { className: 'tkheads', role: 'group', 'aria-label': 'Channels' });
    this.element = el('div', { className: 'tkheadrow' }, [this.strip, this.inSong]);
  }

  get #writes() { return this.inSong.getAttribute('aria-pressed') === 'true'; }
  isSilent(channel) { return this.muted.has(channel) || (this.solo.size > 0 && !this.solo.has(channel)); }

  mutedInSong(module, channel) { const { host } = this.view; return host.block ? listHas(written(host, 'mute'), channel, module) : module.channels[channel - 1].muted; }

  toggleMute(channel) {
    if (this.#writes) return this.view.allowed(true) ? this.#writeMute(channel) : null;
    if (!this.muted.delete(channel)) this.muted.add(channel);
    return this.#tell();
  }

  toggleSolo(channel) { if (!this.solo.delete(channel)) this.solo.add(channel); this.#tell(); }

  /** Tells the player which channels are silent. */
  tellMutes() {
    const count = this.view.controller.module?.channels.length ?? 0;
    for (let c = 1; c <= count; c++) this.view.sound?.mute(c, this.isSilent(c));
  }

  #tell() { this.tellMutes(); this.read(); }

  #writeMute(channel) {
    const { controller, host } = this.view, { module } = controller;
    if (!module || channel > module.channels.length) return null;
    if (!host.block) return controller.run({ op: 'channel-set', channel, muted: !module.channels[channel - 1].muted });
    // names and instruments in the list stay as they were written: only this channel comes in or goes out
    const parts = pieces(written(host, 'mute'), '+');
    if (this.mutedInSong(module, channel)) return host.setBlock?.([['mute', parts.flatMap((p) => withoutChannel(p, channel, module)).join('+')]], `Channel ${channel} is heard again`);
    return host.setBlock?.([['mute', [...parts, channel].join('+')]], `Muted channel ${channel}`);
  }

  /** The module, the channels on screen or the settings of the block are other ones. */
  read() {
    const { controller, grid, host } = this.view, { module } = controller, l = grid.layout;
    if (!module || !l) return;
    const { firstChannel, channel: now } = controller.grid, last = Math.min(module.channels.length, firstChannel + Math.ceil(Math.max(1, this.strip.clientWidth - l.gutter) / l.channelWidth));
    for (const [c, head] of this.#heads) if (c <= firstChannel || c > last) { head.card.remove(); this.#heads.delete(c); }
    const sections = new Map((host.sections?.() ?? []).filter((s) => s.kind === 'channel').map((s) => [Number(s.label), Object.fromEntries((s.parameters ?? []).map((p) => [p.name, p.value]))]));
    for (let c = firstChannel + 1; c <= last; c++) {
      if (!this.#heads.has(c)) { const head = this.#make(c); this.#heads.set(c, head); this.strip.append(head.card); }
      const head = this.#heads.get(c), channel = module.channels[c - 1], section = sections.get(c), silent = this.mutedInSong(module, c);
      head.card.style.transform = `translateX(${l.gutter + (c - 1 - firstChannel) * l.channelWidth}px)`;
      head.card.style.width = `${Math.max(20, l.channelWidth - 2)}px`;
      head.card.classList.toggle('now', c === now);
      head.name.textContent = `${c} ${channel.name || 'Channel'}`;
      head.name.setAttribute('aria-label', `Channel ${c} ${channel.name}`.trim());
      head.mute.show(this.#writes ? silent : this.muted.has(c));
      head.solo.show(this.solo.has(c));
      head.volume.show(host.block ? numberOf(section?.gain) : channel.volume);
      head.pan.show(host.block ? numberOf(section?.pan) : channel.pan);
      const on = host.block ? Boolean(host.setBlock) : controller.editable;
      head.volume.enable(on);
      head.pan.enable(on);
      head.note.textContent = [channel.plugin > 0 ? `plugin ${channel.plugin}` : '', silent ? 'muted in the song' : ''].filter(Boolean).join(', ');
      head.tint.style.background = channel.color === null || channel.color === undefined ? '' : `#${channel.color.toString(16).padStart(6, '0')}`;
    }
  }

  #make(channel) {
    const { view } = this, { controller, host } = view;
    const section = (option, value) => host.setBlock?.([[`channel${channel}.${option}`, value]], `Channel ${channel}: ${option} ${value}`);
    const name = el('button', { type: 'button', className: 'tkheadname', title: 'A click opens the menu of the channel; drag it to move the channel' });
    name.addEventListener('click', () => { if (!this.#drag?.moved) { const box = name.getBoundingClientRect(); this.menu(channel, box.left, box.bottom); } this.#drag = null; });
    name.addEventListener('pointerdown', (e) => { if (e.button === 0 && e.pointerType !== 'touch') { this.#drag = { channel, x: e.clientX, moved: false, to: channel };
      name.setPointerCapture(e.pointerId); } });
    name.addEventListener('pointermove', (e) => this.#dragged(e));
    name.addEventListener('pointerup', () => this.#dropped());
    name.addEventListener('pointercancel', () => { this.#drag = null; this.#showDrop(0); });
    const mute = toggle('M', `Mute channel ${channel}`, 'Mute (Alt+M)', () => this.toggleMute(channel));
    const solo = toggle('S', `Solo channel ${channel}`, 'Hear this channel alone (Alt+S)', () => this.toggleSolo(channel));
    const volume = host.block ? dial(`Channel ${channel} gain`, -60, 12, (v) => section('gain', `${v} dB`), { unit: 'dB' })
      : dial(`Channel ${channel} volume`, 0, 64, (v) => controller.run({ op: 'channel-set', channel, volume: v }));
    const pan = host.block ? dial(`Channel ${channel} pan`, -100, 100, (v) => section('pan', String(v)))
      : dial(`Channel ${channel} pan`, 0, 256, (v) => controller.run({ op: 'channel-set', channel, pan: v }));
    const tint = el('div', { className: 'tktint' }), level = el('div', { className: 'tklevel' }), note = el('span', { className: 'note' });
    const card = el('div', { className: 'tkhead' }, [tint, el('div', { className: 'tkheadtop' }, [name, mute, solo]), el('div', { className: 'tkheaddials' }, [volume, pan, note]), level]);
    return { card, name, mute, solo, volume, pan, note, tint, level };
  }

  #dragged(e) {
    const drag = this.#drag;
    if (!drag || (!drag.moved && Math.abs(e.clientX - drag.x) < 12) || !this.view.controller.editable) return;
    drag.moved = true;
    const l = this.view.grid.layout, x = e.clientX - this.strip.getBoundingClientRect().left - l.gutter;
    drag.to = Math.min(this.view.controller.module.channels.length, Math.max(1, Math.floor(x / l.channelWidth) + 1 + this.view.controller.grid.firstChannel));
    this.#showDrop(drag.to === drag.channel ? 0 : drag.to);
  }

  #showDrop(channel) { for (const [c, head] of this.#heads) head.card.classList.toggle('drop', c === channel); }

  #dropped() {
    const drag = this.#drag;
    this.#showDrop(0);
    if (drag?.moved && drag.to !== drag.channel && this.view.allowed()) this.view.controller.run({ op: 'channel-move', channel: drag.channel, to: drag.to });
  }

  levels(levels) { for (const [c, head] of this.#heads) head.level.style.transform = `scaleX(${Math.min(1, Math.max(0, levels?.[c - 1] ?? 0))})`; }

  #nameOf(module, channel) {
    const { name } = module.channels[channel - 1];
    return name && !/["\u0000-\u001f]/.test(name) && module.channels.filter((c) => c.name === name).length === 1 ? `"${name}"` : String(channel);
  }

  /** Puts a channel in a list of the block under the first free word (lane3=…); says so when all are taken. Gives the word. */
  addTo(list, word, most, what, done) {
    const { host } = this.view, text = written(host, list), used = new Set(pieces(text, ' ').map((p) => p.split('=')[0]));
    for (let i = 1; i <= most; i++) {
      if (used.has(word + i)) continue;
      host.setBlock([[list, `${text} ${word}${i}=${what}`.trim()]], `${done}: ${word}${i}`);
      return word + i;
    }
    this.view.say(`All ${most} are in use. A second tracker block with the same file has ${most} more.`);
    return null;
  }

  menu(channel, x, y) {
    const { view } = this, { controller, host } = view, { module } = controller;
    if (!module) return;
    controller.do((g, m) => ({ next: click(g, m, { row: g.row, channel, column: 0 }), command: null, status: '', notes: [], refused: false }));
    const name = this.#nameOf(module, channel);
    view.menu(x, y, [
      ...view.commandItems('Channel', { to: String(channel) }, { channel }),
      ...(host.block && host.setBlock ? [
        '-',
        { label: 'Give this channel a lane', title: 'The channel leaves the mix of the block and comes out of a lane of its own, for its own effects',
          fn: () => this.addTo('lanes', 'lane', 8, name, `Gave channel ${channel} a lane`) },
        { label: 'Send its notes to another block', title: 'A synth or a sampler can take the notes of this channel',
          fn: () => this.addTo('note-lanes', 'notes', 4, name, `Channel ${channel} gives its notes`) },
        { label: 'Use the volume of this channel elsewhere', title: 'Another block can follow the volume of this channel',
          fn: () => this.addTo('controls', 'control', 4, `volume:${channel}`, `Channel ${channel} gives its volume`) },
      ] : []),
    ]);
  }
}
