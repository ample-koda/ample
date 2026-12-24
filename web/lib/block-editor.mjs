// Which editor a block has: what opens when a block is opened (issues 7 and 21). Twin of BlockOpening in src/Ample.Serendipity/BlockOpening.cs, with the windows the page has. Pure.

/** The kind of editor of a block: rack, tracker, roll, melody, steps, lyrics, mixer, window (the knobs of an instrument or an effect) or properties (its values in the panel). */
export function editorOf(node, template) {
  switch (node?.tpl) {
    case 'sequencer': return 'rack';
    case 'tracker': return 'tracker';
    case 'midi-clip': return node.params?.notes === undefined && (node.params?.melody !== undefined || node.params?.chords !== undefined) ? 'melody' : 'roll';
    case 'midi': return 'roll';
    case 'drums': case 'guitar': return 'steps';
    case 'lyrics': return 'lyrics';
    case 'mixer': case 'bus': return 'mixer';
    default: return (template?.parameters ?? []).some((p) => p.name !== 'enabled') ? 'window' : 'properties';
  }
}
