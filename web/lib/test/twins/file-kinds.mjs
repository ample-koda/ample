import * as model from '../../file-kinds.mjs';

export default {
  kinds: () => model.FILE_KINDS.map(({ id, label, ext, block, param }) => ({ id, label, ext, block, param })),
  kindOf: ({ path, folder }) => model.kindOf(path, folder)?.id,
  accepts: ({ param, kind }) => model.paramAccepts(param, model.kindById(kind)),
  formatValue: ({ path }) => model.formatValue(path),
};
