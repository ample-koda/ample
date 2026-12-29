// A copy of spec/old-choices.json (OldChoicesTests keeps it equal). The language assembly may not depend on System.IO, so the table is compiled in as text.
namespace Ample.Language;

internal static class OldChoicesData
{
    internal const string Json = """""
{
 "$comment": "How AMPLE 0.1.32 read a word that a choice of a template does not take: else is the choice it was read as (null: 0.1.32 refused it), ignoreCase when it compared without case, words for other words it took, quoted for the choice any quoted value was read as (0.1.32 compared the text with its quotes), fixed for a parameter 0.1.32 did not read at all. Only the parameters 0.1.32 had. Read by src/Ample.Language/OldChoices.cs (embedded) and web/lib/old-choices.mjs (a copy that web/lib/test/old-choices.test.mjs compares).",
 "types": {
  "ace-music": {
   "solver": {"options":["euler","sde"],"else":"euler"}
  },
  "ai-voice": {
   "fit": {"options":["off","stretch"],"else":"off"},
   "solver": {"options":["euler","sde"],"else":"euler"}
  },
  "ambience": {
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "arpeggiator": {
   "enabled": {"options":["on","off"],"else":"on"},
   "rate": {"options":["1/4","1/8","1/16","1/32"],"else":"1/16"},
   "pattern": {"options":["up","down","updown","random"],"else":"up"}
  },
  "autotune": {
   "enabled": {"options":["on","off"],"else":"on"},
   "vibrato": {"options":["keep","flatten"],"else":"keep","keep":"^[+-]?[0-9]"},
   "method": {"options":["spectral","psola"],"else":"spectral"}
  },
  "bass": {
   "pattern": {"options":["bass-A"],"else":"bass-A"}
  },
  "bitcrusher": {
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "chord": {
   "enabled": {"options":["on","off"],"else":"on"},
   "type": {"options":["major","minor","sus2","sus4","7","maj7","min7","dim","power"],"else":"major"}
  },
  "chorus": {
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "click": {
   "accent": {"options":["on","off"],"else":"on","ignoreCase":true},
   "per_beat": {"options":["1","2","4"],"else":"1","patterns":[["^[ ]*[+]?0*1[ ]*$","1"],["^[ ]*[+]?0*2[ ]*$","2"],["^[ ]*[+]?0*4[ ]*$","4"]]}
  },
  "compressor": {
   "envelope": {"options":["precise","legacy"],"else":null},
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "convolution": {
   "enabled": {"options":["on","off"],"else":"on"},
   "ir": {"options":["file","room","hall","plate","church","street","real-stairwell","real-garage","real-car","real-basement","real-microverb"],"else":null},
   "normalize": {"options":["on","off"],"else":"on"}
  },
  "crossfade": {
   "shape": {"options":["lin","equal","exp"],"else":null,"ignoreCase":true,"words":{"linear":"lin"}}
  },
  "curve": {
   "unit": {"options":["none","Hz","dB","%","ms","st","cents"],"else":"none","keep":"^(s|oct|deg|bars|dBFS)$"}
  },
  "cut": {
   "enabled": {"options":["on","off"],"else":"on","quoted":"on"},
   "loop": {"options":["off","on"],"else":"off","quoted":"off"}
  },
  "deesser": {
   "envelope": {"options":["precise","legacy"],"else":null},
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "delay-llama": {
   "enabled": {"options":["on","off"],"else":"on"},
   "character": {"options":["on","off"],"else":"on"}
  },
  "delay": {
   "enabled": {"options":["on","off"],"else":"on"},
   "sync": {"options":["off","1/1","1/2","1/4","1/8","1/16","1/32","1/2d","1/4d","1/8d","1/16d","1/4t","1/8t","1/16t","1/1 step","1/2 step","1/4 step","1/8 step","1/16 step","1/32 step","1/2d step","1/4d step","1/8d step","1/16d step","1/4t step","1/8t step","1/16t step"],"else":"off","oldOptions":["off","1/1","1/2","1/4","1/8","1/16","1/32","1/4t","1/8t","1/16t"]}
  },
  "denoise": {
   "enabled": {"options":["on","off"],"else":"on"},
   "noise": {"options":["auto","start"],"else":"auto"},
   "optimize": {"options":["auto","speed","memory"],"else":"auto"}
  },
  "distortion": {
   "enabled": {"options":["on","off"],"else":"on"},
   "mode": {"options":["soft","hard"],"else":"soft","patterns":[["^[ ]*[+-]?0*1(?![0-9])","hard"]]}
  },
  "duck": {
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "eq": {
   "rounding": {"options":["precise","legacy"],"else":"precise"},
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "fade": {
   "enabled": {"options":["on","off"],"else":"on"},
   "direction": {"options":["out","in"],"else":"out"},
   "shape": {"options":["lin","equal","exp"],"else":null,"ignoreCase":true,"words":{"linear":"lin"}}
  },
  "filter": {
   "rounding": {"options":["precise","legacy"],"else":"precise"},
   "enabled": {"options":["on","off"],"else":"on"},
   "type": {"options":["lowpass","highpass","bandpass","notch","peak","allpass","lowshelf","highshelf","comb+","comb-","formant"],"else":"lowpass","oldOptions":["lowpass","highpass","bandpass","notch"],"unlessParameter":"model","keep":"^[+-]?[0-9]"},
   "slope": {"options":["6","12","18","24","36","48"],"else":"12","oldOptions":["12","24","36","48"],"unlessParameter":"model"},
   "lfo_rate": {"options":["off","1/1","1/2","1/4","1/8","1/16","1/32","1/4t","1/8t","1/16t"],"else":"off"},
   "lfo_shape": {"options":["sine","triangle","saw","square"],"else":"sine"}
  },
  "fire": {
   "enabled": {"options":["on","off"],"else":"on"},
   "direction": {"options":["rising","falling"],"else":"rising"}
  },
  "flanger": {
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "follow": {
   "enabled": {"options":["on","off"],"else":"on"},
   "baseline": {"options":["on","off"],"else":"on"},
   "normalize": {"options":["on","off"],"else":"on"},
   "curve": {"options":["linear","soft"],"else":"linear"},
   "unit": {"options":["none","Hz","dB","%","ms","st","cents"],"else":"none","keep":"^(s|oct|deg|bars|dBFS)$"}
  },
  "gate": {
   "envelope": {"options":["precise","legacy"],"else":null},
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "gm": {
   "limiter": {"options":["soft","off"],"else":null},
   "level": {"options":["auto","raw"],"else":"auto"}
  },
  "granular": {
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "guitar": {
   "voicing": {"options":["open","triad","power"],"else":null}
  },
  "import-audio": {
   "loop": {"options":["off","on"],"else":"off","quoted":"off"},
   "crossfade_curve": {"options":["equal-power","linear","cosine","log"],"else":"equal-power","ignoreCase":true},
   "fingerprint": {"options":["content","strict","loose"],"else":"content"}
  },
  "join": {
   "enabled": {"options":["on","off"],"else":"on","quoted":"on"}
  },
  "limiter": {
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "lyrics": {
   "timing": {"options":["per-word","per-line"],"else":"per-word"},
   "first5s": {"options":["check","ignore"],"else":"check"}
  },
  "map": {
   "enabled": {"options":["on","off"],"else":"on","fixed":"on"},
   "unit": {"options":["none","Hz","dB","%","ms","st","cents"],"else":"none","keep":"^(s|oct|deg|bars|dBFS)$"},
   "invert": {"options":["on","off"],"else":"on"},
   "limit": {"options":["on","off"],"else":"on"}
  },
  "meter": {
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "miauw": {
   "enabled": {"options":["on","off"],"else":"on"},
   "voice": {"options":["Molly","Milo","Luna","Bruno"],"else":"Molly","ignoreCase":true,"number":[[0.5,"Molly"],[1.5,"Milo"],[2.5,"Luna"],[null,"Bruno"]],"words":{"0":"Molly","1":"Milo","2":"Luna","3":"Bruno","molly":"Molly","milo":"Milo","luna":"Luna","bruno":"Bruno"}},
   "say": {"options":["nothing","Molly","Milo","Luna","Bruno"],"else":"nothing","ignoreCase":true,"number":[[0.5,"nothing"],[1.5,"Molly"],[2.5,"Milo"],[3.5,"Luna"],[null,"Bruno"]],"words":{"0":"nothing","1":"Molly","2":"Milo","3":"Luna","4":"Bruno","molly":"Molly","milo":"Milo","luna":"Luna","bruno":"Bruno"}},
   "poly": {"options":["on","off"],"else":"on","number":[[0.5,"off"],[null,"on"]],"words":{"0":"off","1":"on"}}
  },
  "midi-humanize": {
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "midi-render": {
   "limiter": {"options":["soft","off"],"else":null}
  },
  "midi": {
   "limiter": {"options":["soft","off"],"else":null}
  },
  "normalize": {
   "enabled": {"options":["on","off"],"else":"on"},
   "mode": {"options":["peak","loudness"],"else":"peak"}
  },
  "pan": {
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "peq": {
   "enabled": {"options":["on","off"],"else":"on"},
   "band1_type": {"options":["peak","lowshelf","highshelf","notch","lowcut","highcut"],"else":"peak"},
   "band1_enabled": {"options":["on","off"],"else":"on"},
   "band2_type": {"options":["peak","lowshelf","highshelf","notch","lowcut","highcut"],"else":"peak"},
   "band2_enabled": {"options":["on","off"],"else":"on"},
   "band3_type": {"options":["peak","lowshelf","highshelf","notch","lowcut","highcut"],"else":"peak"},
   "band3_enabled": {"options":["on","off"],"else":"on"},
   "band4_type": {"options":["peak","lowshelf","highshelf","notch","lowcut","highcut"],"else":"peak"},
   "band4_enabled": {"options":["on","off"],"else":"on"},
   "band5_type": {"options":["peak","lowshelf","highshelf","notch","lowcut","highcut"],"else":"peak"},
   "band5_enabled": {"options":["on","off"],"else":"on"},
   "band6_type": {"options":["peak","lowshelf","highshelf","notch","lowcut","highcut"],"else":"peak"},
   "band6_enabled": {"options":["on","off"],"else":"on"}
  },
  "phaser": {
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "piano": {
   "velocity": {"options":["natural"],"else":"natural"}
  },
  "pitch": {
   "enabled": {"options":["on","off"],"else":"on"},
   "method": {"options":["wsola","voice","granular","repsycho"],"else":"wsola"}
  },
  "quantize": {
   "enabled": {"options":["on","off"],"else":"on"},
   "grid": {"options":["1/4","1/8","1/8t","1/16","1/32"],"else":"1/4"},
   "lengths": {"options":["on","off"],"else":"on"}
  },
  "reverb": {
   "rounding": {"options":["precise","legacy"],"else":"precise"},
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "reverse": {
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "rewind": {
   "enabled": {"options":["on","off"],"else":"on"},
   "sound": {"options":["auto","fx","spin","silence"],"else":"spin"},
   "curve": {"options":["motor","linear"],"else":"motor"},
   "end": {"options":["stop","loop"],"else":"stop"}
  },
  "sampler": {
   "enabled": {"options":["on","off"],"else":"on"},
   "mode": {"options":["oneshot","hold"],"else":"oneshot"}
  },
  "scratch": {
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "shift": {
   "enabled": {"options":["on","off"],"else":"on","quoted":"on"}
  },
  "speech": {
   "engine": {"options":["retro","humanico","flite"],"else":null,"ignoreCase":true},
   "voice": {"options":["kal16","slt","rms","awb"],"else":null,"ignoreCase":true},
   "mode": {"options":["text","words"],"else":null,"ignoreCase":true},
   "duration_policy": {"options":["natural","gate","fit"],"else":null,"ignoreCase":true},
   "lead_trim": {"options":["off","on"],"else":null,"ignoreCase":true},
   "level": {"options":["engine","matched","peak"],"else":null,"ignoreCase":true}
  },
  "stretch": {
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "synth": {
   "enabled": {"options":["on","off"],"else":"on"},
   "wave": {"options":["sine","triangle","saw","square","noise"],"else":"saw"}
  },
  "transpose": {
   "enabled": {"options":["on","off"],"else":"on"}
  },
  "tremolo": {
   "enabled": {"options":["on","off"],"else":"on"},
   "mode": {"options":["tremolo","autopan"],"else":"tremolo"},
   "sync": {"options":["off","1/1","1/2","1/4","1/8","1/16","1/32","1/2d","1/4d","1/8d","1/16d","1/2t","1/4t","1/8t","1/16t"],"else":"off","oldOptions":["off","1/1","1/2","1/4","1/8","1/16"],"keep":"^[^/]*/[+]?0*[1-9][0-9]*$"},
   "shape": {"options":["sine","triangle","square","saw-up","saw-down","gate"],"else":"sine","oldOptions":["sine","triangle","square","gate"]}
  },
  "trim": {
   "enabled": {"options":["on","off"],"else":"on"},
   "sections": {"options":["warn","all","first","last"],"else":"all"}
  },
  "variants": {
   "vary": {"options":["seed"],"else":"seed"}
  },
  "voice-clone": {
   "model": {"options":["chatterbox","qwen3","xtts"],"else":null},
   "auto_detect": {"options":["off","on"],"else":"off"}
  },
  "volume": {
   "enabled": {"options":["on","off"],"else":"on"},
   "linked": {"options":["on","off"],"else":"on"},
   "left": {"options":["on","off"],"else":"on"},
   "right": {"options":["on","off"],"else":"on"},
   "mono": {"options":["off","on"],"else":"off"}
  },
  "width": {
   "enabled": {"options":["on","off"],"else":"on"}
  }
 }
}
""""";
}
