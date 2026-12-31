// The built-in drum kits for the browser (twin of Ample.Audio.Engine.DrumKits, DrumVoiceRenderer.SetOfKit and the sampled-drums path of the drums block).
// Made by node tools/gen-drum-kits.mjs from spec/drum-kits.json; do not edit.
// web/lib/test/drum-kits.test.mjs holds the browser to the samples the server renders (vectors drumkit:<kit>:song). @ample:drum-kits

/** The lines of a voice text, joined. */
const lines = (...parts) => parts.join("\n");

/** The kits made of voices: the text of each voice, as in the `voice` sections of a drum-voice block. */
export const KIT_VOICES = {
  "ample-circuit": {
    clap: "preset 808-clap",
    rim: lines(
      "tone 100 %  pitch 1800Hz  tone-decay 25ms  decay 80ms",
      "mode 1 { ratio 1.722  level 67 %  decay 25ms }",
      "click 10 %  click-length 2ms",
      "level -6dB"
    ),
    kick: lines(
      "tone 100 %  pitch 160Hz..50Hz  pitch-decay 35ms  tone-decay 1500ms  decay 1500ms",
      "click 70 %  click-length 4ms",
      "level -3.3dB"
    ),
    snare: lines(
      "tone 50 %  pitch 190Hz  tone-decay 250ms  decay 2000ms",
      "mode 1 { ratio 1.59  level 57 %  decay 150ms }",
      "noise 60 %  noise-filter bandpass  cutoff 4900Hz  resonance 20 %  noise-decay 650ms",
      "level -6.5dB"
    ),
    hat: lines(
      "tone 0 %  noise 4 %  noise-filter highpass  cutoff 3500Hz  noise-decay 700ms  decay 700ms  drive 20 %",
      "metal { base 330Hz  ratios \"1 1.21 1.47 1.66 2.03 2.41\"  decay 700ms  highpass 3000Hz  bandpass 3800Hz  bandpass-resonance 50 % }",
      "level -6.6dB"
    ),
    open: lines(
      "tone 0 %  noise 4 %  noise-filter highpass  cutoff 3500Hz  noise-decay 2400ms  decay 2400ms  drive 20 %",
      "metal { base 330Hz  ratios \"1 1.21 1.47 1.66 2.03 2.41\"  decay 2400ms  highpass 3000Hz  bandpass 3800Hz  bandpass-resonance 50 % }",
      "level -5dB"
    ),
    lowtom: lines(
      "tone 100 %  pitch 89.25Hz..85Hz  pitch-decay 50ms  tone-decay 4000ms  decay 4000ms",
      "noise 25 %  noise-filter bandpass  cutoff 3000Hz  resonance 38 %  noise-decay 130ms",
      "mode 2 { ratio 1.59  level 50 %  decay 1760ms }",
      "mode 3 { ratio 2.14  level 28 %  decay 990ms }",
      "level -9.5dB"
    ),
    tom: lines(
      "tone 100 %  pitch 120.75Hz..115Hz  pitch-decay 50ms  tone-decay 4000ms  decay 4000ms",
      "noise 25 %  noise-filter bandpass  cutoff 3000Hz  resonance 38 %  noise-decay 130ms",
      "mode 2 { ratio 1.59  level 50 %  decay 1760ms }",
      "mode 3 { ratio 2.14  level 28 %  decay 990ms }",
      "level -9.8dB"
    ),
    hightom: lines(
      "tone 100 %  pitch 264.5Hz..230Hz  pitch-decay 20ms  tone-decay 1430ms  decay 1430ms",
      "noise 90 %  noise-filter bandpass  cutoff 3000Hz  resonance 38 %  noise-decay 385ms",
      "level -8.4dB"
    ),
    crash: lines(
      "tone 0 %  noise 25 %  noise-filter highpass  cutoff 6500Hz  noise-decay 300ms  decay 2500ms",
      "metal { base 410.6Hz  decay 0ms  highpass 6000Hz  bandpass 7500Hz  bandpass-resonance 17 %  punch 80 %  punch-decay 30ms }",
      "level 0.8dB"
    ),
    ride: lines(
      "tone 8 %  wave square  pitch 3150Hz  tone-decay 15ms  noise 30 %  noise-filter highpass  cutoff 6000Hz  noise-decay 15ms  decay 2100ms",
      "metal { base 256.6Hz  decay 0ms  highpass 3500Hz  bandpass 8000Hz  bandpass-resonance 45 % }",
      "level 4.5dB"
    ),
  },
  "808": {
    kick: "preset 808-kick",
    snare: "preset 808-snare",
    clap: "preset 808-clap",
    rim: "preset 808-rim",
    cowbell: "preset 808-cowbell",
    hat: "preset 808-hat",
    open: "preset 808-open-hat",
    tom: "preset 808-tom",
    lowtom: "preset 808-tom  pitch 150Hz..105Hz",
    hightom: "preset 808-tom  pitch 300Hz..210Hz",
    crash: "preset 808-open-hat  cutoff 5000Hz  noise-decay 1600ms  decay 1800ms",
    ride: "preset 808-open-hat  cutoff 8000Hz  noise-decay 900ms  decay 1000ms  level -6dB",
  },
  "909": {
    kick: "preset 909-kick",
    snare: "preset 909-snare",
    clap: "preset 909-clap",
    rim: "preset 808-rim",
    hat: "preset 909-hat",
    open: "preset 909-open-hat",
    tom: "preset 808-tom  click 20 %",
    lowtom: "preset 808-tom  click 20 %  pitch 160Hz..110Hz",
    hightom: "preset 808-tom  click 20 %  pitch 300Hz..220Hz",
    crash: "preset 909-open-hat  cutoff 6000Hz  noise-decay 1800ms  decay 2000ms",
    ride: "preset 909-open-hat  cutoff 10000Hz  noise-decay 1000ms  decay 1100ms  level -6dB",
  },
  "chip": {
    kick: "preset chip-kick",
    snare: "preset chip-snare",
    hat: "preset chip-hat",
    open: "preset chip-hat  noise-decay 200ms  decay 220ms",
    clap: "preset chip-snare  noise-decay 80ms  decay 90ms",
    rim: "preset chip-snare  pitch 800Hz..700Hz  tone-decay 15ms  noise-decay 20ms  decay 25ms",
    tom: "preset chip-kick  pitch 300Hz..200Hz",
    lowtom: "preset chip-kick  pitch 220Hz..150Hz",
    hightom: "preset chip-kick  pitch 400Hz..300Hz",
    crash: "preset chip-hat  noise-decay 900ms  decay 1000ms",
    ride: "preset chip-hat  cutoff 6000Hz  noise-decay 400ms  decay 450ms",
  },
};

