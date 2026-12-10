// How AMPLE 0.1.32 read a word that a choice of a template does not take (spec/old-choices.json): an ample 1 song keeps that reading
// (AmpleVersions.ForBuild), an ample 2 song refuses the word (AMP2104). Twin of src/Ample.Language/OldChoices.cs.
import { OLD_CHOICES } from './old-choices-data.mjs';

export { OLD_CHOICES };

const NUMBER = /^\s*[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?\s*$/;

/**
 * The choice 0.1.32 read a written word as: the word when the choice takes it, null when 0.1.32 refused it or the parameter has no row.
 * `params` are the other lines of the block (a filter that writes model reads the choices of now).
 */
export function oldChoiceReadAs(type, name, word, params = {}, quoted = false) {
  const rule = OLD_CHOICES[type]?.[name];
  if (!rule) return null;
  if (rule.fixed) return rule.fixed;   // 0.1.32 did not read the parameter (map enabled)
  if (quoted && rule.quoted) return rule.quoted;   // 0.1.32 compared the text with its quotes (cut enabled "off" played on)
  const newer = rule.unlessParameter && params[rule.unlessParameter] !== undefined;
  const options = !newer && rule.oldOptions ? rule.oldOptions : rule.options;
  if (options.includes(word)) return word;
  const key = rule.ignoreCase ? word.toLowerCase() : word;
  if (rule.words && Object.hasOwn(rule.words, key)) return rule.words[key];
  if (rule.ignoreCase) {
    const folded = options.find((o) => o.toLowerCase() === key);
    if (folded) return folded;
  }
  if (rule.keep && new RegExp(rule.keep).test(word)) return word;
  for (const [form, choice] of rule.patterns || []) if (new RegExp(form).test(word)) return choice;
  if (rule.number && NUMBER.test(word)) {
    const n = Number(word);
    for (const [below, choice] of rule.number) if (below === null || n < below) return choice;
  }
  return rule.else ?? null;
}
