// Where a new sound can play: the mixers and buses that lead to the master, the nearest first. The page only asks which one when there is more than one mixer; the cable itself is
// made by route.auto (docs/song-edits.md), which chooses the same way (RouteEdits.Targets; spec-tests/nectar/route-targets.json holds both to it). Pure. @ample:route

/**
 * @param {{ nodes: { id: string, tpl: string }[], links: { from: string, to: string, inName?: string, disabled?: boolean }[] }} graph the song as the page draws it
 * @returns {{ id: string, tpl: string }[]} the mixers and buses
 */
export function soundTargets({ nodes, links }) {
  const byId = new Map(nodes.map((n) => [n.id, n]));
  const into = new Map();
  for (const l of links) if (!l.disabled && l.inName !== 'key') into.set(l.to, [...(into.get(l.to) ?? []), l.from]);
  const found = [], seen = new Set(), ahead = nodes.filter((n) => n.tpl === 'master');
  for (let i = 0; i < ahead.length; i++) {
    const node = ahead[i];
    if (seen.has(node.id)) continue;
    seen.add(node.id);
    if (node.tpl === 'mixer' || node.tpl === 'bus') found.push(node);
    for (const from of into.get(node.id) ?? []) if (byId.has(from)) ahead.push(byId.get(from));
  }
  return found;
}

const laneOf = (input) => { const m = /^(?:audio|in)(\d+)$/.exec(input ?? ''); return m ? Number(m[1]) : 0; };
/**
 * The strip of a mixer or bus that a sound lands on, through the effects behind it: { mixer, track } from 1; null when it reaches none, or when more than one effect hears it on the way.
 * @param {{ nodes: { id: string, tpl: string }[], links: { from: string, to: string, inName?: string, disabled?: boolean }[], isEffect: (tpl: string) => boolean }} graph @param {string} block
 */
export function trackOf({ nodes, links, isEffect }, block) {
  const typeOf = new Map(nodes.map((n) => [n.id, n.tpl])), seen = new Set();
  for (let now = block; now && !seen.has(now);) {
    seen.add(now);
    const hears = links.filter((l) => l.from === now && !l.disabled && l.inName !== 'key');
    const strip = hears.find((l) => ['mixer', 'bus'].includes(typeOf.get(l.to)) && laneOf(l.inName) > 0);
    if (strip) return { mixer: strip.to, track: laneOf(strip.inName) };
    const effects = [...new Set(hears.map((l) => l.to).filter((id) => isEffect(typeOf.get(id))))];
    now = effects.length === 1 ? effects[0] : null;
  }
  return null;
}

/**
 * Whether a sound without a strip is heard all the same: it goes straight to the master, through the effects behind it. A strip of a mixer comes first, so ask trackOf before.
 * @param {{ nodes: { id: string, tpl: string }[], links: { from: string, to: string, inName?: string, disabled?: boolean }[], isEffect: (tpl: string) => boolean }} graph @param {string} block
 */
export function goesToMaster({ nodes, links, isEffect }, block) {
  if (trackOf({ nodes, links, isEffect }, block)) return false;
  const typeOf = new Map(nodes.map((n) => [n.id, n.tpl])), ahead = [block];
  for (let i = 0; i < ahead.length; i++) {
    for (const l of links) {
      if (l.from !== ahead[i] || l.disabled || l.inName === 'key') continue;
      if (typeOf.get(l.to) === 'master') return true;
      if (isEffect(typeOf.get(l.to)) && !ahead.includes(l.to)) ahead.push(l.to);
    }
  }
  return false;
}

const SIDE = new Set(['key', 'reference', 'trigger']);
/** Whether a type of block is a sound of its own: audio out, and no audio in apart from a key or a voice to imitate. */
export function isSound(template) {
  if (!template || ['mixer', 'bus', 'master', 'send', 'join'].includes(template.id)) return false;
  const stream = (p) => ['audio', 'render', 'region'].includes(p.type);
  return (template.outputs ?? []).some((p) => p.type === 'audio') && !(template.inputs ?? []).some((p) => stream(p) && !SIDE.has(p.name));
}
