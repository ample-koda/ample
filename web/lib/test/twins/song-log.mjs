import { inSong, levelCounts, logRows, messageText, whereText } from '../../log-view.mjs';

export default {
  rows: ({ events, shown }) => logRows(events, shown).map(({ kind, event, count }) => (kind === 'budget'
    ? { budget: true, level: event.level, text: event.message }
    : { level: event.level, where: whereText(event), text: messageText(event), count, line: inSong(event) ? event.line : 0 })),
  counts: ({ events }) => levelCounts(events),
};
