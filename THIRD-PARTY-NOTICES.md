# Third-party notices

AMPLE is MIT licensed. It uses the following third-party software and sound sets. Each entry gives the copyright line and the licence; the full licence texts are in [LICENSES/](LICENSES/). The short overview with the reason for each dependency is in the [README](README.md#external-dependencies). Versions are the ones in `Directory.Packages.props`, `package.json` and `audio-packs/packs.json`.

## Shipped with AMPLE

| Dependency | Version | Copyright | Licence |
| --- | --- | --- | --- |
| .NET runtime (self-contained release) | .NET 9 | .NET Foundation and Contributors | [MIT](LICENSES/dotnet-runtime.txt); its own third-party notices: https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT |
| Markdig | 1.4.0 | Alexandre Mutel | [BSD-2-Clause](LICENSES/markdig.txt) |
| Microsoft.Data.Sqlite | 10.0.12 | Microsoft Corporation | [MIT](LICENSES/dotnet-runtime.txt) |
| SQLitePCLRaw | 2.1.12 | 2014-2024 SourceGear, LLC | [Apache-2.0](LICENSES/Apache-2.0.txt) |
| SQLite | bundled by SQLitePCLRaw | none: public domain | https://www.sqlite.org/copyright.html |
| Humanico voice (Klatt synthesis, phone tables and calibration ported or derived in `src/Ample.Speech`; pinned at revision ce793bc9304cf34637199b0efde72c8afe130b1d) | ce793bc9 | 2026 Jacob Garcia | [MIT](LICENSES/humanico-voice.txt) |
| CMU Pronouncing Dictionary (cmudict.dict, embedded in `Ample.Speech`) | 2026-11-18 file, SHA-256 81917843C7F44CE2B094AC63873C2C7A4CF802040792C455BA3CA406891C3D22 | 1993-2015 Carnegie Mellon University | [BSD-2-Clause](LICENSES/cmudict.txt) |
| Flite speech synthesis (a modified C# translation of the engine, and the converted data tables of the voice `cmu_us_kal16`, the CMU lexicon and the US English front end, for `Ample.Speech`; not endorsed by Carnegie Mellon University or the authors of Flite; pinned at commit 6c9f20dc915b17f5619340069889db0aa007fcdc; the voice recording is by Kevin A. Lenzo and Alan W Black) | 6c9f20dc | 1999-2017 Carnegie Mellon University; 1998-2001 Centre for Speech Technology Research, University of Edinburgh; the voice data of kal16: 1998 Alan W Black and Kevin Lenzo, 1996-1997 University of Edinburgh | [Flite licence (X11-like)](LICENSES/flite.txt) |
| Flite clustergen voices `cmu_us_slt`, `cmu_us_rms` and `cmu_us_awb` (the converted data tables of the voices, a modification, for `Ample.Speech`; not endorsed by Carnegie Mellon University, the authors of Flite or the authors of the ARCTIC databases; the recordings are of the speakers slt, rms and awb of the CMU ARCTIC speech databases; pinned at Flite commit 6c9f20dc915b17f5619340069889db0aa007fcdc) | 6c9f20dc | 1999-2007 Carnegie Mellon University (the voice definitions, author Alan W Black); 2003 Carnegie Mellon University, John Kominek and Alan W Black (the ARCTIC databases); 1998-2020 Carnegie Mellon University, Alan W Black and Kevin A. Lenzo (Festvox) | [CMU ARCTIC, Festvox and Flite terms](LICENSES/cmu-arctic.txt) |
| exp and log of the clustergen vocoder (a C# translation of `math/exp.c` and `math/log.c` with their tables, in `Ample.Speech`; a modification, not endorsed by Arm Limited) | commit 20859d3fd9e797dde592c489c8ef7d383f778620 | 2018-2026 Arm Limited | [MIT](LICENSES/arm-optimized-routines.txt) (the project offers MIT OR Apache-2.0 WITH LLVM-exception) |
| mda Piano (a C# translation of `plugins/mdaPiano.cpp` and `mdaPiano.h`, and the wave table of `mdaPianoData.h` as `src/Ample.Audio/Instruments/MdaPianoWaves.bin`, for the `mda-piano` block; a modification, not endorsed by the authors) | mda-vst2 master, 2026-12-09 | 2008 Paul Kellett; 2019 Elk Audio OS | [MIT](LICENSES/mda-vst2.txt) |
| mda ePiano (a C# translation of `plugins/mdaEPiano.cpp` and `mdaEPiano.h`, and the wave table of `mdaEPianoData.h` as `src/Ample.Audio/Instruments/MdaEPianoWaves.bin`, for the `mda-epiano` block; a modification, not endorsed by the authors) | mda-vst2 master, 2026-12-10 | 2008 Paul Kellett; 2019 Elk Audio OS | [MIT](LICENSES/mda-vst2.txt) |
| mda DX10 (a C# translation of `plugins/mdaDX10.cpp` and `mdaDX10.h`, with its 32 programs, for the `mda-dx10` block; a modification, not endorsed by the authors) | mda-vst2 master, 2026-12-10 | 2008 Paul Kellett; 2019 Elk Audio OS | [MIT](LICENSES/mda-vst2.txt) |
| Mutable Instruments Plaits (a C# translation of `plaits/dsp/` (voice, engines, oscillators, speech, physical modelling, envelopes) in `src/Ample.Audio/Mutable/Plaits`, and the tables of `plaits/resources.cc` and the LPC word banks as `PlaitsTables.bin`, for the `macro` block; a modification, not endorsed by the author) | commit f4cfa7697095a28d292bff758beb51deb49b5a86 | 2016-2021 Emilie Gillet | [MIT](LICENSES/mutable-instruments.txt) |
| Mutable Instruments Marbles (a C# and JavaScript translation of the random section of `marbles/random/` (random sequence, beta distributions, quantizer, t generator models, output channel) in `src/Ample.Audio/Mutable/Marbles` and `web/lib/marbles-core.mjs`, and the tables of `marbles/resources.cc` as `MarblesTables.cs` and `web/lib/marbles-tables.mjs`, for the `marbles` block; a modification, not endorsed by the author) | eurorack commit f4cfa7697095a28d292bff758beb51deb49b5a86 | 2015 Emilie Gillet | [MIT](LICENSES/mutable-instruments.txt) |
| Mutable Instruments stmlib (a C# translation of the DSP helpers of `dsp/` and `utils/random.h` in `src/Ample.Audio/Mutable/Stmlib`, shared by the ports of Plaits and Elements; a modification, not endorsed by the author) | commit e3bd7c9cc00e4364166f9905c0509b6ffd0535ec | 2012-2019 Emilie Gillet | [MIT](LICENSES/mutable-instruments.txt) |
| mda Leslie (a C# translation of `plugins/mdaLeslie.cpp` and `mdaLeslie.h`, and a JavaScript one in `web/lib/mda-leslie-core.mjs`, for the `mda-leslie` block; a modification, not endorsed by the authors) | mda-vst2 master, 2026-12-10 | 2008 Paul Kellett; 2019 Elk Audio OS | [MIT](LICENSES/mda-vst2.txt) |
| mda Loudness (a C# translation of `plugins/mdaLoudness.cpp` and `mdaLoudness.h`, and a JavaScript one in `web/lib/mda-loudness-core.mjs`, for the `mda-loudness` block; a modification, not endorsed by the authors) | mda-vst2 master, 2026-12-10 | 2008 Paul Kellett; 2019 Elk Audio OS | [MIT](LICENSES/mda-vst2.txt) |
| mda SubSynth (a C# translation of `plugins/mdaSubSynth.cpp` and `mdaSubSynth.h`, and a JavaScript one in `web/lib/mda-subsynth-core.mjs`, for the `mda-subsynth` block; a modification, not endorsed by the authors) | mda-vst2 master, 2026-12-10 | 2008 Paul Kellett; 2019 Elk Audio OS | [MIT](LICENSES/mda-vst2.txt) |
| mda TalkBox (a C# translation of `plugins/mdaTalkBox.cpp` and `mdaTalkBox.h`, for the `talkbox` block; a modification, not endorsed by the authors) | mda-vst2 master, 2026-12-09 | 2008 Paul Kellett; 2019 Elk Audio OS | [MIT](LICENSES/mda-vst2.txt) |
| Airwindows ToTape9 and TapeDust (C# and JavaScript translations of `plugins/LinuxVST/src/ToTape9/ToTape9Proc.cpp` and `TapeDust/TapeDustProc.cpp`, for the `tape` block; a modification, not endorsed by the author) | airwindows b2b3533b, 2026-12-05 | 2018 Chris Johnson | [MIT](LICENSES/airwindows.txt) |
| Airwindows StereoEnsemble (C# and JavaScript translations of `plugins/LinuxVST/src/StereoEnsemble/StereoEnsembleProc.cpp`, for `chorus` with `voices { model stereo-ensemble }`; a modification, not endorsed by the author) | airwindows b2b3533b, 2026-12-05 | 2016 Chris Johnson | [MIT](LICENSES/airwindows.txt) |
| Freeverb by Jezar at Dreampoint (a C# and JavaScript translation of `revmodel.cpp`, `comb.hpp`, `allpass.hpp`, `tuning.h` and `denormals.h`, for `room { model freeverb }` of the `reverb` block; a modification, not endorsed by the author) | Freeverb 3, June 2000 | public domain (Jezar at Dreampoint) | [public domain](LICENSES/freeverb.txt) |
| The FreeVerb class of the Synthesis ToolKit (a C# and JavaScript translation of `FreeVerb.h` and `FreeVerb.cpp` with the parts of `Delay` and `OnePole` it uses, for `freeverb { flavour stk }` of the `reverb` block) | STK, commit 6aacd35 (2025) | Copyright (c) 1995-2023 Perry R. Cook and Gary P. Scavone | [STK licence (MIT-style)](LICENSES/stk.txt) |
| Airwindows kCyberCity (a C# and JavaScript translation of `plugins/WinVST/kCyberCity/kCyberCityProc.cpp`, for `room { model kcybercity }` of the `reverb` block; a modification, not endorsed by the author) | airwindows master, 2026-12-10 | 2011-2026 Chris Johnson | [MIT](LICENSES/airwindows.txt) |
| Airwindows Galactic (a C# translation of `plugins/WinVST/Galactic/GalacticProc.cpp`, for the `galactic` block; a modification, not endorsed by the author) | airwindows master, 2026-12-09 | 2018 Chris Johnson | [MIT](LICENSES/airwindows.txt) |
| Airwindows Density3, PurestDrive, Mackity and Tube2 (a C# translation of `plugins/WinVST/Density3/Density3Proc.cpp`, `PurestDrive/PurestDriveProc.cpp`, `Mackity/MackityProc.cpp` and `Tube2/Tube2Proc.cpp`, for the models of the `distortion` block; a modification, not endorsed by the author) | airwindows master, 2026-12-10 | 2011-2018 Chris Johnson | [MIT](LICENSES/airwindows.txt) |
| Airwindows PeaksOnly (a C# translation of `plugins/WinVST/PeaksOnly/PeaksOnlyProc.cpp`, for a model of the `distortion` block; a modification, not endorsed by the author) | airwindows master, 2026-12-10 | 2011-2023 Chris Johnson | [MIT](LICENSES/airwindows.txt) |
| Airwindows Desk4 (a C# translation of `plugins/WinVST/Desk4/Desk4Proc.cpp`, for a model of the `distortion` block; a modification, not endorsed by the author) | airwindows master, 2026-12-10 | 2011-2023 Chris Johnson | [MIT](LICENSES/airwindows.txt) |
| The arc sine of `EngineMath.Asin` (the algorithm and the constants of fdlibm `e_asin.c`) | fdlibm 5.3 | 1993 Sun Microsystems | [Sun permissive notice](LICENSES/fdlibm.txt) |
| Airwindows BitGlitter (a C# translation of `plugins/WinVST/BitGlitter/BitGlitterProc.cpp`, for a model of the `bitcrusher` block; a modification, not endorsed by the author) | airwindows master, 2026-12-10 | 2011-2018 Chris Johnson | [MIT](LICENSES/airwindows.txt) |
| Airwindows DeRez5 (a C# translation of `plugins/WinVST/DeRez5/DeRez5Proc.cpp`, for a model of the `bitcrusher` block; a modification, not endorsed by the author) | airwindows master, 2026-12-10 | 2011-2023 Chris Johnson | [MIT](LICENSES/airwindows.txt) |
| Airwindows Pockey2 (a C# translation of `plugins/WinVST/Pockey2/Pockey2Proc.cpp`, for a model of the `bitcrusher` block; a modification, not endorsed by the author) | airwindows master, 2026-12-10 | 2011-2023 Chris Johnson | [MIT](LICENSES/airwindows.txt) |
| Airwindows BassKit (a C# translation of `plugins/LinuxVST/src/BassKit/BassKitProc.cpp`, for the `basskit` block; a modification, not endorsed by the author) | airwindows master (b2b3533b), 2026-12-10 | 2018 Chris Johnson | [MIT](LICENSES/airwindows.txt) |
| Airwindows OrbitKick (a C# translation of `plugins/LinuxVST/src/OrbitKick/OrbitKickProc.cpp`, for the `orbitkick` block; a modification, not endorsed by the author) | airwindows master (b2b3533b), 2026-12-10 | 2018 Chris Johnson | [MIT](LICENSES/airwindows.txt) |
| Airwindows kAlienSpaceship (C# and JavaScript translations of `plugins/LinuxVST/src/kAlienSpaceship/kAlienSpaceshipProc.cpp`, for `reverb` with `room { model alien-spaceship }`; a modification, not endorsed by the author) | airwindows b2b3533b, 2026-12-05 | 2025 Chris Johnson | [MIT](LICENSES/airwindows.txt) |
| Mutable Instruments Elements (a C# translation of `elements/dsp/` (exciter, resonator, string, tube, envelope, voice, part, fx engine, diffuser, reverb) in `src/Ample.Audio/Mutable/Elements`, the lookup tables of `elements/resources.cc` as `ElementsTables.cs` and its strike and noise samples as `src/Ample.Audio/Instruments/ModalSamples.bin`, for the `modal` block; a modification, not endorsed by the author) | eurorack commit f4cfa7697095a28d292bff758beb51deb49b5a86 | 2014-2015 Emilie Gillet | [MIT](LICENSES/mutable-instruments.txt) |
| The Synthesis ToolKit in C++ (STK) (a C# translation of `Clarinet`, `StifKarp`, `Shakers`, `Voicer` and the classes they use (`Noise`, `SineWave`, `Envelope`, `OneZero`, `BiQuad`, `Delay`, `DelayL`, `DelayA`, `Filter::phaseDelay`), and of `Flute`, `Saxofony`, `Brass`, `Recorder`, `BlowBotl`, `BlowHole`, `Whistle`, `Bowed`, `Plucked`, `Sitar`, `Mandolin`, `Guitar`, `Twang` with `ADSR`, `PoleZero`, `Iir`, `Fir`, `JetTable`, `ReedTable`, `BowTable`, `Sphere`, `Vector3D` and the part of `FileWvIn` that Mandolin uses, and of `FM`, `Rhodey`, `Wurley`, `TubeBell`, `BeeThree`, `HevyMetl`, `PercFlut`, `FMVoices`, `Modal`, `ModalBar`, `BandedWG`, `VoicForm`, `SingWave`, `Modulate`, `FormSwep`, `Phonemes`, `Mesh2D`, `Resonate`, `JCRev`, `NRev`, `PRCRev` with `TwoZero`, `FileLoop` and `FileWvIn`, in `src/Ample.Audio/Stk`, for the `physical` block; a modification. Also STK's `rawwaves/mand1.raw` to `mand12.raw`, unchanged, in `src/Ample.Audio/Stk/rawwaves`; and `sinewave.raw`, `fwavblnk.raw`, `marmstk1.raw` and `impuls20.raw` as 16-bit tables in `src/Ample.Audio/Stk/StkRawTables.cs`, unchanged) | thestk/stk commit 6aacd35 | 1995-2023 Perry R. Cook and Gary P. Scavone | [MIT-like, STK licence](LICENSES/stk.txt) |
| OpenMPT / libopenmpt (tracker replay rules, module formats, effects and the built-in plugins of the `tracker` block; rewritten in C# and JavaScript, a modification, not endorsed by the authors; inside it, as its source names them: the Paula pulses after Antti S. Lankila, the echo after BSD-2-Clause code of Grzegorz Kraszewski, the use of the FM chip by Schism Tracker contributors who allowed the BSD licence) | 0.8.10 | 2004-2026 OpenMPT Project Developers and Contributors; 1997-2003 Olivier Lapicque | [BSD-3-Clause](LICENSES/OpenMPT.txt) |
| Opal OPL3 emulator of Reality Adlib Tracker 2 (rewritten in C# and JavaScript for the `tracker` and `opl` blocks) | 2.0a | none: public domain | [Public domain](LICENSES/Opal.txt) |
| NVorbis | 0.10.5 | 2020 Andrew Ward | [MIT](LICENSES/nvorbis.txt) |
| spessasynth_core (vendored in `web/vendor/spessasynth/`) | 4.4.10 | spessasus | [Apache-2.0](LICENSES/Apache-2.0.txt) |
| stb-vorbis (vendored, with spessasynth_core) | 0.0.7 | spessasus | [Apache-2.0](LICENSES/Apache-2.0.txt) |
| fflate (vendored, with spessasynth_core) | 0.8.3 | 2026 Arjun Barrett | [MIT](LICENSES/fflate.txt) |
| PdfPig | 0.1.12 | UglyToad and contributors | [Apache-2.0](LICENSES/Apache-2.0.txt) |
| System.CommandLine | 2.0.12 | Microsoft Corporation | [MIT](LICENSES/dotnet-runtime.txt) |
| Microsoft.Extensions.Logging.Abstractions | 8.0.3 | .NET Foundation and Contributors | [MIT](LICENSES/dotnet-runtime.txt) |
| System.Security.Cryptography.ProtectedData | 9.0.0 | .NET Foundation and Contributors | [MIT](LICENSES/dotnet-runtime.txt) |
| Microsoft.Playwright (.NET) | 1.63.0 | Microsoft Corporation | [MIT](LICENSES/playwright-dotnet.txt) |
| Playwright driver (`koda-browser` pack) | 1.63.0 | Microsoft Corporation | [Apache-2.0](LICENSES/Apache-2.0.txt), [NOTICE](LICENSES/playwright-NOTICE.txt); the driver's own list of third-party licences is `ThirdPartyNotices.txt` inside the pack |
| Node.js (inside the `koda-browser` pack) | as shipped by the Playwright driver | Node.js contributors | [MIT, with bundled components](LICENSES/nodejs.txt) |
| @codemirror/state | 6.7.6, bundled in `web/vendor/codemirror-ample.js` | 2018-2021 Marijn Haverbeke and others | [MIT](LICENSES/codemirror.txt) |
| @codemirror/view | 6.43.14, bundled in `web/vendor/codemirror-ample.js` | 2018-2021 Marijn Haverbeke and others | [MIT](LICENSES/codemirror.txt) |
| @codemirror/language | 6.13.1, bundled in `web/vendor/codemirror-ample.js` | 2018-2021 Marijn Haverbeke and others | [MIT](LICENSES/codemirror.txt) |
| @codemirror/commands | 6.11.1, bundled in `web/vendor/codemirror-ample.js` | 2018-2021 Marijn Haverbeke and others | [MIT](LICENSES/codemirror.txt) |
| @codemirror/search | 6.7.2, bundled in `web/vendor/codemirror-ample.js` | 2018-2021 Marijn Haverbeke and others | [MIT](LICENSES/codemirror.txt) |
| @codemirror/streamparser | 6.0.0, bundled in `web/vendor/codemirror-ample.js` | 2018-2021 Marijn Haverbeke and others | [MIT](LICENSES/codemirror.txt) |
| @lezer/common | 1.5.3, bundled | 2018 Marijn Haverbeke and others | [MIT](LICENSES/lezer.txt) |
| @lezer/highlight | 1.2.5, bundled | 2018 Marijn Haverbeke and others | [MIT](LICENSES/lezer.txt) |
| @lezer/lr | 1.4.11, bundled | 2018 Marijn Haverbeke and others | [MIT](LICENSES/lezer.txt) |
| @marijn/find-cluster-break | 1.0.4, bundled | Marijn Haverbeke | [MIT](LICENSES/crelt.txt) |
| style-mod | 4.1.4, bundled | 2018 Marijn Haverbeke and others | [MIT](LICENSES/style-mod.txt) |
| w3c-keyname | 2.2.8, bundled | 2016 Marijn Haverbeke and others | [MIT](LICENSES/w3c-keyname.txt) |
| crelt | 1.0.7, bundled | 2020 Marijn Haverbeke | [MIT](LICENSES/crelt.txt) |
| vscode-languageclient | 9.0.1 (VS Code extension) | Microsoft Corporation | [MIT](LICENSES/vscode-languageclient.txt) |
| vscode-languageserver-protocol, vscode-languageserver-types, vscode-jsonrpc | 3.17.5, 3.17.5, 8.2.0 | Microsoft Corporation | [MIT](LICENSES/vscode-languageclient.txt) (VS Code extension) |
| semver, minimatch | 7.8.5, 5.1.9 | Isaac Z. Schlueter and Contributors | [ISC](LICENSES/isc-npm.txt) (VS Code extension) |
| brace-expansion, balanced-match | 2.1.7, 1.0.2 | 2013 Julian Gruber | [MIT](LICENSES/juliangruber.txt) (VS Code extension) |
| WixToolset.Dtf.CustomAction | 6.0.2 (Windows installer) | .NET Foundation and contributors | [WiX Open Source Maintenance Fee EULA](LICENSES/wix-osmfeula.txt) |

## Shipped with AMPLE Serendipity (the native Windows Studio)

These are used by `src/Ample.Serendipity`. The Microsoft Public License (Ms-PL) packages are used unmodified, as package references: their files stay under the Ms-PL
and are kept apart from AMPLE's own MIT code. The Studio package ships this file and `LICENSES/`.

| Dependency | Version | Copyright | Licence |
| --- | --- | --- | --- |
| NAudio | 2.2.1 | Mark Heath and contributors | [MIT](LICENSES/naudio.txt) |
| NAudio.Lame | 2.1.0 | 2013-2019 Corey Murtagh | [MIT](LICENSES/naudio-lame.txt) |
| LAME (libmp3lame.32.dll, libmp3lame.64.dll, shipped with NAudio.Lame) | as in the dll of NAudio.Lame 2.1.0 | The LAME project | [LGPL-2.1](LICENSES/lgpl-2.1.txt); the MP3 export links it dynamically; the dll sits next to the Studio program and can be replaced by another build of the same library (the Studio loads it only from there, never from a project folder) |
| AvalonEdit | 6.3.0.90 | 2000-2023 AlphaSierraPapa for the SharpDevelop Team (AvalonEdit Contributors) | MIT (package licence expression) |
| Dirkster.AvalonDock | 5.0.2 | AvalonDock contributors (package copyright 2017-2026) | [Ms-PL](LICENSES/avalondock-ms-pl.txt) |
| Dirkster.AvalonDock.Themes.VS2013 | 5.0.2 | AvalonDock contributors | [Ms-PL](LICENSES/avalondock-ms-pl.txt) |
| Dirkster.AvalonDock.Serializer.Xml | 5.0.2 | AvalonDock contributors | [Ms-PL](LICENSES/avalondock-ms-pl.txt) |

The Debian package `ample-serendipity` (Serendipity on Ubuntu, through Wine) holds these too. Wine itself and the other fonts are packages of Ubuntu, not part of it.

| Component | Version | Copyright | Licence |
| --- | --- | --- | --- |
| .NET runtime and Windows Desktop runtime for Windows (`runtime/`) | 9.0.23 | .NET Foundation and contributors | MIT; the licence and the notices of the runtime are in `runtime/` |
| Selawik (font, unmodified) | 1.01 | 2015 Microsoft Corporation | [OFL-1.1](LICENSES/selawik.txt) |
| Uno.Fonts.Fluent (icon font "Symbols", unmodified) | 2.10.1 | 2015-2023 Uno Platform inc. | [Apache-2.0](LICENSES/Apache-2.0.txt) |

## The VLC plugin (alpha)

| Component | Version | Copyright | Licence |
|---|---|---|---|
| VLC plugin headers (vlc_common.h, vlc_plugin.h and the other headers of the VLC SDK) | 3.0 and 4.0 SDK | VideoLAN and the VLC authors | [LGPL-2.1](LICENSES/lgpl-2.1.txt); the plugin (libamplet_plugin.dll) is built against these headers and links libvlccore dynamically; it ships no code of VLC, and VLC is not part of AMPLE |

## Sounds, models and programs

| Dependency | Copyright | Licence |
| --- | --- | --- |
| Karoryfer Samples packs (Growlybass, Shinyguitar, The Hat with the Phat, Frankensnare, Swirly Drums, Unruly Drums, Big Rusty Drums, Black and Green Guitars, Meatbass, Black and Blue Basses, Emily Guitar), Osiris Piano, Virtuosity Drums, VSCO 2 Community Edition | their authors, see `audio-packs/packs.json` | [CC0-1.0](LICENSES/CC0-1.0.txt) |
| Roland TR-808 samples (pack `tr-808`) | Michael Fischer (Technopolis), 1994, packaged by fluid-music (open-drums) | No licence text: the author's `TR808.TXT` says the samples are "ABSOLUTELY FREE!" and the packager says "no licensing restrictions". AMPLE does not give legal advice: check the terms yourself before you use or release music with these samples. The text is kept as `LICENSE.txt` in the pack |
| Naked Drums | Wilkinson Audio | [CC-BY-4.0](LICENSES/CC-BY-4.0.txt): credit required |
| Headroom Piano | Bengt Nilsson | [CC-BY-4.0](LICENSES/CC-BY-4.0.txt): credit required |
| Salamander Grand Piano V3 | Alexander Holm | [CC-BY-3.0](LICENSES/CC-BY-3.0.txt): credit required |
| MuseScore General SoundFont | S. Christian Collins; FluidR3 by Frank Wen, FluidR3Mono by Michael Cowgill; Temple Blocks by Ethan Winer; Drumline Cymbals by Michael Schorsch | [MIT](LICENSES/musescore-general.txt) |
| Freesound recordings used for impulse responses and the Remix demos | their authors, see `web/remix/assets/*/SOURCE.md` and `docs/upstream-sources.md` | [CC0-1.0](LICENSES/CC0-1.0.txt) |
| ACE-Step 1.5 and the GGUF models, acestep.cpp (optional, separate server) | their authors | MIT |
| Demucs, faster-whisper, Chatterbox (optional, in your own Python) | their authors | MIT |
| Qwen3-TTS (optional) | Alibaba Cloud / Qwen team | Apache-2.0 |
| XTTS-v2 (optional; runs only after the user accepts the licence in the settings, never chosen by default) | Coqui | Coqui Public Model License (non-commercial) |
| FFmpeg, MuseScore, Audiveris (optional programs AMPLE starts; not distributed with it) | their authors | LGPL/GPL (depends on the build), GPL-3.0, AGPL-3.0 |
| MonkSynth (read as a reference for the Delay Llama, no code copied) | 2026 Jonathan Taylor | MIT, see [docs/third-party-credits.md](docs/third-party-credits.md) |

The optional models and programs are not part of an AMPLE release: you install them yourself and their licences apply to your use of them.

## Build and development tools (not shipped)

| Dependency | Version | Copyright | Licence |
| --- | --- | --- | --- |
| xunit, xunit.runner.visualstudio | 2.9.3, 3.1.5 | .NET Foundation | [Apache-2.0](LICENSES/Apache-2.0.txt) |
| Microsoft.NET.Test.Sdk | 17.14.1 | Microsoft Corporation | [MIT](LICENSES/dotnet-runtime.txt) |
| Verify.Xunit | 31.12.5 | .NET Foundation and Contributors | [MIT](LICENSES/verify.txt) |
| FlaUI.Core, FlaUI.UIA3 (native Studio UI tests) | 5.0.0 | 2016-2024 FlaUI contributors | [MIT](LICENSES/flaui.txt) |
| NetArchTest.Rules | 1.3.2 | 2018 Ben Morris | [MIT](LICENSES/netarchtest.txt) |
| @playwright/test | 1.63.0 | Microsoft Corporation | [Apache-2.0](LICENSES/Apache-2.0.txt) |
| esbuild | 0.28.2 | 2020 Evan Wallace | [MIT](LICENSES/esbuild.txt) |
| vscode-textmate | 9.3.2 | Microsoft Corporation | [MIT](LICENSES/vscode-textmate.txt) |
| vscode-oniguruma | 2.0.1 | Microsoft Corporation | [MIT](LICENSES/vscode-oniguruma.txt) |
| Microsoft.NETFramework.ReferenceAssemblies | 1.0.3 | Microsoft Corporation | [MIT](LICENSES/microsoft-netframework-referenceassemblies.txt) |
| WiX Toolset | 4.0.6 | .NET Foundation and contributors | [MS-RL](LICENSES/wix-ms-rl.txt) |
| Microsoft.VSSDK.BuildTools | 17.14.2142 (Visual Studio extension) | Microsoft Corporation | Microsoft software licence terms, in the package |
| Microsoft.VisualStudio.ProjectSystem.SDK | 17.9.380 (supplied by Visual Studio) | Microsoft Corporation | Microsoft software licence terms, in the package |
| Microsoft.VisualStudio.LanguageServer.Client | 17.14.60 (supplied by Visual Studio) | Microsoft Corporation | Microsoft software licence terms, in the package |
| Microsoft.VisualStudio.CoreUtility, Microsoft.VisualStudio.Text.Logic, Microsoft.VisualStudio.Text.UI.Wpf | 17.14.249, 17.14.249, 17.14.249 | Microsoft Corporation | Microsoft software licence terms, in the package |
| Microsoft.VisualStudio.Shell.Framework, Microsoft.VisualStudio.Shell.15.0 | 17.14.40264, 17.14.40264 | Microsoft Corporation | Microsoft software licence terms, in the package |
| Microsoft.VisualStudio.TemplateWizardInterface | 17.10.40170 (supplied by Visual Studio) | Microsoft Corporation | Microsoft software licence terms, in the package |
| libopenmpt and openmpt123 (the first oracle of the tracker tests) | 0.8.10 | 2004-2026 OpenMPT Project Developers and Contributors; 1997-2003 Olivier Lapicque | [BSD-3-Clause](LICENSES/OpenMPT.txt) |
| ymfm (the second oracle of the OPL tests) | commit 7c14828549bcfc0fde5347aa32518eb25386d68b | Aaron Giles | BSD-3-Clause |