/** The kit names in the order of the table. */
export const KIT_ORDER = ["ample-circuit", "808", "909", "chip"];

/** The gain of each kit in dB (DrumKits.KitGainDb). */
export const KIT_GAIN_DB = { "ample-circuit": -3.7, "808": -4.7, "909": -7.9, "chip": -2.9 };

/** The names of each kit (DrumKitCatalog.Names): its voices, the name of each ample N, the names with their versions [version, ample or null]. */
export const KIT_NAMES_TABLE = {
  "ample-circuit": {
    voices: ["clap", "rim", "kick", "snare", "hat", "open", "lowtom", "tom", "hightom", "crash", "ride"],
    byAmple: [[1, "classic"], [2, "modern"]],
    names: [["classic", [["1", 1]]], ["modern", [["2", 2]]]],
  },
  "808": {
    voices: ["kick", "snare", "clap", "rim", "cowbell", "hat", "open", "tom", "lowtom", "hightom", "crash", "ride"],
    byAmple: [[1, "classic"], [2, "modern"]],
    names: [["classic", [["1", 1]]], ["modern", [["2", 2]]]],
  },
  "909": {
    voices: ["kick", "snare", "clap", "rim", "hat", "open", "tom", "lowtom", "hightom", "crash", "ride"],
    byAmple: [[1, "classic"], [2, "modern"], [4, "balanced"]],
    names: [["classic", [["1", 1]]], ["modern", [["2", 2]]], ["balanced", [["3", 4]]]],
  },
  "chip": {
    voices: ["kick", "snare", "hat", "open", "clap", "rim", "tom", "lowtom", "hightom", "crash", "ride"],
    byAmple: [[1, "classic"]],
    names: [["classic", [["1", 1]]]],
  },
};

/** The voices each name and version of a kit replaces, by kit and then by "name version" (DrumKits.NameVoices). */
export const KIT_NAME_VOICES = {
  "ample-circuit": {
    "classic 1": {
    },
    "modern 2": {
      crash: "preset crash  level 0.9dB",
      ride: "preset ride-bow  level -3.1dB",
    },
  },
  "808": {
    "classic 1": {
    },
    "modern 2": {
      crash: "preset crash  level 10.3dB",
      ride: "preset ride-bow  level -3.3dB",
    },
  },
  "909": {
    "classic 1": {
    },
    "modern 2": {
      crash: "preset crash  level 10.3dB",
      ride: "preset ride-bow  level -2.9dB",
    },
    "balanced 3": {
      kick: "preset 909-kick  gain -3dB",
      snare: "preset 909-snare  gain -0.5dB",
      clap: "preset 909-clap  gain 1.5dB",
      rim: "preset 808-rim  gain 3dB",
      hat: "preset 909-hat  gain 4dB",
      open: "preset 909-open-hat  gain -3.5dB",
      tom: "preset 808-tom  click 20 %  gain -3dB",
      lowtom: "preset 808-tom  click 20 %  pitch 160Hz..110Hz  gain -3dB",
      hightom: "preset 808-tom  click 20 %  pitch 300Hz..220Hz  gain -3dB",
      crash: "preset crash  level 10.3dB  gain -9.5dB",
      ride: "preset ride-bow  level -2.9dB  gain -2.5dB",
    },
  },
  "chip": {
    "classic 1": {
    },
  },
};

/** The Big Rusty kit: its name, the folder of the installed packs and its gain in dB. */
export const RUSTY_KIT = { name: "pack:big-rusty", folder: "pack:free/big-rusty-drums/kit", gainDb: 13 };
