import { FLITE_WORDS_RANGE, fieldChanges, modeChanges, voiceChanges } from '../../speech-defaults.mjs';
import { FLITE_PHONEMES, fliteProblem } from '../../flite-phones.mjs';
import { isQuoted, quoteLiteral, unquoteLiteral } from '../../string-literal.mjs';

const written = (items) => items.map(({ name, value, remove }) => ({ name, value: remove ? null : value }));

export default {
  isQuoted: ({ raw }) => isQuoted(raw),
  unquote: ({ raw }) => unquoteLiteral(raw),
  quote: ({ text }) => quoteLiteral(text),
  ranges: () => FLITE_WORDS_RANGE,
  phonemes: () => FLITE_PHONEMES,
  // the web names every phoneme after an unknown one; the native Studio has them in its tip
  fliteProblem: ({ phonemes }) => fliteProblem(phonemes)?.message.replace(/ The phonemes are: .*$/, '') ?? null,
  voiceChanges: ({ key, written: params, phonemes, draft }) => written(voiceChanges(key, params, phonemes, draft)),
  modeChanges: ({ mode, phonemes, draft }) => written(modeChanges(mode, phonemes, draft)),
  fieldChanges: ({ phonemes, value }) => written(fieldChanges(phonemes, value)),
};
