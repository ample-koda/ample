import { parseGmProgram } from '../../gm-programs.mjs';
import * as model from '../../seq-channel-model.mjs';

export default {
  settings: ({ type }) => model.settingsOf(type)
    .map(({ key, label, fallback, min = null, max = null, whole = null, options = null }) => ({ key, label, fallback, min, max, whole, options })),
  changes: ({ channel, typed }) => model.channelChanges(channel, typed),
  drop: ({ channel, path, folder = false }) => model.dropKey(channel, path, folder),
  program: ({ text }) => parseGmProgram(text),
  noSound: ({ channel }) => model.noSound(channel),
  auditionPitch: ({ channel }) => model.auditionPitch(channel),
};
