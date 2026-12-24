// The twin of src/Ample.Tracker/Text/TextParser.cs: the same names, the same order of work, the same bits.
import { checkToken } from '../base.mjs';
import { TrackerFormat, trackerPlace } from '../model/enums.mjs';
import { IssueList } from '../model/issue-list.mjs';
import { trackerModule } from '../model/module.mjs';
import { profilesFormatOf, profilesNames } from '../model/profiles.mjs';
import { sectionParserRead } from './section-parser.mjs';
import { TextAssembler } from './text-assembler.mjs';
import { TrackerTextMap } from './text-map.mjs';
import { textSplitCut } from './text-split.mjs';

// What a text gave: the module as far as it could be read, also when there are errors.
export class TextReading {
  // The module.
  module = null;
  // Where everything stands.
  map = null;
  // What is wrong.
  issues = null;

  // Makes it.
  constructor(module, map, issues) {
    this.module = module;
    this.map = map;
    this.issues = issues;
  }
}

// Reads a whole text: cuts it into statements, reads those that are new, and makes a module of them.

// Reads a text; with an earlier reading only what changed is read again.
export function textParserRead(text, before, samples, limits, token) {
  let issues = new IssueList(limits.maxIssues);
  if (text.length > limits.maxFileBytes) {
    issues.error('AMP7030', `The text has ${text.length} characters; AMPLE reads at most ${limits.maxFileBytes}.`, trackerPlace(1, 1));
    return new TextReading(trackerModule(), new TrackerTextMap(text, [], TrackerFormat.Mptm), issues);
  }

  let sections = textSplitCut(text, before);
  let format = textParserFormatOf(sections);
  for (const s of sections) {
    if (s.result !== null && (s.keyword !== 'pattern' || s.readAs === format)) continue;
    checkToken(token);
    s.result = sectionParserRead(s, format);
    s.readAs = format;
  }

  let map = new TrackerTextMap(text, sections, format);
  let made = new TextAssembler(sections, format, samples, limits, issues);
  let module = made.make(token);
  return new TextReading(module, map, issues);
}

// The format that the statements of a text name; that of the profile without one, and MPTM without both.
export function textParserFormatOf(sections) {
  let byProfile = null;
  for (const s of sections) {
    if (s.keyword !== 'format' && s.keyword !== 'profile') continue;
    s.result ??= sectionParserRead(s, TrackerFormat.Mptm);
    if (s.result.number < 0) continue;
    if (s.keyword === 'format') return s.result.number;
    if (s.keyword === 'profile' && byProfile === null) byProfile = profilesFormatOf(profilesNames()[s.result.number]);
  }

  return byProfile ?? TrackerFormat.Mptm;
}
