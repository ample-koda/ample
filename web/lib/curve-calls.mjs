// The one reading of a curve call with whitespace before its bracket (gain auto (1:-3, 5:-6)): the JavaScript twin of Ample.Language.CurveCalls
// (src/Ample.Language/CurveCalls.cs). The shared table spec-tests/curve-calls/cases.json runs both. The renderers look for `auto(`, so before ample 4 the
// spaced form was no curve (it gave no error); from ample 4 a block reads it as the call without the space. A block of an older song keeps its text.
// @ample:curve-calls
import { isCurveOption, isCurveParameter } from './curve-parameters.mjs';
import { escapes, escapesFrom4 } from './quotes.mjs';

/** The first AMPLE version that reads the spaced call as the call (AmpleVersions.CurveCallSpaceFrom). */
export const CURVE_CALL_SPACE_FROM = 4;
/** The name of the line that keeps the reading of ample 3 in a block (CurveCalls.Parameter). */
export const CURVE_CALLS_PARAMETER = 'curve-calls';
/** The word of the reading of ample 3 (CurveCalls.Legacy). */
export const CURVE_CALLS_LEGACY = 'ample-legacy-v0.3.0';

// a curve name at the start of the value (after white space and one quote), then white space on the line, then the bracket
const SPACED = /^([ \t]*"?[ \t]*(?:auto|lfo|env|fadein|fadeout))[ \t]+\(/;

/** The value without the whitespace between a curve name at its start and the bracket; anything else as it is (CurveCalls.Canonical). */
export const canonicalCurveCall = (value) => (typeof value === 'string' ? value.replace(SPACED, '$1(') : value);

/** Whether the value is a curve call written with whitespace before its bracket (CurveCalls.IsSpaced). */
export const isSpacedCurveCall = (value) => typeof value === 'string' && SPACED.test(value);

const isWordChar = (c) => /[\p{L}\p{N}]/u.test(c);

/** The text without a comment at its end (Comments.WithoutTrailing): a # outside a string that does not follow a letter or a digit starts it. */
export function withoutTrailingComment(text) {
  let inString = false;
  for (let k = 0; k < text.length; k++) {
    if (escapesFrom4(text, k, inString)) { k++; continue; }
    if (text[k] === '"') inString = !inString;
    else if (!inString && text[k] === '#' && !(k > 0 && isWordChar(text[k - 1]))) return text.slice(0, k).trimEnd();
  }
  return text;
}

/** The word a curve-calls value holds: no comment, no space around it, one pair of quotes taken off (CurveCalls.Word). */
export function curveCallsWord(value) {
  const text = withoutTrailingComment(String(value ?? '')).trim();
  return text.length >= 2 && text.startsWith('"') && text.endsWith('"') ? text.slice(1, -1).trim() : text;
}

/** Whether the played parameters say curve-calls ample-legacy-v0.3.0 (CurveCalls.IsLegacy): exactly that word. */
export const curveCallsLegacy = (params) => curveCallsWord(params?.[CURVE_CALLS_PARAMETER]) === CURVE_CALLS_LEGACY;

/**
 * The value of the last curve-calls line of the block whose header is on line `header` (0-based), read from its own statements only: not from a section inside it, not
 * from another block, an inline block or a compact line (a; b) included, a quoted value and a trailing comment too (the same block parameter CurveCalls.IsLegacy
 * reads from the parsed block; the table spec-tests/curve-calls/cases.json has the cases). Null when the block has none. A block of ample 2 or later (braces end it).
 */
export function curveCallsValue(lines, header) {
  let depth = 0, statement = '', found = null;
  const end = () => {
    if (depth === 1) {
      const m = new RegExp(`^${CURVE_CALLS_PARAMETER}(?:[ \\t]+(.*))?$`, 's').exec(statement.trim());
      if (m) found = m[1] ?? '';
    }

    statement = '';
  };
  for (let i = header; i < lines.length; i++) {
    const line = String(lines[i]);
    let inString = false;
    for (let k = 0; k < line.length; k++) {
      const c = line[k];
      if (inString) {
        if (escapes(line, k, true)) { statement += c + line[++k]; continue; }
        if (c === '"') inString = false;
        statement += c;
        continue;
      }

      // quotes-ok: the rule is asked a few lines above, where the text is walked
      if (c === '"') { inString = true; statement += c; continue; }
      if (c === '#' && !(k > 0 && isWordChar(line[k - 1]))) break;   // a comment: the rest of the line
      if (c === '{') { end(); depth++; continue; }
      if (c === '}') { end(); depth--; if (depth <= 0) return found; continue; }
      if (c === ';' && depth === 1 && (k + 1 >= line.length || ' \t};'.includes(line[k + 1]))) { end(); continue; }
      statement += c;
    }

    end();
  }

  return found;
}

/** Whether a block read as `version` reads the spaced call as the call (CurveCalls.Reads): ample 4 or later, and not the legacy word. */
export const readsSpacedCurves = (params, version) => version >= CURVE_CALL_SPACE_FROM && !curveCallsLegacy(params);

/**
 * The parameters of a block of `type` with every spaced curve call written without its space, for the parameters that can take a curve (CurveParameters); the same
 * object when none is spaced (CurveCalls.Canonical(BlockNode)). A text, a lyric or a file name that starts with a curve name is left as written.
 */
export function canonicalParams(params, type) {
  if (!params || curveCallsLegacy(params) || !Object.entries(params).some(([name, v]) => isCurveParameter(type, name) && isSpacedCurveCall(v))) return params;
  return Object.fromEntries(Object.entries(params).map(([name, value]) => [name, isCurveParameter(type, name) ? canonicalCurveCall(value) : value]));
}

/**
 * The sections of a block of `type` as read (readSection: { kind, params: [{ name, value }], sections }) with the spaced curve calls of their options written without
 * the space; the sections themselves when none is spaced. legacy: the block says curve-calls ample-legacy-v0.3.0.
 */
export function canonicalSections(type, sections, legacy = false) {
  if (legacy || !Array.isArray(sections)) return sections;
  const changed = (list) => list.some((s) => s.params.some((p) => isCurveOption(type, s.kind, p.name) && isSpacedCurveCall(p.value)) || changed(s.sections ?? []));
  if (!changed(sections)) return sections;
  const walk = (s) => ({
    ...s,
    params: s.params.map((p) => (isCurveOption(type, s.kind, p.name) && isSpacedCurveCall(p.value) ? { ...p, value: canonicalCurveCall(p.value) } : p)),
    sections: (s.sections ?? []).map(walk),
  });
  return sections.map(walk);
}

/** The step from ample 3 (CurveCalls.KeepLegacy): a block of `type` read as ample 3 or older with a spaced call and no curve-calls line gets the legacy word. */
export const keepCurveCallsLegacy = (params, type) =>
  !params || params[CURVE_CALLS_PARAMETER] !== undefined || !Object.entries(params).some(([name, v]) => isCurveParameter(type, name) && isSpacedCurveCall(v))
    ? params
    : { ...params, [CURVE_CALLS_PARAMETER]: CURVE_CALLS_LEGACY };
