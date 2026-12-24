// The twin of src/Ample.Tracker/Editing/SettingEdits.cs: the same names, the same order of work, the same bits.
import { editRunIsLine } from './run.mjs';
import { statementsFlags, statementsOnce, statementsSong } from './statements.mjs';
import { FormatConversion } from '../formats/format-conversion.mjs';
import { LossList } from '../formats/loss-list.mjs';
import { numHex } from '../foundations/num.mjs';
import { TrackerPlaceK, TrackerSeverity } from '../model/enums.mjs';
import { TrackerLimitsK } from '../model/limits.mjs';
import { ModuleFacts } from '../model/module.mjs';
import { trackerMidiMacros } from '../model/plugin.mjs';
import { profilesDefaultName, profilesFormatOf, profilesNames, profilesOf, profilesWith } from '../model/profiles.mjs';
import { quirkNames, quirkOf } from '../model/quirk.mjs';
import { textParserRead } from '../text/text-parser.mjs';
import { TextWords, textWordsNear } from '../text/text-words.mjs';

// Changes what holds for the whole song: its values, rules, message and macros.
export const SettingEdits = {
  // The longest macro that a file holds.
  MacroLength: 31,
};

// The flags as words of their line, without one of them.
export function settingEditsFlagWords(m, without) {
  let words = [];
  for (const word of statementsFlags(m).split(' ')) {
    if (word.length > 0 && word !== 'flags' && word !== without && word !== 'no-' + without) words.push(word);
  }

  return words;
}

// Sets a value of the song with the words of the text; an empty value puts the default of the profile back.
export function settingEditsSet(state, key, value) {
  if (key === 'title' || key === 'artist') {
    if (editRunIsLine(state, key === 'title' ? 'The title' : 'The artist', value)) {
      state.now = key === 'title' ? ({ ...state.now, title: value }) : ({ ...state.now, artist: value });
    }
    return;
  }

  let flag = TextWords.Flags.indexOf(key) >= 0;
  let word = value.trim(), name = key === 'sample-gain' ? 'mix' : key;
  if (!flag && (TextWords.SongKeys.indexOf(key) < 0 || key === 'highlight')) {
    state.bad(`"${key}" is no value of a song.`);
    return;
  }

  if (flag && state.choice(key, word, ['on', 'off', '']) < 0) return;
  if (key === 'swing') word = word.replaceAll(', ', ',').replaceAll(' ', ',');
  for (let i = 0; i < word.length; i++) {
    if (word[i] > ' ' && word[i] !== '#' && word[i] !== '"' && word[i] !== '{' && word[i] !== '}') continue;
    state.bad(`The value of ${key} is one word or number, not "${value}".`);
    return;
  }

  // The values are said once more in a small text with the new one among them: the text has the rules of what a value can be.
  let flags = settingEditsFlagWords(state.now, flag ? key : '');
  let lines = ['tracker 1', 'format ' + TextWords.Formats[state.format], statementsOnce(state.now, 'profile')[0]];
  for (const p of statementsSong(state.now)) {
    if (p.key !== name && (p.key !== 'pitch-law' || key !== 'linear-slides')) lines.push(`${p.key} ${p.value}`);
  }

  if (flag && word.length > 0) flags.push(word === 'on' ? key : 'no-' + key);
  if (flags.length > 0) lines.push('flags ' + flags.join(' '));
  if (!flag && word.length > 0) lines.push(`${name} ${word}`);
  let read = textParserRead(lines.join('\n'), null, (path) => null, TrackerLimitsK.Default, null);
  for (const i of read.issues.items) {
    if (i.severity === TrackerSeverity.Error) {
      state.bad(i.message);
      return;
    }

    if (i.severity === TrackerSeverity.Warning) state.issues.push(({ ...i, place: TrackerPlaceK.None }));
  }

  settingEditsGive(state, read.module.profile, read.module.sequences[0].tempo, read.module.sequences[0].speed);
}

// The profile, and the tempo and speed of the first order list. Lists that had the same go on having the same.
export function settingEditsGive(state, profile, tempo, speed) {
  let sequences = [];
  for (const s of state.now.sequences) {
    let first = state.now.sequences[0];
    sequences.push(({ ...s, tempo: s.tempo === first.tempo ? tempo : s.tempo, speed: s.speed === first.speed ? speed : s.speed }));
  }

  state.now = ({ ...state.now, profile, sequences: [...sequences] });
}

