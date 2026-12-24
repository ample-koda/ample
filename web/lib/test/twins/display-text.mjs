import * as text from '../../display-text.mjs';

export default {
  size: ({ bytes }) => text.fileSize(bytes),
  clock: ({ seconds }) => text.clockText(seconds),
  matches: ({ row, query }) => text.matchesRow(row, query),
};
