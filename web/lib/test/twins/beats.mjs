import * as model from '../../beat-model.mjs';

export default {
  parseGrid: ({ text }) => model.parseGrid(text),
  fillGridOf: ({ text }) => model.fillGridOf(text),
  mapVoices: ({ beat, kit }) => model.mapVoices(beat, kit),
  gridOnKit: ({ text, mapping }) => model.gridOnKit(model.parseGrid(text), mapping),
  tempoFit: ({ bpm, min, max }) => model.tempoFit(bpm, { min, max }),
  blockNameOf: ({ id }) => model.blockNameOf(id),
};
