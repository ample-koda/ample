import { autoArrange } from '../../auto-arrange.mjs';

export default {
  arrange: ({ nodes, links, selected, pinned = [], mode = 'ltr' }) => autoArrange(nodes, links, selected, pinned, { mode }),
};
