import { text } from '../../koda-text.mjs';

export default {
  label: ({ risk }) => text('en', `risk.${risk}`),
  mode: ({ risk }) => text('en', `do.mode.${risk}`),
};