// Makes the module one of another format; what is lost becomes issues.
export function settingEditsConvert(state, to) {
  let format = state.choice('to', to, TextWords.Formats);
  if (format < 0) return;
  let losses = new LossList();
  let made = FormatConversion.convert(state.now, profilesDefaultName(format), losses, null);
  if (losses.refusals.length > 0) {
    state.over(losses.refusals[0].message);
    return;
  }

  state.now = made;
  state.issues.push(...losses.issues());
}

// Gives the module the rules of another program. What the song itself says (volumes, gains, rows, swing, and every flag that was not as
// usual) stays.
export function settingEditsSetProfile(state, name) {
  let next = profilesOf(name);
  if (next === null) {
    state.choice('The profile', name, [...profilesNames()]);
    return;
  }

  let p = state.now.profile, usual = profilesOf(p.name) ?? profilesOf(profilesDefaultName(p.format));
  let family = profilesFormatOf(name) === profilesFormatOf(usual.name);
  state.now = ({ ...state.now, profile: ({ ...p, name, quirks: next.quirks, mix: next.mix, resampling: next.resampling, ramp: next.ramp,
    pitch: family || p.pitch !== usual.pitch ? p.pitch : next.pitch, tempo: p.tempo !== usual.tempo ? p.tempo : next.tempo,
    amigaLimits: p.amigaLimits !== usual.amigaLimits ? p.amigaLimits : next.amigaLimits,
    fastVolumeSlides: p.fastVolumeSlides !== usual.fastVolumeSlides ? p.fastVolumeSlides : next.fastVolumeSlides,
    oldEffects: p.oldEffects !== usual.oldEffects ? p.oldEffects : next.oldEffects,
    compatibleGxx: p.compatibleGxx !== usual.compatibleGxx ? p.compatibleGxx : next.compatibleGxx,
    extendedFilterRange: p.extendedFilterRange !== usual.extendedFilterRange ? p.extendedFilterRange : next.extendedFilterRange,
    vBlank: p.vBlank !== usual.vBlank ? p.vBlank : next.vBlank,
    playZeroVolume: p.playZeroVolume !== usual.playZeroVolume ? p.playZeroVolume : next.playZeroVolume }) });
}

// Switches one behaviour on or off.
export function settingEditsSetQuirk(state, quirk, on) {
  let number = quirkOf(quirk);
  if (number < 0) {
    let near = textWordsNear(quirk, [...quirkNames()]);
    state.bad(`${quirk} is no behaviour that AMPLE knows${(near.length > 0 ? `; ${near} was meant?` : '.')}`);
    return;
  }

  state.now = ({ ...state.now, profile: profilesWith(state.now.profile, number, on) });
}

// Sets the message.
export function settingEditsSetMessage(state, text) {
  let message = text.replaceAll('\r\n', '\n').replaceAll('\r', '\n');
  if (state.within('The length of the message', message.length, 0, 65535)) state.now = ({ ...state.now, message });
}

// Sets a MIDI macro; an empty value puts the default back.
export function settingEditsSetMacro(state, macro, value) {
  if (!editRunIsLine(state, 'A macro', value) || !state.within('The length of a macro', value.length, 0,
    SettingEdits.MacroLength)) return;
  let m = state.now.macros, usual = ModuleFacts.Macros;
  let global = [...m.global], parametered = [...m.parametered], single = [...m.fixed], words = macro.trim().split(' ');
  let which = words.length === 1 ? TextWords.Globals.indexOf(words[0]) : -1;
  let number = words.length === 2 ? numHex(words[1]) : -1;
  if (which >= 0) global[which] = value.length > 0 ? value : usual.global[which];
  else if (words[0] === 'sfx' && number >= 0 && number < 16) parametered[number] = value.length > 0 ? value : usual.parametered[number];
  else if (words[0] === 'zxx' && number >= 128 && number < 256) single[number - 128] = value.length > 0
    ? value : usual.fixed[number - 128];
  else {
    state.bad(`"${macro}" is no macro: it is one of ${TextWords.Globals.join(', ')}, sfx 0 to sfx F, or zxx 80 to zxx FF.`);
  }
  if (!state.refused) {
    state.now = ({ ...state.now, macros: trackerMidiMacros([...global], [...parametered], [...single]) });
  }
}
