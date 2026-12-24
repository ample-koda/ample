import * as model from '../../fade-model.mjs';

const position = (p) => ({ value: p.value, seconds: p.seconds });
const parsed = (text) => {
  const f = model.parseFade(text);
  return f && { fadeIn: f.fadeIn, start: position(f.start), length: position(f.length), shape: f.shape };
};

export default {
  shapes: () => model.FADE_SHAPES,
  fadeable: ({ type, name }) => model.fadeable(type, name),
  parse: ({ text }) => parsed(text),
  rewrite: ({ text }) => parsed(text) && model.formatFade(parsed(text)),
  amountAt: ({ text, seconds, secondsPerBar }) => model.fadeAmountAt(model.parseFade(text), seconds, secondsPerBar),
};
