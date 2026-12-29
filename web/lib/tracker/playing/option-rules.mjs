// The twin of src/Ample.Tracker/Playing/OptionRules.cs: the same names, the same order of work, the same bits.
import { hashingOfText } from '../model/hashing.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { profilesOf } from '../model/profiles.mjs';
import { Mixer } from './mixer.mjs';
import { TrackerTicks } from './options.mjs';
import { Score } from './score.mjs';
import { OuterClock } from './outer-clock.mjs';

// Which options can be played, and their canonical text.
export const OptionRules = {
  // The longest render, in frames.
  MostFrames: 1 * 2 ** 40,
};

export function optionRulesNeed(good, what) {
  if (!good) throw new RangeError(what);
}

// Throws an ArgumentException that names the first option outside its range.
export function optionRulesCheck(module, o) {
  optionRulesNeed(o.sampleRate >= 8000 && o.sampleRate <= 192000, `SampleRate ${o.sampleRate} is outside 8000 to 192000.`);
  optionRulesNeed(o.sequence >= 0 && o.sequence < Math.max(1, module.sequences.length), `The module has no sequence ${o.sequence}.`);
  let orders = o.sequence < module.sequences.length ? module.sequences[o.sequence].orders.length : 0;
  optionRulesNeed(o.startOrder >= 0 && o.startOrder < Math.max(1, orders), `The sequence has no order ${o.startOrder}.`);
  optionRulesNeed(o.startRow >= 0 && o.startRow < ModelLimits.Rows, `StartRow ${o.startRow} is outside 0 to ${ModelLimits.Rows - 1}.`);
  optionRulesNeed(o.endOrder >= -1 && o.endOrder <= orders, `The sequence has no order ${o.endOrder}.`);
  optionRulesNeed(o.endRow >= 0 && o.endRow < ModelLimits.Rows, `EndRow ${o.endRow} is outside 0 to ${ModelLimits.Rows - 1}.`);
  optionRulesNeed(o.repeats >= -1 && o.repeats <= 1_000_000, `Repeats ${o.repeats} is outside -1 to 1000000.`);
  optionRulesNeed(o.maxFrames >= 1 && o.maxFrames <= OptionRules.MostFrames,
    `MaxFrames ${o.maxFrames} is outside 1 to ${OptionRules.MostFrames}.`);
  optionRulesNeed(o.tailSeconds >= 0 && o.tailSeconds <= 600, `TailSeconds ${o.tailSeconds} is outside 0 to 600.`);
  optionRulesNeed(o.profile === 'auto' || profilesOf(o.profile) !== null, `There is no profile ${o.profile}.`);
  optionRulesNeed(o.stereoSeparation >= 0 && o.stereoSeparation <= 200, `StereoSeparation ${o.stereoSeparation} is outside 0 to 200.`);
  optionRulesNeed(o.ticks === undefined || o.ticks === TrackerTicks.Exact || o.ticks === TrackerTicks.OpenMpt, `Ticks ${o.ticks} is no choice.`);
  optionRulesNeed(optionRulesIsFactor(o.tempoFactor), 'TempoFactor is outside 1/4 to 4.');
  optionRulesNeed(optionRulesIsFactor(o.pitchFactor), 'PitchFactor is outside 1/4 to 4.');
  optionRulesNeed(OuterClock.isPossible(o.tempoMap),
    'TempoMap has fewer than two points, does not begin at 0 or before it, does not rise or has a stretch that is too long.');
  for (const lane of o.laneOfChannel) {
    optionRulesNeed(lane >= 0 && lane <= Mixer.lanes, `LaneOfChannel ${lane} is outside 0 to ${Mixer.lanes}.`);
  }
  for (const lane of o.laneOfInstrument) {
    optionRulesNeed(lane >= 0 && lane <= Mixer.lanes, `LaneOfInstrument ${lane} is outside 0 to ${Mixer.lanes}.`);
  }
  let frame = 0;
  let channel = 0;
  for (const note of o.notes) {
    optionRulesNeed(note.channel >= 1 && note.channel <= Score.mostOutside,
      `The channel ${note.channel} of a note is outside 1 to ${Score.mostOutside}.`);
    optionRulesNeed(Math.abs(note.cents) <= Score.mostCents,
      `The bend ${note.cents} of a note is outside -${Score.mostCents} to ${Score.mostCents}.`);
    optionRulesNeed(note.frame > frame || (note.frame === frame && note.channel >= channel),
      'Notes are not sorted by frame, then channel.');
    frame = note.frame;
    channel = note.channel;
  }
}

export function optionRulesIsFactor(factor) {
  const value = factor.numerator / factor.denominator;
  return factor.denominator > 0 && factor.numerator > 0 && value >= 0.25 && value <= 4;
}

// Everything that changes a sample, as one line of text.
export function optionRulesText(o) {
  let parts = [`rate ${o.sampleRate}`, `sequence ${o.sequence}`, `from ${o.startOrder}/${o.startRow}`, `to ${o.endOrder}/${o.endRow}`,
    `repeats ${o.repeats}`, `most ${o.maxFrames}`, `tail ${o.tail}/${o.tailSeconds}`, `profile ${o.profile}`, `read ${o.interpolation}`,
    `width ${o.stereoSeparation}`, `ramp ${o.ramping}`, `seed ${optionRulesSeedText(o)}`,
    `tempo ${o.tempoFactor.numerator}/${o.tempoFactor.denominator}`, `pitch ${o.pitchFactor.numerator}/${o.pitchFactor.denominator}`,
    `patterns ${(o.playPatterns ? 1 : 0)}`, `silent ${optionRulesMaskText(o.silentInstruments)}`,
    `muted ${optionRulesMaskText(o.mutedChannels)}`, `solo ${optionRulesMaskText(o.soloChannels)}`,
    `lanes ${optionRulesNumbers(o.laneOfChannel)}/${optionRulesNumbers(o.laneOfInstrument)}`];
  let notes = [];
  for (const note of o.notes) {
    let c = note.cell;
    notes.push(`${note.frame} ${note.channel} ${(note.off ? 1 : 0)} ${c.note} ${c.instrument} ${c.volumeCommand} ${c.volume} ${c.effect} ${c.param}${note.cents === 0 ? '' : ` ${note.cents}`}`);
  }

  // only when it is chosen: every song from before the choice keeps its text
  if ((o.ticks ?? TrackerTicks.Exact) !== TrackerTicks.Exact) parts.push(`ticks ${o.ticks}`);
  parts.push(notes.length === 0 ? 'notes none' : `notes ${hashingOfText(notes.join('\n'))}`);
  if (o.tempoMap?.length > 0) parts.push(`map ${hashingOfText(o.tempoMap.map((p) => `${p.steady} ${p.frame}`).join('\n'))}${o.tempoMapMovesPitch ? ' pitch' : ''}`);
  return parts.join('; ');
}

export function optionRulesNumbers(numbers) {
  let parts = [];
  for (const number of numbers) parts.push(`${number}`);
  while (parts.length > 0 && parts[parts.length - 1] === '0') parts.splice(parts.length - 1, 1);
  return parts.join(',');
}

function optionRulesSeedText(o) { return BigInt.asUintN(64, BigInt(o.seed)).toString(); }
function optionRulesMaskText(mask) {
  const parts = Array.from(mask, (word) => BigInt.asUintN(64, BigInt(word)).toString(16));
  while (parts.length > 0 && parts.at(-1) === '0') parts.pop();
  return parts.join(',');
}
