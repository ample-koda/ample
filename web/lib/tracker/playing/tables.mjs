// The twin of src/Ample.Tracker/Playing/Tables.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Tables.cpp, Sndmix.cpp and Snd_fx.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { exp2, sin } from '../../deterministic-math.mjs';

// The numbers of the old programs: periods, slides, waves. Never written after they are made.
export const Tables = {
  // Periods of ProTracker, 7 octaves from C-1 of FT2, also what a MOD file holds.
  ModPeriods: Int32Array.of(3424, 3232, 3048, 2880, 2712, 2560, 2416, 2280, 2152, 2032, 1920, 1812, 1712, 1616, 1524, 1440, 1356, 1280,
    1208, 1140, 1076, 1016, 960, 907, 856, 808, 762, 720, 678, 640, 604, 570, 538, 508, 480, 453, 428, 404, 381, 360, 339, 320, 302,
    285, 269, 254, 240, 226, 214, 202, 190, 180, 170, 160, 151, 143, 135, 127, 120, 113, 107, 101, 95, 90, 85, 80, 75, 71, 67, 63, 60,
    56, 53, 50, 47, 45, 42, 40, 37, 35, 33, 31, 30, 28),
  // Periods of one octave for the 16 finetunes of ProTracker: 0 to 7, then -8 to -1.
  TunedPeriods: Int32Array.of(1712, 1616, 1524, 1440, 1356, 1280, 1208, 1140, 1076, 1016, 960, 907, 1700, 1604, 1514, 1430, 1348, 1274,
    1202, 1134, 1070, 1010, 954, 900, 1688, 1592, 1504, 1418, 1340, 1264, 1194, 1126, 1064, 1004, 948, 894, 1676, 1582, 1492, 1408,
    1330, 1256, 1184, 1118, 1056, 996, 940, 888, 1664, 1570, 1482, 1398, 1320, 1246, 1176, 1110, 1048, 990, 934, 882, 1652, 1558, 1472,
    1388, 1310, 1238, 1168, 1102, 1040, 982, 926, 874, 1640, 1548, 1460, 1378, 1302, 1228, 1160, 1094, 1032, 974, 920, 868, 1628, 1536,
    1450, 1368, 1292, 1220, 1150, 1086, 1026, 968, 914, 862, 1814, 1712, 1616, 1524, 1440, 1356, 1280, 1208, 1140, 1076, 1016, 960,
    1800, 1700, 1604, 1514, 1430, 1350, 1272, 1202, 1134, 1070, 1010, 954, 1788, 1688, 1592, 1504, 1418, 1340, 1264, 1194, 1126, 1064,
    1004, 948, 1774, 1676, 1582, 1492, 1408, 1330, 1256, 1184, 1118, 1056, 996, 940, 1762, 1664, 1570, 1482, 1398, 1320, 1246, 1176,
    1110, 1048, 988, 934, 1750, 1652, 1558, 1472, 1388, 1310, 1238, 1168, 1102, 1040, 982, 926, 1736, 1640, 1548, 1460, 1378, 1302,
    1228, 1160, 1094, 1032, 974, 920, 1724, 1628, 1536, 1450, 1368, 1292, 1220, 1150, 1086, 1026, 968, 914),
  // Periods of one octave of Scream Tracker 3.
  S3mPeriods: Int32Array.of(1712, 1616, 1524, 1440, 1356, 1280, 1208, 1140, 1076, 1016, 960, 907),
  // The rates of the 16 finetunes of MOD in Scream Tracker 3 and in S2x.
  FinetuneRates: Int32Array.of(7895, 7941, 7985, 8046, 8107, 8169, 8232, 8280, 8363, 8413, 8463, 8529, 8581, 8651, 8723, 8757),
  // Periods of FT2's Amiga mode, 8 steps for each half tone of one octave and half a tone more.
  XmPeriods: Int32Array.of(907, 900, 894, 887, 881, 875, 868, 862, 856, 850, 844, 838, 832, 826, 820, 814, 808, 802, 796, 791, 785, 779,
    774, 768, 762, 757, 752, 746, 741, 736, 730, 725, 720, 715, 709, 704, 699, 694, 689, 684, 678, 675, 670, 665, 660, 655, 651, 646,
    640, 636, 632, 628, 623, 619, 614, 610, 604, 601, 597, 592, 588, 584, 580, 575, 570, 567, 563, 559, 555, 551, 547, 543, 538, 535,
    532, 528, 524, 520, 516, 513, 508, 505, 502, 498, 494, 491, 487, 484, 480, 477, 474, 470, 467, 463, 460, 457, 453, 450, 447, 443,
    440, 437, 434, 431),
  // How fast the invert loop effect of ProTracker (EFx) goes.
  InvertLoopSpeeds: Int32Array.of(0, 5, 6, 7, 8, 10, 11, 13, 16, 19, 22, 26, 32, 43, 64, 128),
  // The random waveform of ProTracker, 64 values.
  ModRandom: Int32Array.of(98, -127, -43, 88, 102, 41, -65, -94, 125, 20, -71, -86, -70, -32, -16, -96, 17, 72, 107, -5, 116, -69, -62,
    -40, 10, -61, 65, 109, -18, -38, -13, -76, -23, 88, 21, -94, 8, 106, 21, -112, 6, 109, 20, -88, -30, 9, -127, 118, 42, -34, 89, -4,
    -51, -72, 21, -29, 112, 123, 84, -101, -92, 98, -54, -95),
  // Volume change of a retrigger in sixteenths; 0 is no multiplication.
  RetriggerScale: Int32Array.of(0, 0, 0, 0, 0, 0, 10, 8, 0, 0, 0, 0, 0, 0, 24, 32),
  // Volume change of a retrigger, added.
  RetriggerAdd: Int32Array.of(0, -1, -2, -4, -8, -16, 0, 0, 0, 1, 2, 4, 8, 16, 0, 0),
  // The speeds of the tone portamento in the volume column of Impulse Tracker.
  ItVolumePorta: Int32Array.of(0, 1, 4, 8, 16, 32, 64, 96, 128, 255),
  // Loudness of the original mix by half the number of channels, in 1/128.
  PreAmp: Int32Array.of(0x60, 0x60, 0x60, 0x70, 0x80, 0x88, 0x90, 0x98, 0xA0, 0xA4, 0xA8, 0xAC, 0xB0, 0xB4, 0xB8, 0xBC),
  // 65536 x 2^(-n / 768) with the three wrong numbers that are in Impulse Tracker's source.
  FineSlideDown: Int32Array.of(65535, 65477, 65418, 65359, 65300, 65241, 65182, 65123, 65065, 65006, 64947, 64888, 64830, 64772, 64713,
    64645),
};
// A sine of 64 steps up to 127, as ProTracker and FT2 have it.
Tables.ModSine = tablesSine(64, 127);
// A sine of 256 steps up to 64, as Impulse Tracker has it.
Tables.ItSine = tablesSine(256, 64);
// 65536 x 2^(n / 192), with Impulse Tracker's rounding.
Tables.SlideUp = tablesSlides(256, 192, 1);
// 65536 x 2^(-n / 192).
Tables.SlideDown = tablesSlides(256, 192, -1);
// 65536 x 2^(n / 768).
Tables.FineSlideUp = tablesSlides(16, 768, 1);
// FT2's linear frequencies: floor(8363 x 64 x 2^(-n / 768)).
Tables.XmLinear = tablesMakeXmLinear();
// FT2's square root pan law: round(65536 x sqrt(n / 256)), n from 0 to 256.
Tables.XmPan = tablesMakeXmPan();

export function tablesSine(steps, high) {
  let wave = new Int32Array(steps);
  for (let i = 0; i < Math.trunc(steps / 2); i++) {
    let value = (Math.floor(high * sin(Math.PI * 2 * i / steps) + 0.5) | 0);
    wave[i] = value;
    wave[i + Math.trunc(steps / 2)] = value === 0 ? 0 : -value;
  }

  return wave;
}

export function tablesSlides(count, octave, way) {
  let slides = new Int32Array(count);
  for (let i = 0; i < count; i++) slides[i] = (Math.floor(65536 * exp2(way * i / octave) + 0.5) | 0);
  return slides;
}

export function tablesMakeXmLinear() {
  let table = new Int32Array(768);
  for (let i = 0; i < 768; i++) table[i] = (Math.floor(535232 * exp2(-i / 768.0)) | 0);
  return table;
}

export function tablesMakeXmPan() {
  let table = new Int32Array(257);
  for (let i = 0; i <= 256; i++) table[i] = (Math.floor(65536 * Math.sqrt(i / 256.0) + 0.5) | 0);
  return table;
}
