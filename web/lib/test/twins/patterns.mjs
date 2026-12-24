import * as set from '../../pattern-model.mjs';

export default {
  constants: () => ({ main: set.MAIN, builtIn: set.BUILT_IN }),
  patterns: ({ text }) => { const { patterns, problems } = set.parsePatterns(text); return { patterns, problems, written: set.formatPatterns(patterns) }; },
  song: ({ text }) => { const { entries, problems } = set.parseSong(text); return { entries, problems, written: set.formatSong(entries) }; },
  ranges: ({ song }) => set.sectionRanges(song),
  nameAtBar: ({ song, bar }) => set.nameAtBar(song, bar),
  uniqueName: ({ base, taken }) => set.uniqueName(base, taken),
  names: ({ patterns }) => set.sectionNames(patterns),
  check: ({ patterns, song }) => set.check(patterns, song),
  add: ({ patterns, name, grid }) => { const made = set.addPattern(patterns, [], name, grid); return { patterns: made.patterns, name: made.name }; },
  duplicate: ({ patterns, from, grid }) => { const made = set.duplicatePattern(patterns, [], from, grid); return { patterns: made.patterns, name: made.name }; },
  rename: ({ patterns, song, from, to }) => { const made = set.renamePattern(patterns, song, from, to); return made && { patterns: made.patterns, entries: made.entries }; },
  delete: ({ patterns, song, name }) => set.deletePattern(patterns, song, name),
  setGrid: ({ patterns, name, grid }) => set.setGrid(patterns, name, grid),
  addSection: ({ song, name, bars, at }) => set.addSection(song, name, bars, at),
  removeSection: ({ song, index }) => set.removeSection(song, index),
  moveSection: ({ song, from, to }) => set.moveSection(song, from, to),
  setBars: ({ song, index, bars }) => set.setBars(song, index, bars),
};
