import { parseView, snapLlama } from '../../view-lines.mjs';
import { freshName, sectionAt } from '../../view-sections.mjs';

const read = (text) => {
  const { found, unread, pins, ...view } = parseView(text);
  const sections = [...view.sections].sort((a, b) => a.at - b.at);
  return { ...view, sections, pins: [...new Set(pins)].sort(), unread: [...unread].sort() };
};

export default {
  read: ({ text }) => read(text),
  snapLlama: ({ scale }) => snapLlama(scale),
  freshName: ({ list }) => freshName(list),
  sectionAt: ({ list, bar }) => sectionAt(list, bar),
};
