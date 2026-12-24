import { blobFolds, blobFoldText } from '../../blob-fold.mjs';

export default { folds: ({ text }) => blobFolds(text).map((f) => ({ line: f.line, text: blobFoldText(f.bytes) })) };
