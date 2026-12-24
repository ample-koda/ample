import { fuzzyScore, rankFiles } from '../../fuzzy.mjs';

export default {
  score: ({ query, path }) => fuzzyScore(query, path),
  rank: ({ paths, query, recent, limit }) => rankFiles(paths, query, recent, limit),
};
