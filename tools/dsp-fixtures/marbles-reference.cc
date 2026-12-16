// Reference harness of the marbles block: runs the original C++ of Mutable Instruments Marbles (MIT, Emilie Gillet; eurorack commit f4cfa769,
// stmlib d18def8) unchanged, sample by sample at 32 kHz, and writes spec-tests/marbles/reference.json for MarblesReferenceTests (C#) and
// marbles-core.test.mjs (JS). The t section is TGenerator::Process with its own clock (block size 1, a reset on the first sample); the three
// x channels are OutputChannel::Process on the ramps that XYGenerator gives them in the clock mode t1/t2/t3 (control mode identical), each with
// its own RandomSequence and generator, as the AMPLE port does. An x channel takes a value where its ramp wraps; that is an event here.
//
// Build (g++ on x86-64, SSE floats):
//   E=<eurorack checkout with stmlib>; g++ -O1 -ffp-contract=off -I$E -o marbles-reference tools/dsp-fixtures/marbles-reference.cc \
//     $E/marbles/random/t_generator.cc $E/marbles/random/output_channel.cc $E/marbles/random/quantizer.cc \
//     $E/marbles/random/lag_processor.cc $E/marbles/ramp/ramp_extractor.cc $E/marbles/resources.cc $E/stmlib/dsp/units.cc $E/stmlib/utils/random.cc
//   ./marbles-reference > spec-tests/marbles/reference.json
#include <cstdio>
#include <vector>

#define private public
#define protected public
#include "marbles/random/t_generator.h"
#include "marbles/random/output_channel.h"
#include "marbles/random/random_sequence.h"
#include "marbles/random/random_stream.h"
#include "marbles/random/random_generator.h"
#undef private
#undef protected

using namespace marbles;

static const float kScales[6][12] = {
  { 0.0000f, 0.0833f, 0.1667f, 0.2500f, 0.3333f, 0.4167f, 0.5000f, 0.5833f, 0.6667f, 0.7500f, 0.8333f, 0.9167f },
  { 0.0000f, 0.0833f, 0.1667f, 0.2500f, 0.3333f, 0.4167f, 0.5000f, 0.5833f, 0.6667f, 0.7500f, 0.8333f, 0.9167f },
  { 0.0000f, 0.0833f, 0.1667f, 0.2500f, 0.3333f, 0.4167f, 0.5000f, 0.5833f, 0.6667f, 0.7500f, 0.8333f, 0.9167f },
  { 0.0000f, 0.1275f, 0.2625f, 0.4600f, 0.5883f, 0.7067f, 0.8817f },
  { 0.0000f, 0.0752f, 0.1699f, 0.2630f, 0.3219f, 0.4150f, 0.4918f, 0.5850f, 0.6601f, 0.7549f, 0.8479f, 0.9069f },
  { 0.0000f, 0.0752f, 0.1699f, 0.2630f, 0.3219f, 0.4150f, 0.4918f, 0.5850f, 0.6601f, 0.7549f, 0.8479f, 0.9069f },
};
static const unsigned char kWeights[6][12] = {
  { 255, 16, 96, 24, 128, 64, 8, 192, 16, 96, 24, 128 },
  { 255, 16, 96, 128, 8, 64, 4, 192, 96, 16, 128, 16 },
  { 255, 4, 96, 4, 4, 140, 4, 192, 4, 96, 4, 4 },
  { 255, 128, 32, 8, 192, 64, 16 },
  { 255, 128, 4, 4, 128, 64, 4, 192, 64, 4, 4, 64 },
  { 255, 4, 128, 64, 4, 128, 4, 192, 4, 64, 128, 4 },
};
static const char* kScaleNames[6] = { "major", "minor", "pentatonic", "pelog", "bhairav", "shri" };
static const char* kModelNames[7] = { "coin", "clusters", "drums", "independent", "divider", "three-states", "markov" };
static const char* kRangeNames[3] = { "narrow", "positive", "full" };

struct Case {
  int model; float t_bias; float jitter; float deja_vu_knob; int deja_vu_on;  // 0 both, 1 t, 2 x
  int length; float spread; float x_bias; float steps; int scale; int range; unsigned seeds[4]; int ticks;
};

// the dead band of the deja vu knob in marbles.cc (Process)
static float DejaVuOfKnob(float deja_vu) {
  if (deja_vu < 0.47f) {
    deja_vu *= 1.06382978723f;
  } else if (deja_vu > 0.53f) {
    deja_vu = 0.5f + (deja_vu - 0.53f) * 1.06382978723f;
  } else {
    deja_vu = 0.5f;
  }
  return deja_vu;
}

