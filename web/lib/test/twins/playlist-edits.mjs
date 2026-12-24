// What the menus of the Playlist offer for a line, and the blocks it is made of (native: PlaylistChoices.cs).
import { effectTypes, ownBlocks, sourceTypes, targetsOf } from '../../playlist-edits.mjs';
import { allTemplates, documentOf, graphOf, templates } from '../twin-graph.mjs';
import { derivePlaylist } from '../../playlist-model.mjs';

const lineOf = ({ song, line }) => derivePlaylist(documentOf(song), templates).lines.find((l) => l.chain.includes(line) || l.sources.some((s) => s.block === line));

export default {
  effectTypes: () => effectTypes(allTemplates()),
  sourceTypes: () => sourceTypes(allTemplates()),
  targets: (a) => targetsOf(graphOf(a.song), lineOf(a)),
  sendTargets: (a) => targetsOf(graphOf(a.song), lineOf(a), true),
  ownBlocks: (a) => ownBlocks(lineOf(a)).sort(),
};
