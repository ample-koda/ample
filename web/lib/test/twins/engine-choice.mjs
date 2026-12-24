import { engineProblem, formatEngine, parseEngine } from '../../engine-choice.mjs';

const state = ({ configured, connected, models }) => ({ faer: { configured, connected }, models });

export default {
  parse: ({ text }) => parseEngine(text),
  // the caller of the web writes the quotes
  format: ({ route, model }) => formatEngine(route, model),
  problem: ({ route, model, servers }) => engineProblem({ blockType: 'ace-music', route, model, state: state(servers) }),
};
