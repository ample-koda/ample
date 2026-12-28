// The twin of src/Ample.Tracker/Formats/WritePlanner.cs: the same names, the same order of work, the same bits.
import { checkToken } from '../base.mjs';
import { FlavourRules } from './flavour-rules.mjs';
import { FormatConversion } from './format-conversion.mjs';
import { formatReaderRead } from './format-reader.mjs';
import { FormatRules } from './format-rules.mjs';
import { itWriterWrite } from './it-writer.mjs';
import { LossList } from './loss-list.mjs';
import { modWriterWrite } from './mod-writer.mjs';
import { profileFitTell } from './profile-fit.mjs';
import { s3mWriterWrite } from './s3m-writer.mjs';
import { TargetFit } from './target-fit.mjs';
import { xmWriterWrite } from './xm-writer.mjs';
import { numText } from '../foundations/num.mjs';
import { moduleDifferenceFind } from '../model/difference.mjs';
import { TrackerFormat, TrackerPlaceK, TrackerSeverity, trackerIssue, trackerWritePlan } from '../model/enums.mjs';
import { hashingOfText } from '../model/hashing.mjs';
import { trackerLimits } from '../model/limits.mjs';
import { moduleFactsContentHash } from '../model/module.mjs';

// What a write comes to: the plan, and the file that it speaks of.
export class WrittenFile {
  // The plan.
  plan = null;
  // The file; empty when the plan refuses.
  bytes = null;

  // Makes it.
  constructor(plan, bytes) {
    this.plan = plan;
    this.bytes = bytes;
  }
}

// Plans and writes files. Every file is made and read back before anybody gets its plan: what the plan does not name is in the file.

// What an export would lose or refuse.
export function writePlannerPlan(module, options, token) { return writePlannerMake(module, options, -1, token).plan; }

// The file of a plan that a person has seen.
export function writePlannerWrite(module, options, acceptedPlanId, token) {
  let made = writePlannerMake(module, options, -1, token);
  if (made.plan.refusals.length > 0) throw new RangeError(made.plan.refusals[0].message);
  if (made.plan.planId !== acceptedPlanId) {
    throw new RangeError('The accepted plan is not the one of this song and this format: look at its losses again.');
  }
  return made.bytes;
}

// The plan and the file.
export function writePlannerMake(module, options, spoil, token) {
  checkToken(token);
  let losses = new LossList();
  let auto = options.flavour === 'auto', own = module.profile.format === options.target;
  let source = module;
  let flavour = auto ? FlavourRules.choose(module, options.target) : options.flavour;
  if (auto && !own && options.target === TrackerFormat.Mod) {
    // Which notes a MOD needs is known when the samples have their rate.
    let tried = FormatConversion.convert(module, 'mod-pc', new LossList(), token);
    flavour = tried.channels.length <= 4 && FlavourRules.paulaNotes(tried) ? 'pt' : 'multi';
  }

  let rules = FlavourRules.of(options.target, flavour);
  if (rules === null) {
    losses.refuse(`${FormatRules.of(options.target).name} has no flavour ${flavour}.`, TrackerPlaceK.None);
    return writePlannerFinish(module, options, flavour, losses, []);
  }

  if (auto && own && options.sequence === 0 && spoil < 0 && writePlannerIsUnedited(module, token)) {
    let kept = module.original.slice();
    let id = writePlannerPlanId(module, options, flavour, [], true);
    return new WrittenFile(trackerWritePlan(options.target, flavour, [], [], kept.length, id), kept);
  }
  if (!own) source = FormatConversion.convert(module, rules.profile, losses, token);
  let fitted = TargetFit.fit(module, source, rules, options.sequence, losses, token);
  if (losses.refusals.length > 0) return writePlannerFinish(module, options, flavour, losses, []);
  let bytes = (options.target === TrackerFormat.Mod ? modWriterWrite(fitted.module)
    : options.target === TrackerFormat.S3m ? s3mWriterWrite(fitted.module, losses,
    token) : options.target === TrackerFormat.Xm ? xmWriterWrite(fitted.module, fitted.owned, rules, losses,
    token) : itWriterWrite(fitted.module, rules, losses, token));
  if (losses.refusals.length > 0) return writePlannerFinish(module, options, flavour, losses, []);
  if (spoil >= 0) bytes[spoil] = ((bytes[spoil] ^ 1) & 255);
  let wrong = writePlannerCheck(fitted.module, bytes, `${FormatRules.of(options.target).name} (${flavour})`, losses, token);
  return wrong === null ? writePlannerFinish(module, options, flavour, losses, bytes) : writePlannerFailed(module,
    options, flavour, losses, wrong);
}

export function writePlannerLimits() { return trackerLimits({ maxFileBytes: 1 * 2 ** 31, maxSampleBytes: 1 * 2 ** 31,
  maxCells: 1 * 2 ** 31 }); }

// The file that a module came from is the export of a module that nobody changed.
export function writePlannerIsUnedited(m, token) {
  if (m.original.length === 0) return false;
  let again = formatReaderRead(m.original.slice(), writePlannerLimits(), token, null).module;
  return again !== null && again.profile.format === m.profile.format && moduleDifferenceFind(m, again).length === 0;
}

// Reads the file back: it has to be the module that was meant.
export function writePlannerCheck(meant, bytes, dialect, losses, token) {
  let read = formatReaderRead(bytes, writePlannerLimits(), token, null);
  if (read.module === null) {
    let why = read.issues.length > 0 ? read.issues[read.issues.length - 1].message : 'no reason';
    return trackerIssue('AMP7079', TrackerSeverity.Error, `The written file cannot be read back: ${why}`, TrackerPlaceK.None);
  }

  let back = read.module, expected = ({ ...meant, madeWith: back.madeWith, savedWith: back.savedWith });
  if (meant.profile.format === TrackerFormat.Mod && back.profile.format === TrackerFormat.Mod) {
    // A MOD does not name its rules: a reader finds them by its mark and its effects.
    profileFitTell(meant.profile, back.profile, dialect, meant, losses);
    expected = ({ ...expected, profile: back.profile });
  }

  let found = moduleDifferenceFind(expected, back);
  if (found.length === 0) return null;
  let more = found.length > 1 ? ` and ${found.length - 1} more` : '';
  return trackerIssue('AMP7079', TrackerSeverity.Error,
    `The written file is not the song: ${found[0].what}${more}. This is an error in AMPLE, and no file is made.`, found[0].place);
}

export function writePlannerFailed(module, options, flavour, losses, wrong) {
  let lost = losses.losses(), id = writePlannerPlanId(module, options, flavour, lost, false);
  return new WrittenFile(trackerWritePlan(options.target, flavour, lost, [wrong], 0, id), []);
}

export function writePlannerFinish(module, options, flavour, losses, bytes) {
  let lost = losses.losses();
  return new WrittenFile(trackerWritePlan(options.target, flavour, lost, losses.refusals, bytes.length,
    writePlannerPlanId(module, options, flavour, lost, false)), bytes);
}

// The same song, format, sequence and losses give the same name, so that a person accepts what is written. Two sequences of one song can
// lose the same, and the untouched file is another one than a file that is written again.
export function writePlannerPlanId(module, options, flavour, losses, untouched) {
  let text = `${moduleFactsContentHash(module)}\n${FormatRules.of(options.target).name}\n${flavour}\n`;
  text += `sequence ${numText(options.sequence)}\n${(untouched ? 'untouched' : 'written')}\n`;
  for (const l of losses) text += `${l.what}\n${numText(l.count)}\n${(l.changesSound ? 'sound' : '')}\n`;
  return hashingOfText(text).slice(0, 16);
}