struct Event { int channel; long sample; float voltage; float quantized; };

static void Run(const Case& c, bool last) {
  const float sr = 32000.0f;
  float deja_vu = DejaVuOfKnob(c.deja_vu_knob);
  float t_deja_vu = c.deja_vu_on == 2 ? 0.0f : deja_vu;
  float x_deja_vu = c.deja_vu_on == 1 ? 0.0f : deja_vu;

  RandomGenerator generator_t;
  RandomStream stream_t;
  generator_t.Init(c.seeds[0]);
  stream_t.Init(&generator_t);
  static TGenerator t;
  t.Init(&stream_t, sr);
  t.set_model(TGeneratorModel(c.model));
  t.set_range(T_GENERATOR_RANGE_1X);
  t.set_rate(0.0f);   // 2 Hz: 16000 samples per step
  t.set_bias(c.t_bias);
  t.set_jitter(c.jitter);
  t.set_deja_vu(t_deja_vu);
  t.set_length(c.length);
  t.set_pulse_width_mean(0.5f);
  t.set_pulse_width_std(0.0f);

  static RandomGenerator generator_x[3];
  static RandomStream stream_x[3];
  static RandomSequence sequence[3];
  static OutputChannel channel[3];
  Scale scale;
  scale.base_interval = 1.0f;
  scale.num_degrees = c.scale == 3 ? 7 : 12;
  for (int i = 0; i < scale.num_degrees; ++i) {
    scale.degree[i].voltage = kScales[c.scale][i];
    scale.degree[i].weight = kWeights[c.scale][i];
  }
  for (int i = 0; i < 3; ++i) {
    generator_x[i].Init(c.seeds[i + 1]);
    stream_x[i].Init(&generator_x[i]);
    sequence[i].Init(&stream_x[i]);
    channel[i].Init();
    channel[i].LoadScale(0, scale);
    channel[i].set_scale_index(0);
    // XYGenerator::Process, control mode identical (amount 1), not register mode
    channel[i].set_spread(0.5f + (c.spread - 0.5f) * 1.0f);
    channel[i].set_bias(0.5f + (c.x_bias - 0.5f) * 1.0f);
    channel[i].set_steps(0.5f + (c.steps - 0.5f) * 1.0f);
    channel[i].set_register_mode(false);
    channel[i].set_scale_offset(c.range == 0 ? ScaleOffset(2.0f, 0.0f) : c.range == 1 ? ScaleOffset(5.0f, 0.0f) : ScaleOffset(10.0f, -5.0f));
    sequence[i].Record();
    sequence[i].set_length(c.length);
    sequence[i].set_deja_vu(x_deja_vu);
    sequence[i].Reset();
  }

  std::vector<long> crossings;   // the sample where each step starts (step -1 at sample 0)
  crossings.push_back(0);
  std::vector<Event> events;
  float previous_master = 0.0f;
  for (long n = 0; (long)crossings.size() <= c.ticks + 2; ++n) {
    float external = 0.0f, master = 0.0f, slave[2] = { 0.0f, 0.0f };
    Ramps ramps;
    ramps.external = &external;
    ramps.master = &master;
    ramps.slave[0] = &slave[0];
    ramps.slave[1] = &slave[1];
    bool gate[2];
    stmlib::GateFlags clock = 0;
    bool reset = n == 0;
    t.Process(false, &reset, &clock, ramps, gate, 1);
    if (n > 0 && master < previous_master) crossings.push_back(n);
    previous_master = master;
    const float* phase[3] = { &slave[0], &master, &slave[1] };
    for (int i = 0; i < 3; ++i) {
      bool wraps = *phase[i] < channel[i].previous_phase_;
      float output;
      channel[i].Process(&sequence[i], phase[i], &output, 1, 1);
      if (wraps) events.push_back({ i, n, channel[i].voltage_, channel[i].quantized_voltage_ });
    }
  }

  printf("    {\n      \"model\": \"%s\", \"tBias\": %.9g, \"jitter\": %.9g, \"dejaVu\": %.9g, \"dejaVuOn\": \"%s\", \"length\": %d,\n",
      kModelNames[c.model], c.t_bias, c.jitter, c.deja_vu_knob, c.deja_vu_on == 0 ? "both" : c.deja_vu_on == 1 ? "t" : "x", c.length);
  printf("      \"spread\": %.9g, \"xBias\": %.9g, \"steps\": %.9g, \"scale\": \"%s\", \"range\": \"%s\", \"seeds\": [%u, %u, %u, %u], \"ticks\": %d,\n",
      c.spread, c.x_bias, c.steps, kScaleNames[c.scale], kRangeNames[c.range], c.seeds[0], c.seeds[1], c.seeds[2], c.seeds[3], c.ticks);
  printf("      \"stepSamples\": [");
  for (int k = 0; k < c.ticks + 1; ++k) printf("%s%ld", k ? ", " : "", crossings[k + 1] - crossings[k]);
  printf("],\n      \"events\": [\n");
  bool first = true;
  for (size_t e = 0; e < events.size(); ++e) {
    const Event& ev = events[e];
    size_t k = 0;
    while (k + 1 < crossings.size() && crossings[k + 1] <= ev.sample) ++k;
    if ((int)k > c.ticks || k + 1 >= crossings.size()) continue;
    double fraction = double(ev.sample - crossings[k]) / double(crossings[k + 1] - crossings[k]);
    printf("%s        [%d, %d, %.6f, %.9g, %.9g]", first ? "" : ",\n", ev.channel, (int)k - 1, fraction, ev.voltage, ev.quantized);
    first = false;
  }
  printf("\n      ]\n    }%s\n", last ? "" : ",");
}

