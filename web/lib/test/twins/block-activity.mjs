import * as model from '../../block-activity.mjs';

const node = ({ disabled, notes, bars, ...n }) => ({ ...n, flags: disabled ? ['disabled'] : [], params: { notes, bars } });

export default {
  fxKinds: () => model.FX_KINDS,
  fxKind: ({ types }) => types.map(model.fxKind),
  takeTime: ({ seconds, bar, tempo, firstBar, parts }) => model.takeTime({ seconds }, bar, tempo, firstBar, parts),
  localBar: ({ parts, bar }) => model.localBar(parts, bar),
  inParts: ({ parts, bar }) => model.inParts(parts, bar),
  songBar: ({ time, tempo, firstBar }) => model.songBar(time, tempo, firstBar),
  levelAt: ({ peaks, seconds, bar, tempo, firstBar, hold, parts }) => model.levelAt({ peaks, seconds }, bar, tempo, firstBar, hold, parts),
  activity: ({ nodes, links, bar }) => {
    const lit = model.activity({ nodes: nodes.map(node), links }, bar);
    return { nodes: [...lit.nodes].sort(), links: [...lit.links].sort() };
  },
  noteReferences: ({ nodes }) => model.noteReferences(nodes.map(node)),
};
