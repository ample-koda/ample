// What plays live, what is made again and what plays its built take (native: FuseCapabilities.cs, FuseChain.cs, EffectWindow.cs, StreamingEffects.cs).
import { graphOf, templateOf } from '../twin-graph.mjs';
import { WINDOW_TYPES, baseId, compressorLaw, effectWindowBars, effectWindowOf, planChain } from '../../live-chain-model.mjs';

const take = () => ({ take: true });
// the page also has the bars a block is placed at
const pageOf = (song) => {
  const { nodes, links } = graphOf(song);
  return { nodes: nodes.map((n) => ({ ...n, parts: song.blocks.find((b) => b.name === n.id).parts ?? [] })), links };
};
const planOf = (song, block, songVersion) => {
  const { nodes, links } = pageOf(song);
  return planChain({ nodes, links, target: block, takeOf: take, songVersion });
};

export default {
  // the smallest song in which the block can play: notes from a clip, sound from a block that only has a take
  plays: ({ type, params = {} }) => {
    const t = templateOf(type);
    if (!t.outputs.some((o) => o.type === 'audio')) return 'no sound of its own';
    const from = t.inputs.flatMap((i) => ({ audio: [`sound.audio -> ${i.name}`], midi: [`riff.notes -> ${i.name}`] })[i.type] ?? []).slice(0, 1);
    const blocks = [{ name: 'riff', type: 'midi-clip' }, { name: 'sound', type: 'ace-music' }, { name: 'it', type, params, from }];
    const plan = planOf({ blocks }, 'it', 3);
    if (!plan.ok) return plan.reason;
    const item = plan.items.find((i) => baseId(i.id) === 'it');
    if (!item) return 'live';   // a pass-through: the plan looks through it
    return { effect: 'live', sum: 'live', local: 'made again', source: 'take' }[item.kind];
  },
  chain: ({ song, block }) => {
    const plan = planOf(song, block, 3);
    if (!plan.ok) return { refused: true };
    return { live: plan.items.filter((i) => i.kind === 'effect').map((i) => i.id), source: plan.sources[0] };
  },
  windowTypes: () => [...WINDOW_TYPES].sort(),
  window: ({ song, block, version }) => {
    const { nodes, links } = pageOf(song), byId = new Map(nodes.map((n) => [n.id, n])), node = byId.get(block);
    return effectWindowOf(node, byId, links, version) ? effectWindowBars(node) : null;
  },
  compressorLaw: ({ params }) => compressorLaw(params),
};