int main() {
  const Case cases[] = {
    // model, t-bias, jitter, deja vu, on, length, spread, x-bias, steps, scale, range, seeds, ticks
    { 0, 0.5f, 0.0f, 0.0f, 0, 8, 0.5f, 0.5f, 0.75f, 0, 0, { 1, 2, 3, 4 }, 40 },
    { 0, 0.3f, 0.4f, 0.4f, 0, 8, 0.35f, 0.4f, 0.8f, 2, 0, { 11, 12, 13, 14 }, 40 },
    { 0, 0.7f, 0.0f, 0.5f, 0, 5, 0.6f, 0.6f, 0.6f, 1, 1, { 21, 22, 23, 24 }, 40 },
    { 1, 0.8f, 0.0f, 0.0f, 0, 8, 0.1f, 0.2f, 0.95f, 0, 0, { 31, 32, 33, 34 }, 40 },
    { 1, 0.2f, 0.25f, 0.5f, 1, 4, 0.97f, 0.8f, 0.5f, 4, 2, { 41, 42, 43, 44 }, 40 },
    { 2, 0.9f, 0.0f, 0.0f, 0, 8, 0.5f, 0.5f, 0.3f, 3, 0, { 51, 52, 53, 54 }, 40 },
    { 2, 0.3f, 0.0f, 0.7f, 2, 16, 0.45f, 0.55f, 0.85f, 5, 1, { 61, 62, 63, 64 }, 40 },
    { 3, 0.6f, 0.1f, 0.2f, 0, 8, 0.02f, 0.7f, 0.7f, 2, 0, { 71, 72, 73, 74 }, 40 },
    { 4, 0.7f, 0.0f, 0.0f, 0, 8, 0.5f, 0.5f, 0.75f, 0, 0, { 81, 82, 83, 84 }, 40 },
    { 4, 0.15f, 0.3f, 0.9f, 0, 3, 0.5f, 0.3f, 0.65f, 1, 2, { 91, 92, 93, 94 }, 40 },
    { 5, 0.5f, 0.0f, 0.0f, 0, 8, 0.75f, 0.5f, 0.9f, 2, 0, { 101, 102, 103, 104 }, 40 },
    { 6, 0.7f, 0.0f, 0.3f, 0, 8, 0.5f, 0.5f, 0.75f, 0, 0, { 111, 112, 113, 114 }, 40 },
    { 6, 0.2f, 0.6f, 0.8f, 0, 6, 0.3f, 0.65f, 0.55f, 4, 1, { 121, 122, 123, 124 }, 40 },
  };
  const int n = sizeof(cases) / sizeof(cases[0]);
  printf("{\n  \"about\": \"Made by tools/dsp-fixtures/marbles-reference.cc from the original C++ of Mutable Instruments Marbles (MIT); "
      "events: channel, step, fraction of the step, X voltage, quantized voltage.\",\n  \"cases\": [\n");
  for (int i = 0; i < n; ++i) Run(cases[i], i == n - 1);
  printf("  ]\n}\n");
  return 0;
}
