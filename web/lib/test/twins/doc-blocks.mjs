import { markdownBlocks } from '../../doc-comments.mjs';

export default {
  blocks: ({ markdown }) => markdownBlocks(markdown),
};
