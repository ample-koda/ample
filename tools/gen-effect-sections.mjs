// Makes the section part of the templates of delay, reverb, width, compressor, chorus, peq, eq, limiter, gate, distortion and bitcrusher (their 2.0, plan instrument-depth M13) from the table below.
// Run: node tools/gen-effect-sections.mjs (writes the templates); node tools/gen-effect-sections.mjs --check.
import { readFileSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const num = (name, unit, min, max, def, doc) => ({ name, kind: 'number', ...(unit ? { unit } : {}), min, max, default: def, doc });
const choice = (name, options, def, doc) => ({ name, kind: 'choice', options, default: def, doc });
// a text option whose doc says it takes a curve is marked "curve": true (the curve calls of the language read only those, spec/schema/template.schema.json)
const takesCurve = (doc) => /takes a curve|a curve \(auto|auto, lfo, env/i.test(doc);
const text = (name, def, doc, units) => ({ name, ...(takesCurve(doc) ? { curve: true } : {}), kind: 'text', ...(units ? { units } : {}), default: def, doc });
const TIME_UNITS = ['ms', 's', 'bars'];
const section = (kind, options) => ({ kind, label: 'none', options });
const NOTE = ' 2.0 with sections.';
// earlier forms of the note, taken off before the note is added (sections shipped on 2026-12-10, owner)
const OLD_NOTES = [' 2.0 with sections (experimental: AMPLE_EXPERIMENTAL=sections).', ' With sections this is version 2.0 (experimental, AMPLE_EXPERIMENTAL=sections).'];
const DESCRIPTIONS = {
  delay: 'Delay. Repeats the sound after a set time (for example 250 ms); feedback sets the echoes, mix their level. Audio in, audio out.',
  reverb: 'Reverb. Size and decay set the room; mix sets the level. Audio in, audio out.',
  width: 'Stereo width. 0 mono, 100 unchanged, above 100 wider. Audio in, audio out.',
  bitcrusher: 'Gives the sound a lo-fi, crunchy character by using fewer bits and a lower sample rate. Takes audio and gives audio; '
    + 'mix sets how much of the effect you hear. With sections, crusher { model } picks an Airwindows lo-fi effect.',
  distortion: 'Warm saturation up to heavy distortion; also useful to make a voice rougher. With sections, saturation { model } picks an Airwindows saturation.',
};

const delay = [
  section('echo', [
    choice('mode', ['mono', 'stereo', 'pingpong', 'inverted', 'cross', 'alternate'], 'stereo',
      'mono: one line. stereo: a line per side. pingpong: the echoes alternate. inverted: stereo with the sides swapped. cross: each side feeds the other.'
      + ' alternate: each echo on the other side than the one before, the first one swapped.'),
    text('left', '', 'The time of the left side: milliseconds (375 ms) or a note value (1/8, 1/8d, 1/8t). Empty: time or sync.', TIME_UNITS),
    text('right', '', 'The time of the right side, as left.', TIME_UNITS),
    num('pan', '%', -100, 100, '0 %', 'The balance of the echoes.'),
    num('count', '', 0, 16, '0', 'The number of echoes (0: as many as the feedback gives).'),
    num('dry', '%', 0, 100, '100 %', 'The level of the sound itself; mix is the level of the echoes.'),
  ]),
  section('loop', [
    num('input', '%', 0, 200, '100 %', 'The level of the sound that goes into the echoes.'),
    num('low-cut', 'Hz', 0, 20000, '0 Hz', 'Takes the lows out of every repeat (0 Hz: off).'),
    num('high-cut', 'Hz', 0, 20000, '0 Hz', 'Takes the highs out of every repeat (0 Hz: off).'),
    num('saturation', '%', 0, 100, '0 %', 'Soft clipping of every repeat.'),
    text('freeze', 'off', 'Stops new sound going into the echoes and keeps what is going round: off, on, a percent or a curve (auto, lfo, env). 100 % holds it without fading.'),
  ]),
  section('wobble', [
    num('rate', 'Hz', 0, 20, '0 Hz', 'The speed of the change of the time.'),
    num('depth', 'ms', 0, 50, '0 ms', 'How far the time moves.'),
  ]),
  section('duck', [
    num('amount', '%', 0, 100, '0 %', 'How much the sound lowers the echoes while it plays.'),
    num('release', 'ms', 1, 5000, '200 ms', 'How fast the echoes come back.'),
  ]),
  section('taps', [
    num('count', '', 0, 32, '0', 'The number of echoes, each a copy of the sound (0: off, the echo and loop sections work as before).'),
    text('time', '', 'The time between two echoes: milliseconds (441 ms) or a note value (1/4). Empty: time or sync.', TIME_UNITS),
    num('gain-step', 'dB', -60, 0, '-6 dB', 'The level of each echo against the one before.'),
    num('pan', '%', -100, 100, '0 %', 'Where the sound itself sits and the steps start (equal power); feed the delay an unpanned sound.'),
    num('pan-step', '%', -200, 200, '0 %', 'How far each echo moves from the one before; it stops at the side.'),
    num('pitch-step', 'cents', -1200, 1200, '0 cents', 'The pitch of each echo against the one before.'),
  ]),
];

const reverb = [
  section('room', [
    num('time', 's', 0.1, 20, '1.5 s', 'The time the tail takes to fall by 60 dB.'),
    num('predelay', 'ms', 0, 500, '0 ms', 'How long before the room answers.'),
    num('damping', '%', 0, 100, '30 %', 'How much sooner the highs die than the lows.'),
    num('diffusion', '%', 0, 100, '70 %', 'How much the echoes are smeared into one tail.'),
    num('dry', '%', 0, 100, '100 %', 'The level of the sound itself; mix is the level of the room.'),
    choice('type', ['room', 'hall', 'plate', 'chamber', 'spring'], 'room',
      'room: the plain room. hall: longer and darker. plate: short and bright with dense echoes. chamber: a little longer and darker than a room. spring: a short room with a chirp.'),
    text('freeze', 'off', 'Stops new sound going into the room and holds the tail: off, on, a percent or a curve (auto, lfo, env).'),
    choice('model', ['ample', 'nectar', 'freeverb', 'kcybercity', 'alien-spaceship'], 'ample',
      'ample: this room. nectar: the measured reverb, set by the nectar section (knobs 0 to 1). freeverb: Jezar\'s Freeverb, set by the freeverb section'
      + ' (knobs 0 to 1). kcybercity: the Airwindows kCyberCity (a 3264 seat arena), set by the kcybercity section (knobs 0 to 1).'
      + ' alien-spaceship: the Airwindows kAlienSpaceship, set by the alien-spaceship section (knobs 0 to 1).'
      + ' With nectar, freeverb, kcybercity or alien-spaceship the other room options and sections are an error.'),
  ]),
  section('nectar', [
    num('low-cut', '', 0, 1, '0', 'Low cut of the room, outside its loop: 0 is 20 Hz, 1 is 2989 Hz (first order).'),
    num('high-cut', '', 0, 1, '1', 'High cut of the room, outside its loop: 0 is 450 Hz, 1 is off (first order).'),
    num('predelay', '', 0, 1, '0', 'Time before the room answers: 1 is 250 ms.'),
    num('size', '', 0, 1, '0.402', 'Size of the room: the first answer comes 1.7 ms (0) to 13.3 ms (1) after the sound.'),
    num('diffusion', '', 0, 1, '1', 'Early echoes smeared into one tail; 0 has no early part.'),
    num('colour', '', 0, 1, '0.5', 'Below 0.5 the lows die sooner and start louder; 0.5 and up is neutral.'),
    num('decay', '', 0, 1, '0.086', 'Length of the tail: 0.05 is about 1.5 s, 0.086 about 2.6 s, 0.2267 about 6.2 s (measured up to 0.25).'),
    num('damping', '', 0, 1, '0.166', 'How much sooner the highs die: 0 dark, 1 none.'),
    num('dry', '', 0, 1, '1', 'Level of the sound itself.'),
    num('wet', '', 0, 1, '0.25', 'Level of the room.'),
    num('modulation-rate', 'Hz', 0, 10, '0 Hz', "Speed of the slow movement of the room's lines (0 Hz: still). Needs modulation-depth."),
    num('modulation-depth', 'ms', 0, 5, '0 ms',
      "How far the room's lines move: a held note rings shorter and less on one pitch (0 ms: still). Needs modulation-rate."),
    choice('shape', ['lines', 'tank'], 'lines', 'lines: eight lines. tank: one loop read at fourteen taps per side, the input summed to mono.'),
  ]),
  section('freeverb', [
    num('room-size', '', 0, 1, '0.5', 'Size of the room: the combs feed back 0.7 + 0.28 x this (0.84 at 0.5, 0.98 at 1).'),
    num('damping', '', 0, 1, '0.5', 'How much sooner the highs die: the low pass in the combs is 0.4 x this.'),
    num('width', '', 0, 1, '1', 'Stereo width of the room: 0 the same tail on both sides, 1 each side its own.'),
    num('wet', '', 0, 1, '0.333', 'Level of the room: 3 x this (the original starts at 1/3).'),
    num('dry', '', 0, 1, '0.5', 'Level of the sound itself: 2 x this, so 0.5 is the sound as it is and 0 the room alone (the original starts at 0).'),
    text('freeze', 'off', 'Holds the tail and lets no new sound in: off, on, a percent or a curve (auto, lfo, env); from 50 % it holds, as the original\'s mode.'),
    choice('flavour', ['jezar', 'stk'], 'jezar',
      'jezar: the original of 2000 (wet and dry). stk: the FreeVerb of the Synthesis ToolKit: one mix knob, a tail about 4.8 dB louder that starts sooner,'
      + ' room-size 0.75 and damping 0.25 when not written.'),
    num('mix', '', 0, 1, '0.75', 'Only with flavour stk: 0 the sound itself, 1 only the room (STK starts at 0.75). jezar reads wet and dry instead.'),
  ]),
  section('kcybercity', [
    num('regen', '', 0, 1, '0.5', 'How long the room holds its tail: the feedback of the 6 by 6 matrix and the movement of the air in it (the plugin\'s Regen).'),
    num('position', '', 0, 1, '1', 'Where you sit in the arena: one of 28 arrangements of the early reflections (the plugin\'s Positin), 0 to 1.'),
    num('dry-wet', '', 0, 1, '0.5', 'Balance of the sound itself and the room: 0 only the sound, 1 only the room (the plugin\'s Dry/Wet).'),
  ]),
  section('alien-spaceship', [
    num('regen', '', 0, 1, '0.5', 'Feedback of the big room (72 lines, 18 to 377 ms): 0 a short tail, 1 a very long one.'),
    num('derez', '', 0, 1, '0.5', 'Rate the room runs at: 1 the full rate, lower is coarser and darker (the plugin\'s undersampling).'),
    num('filter', '', 0, 1, '0.5', 'Second undersampler, on the sound between the early reflections and the room: lower is darker.'),
    num('early', '', 0, 1, '0.5', 'Level of the early reflections mixed into the tail (the plugin\'s EarlyRF).'),
    num('position', '', 0, 1, '0.5', 'Where you stand: picks the nine early reflection lengths from a table of 36.'),
    num('wet', '', 0, 1, '0.5', 'Mix: 0 the sound itself, 1 only the room.'),
  ]),
  section('reflections', [
    num('early', '%', 0, 100, '0 %', 'The level of the early reflections, six taps in the first 50 ms.'),
    num('late', '%', 0, 100, '100 %', 'The level of the late tail.'),
  ]),
  section('image', [
    num('width', '%', 0, 200, '100 %', 'The width of the room: 0 is mono, 100 as it is, 200 twice the side signal.'),
  ]),
  section('modulation', [
    num('rate', 'Hz', 0, 10, '0 Hz', 'The speed of the slow movement of the comb times (0 Hz: still).'),
    num('depth', 'ms', 0, 5, '0 ms', 'How far the comb times move.'),
  ]),
  section('tone', [
    num('low-cut', 'Hz', 0, 20000, '160 Hz', 'Takes the lows out of what goes into the room (0 Hz: off).'),
    num('high-cut', 'Hz', 0, 20000, '0 Hz', 'Takes the highs out of what goes into the room (0 Hz: off).'),
    num('colour', '%', -100, 100, '0 %', 'Tilts the tail: below 0 darker, above 0 brighter.'),
  ]),
];

const width = [
  section('image', [
    { ...text('width', '100', 'The side signal in percent, 0 to 1000: 0 is mono, 100 unchanged. Takes a curve (auto, lfo, env).'), min: 0, max: 1000 },
    num('mid', '%', 0, 400, '100 %', 'The level of the middle (what both sides share), after the width.'),
    num('side', '%', 0, 400, '100 %', 'The level of the side signal on top of width.'),
    num('mono-below', 'Hz', 0, 1000, '0 Hz', 'Takes the side signal out below this frequency, so the lows stay in the middle (0 Hz: off).'),
  ]),
];


const compressor = [
  section('curve', [
    choice('type', ['clean', 'smooth', 'vintage', 'soft'], 'clean',
      'clean: no knee. smooth: a 6 dB knee. vintage: a 7 dB knee, and the reduction levels off towards 24 dB the further the sound is over the threshold. soft: a 15 dB knee.'),
    text('knee', 'type', 'The width of the knee in dB, 0 to 24 (0 is none), or type for the width the type gives.'),
    num('range', 'dB', 0, 60, '0 dB', 'The most the level is turned down, or up with a ratio below 1 (0 dB: no limit).'),
  ]),
  section('detector', [
    choice('mode', ['peak', 'rms'], 'peak', 'peak: the loudest sample. rms: the average power over window.'),
    num('window', 'ms', 1, 500, '10 ms', 'The averaging time of rms.'),
    num('link', '%', 0, 100, '100 %', 'How much of the loudest channel both channels follow: 100 is one gain for both, 0 two separate compressors.'),
    choice('stereo', ['left-right', 'mid-side'], 'left-right', 'left-right: each channel is detected and turned down. mid-side: the middle and the side are.'),
    num('lookahead', 'ms', 0, 20, '0 ms', 'How far ahead of the sound the detector looks, so the gain is down before a peak arrives.'),
  ]),
  section('time', [
    num('hold', 'ms', 0, 1000, '0 ms', 'How long the gain stays down after the level falls, before release starts.'),
    choice('auto-release', ['off', 'on'], 'off', 'on: short peaks let go quickly and long compression slowly; release is the longest time.'),
  ]),
  section('key', [
    num('low-cut', 'Hz', 0, 8000, '0 Hz', 'Only sound above this frequency drives the reduction (0 Hz: off). Also works without a key input.'),
    num('high-cut', 'Hz', 0, 20000, '0 Hz', 'Only sound below this frequency drives the reduction (0 Hz: off).'),
    choice('listen', ['off', 'on'], 'off', 'on: the output is the filtered sound the detector sees.'),
  ]),
  section('output', [
    text('mix', '100', 'The level of the compressed sound in percent, the rest is the sound itself (parallel compression). Takes a curve (auto, lfo, env).'),
    choice('auto-gain', ['off', 'on'], 'off', 'on: adds the reduction a full-scale peak gets, on top of makeup.'),
  ]),
];

const chorus = [
  section('voices', [
    num('count', '', 1, 8, '1', 'The number of moving copies.'),
    num('delay', 'ms', 1, 80, '20 ms', 'The delay the copies move around.'),
    num('dry', '%', 0, 100, '100 %', 'The level of the sound itself. Not written: 100 % minus mix, as the chorus without sections. mix is the level of the copies.'),
    choice('model', ['ample', 'stereo-ensemble'], 'ample',
      'ample is the moving chorus of these sections. stereo-ensemble is the Airwindows StereoEnsemble: twelve fixed delays panned across the image '
      + '(no movement), set in its stereo-ensemble section; it reads no other section and not depth, period or mix.'),
  ]),
  section('stereo-ensemble', [
    num('depth', '%', 0, 100, '50 %', 'The length of the twelve delays: 0 % is 0.66 times the plugin\'s lengths (about 20 to 110 ms), 100 % about 30 to 170 ms. '
      + 'Read only with voices { model stereo-ensemble }.'),
    num('level', '%', 0, 100, '100 %', 'The level of the copies (the plugin\'s FXlevel); the sound itself is at 100 % minus 0.65 times this. '
      + 'Read only with voices { model stereo-ensemble }.'),
  ]),
  section('lfo', [
    text('rate', '', 'The speed of the movement: Hz (0.5 Hz) or a note value (1/4, 1/8d, 1 bar). Empty: period.', ['Hz', 'bars']),
    choice('shape', ['triangle', 'sine', 'saw', 'square', 'random'], 'triangle', 'The shape of the movement. random glides between a new value on every cycle.'),
  ]),
  section('stereo', [
    num('spread', '%', 0, 100, '100 %', 'How far the copies are spread between left and right.'),
    num('phase', 'deg', 0, 360, '90 deg', 'How far the right side is ahead of the left in the movement.'),
  ]),
  section('feedback', [
    num('amount', '%', -90, 90, '0 %', 'How much of the copies goes back into the delay; below 0 inverts it.'),
  ]),
  section('tone', [
    num('low-cut', 'Hz', 0, 20000, '0 Hz', 'Takes the lows out of the copies (0 Hz: off).'),
    num('high-cut', 'Hz', 0, 20000, '0 Hz', 'Takes the highs out of the copies (0 Hz: off).'),
  ]),
];

const repeated = (kind, limit, options) => ({ kind, label: 'number', limit, options });

const peq = [
  repeated('band', 'eq-bands', [
    choice('type', ['auto', 'peak', 'lowshelf', 'highshelf', 'notch', 'lowcut', 'highcut', 'bandpass', 'tilt'], 'auto',
      'auto: the type of bandN_type (bands 7 and 8: peak). bandpass lets one band through, 12 dB per octave on each side. '
        + 'tilt turns the lows down and the highs up around the frequency by gain (below 0 the other way).'),
    text('hz', '', 'The frequency, 20 to 20000 Hz. Empty: bandN_hz (bands 7 and 8: 4000 Hz and 16000 Hz). Takes a curve (auto, lfo, env).'),
    text('gain', '', 'The gain, -24 to 24 dB. Empty: bandN_gain (0 dB). Takes a curve (auto, lfo, env).'),
    text('q', '', 'How narrow the band is, 0.1 to 18. Empty: bandN_q (1). Takes a curve (auto, lfo, env).'),
    choice('enabled', ['on', 'off'], 'on', 'off leaves the band out, as bandN_enabled.'),
    choice('slope', ['6', '12', '18', '24', '36', '48'], '12',
      'The steepness of lowcut and highcut in dB per octave. 12 is one filter with q; the others are Butterworth filters, '
        + 'and q only sets the peak at the corner of the steepest one. bandpass takes 12, 24, 36 and 48.'),
    choice('stereo', ['stereo', 'mid', 'side', 'left', 'right'], 'stereo', 'The part of the sound the band works on.'),
    choice('dynamic', ['off', 'above', 'below'], 'off',
      'above: the gain only comes in when the sound at this frequency is above threshold. below: when it is below. Over the threshold by x dB the gain moves by x times (1 - 1/ratio) dB, up to gain.'),
    num('threshold', 'dB', -80, 0, '-30 dB', 'The level of the sound at the band frequency where a dynamic band starts to work.'),
    num('ratio', '', 1, 20, '2', 'How far a dynamic band moves its gain for every dB past the threshold.'),
    num('attack', 'ms', 0.1, 500, '10 ms', 'How fast a dynamic band reacts.'),
    num('release', 'ms', 1, 5000, '100 ms', 'How fast a dynamic band lets go.'),
  ]),
  section('output', [
    num('gain', 'dB', -24, 24, '0 dB', 'The level after the last band.'),
  ]),
  section('phase', [
    choice('mode', ['minimum', 'linear'], 'minimum',
      'minimum: the bands as filters, the sound is shifted in phase around each band. '
      + 'linear: no phase shift, the sound is delayed instead; the build moves it back, so it lines up with the rest of the song. '
      + 'With fixed bands only, a band with a curve or a dynamic band is refused unless follow-curves is on.'),
    choice('quality', ['low', 'medium', 'high'], 'medium', 'The length of the linear-phase filter: 2048, 8192 or 32768 taps '
      + '(a delay of about 23, 93 or 372 ms at 44.1 kHz). Longer is more exact in the lows.'),
    choice('follow-curves', ['off', 'on'], 'off', 'Lets bands that follow a curve or are dynamic work in linear phase: the filter is made again every 1/8 of its length '
      + '(6, 23 or 93 ms at 44.1 kHz) and two filters are crossfaded, so a faster move is smoothed to that step. The delay stays the same.'),
  ]),
];

const eq = [
  section('low', [
    text('gain', '', 'The gain, -12 to 12 dB. Empty: the option low. Takes a curve (auto, lfo, env).'),
    text('hz', '', 'The corner of the low shelf, 40 to 2000 Hz. Empty: the option low_hz. Takes a curve (auto, lfo, env).'),
    text('q', '', 'How steep or narrow the band is, 0.1 to 18. Empty: 0.7071. Takes a curve (auto, lfo, env).'),
  ]),
  section('mid', [
    text('gain', '', 'The gain, -12 to 12 dB. Empty: the option mid. Takes a curve (auto, lfo, env).'),
    text('hz', '', 'The centre of the mid band, 20 to 20000 Hz. Empty: halfway between the two corners on a log scale. Takes a curve (auto, lfo, env).'),
    text('q', '', 'How steep or narrow the band is, 0.1 to 18. Empty: 0.8. Takes a curve (auto, lfo, env).'),
  ]),
  section('high', [
    text('gain', '', 'The gain, -12 to 12 dB. Empty: the option high. Takes a curve (auto, lfo, env).'),
    text('hz', '', 'The corner of the high shelf, 1000 to 12000 Hz. Empty: the option high_hz. Takes a curve (auto, lfo, env).'),
    text('q', '', 'How steep or narrow the band is, 0.1 to 18. Empty: 0.7071. Takes a curve (auto, lfo, env).'),
  ]),
  section('output', [
    num('gain', 'dB', -24, 24, '0 dB', 'The level after the bands.'),
  ]),
];


const limiter = [
  section('input', [
    text('gain', '0 dB', 'The level added before limiting, -12 to 36 dB (a limiter pushed this way gets louder, the ceiling stays). Takes a curve (auto, lfo, env).'),
  ]),
  section('time', [
    num('attack', 'ms', 0, 100, '5 ms', 'How long the gain takes to come down; at most the look-ahead (0 ms: at once). The ceiling holds at every setting.'),
    num('hold', 'ms', 0, 1000, '0 ms', 'How long the gain stays down after the level falls, before release starts.'),
    choice('auto-release', ['off', 'on'], 'off', 'on: short peaks let go quickly and long limiting slowly; release is the longest time.'),
    choice('curve', ['smooth', 'linear', 'fast', 'slow'], 'smooth',
      'How the gain comes back. smooth: exponential. linear: the same number of dB per ms. fast: exponential, about three times quicker. '
        + 'slow: the gain moves a part of what is left at every step, a slow start (the limiter without sections).'),
  ]),
  section('curve', [
    num('knee', 'dB', 0, 24, '0 dB', 'The width of the soft approach to the ceiling. The sound stays under the ceiling at every width.'),
  ]),
  section('detector', [
    choice('true-peak', ['off', 'on'], 'off', 'on: peaks between the samples count too, found on a sound played 2, 4 or 8 times as fast.'),
    choice('oversample', ['2', '4', '8'], '4', 'The factor of true-peak.'),
    num('link', '%', 0, 100, '100 %', 'How much of the loudest channel both channels follow: 100 is one gain for both, 0 two separate limiters.'),
  ]),
  section('clip', [
    num('amount', '%', 0, 100, '0 %', 'How much the peaks are rounded off at the ceiling before limiting.'),
    choice('shape', ['tanh', 'sine'], 'tanh', 'tanh: a soft bend. sine: a rounder bend that reaches the ceiling and stays.'),
  ]),
  section('key', [
    num('low-cut', 'Hz', 0, 8000, '0 Hz', 'Only sound above this frequency drives the limiter (0 Hz: off). Also works without a key input.'),
    num('high-cut', 'Hz', 0, 20000, '0 Hz', 'Only sound below this frequency drives the limiter (0 Hz: off).'),
    choice('listen', ['off', 'on'], 'off', 'on: the output is the filtered sound the detector sees.'),
  ]),
  section('output', [
    text('mix', '100', 'The level of the limited sound in percent, the rest is the sound itself (parallel). Takes a curve (auto, lfo, env).'),
    choice('auto-gain', ['off', 'on'], 'off', 'on: takes the gain of the input section off again after limiting, so the sound is as loud as before.'),
  ]),
];

const gate = [
  section('curve', [
    num('ratio', '', 1, 20, '20', 'How much further the sound is turned down for every dB under the threshold: 1 leaves it alone, 20 is nearly a hard gate.'
      + ' Under the threshold the reduction is (ratio - 1) dB per dB, up to range.'),
    num('knee', 'dB', 0, 24, '0 dB', 'The width of the soft approach to the threshold (0 dB: a sharp edge).'),
    num('range', 'dB', 0, 80, '80 dB', 'The most the sound is turned down when the gate is closed. 80 dB is fully closed (silence), 0 dB lets everything through.'),
    num('hysteresis', 'dB', 0, 30, '0 dB', 'The gate opens at the threshold and closes only below threshold minus this value, so a sound that hovers around the threshold does not flutter.'),
  ]),
  section('detector', [
    choice('mode', ['peak', 'rms'], 'peak', 'peak: the loudest sample, falling back over window. rms: the average power over window.'),
    num('window', 'ms', 1, 500, '10 ms', 'The averaging time of rms, or how long a peak takes to fall back.'),
    num('link', '%', 0, 100, '100 %', 'How much of the loudest channel both channels follow: 100 is one gate for both, 0 two separate gates.'),
    num('lookahead', 'ms', 0, 50, '0 ms', 'How far ahead of the sound the detector looks, so the gate is open before a transient arrives. Closing is not earlier and no delay is added.'),
  ]),
  section('key', [
    num('low-cut', 'Hz', 0, 8000, '0 Hz', 'Only sound above this frequency opens the gate (0 Hz: off). Also works without a key input.'),
    num('high-cut', 'Hz', 0, 20000, '0 Hz', 'Only sound below this frequency opens the gate (0 Hz: off).'),
    choice('listen', ['off', 'on'], 'off', 'on: the output is the filtered sound the detector sees.'),
  ]),
  section('output', [
    text('mix', '100', 'The level of the gated sound in percent, the rest is the sound itself (parallel). Takes a curve (auto, lfo, env).'),
  ]),
];

// the flat options whose range grows with 2.0; the 1.x block keeps its old range (the engine refuses a value outside it)
const flat = {
  compressor: {
    ratio: {
      min: 0.4, max: 30,
      doc: 'Reduction: 4 means 4 dB over the threshold becomes 1 dB; below 1 raises what is over the threshold. '
        + 'Can be a curve (auto, lfo, env), followed at every sample. 0.4 to 30 needs sections.',
    },
    attack: { min: 0, max: 500, doc: 'How fast it reacts. Can be a curve (auto, lfo, env), followed at every sample. Below 1 ms needs sections.' },
    release: { min: 1, max: 4000, doc: 'How fast it lets go. Can be a curve (auto, lfo, env), followed at every sample. Above 2000 ms or below 5 ms needs sections.' },
    makeup: { min: -30, max: 30, doc: 'Level added after compressing. Can be a curve (auto, lfo, env), followed at every sample. Below 0 dB or above 12 dB needs sections.' },
  },
  limiter: {
    release: { min: 1, max: 4000, doc: 'How fast the gain comes back. 1 to 4000 ms; below 10 ms or above 1000 ms needs sections.' },
    lookahead: { min: 0, max: 100, doc: 'How far ahead of the sound the limiter looks, so the gain is down before a peak arrives. 0 to 100 ms; below 1 ms or above 20 ms needs sections.' },
  },
  gate: {
    threshold: { min: -80, max: 0, follows: 'sample', doc: 'Below this level the gate closes. Can be a curve (auto, lfo, env), followed at every sample.' },
    attack: { min: 0, max: 200, follows: 'sample', doc: 'How fast it opens. Can be a curve (auto, lfo, env), followed at every sample. 0 to 200 ms; below 1 ms needs sections.' },
    hold: { min: 0, max: 4000, follows: 'sample', doc: 'How long it stays open after the sound drops below the threshold. Can be a curve (auto, lfo, env), followed at every sample. 0 to 4000 ms; above 1000 ms needs sections.' },
    release: { min: 1, max: 4000, follows: 'sample', doc: 'How fast it closes. Can be a curve (auto, lfo, env), followed at every sample. 1 to 4000 ms; below 5 ms or above 2000 ms needs sections.' },
  },
  chorus: { depth: { min: 0, max: 30, doc: 'How far the delay of the copy moves. Can be a curve (auto, lfo, env), followed at every sample. Above 15 ms or below 1 ms needs sections.' } },
};

// extra outputs of a 2.0 block (a control that reports what the block did)
const reports = {
  limiter: {
    name: 'reduction', type: 'control<dB>', title: 'Reduction',
    description: 'How far the sound is turned down, in dB, 1000 values per second. Needs sections. It can drive a parameter or a meter.',
  },
  gate: {
    name: 'reduction', type: 'control<dB>', title: 'Reduction',
    description: 'How far the sound is turned down, in dB, 1000 values per second. Needs sections. It can drive a parameter or a meter.',
  },
  compressor: {
    name: 'reduction', type: 'control<dB>', title: 'Reduction',
    description: 'How far the sound is turned down, in dB (negative when turned up), 1000 values per second. Needs sections. It can drive a parameter or a meter.',
  },
};

const gateKey = {
  name: 'key', type: 'audio', required: false, title: 'Key', pulse: { role: 'key', range: 'same', optional: true },
  description: 'The sound that opens the gate instead of the sound itself (a sidechain).',
};

const limiterKey = {
  name: 'key', type: 'audio', required: false, title: 'Key', pulse: { role: 'key', range: 'same', optional: true },
  description: 'The sound that drives the limiter instead of the sound itself (a sidechain).',
};

const distortion = [
  section('saturation', [
    choice('model', ['ample', 'density3', 'purestdrive', 'mackity', 'tube2', 'desk4', 'peaksonly'], 'ample',
      'ample: this distortion, set by drive, mode, tone, level and mix. density3, purestdrive, mackity, tube2, desk4: a saturation of Airwindows (MIT), set by the'
      + ' section of the same name (knobs 0 to 1, the plugin\'s own); peaksonly (Airwindows PeaksOnly) has no knobs and no section;'
      + ' the flat options and the other sections are then an error.'),
  ]),
  section('density3', [
    num('density', '', 0, 1, '0',
      'The amount, the plugin\'s Density x 5 - 1: 0 is its minimum (-1, the 1 - cos curve of the sound, even harmonics), 0.2 leaves the sound as it is, '
      + 'above 0.2 a sine saturation blends in, from 0.4 it is the whole sound and it gets harder up to 1.'),
    num('highpass', '', 0, 1, '0', 'Takes the lows out before the saturation (a first order high pass; 0 is off, the knob is cubed).'),
    num('output', '', 0, 1, '1', 'The level of the saturated sound.'),
    num('dry-wet', '', 0, 1, '1', 'How much of the saturated sound is heard against the original.'),
  ]),
  section('purestdrive', [
    num('drive', '', 0, 1, '0', 'How much of the sine saturation is let in (0 is the sound as it is); less when the sample before was low or of the other sign, so the highs stay bright.'),
  ]),
  section('mackity', [
    num('in-trim', '', 0, 1, '0.1', 'The level into the stage (the knob times 10, squared: 0.1 is unity).'),
    num('out-pad', '', 0, 1, '1', 'The level out of the stage.'),
  ]),
  section('tube2', [
    num('input', '', 0, 1, '0.5', 'The level into the tube.'),
    num('tube', '', 0, 1, '0.5', 'How far the tube is pushed: the power of the curve (1 to 10) and how lopsided the clipping is.'),
  ]),
  section('desk4', [
    num('overdrive', '', 0, 1, '0.27', 'How hard the desk is driven (the knob is squared): 0 is the sound as it is, up to a strong sine saturation; the output is trimmed to match.'),
    num('hi-choke', '', 0, 1, '0.18', 'How much the fast edges of the sound are rounded off (a slew limit, the knob is cubed).'),
    num('power-sag', '', 0, 1, '0.26', 'How far loud passages sag: a rectified level that thins the sound and clamps it down (the knob is raised to the sixth power).'),
    num('frequency', '', 0, 1, '0.54', 'How long the power sag takes to follow the level (the knob is raised to the fourth power, up to about 0.1 s at 44.1 kHz).'),
    num('output-trim', '', 0, 1, '0.84', 'The level out of the desk.'),
    num('dry-wet', '', 0, 1, '1', 'How much of the effect is heard against the original.'),
  ]),
];

const bitcrusher = [
  section('crusher', [
    choice('model', ['ample', 'bitglitter', 'derez5', 'pockey2'], 'ample',
      'ample: this bitcrusher, set by bits, downsample and mix. bitglitter, derez5, pockey2: a lo-fi effect of Airwindows (MIT), set by the section of the same name'
      + ' (knobs 0 to 1, the plugin\'s own); the flat options and the other sections are then an error.'),
  ]),
  section('bitglitter', [
    num('input', '', 0, 1, '0.5', 'The level into the effect (0.5 is unity; the knob runs from -18 to +18 dB).'),
    num('glitter', '', 0, 1, '0', 'How coarse the sample rate gets: the held sample lasts longer the higher it is.'),
    num('output', '', 0, 1, '0.5', 'The level out of the effect (0.5 is unity).'),
    num('dry-wet', '', 0, 1, '1', 'How much of the effect is heard against the original; it also darkens the effect a little.'),
  ]),
  section('derez5', [
    num('derez', '', 0, 1, '1', 'How far the sample rate is lowered: 1 leaves the sound as it is, less holds a point for longer (it never holds longer than the signal runs in one direction).'),
    num('trim', '', 0, 1, '1', 'How much longer than the run of the signal in one direction a point may be held: 1 is no longer, lower lets the hold grow (0 is the most).'),
    num('square', '', 0, 1, '0', 'From the line between two held points (0) towards steps (1).'),
    num('bright', '', 0, 1, '1', 'A smoothing of the highs before and after the de-rez: 1 is off, lower takes more of the top.'),
    num('bassis', '', 0, 1, '0', 'Takes the bass out before and after the de-rez (0 is off, the knob is raised to the fourth power).'),
    num('output', '', 0, 1, '1', 'The level out of the effect.'),
  ]),
  section('pockey2', [
    num('defreq', '', 0, 1, '0', 'How far the sample rate is lowered: 0 holds nothing, up to a hold of 32 samples at 44.1 kHz (the knob is cubed).'),
    num('derez', '', 0, 1, '0.66', 'How many steps the mu-law coded signal keeps: 0 is 4 bits, 1 is 16 bits.'),
    num('dry-wet', '', 0, 1, '1', 'How much of the effect is heard against the original.'),
  ]),
];

export const effects = { delay, reverb, width, compressor, chorus, peq, eq, limiter, gate, distortion, bitcrusher };

for (const [name, sections] of Object.entries(effects)) {
  const file = fileURLToPath(new URL(`../spec/templates/${name}.json`, import.meta.url));
  const template = JSON.parse(readFileSync(file, 'utf8'));
  template.version = '2.0';
  template.sectionsSince = '2.0';
  template.sections = sections;
  if (name === 'limiter' && !template.inputs.some((input) => input.name === 'key')) template.inputs.splice(1, 0, limiterKey);
  if (name === 'gate' && !template.inputs.some((input) => input.name === 'key')) template.inputs.splice(1, 0, gateKey);
  // a block with two audio inputs describes each for Pulse (tools/template-contract.test.mjs)
  if ((name === 'limiter' || name === 'gate') && template.inputs[0]?.type === 'audio') template.inputs[0].pulse ??= { role: 'audio', range: 'same', optional: true };
  if ((name === 'limiter' || name === 'gate')) for (const input of template.inputs) if (input.name === 'key') input.pulse ??= { role: 'key', range: 'same', optional: true };
  if (reports[name] && !template.outputs.some((o) => o.name === reports[name].name)) template.outputs.splice(1, 0, reports[name]);
  for (const [option, change] of Object.entries(flat[name] ?? {})) Object.assign(template.parameters.find((p) => p.name === option), change);
  template.description = (DESCRIPTIONS[name] ?? [...OLD_NOTES, NOTE].reduce((text, note) => text.split(note)[0], template.description)) + NOTE;
  const out = JSON.stringify(template, null, 2) + '\n';
  if (process.argv.includes('--check')) {
    if (readFileSync(file, 'utf8').replace(/\r\n/g, '\n') !== out) { console.error(`spec/templates/${name}.json is out of date: node tools/gen-effect-sections.mjs`); process.exit(1); }
    console.log(`${name} sections current`);
  } else {
    writeFileSync(file, out);
    console.log(`wrote spec/templates/${name}.json`);
  }
}
