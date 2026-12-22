// Generated from packages/satie-core/src/synth.cpp by scripts/build-unity-package.mts. Do not edit.
// Satie's synthesizer: the C++ engine. The twin of src/engine/synth/vm.ts: the same program, the same
// arithmetic in the same order, so the two give the same samples. Change one, change the other;
// tests/synth.test.ts compares them.
//
// A program comes from outside, so load() checks every count, index and number before anything
// plays. Everything a note needs is made at creation (a pool of notes per layer, their delay
// lines, a wavetable for every pitch the program can play): render() allocates nothing.
// ---- satie/synth.h ----
#ifndef SATIE_SYNTH_H
#define SATIE_SYNTH_H
/*
 * Satie's synthesizer: the engine that plays a synthesizer program.
 *
 * A program is a flat list of numbers that src/engine/synth/program.ts compiles from a patch and
 * its instruments. This engine and src/engine/synth/vm.ts play the same program the same way; tests hold them
 * together sample by sample. A program is untrusted: creation checks every count, index and
 * number and refuses what it cannot play, and rendering never allocates.
 */
#include <stddef.h>
#include <stdint.h>
#ifndef SATIE_API
#if defined(_WIN32) && defined(SATIE_SHARED)
#define SATIE_API __declspec(dllexport)
#elif defined(SATIE_SHARED)
#define SATIE_API __attribute__((visibility("default")))
#else
#define SATIE_API
#endif
#endif
#ifdef __cplusplus
extern "C" {
#endif

typedef struct satie_synth satie_synth;

/* What a host can move while the synthesizer plays. Pitch, brightness and tempo are multipliers, 1 = as written. */
typedef enum satie_synth_control {
  SATIE_SYNTH_PITCH = 0,
  SATIE_SYNTH_BRIGHTNESS = 1,
  SATIE_SYNTH_TEMPO = 2,
  /* 1 raises the quiet output to the loudness Satie evens every take to; 0 (the default) leaves the program's own level. */
  SATIE_SYNTH_EVEN_LOUDNESS = 3,
  /* 0 the whole program, 1 without unison voices, 2 without the reverb as well: what a host sheds when it cannot keep up. */
  SATIE_SYNTH_QUALITY = 4,
  /* SATIE_SYNTH_KNOB + n, n from 0 to 15: one of the sixteen numbers an instrument reads while it plays (the ctl
     word of an expression). They start at 0 and mean what the instrument makes of them. The value is taken as it
     is: a host that wants a knob to glide moves it in small steps. */
  SATIE_SYNTH_KNOB = 16
} satie_synth_control;

/* The program version this engine plays. */
SATIE_API uint32_t satie_synth_program_version(void);
/* NULL when the program is not one this engine can play. channels is 1 or 2. */
SATIE_API satie_synth *satie_synth_create(const double *program, size_t count, double sample_rate, uint32_t channels);
SATIE_API void satie_synth_destroy(satie_synth *synth);
/* Back to the first sample, with the controls as they are. Allocates nothing. Not while another thread renders. */
SATIE_API void satie_synth_reset(satie_synth *synth);
/* Safe to call from another thread than the one that renders. */
SATIE_API void satie_synth_set(satie_synth *synth, uint32_t control, double value);
/* The next frames, between -1 and 1. right may be NULL (and is ignored) when the synthesizer has one channel. */
SATIE_API void satie_synth_render(satie_synth *synth, float *left, float *right, uint32_t frames);

#ifdef __cplusplus
}
#endif
#endif

// ---- end of satie/synth.h ----
#include <atomic>
#include <cmath>
#include <cstring>
#include <limits>
#include <memory>
#include <new>
#include <vector>

namespace {
constexpr double kTau = 6.283185307179586;
constexpr int kTable = 2048;
constexpr int kBlock = 32;
constexpr int kMaxNotes = 16;
constexpr int kMaxHarmonics = 64;
constexpr int kStack = 16;
constexpr double kMagic = 23123.0;
constexpr uint32_t kVersion = 1;
// A program that uses what was added on 2026-11-29 (vm.ts: SYNTH_PROGRAM_EXTENDED).
constexpr uint32_t kExtended = 2;
constexpr double kStringLowHz = 20.0;
constexpr double kTargetRms = 0.0708;
constexpr double kStartRms = 0.0178;
constexpr double kMaxMakeup = 15.85;
constexpr double kReverbSeconds[8] = {2473.0 / 44100, 2767.0 / 44100, 3217.0 / 44100, 3557.0 / 44100,
                                      3907.0 / 44100, 4127.0 / 44100, 2143.0 / 44100, 1933.0 / 44100};
// What a program may ask for. A program past these is refused, not truncated.
constexpr size_t kMaxProgram = 1u << 20;
constexpr int kMaxLayers = 16;
constexpr int kMaxNodes = 64;
constexpr int kMaxEvents = 1024;
constexpr int kMaxExpr = 64;
constexpr int kMaxMix = 32;
constexpr double kMaxDelayMs = 500.0;

enum Op { kOsc = 1, kNoise = 2, kMix = 3, kDelay = 4, kReson = 5, kLfo = 6, kEnvNode = 7, kFilter = 8, kShape = 9, kString = 10 };
enum Token { kPush = 0, kHz = 1, kEnv = 2, kAge = 3, kVel = 4, kRand = 5, kNode = 6, kCtl = 7, kAdd = 10, kSub = 11, kMul = 12, kDiv = 13, kPow = 14, kSin = 15 };

struct SineTable {
  double v[kTable + 1];
  SineTable() { for (int i = 0; i <= kTable; ++i) v[i] = std::sin(kTau * i / kTable); }
};
const SineTable &sine() { static const SineTable t; return t; }

struct NodeDef {
  int op = 0, unison = 0, shape = 0, fm = -1, pm = -1, input = -1;
  double maxMs = 0, curve = 1;
  size_t e0 = 0, e1 = 0, e2 = 0, e3 = 0;
  std::vector<int> mixNodes;
  std::vector<size_t> mixGains;
  std::vector<double> harmonics;
};

struct NodeState {
  double phase = 0, amp = -1, y1 = 0, y2 = 0;
  const double *table = nullptr;
  std::vector<double> line;
  size_t at = 0;
};

struct Note {
  double midi = 0, age = 0, gate = 0, gain = 0, rand = 0;
  double l[4] = {0, 0, 0, 0}, r[4] = {0, 0, 0, 0};
  std::vector<NodeState> states;
};

struct WaveTable { int shape; long key; std::vector<double> v; };

struct Layer {
  double level = 0, attack = 0, decay = 0, sustain = 0, release = 0, cutoff = 0, feedback = 0;
  double pitchPeriod = 1, pitchDepth = 0, cutPeriod = 1, cutDepth = 0, levelPeriod = 1, levelDepth = 0;
  int unison = 1;
  std::vector<double> holds, events, next, outs;
  std::vector<NodeDef> nodes;
  std::vector<Note> pool;
  // The sounding notes in the order they began, as indices into the pool.
  int order[kMaxNotes];
  int count = 0;
  bool begun = false;
  double cursor = 0;
  std::vector<WaveTable> tables;
};

// The attractor's steps. It is chaotic: a last digit that differs is a different orbit a few seconds on, so this
// must round exactly as the TypeScript engine does. A compiler that fuses a multiply and an add into one
// operation rounds once where TypeScript rounds twice; here it may not.
#if defined(__GNUC__) && !defined(__clang__)
__attribute__((optimize("fp-contract=off")))
#endif
void lorenzSteps(double &x, double &y, double &z, double hh, int steps) {
#if defined(__clang__)
#pragma clang fp contract(off)
#endif
  for (int n = 0; n < steps; ++n) {
    const double dx = 10 * (y - x), dy = x * (28 - z) - y, dz = x * y - (8.0 / 3) * z;
    x += dx * hh; y += dy * hh; z += dz * hh;
  }
}

long pitchKey(double midi) { return static_cast<long>(std::floor(midi * 2.0 + 0.5)); }
double midiHz(double midi) { return 440.0 * std::pow(2.0, (midi - 69.0) / 12.0); }
} // namespace

struct satie_synth {
  std::vector<double> p;
  double sr = 0;
  int channels = 2;
  std::vector<Layer> layers;
  uint32_t rng = 1;
  bool extended = false;
  double curVel = 1, curRand = 0;
  double mix = 0, feedback = 0, damp = 0, dcPole = 0, follow = 0;
  std::vector<double> lines[8];
  size_t linePos[8] = {0, 0, 0, 0, 0, 0, 0, 0};
  double lineLp[8] = {0, 0, 0, 0, 0, 0, 0, 0};
  double dc[4] = {0, 0, 0, 0};
  double smooth[3] = {1, 1, 1};
  double power = kStartRms * kStartRms, makeup = kTargetRms / kStartRms, makeupTarget = kTargetRms / kStartRms;
  std::vector<std::vector<double>> bufs;
  double sumL[kBlock], sumR[kBlock], busL[kBlock], busR[kBlock], pendL[kBlock], pendR[kBlock];
  int pendAt = kBlock;
  std::atomic<double> pitch{1.0}, brightness{1.0}, tempo{1.0};
  std::atomic<int> evenLoudness{0}, quality{0};
  // Sixteen numbers the host may move while the program plays; an expression reads one with the ctl token.
  std::atomic<double> knobs[16] = {};

  double random() {
    rng += 0x6d2b79f5u;
    uint32_t t = rng;
    t = (t ^ (t >> 15)) * (t | 1u);
    t ^= t + (t ^ (t >> 7)) * (t | 61u);
    return static_cast<double>(t ^ (t >> 14)) / 4294967296.0;
  }

  double evaluate(size_t at, double hz, double env, double age) const {
    double s[kStack];
    int sp = 0;
    const size_t end = at + 1 + static_cast<size_t>(p[at]);
    for (size_t i = at + 1; i < end; ++i) {
      const int t = static_cast<int>(p[i]);
      if (t == kPush) s[sp++] = p[++i];
      else if (t == kHz) s[sp++] = hz;
      else if (t == kEnv) s[sp++] = env;
      else if (t == kAge) s[sp++] = age;
      else if (t == kVel) s[sp++] = curVel;
      else if (t == kRand) s[sp++] = curRand;
      else if (t == kNode) s[sp++] = bufs[static_cast<size_t>(p[++i])][0];
      else if (t == kCtl) s[sp++] = knobs[static_cast<size_t>(p[++i])].load(std::memory_order_relaxed);
      else if (t == kSin) s[sp - 1] = std::sin(kTau * s[sp - 1]);
      else {
        const double b = s[--sp], a = s[sp - 1];
        s[sp - 1] = t == kAdd ? a + b : t == kSub ? a - b : t == kMul ? a * b : t == kDiv ? a / b : std::pow(a, b);
      }
    }
    return s[0];
  }

  static double envelope(const Layer &d, double t, double gate) {
    const double at = t < gate ? t : gate;
    double env = at < d.attack ? at / d.attack : at < d.attack + d.decay ? 1 - (1 - d.sustain) * (at - d.attack) / d.decay : d.sustain;
    if (t > gate) { const double r = 1 - (t - gate) / d.release; env *= r > 0 ? r : 0; }
    return env;
  }

  void spawn(Layer &layer, double midi, double gate, double gain) {
    if (layer.count >= kMaxNotes) return;
    // A free slot: one the order does not name.
    bool used[kMaxNotes] = {false};
    for (int i = 0; i < layer.count; ++i) used[layer.order[i]] = true;
    int slot = 0;
    while (used[slot]) ++slot;
    Note &note = layer.pool[static_cast<size_t>(slot)];
    note.midi = midi; note.age = 0; note.gate = gate; note.gain = gain;
    for (int i = 0; i < 4; ++i) { note.l[i] = 0; note.r[i] = 0; }
    const long key = pitchKey(midi);
    for (size_t k = 0; k < layer.nodes.size(); ++k) {
      const NodeDef &node = layer.nodes[k];
      NodeState &st = note.states[k];
      st.phase = 0; st.amp = -1; st.y1 = 0; st.y2 = 0; st.at = 0; st.table = nullptr;
      if (node.op == kOsc) {
        st.table = sine().v;
        if (node.shape != 0) for (const WaveTable &w : layer.tables) if (w.shape == node.shape && w.key == key) { st.table = w.v.data(); break; }
      } else if (node.op == kDelay || node.op == kString) std::memset(st.line.data(), 0, st.line.size() * sizeof(double));
      else if (node.op == kLfo && node.shape == 4) { st.y1 = 1 + random(); st.y2 = 1 + random(); st.amp = 20 + random() * 5; st.phase = st.y1 / 20; }
      else if (node.op == kLfo && node.shape >= 2) { st.y1 = random() * 2 - 1; st.y2 = random() * 2 - 1; }
    }
    note.rand = extended ? random() : 0;
    layer.order[layer.count++] = slot;
  }

  void block() {
    const double dt = kBlock / sr;
    const bool stereo = channels == 2;
    const double want[3] = {pitch.load(std::memory_order_relaxed), brightness.load(std::memory_order_relaxed), tempo.load(std::memory_order_relaxed)};
    const double glide = 1 - std::exp(-dt / 0.035);
    for (int c = 0; c < 3; ++c) smooth[c] += glide * ((want[c] > 0.01 ? want[c] : 0.01) - smooth[c]);
    const double pitchNow = smooth[0], brightNow = smooth[1], tempoNow = smooth[2];
    const int q = quality.load(std::memory_order_relaxed);
    for (int i = 0; i < kBlock; ++i) { busL[i] = 0; busR[i] = 0; }

    for (Layer &layer : layers) {
      if (!layer.begun) {
        layer.begun = true;
        for (size_t h = 0; h < layer.holds.size(); h += 2) spawn(layer, layer.holds[h], std::numeric_limits<double>::infinity(), layer.holds[h + 1]);
      }
      for (size_t e = 0, n = 0; e < layer.events.size(); e += 5, ++n) {
        if (layer.cursor >= layer.next[n]) { spawn(layer, layer.events[e], layer.events[e + 2] / tempoNow, layer.events[e + 4]); layer.next[n] += layer.events[e + 3]; }
      }
      layer.cursor += tempoNow * dt;
      const bool thin = q >= 1 && layer.unison > 1;

      for (int n = layer.count - 1; n >= 0; --n) {
        Note &note = layer.pool[static_cast<size_t>(layer.order[n])];
        if (note.age > note.gate + layer.release) {
          for (int m = n; m + 1 < layer.count; ++m) layer.order[m] = layer.order[m + 1];
          --layer.count;
          continue;
        }
        const double t = note.age;
        const double e0 = envelope(layer, t, note.gate), e1 = envelope(layer, t + dt, note.gate);
        const double hz = midiHz(note.midi) * pitchNow * (layer.pitchDepth != 0 ? std::pow(2.0, layer.pitchDepth * std::sin(kTau * t / layer.pitchPeriod) / 1200.0) : 1.0);
        double cutoff = layer.cutoff * brightNow * (layer.cutDepth != 0 ? std::pow(2.0, layer.cutDepth * std::sin(kTau * t / layer.cutPeriod)) : 1.0);
        cutoff = cutoff < 30 ? 30 : cutoff > sr * 0.44 ? sr * 0.44 : cutoff;
        const double level = layer.level * (layer.levelDepth != 0 ? 1 - layer.levelDepth / 2 + (layer.levelDepth / 2) * std::sin(kTau * t / layer.levelPeriod) : 1.0);

        curVel = note.gain; curRand = note.rand;
        for (size_t k = 0; k < layer.nodes.size(); ++k) {
          const NodeDef &node = layer.nodes[k];
          NodeState &st = note.states[k];
          double *out = bufs[k].data();
          if (thin && node.unison > 0) { for (int i = 0; i < kBlock; ++i) out[i] = 0; continue; }
          if (node.op == kOsc) {
            const double f = evaluate(node.e0, hz, e0, t);
            double fade = (sr * 0.48 - f) / (sr * 0.03);
            fade = fade < 0 ? 0 : fade > 1 ? 1 : fade;
            const double amp = evaluate(node.e1, hz, e0, t) * fade * (thin ? layer.unison : 1);
            const double *table = st.table, inc = f / sr;
            const double *fm = node.fm >= 0 ? bufs[static_cast<size_t>(node.fm)].data() : nullptr;
            const double *pm = node.pm >= 0 ? bufs[static_cast<size_t>(node.pm)].data() : nullptr;
            double a = st.amp < 0 ? amp : st.amp, phase = st.phase;
            const double da = (amp - a) / kBlock;
            for (int i = 0; i < kBlock; ++i) {
              double ph = phase;
              if (pm) { ph += pm[i] / kTau; ph -= std::floor(ph); }
              const double x = ph * kTable;
              const int j = static_cast<int>(x);
              a += da;
              out[i] = (table[j] + (table[j + 1] - table[j]) * (x - j)) * a;
              phase += fm ? (f + fm[i]) / sr : inc;
              phase -= std::floor(phase);
            }
            st.phase = phase; st.amp = amp;
          } else if (node.op == kNoise) {
            const double from = evaluate(node.e0, hz, e0, t), to = evaluate(node.e0, hz, e1, t + dt);
            const double ratio = from > 0 && to > 0 ? std::pow(to / from, 1.0 / kBlock) : 1.0;
            double a = from;
            for (int i = 0; i < kBlock; ++i) { out[i] = (random() * 2 - 1) * a; a *= ratio; }
          } else if (node.op == kMix) {
            for (int i = 0; i < kBlock; ++i) out[i] = 0;
            for (size_t m = 0; m < node.mixNodes.size(); ++m) {
              const double *src = bufs[static_cast<size_t>(node.mixNodes[m])].data();
              const double g = evaluate(node.mixGains[m], hz, e0, t);
              for (int i = 0; i < kBlock; ++i) out[i] += src[i] * g;
            }
          } else if (node.op == kDelay) {
            double *line = st.line.data();
            const size_t size = st.line.size();
            const double *src = bufs[static_cast<size_t>(node.input)].data();
            double back = evaluate(node.e0, hz, e0, t) * sr / 1000;
            const double most = static_cast<double>(size) - 2;
            // A value that is not a number (a division by nothing in an expression) reads the present.
            back = !(back > 0) ? 0 : back > most ? most : back;
            size_t at = st.at;
            for (int i = 0; i < kBlock; ++i) {
              line[at] = src[i];
              double r = static_cast<double>(at) - back;
              if (r < 0) r += static_cast<double>(size);
              const size_t j = static_cast<size_t>(r), j1 = j + 1 == size ? 0 : j + 1;
              out[i] = line[j] + (line[j1] - line[j]) * (r - static_cast<double>(j));
              at = at + 1 == size ? 0 : at + 1;
            }
            st.at = at;
          } else if (node.op == kLfo) {
            double rate = evaluate(node.e0, hz, e0, t);
            rate = !(rate > 0) ? 0 : rate > 1000 ? 1000 : rate;
            const double inc = rate / sr;
            const int shape = node.shape;
            const double *sn = sine().v;
            if (shape == 4) {
              const double span = (rate > 50 ? 50 : rate) * dt * 0.75;
              const double count = std::ceil(span / 0.005);
              const int steps = count < 1 ? 1 : static_cast<int>(count);
              const double hh = span / steps;
              double x = st.y1, y = st.y2, z = st.amp;
              lorenzSteps(x, y, z, hh, steps);
              const double was = st.phase, now = x / 20, slope = (now - was) / kBlock;
              for (int i = 0; i < kBlock; ++i) out[i] = was + slope * i;
              st.y1 = x; st.y2 = y; st.amp = z; st.phase = now;
              continue;
            }
            double phase = st.phase, from = st.y1, to = st.y2;
            for (int i = 0; i < kBlock; ++i) {
              if (shape == 0) { const double x = phase * kTable; const int j = static_cast<int>(x); out[i] = sn[j] + (sn[j + 1] - sn[j]) * (x - j); }
              else if (shape == 1) out[i] = phase < 0.5 ? 4 * phase - 1 : 3 - 4 * phase;
              else if (shape == 2) out[i] = from;
              else out[i] = from + (to - from) * phase;
              phase += inc;
              if (phase >= 1) { phase -= 1; if (shape >= 2) { from = to; to = random() * 2 - 1; } }
            }
            st.phase = phase; st.y1 = from; st.y2 = to;
          } else if (node.op == kEnvNode) {
            double a = evaluate(node.e0, hz, e0, t), d = evaluate(node.e1, hz, e0, t), sv = evaluate(node.e2, hz, e0, t), r = evaluate(node.e3, hz, e0, t);
            a = !(a > 0.0005) ? 0.0005 : a; d = !(d > 0.0005) ? 0.0005 : d; r = !(r > 0.0005) ? 0.0005 : r;
            sv = !(sv > 0) ? 0 : sv > 1 ? 1 : sv;
            double v0 = 0, v1 = 0;
            for (int w = 0; w < 2; ++w) {
              const double tt = w == 0 ? t : t + dt, at = tt < note.gate ? tt : note.gate;
              double v = at < a ? at / a : at < a + d ? 1 - (1 - sv) * (at - a) / d : sv;
              if (tt > note.gate) { const double rr = 1 - (tt - note.gate) / r; v *= rr > 0 ? rr : 0; }
              if (node.curve != 1) v = std::pow(v, node.curve);
              if (w == 0) v0 = v; else v1 = v;
            }
            const double dv = (v1 - v0) / kBlock;
            for (int i = 0; i < kBlock; ++i) out[i] = v0 + dv * i;
          } else if (node.op == kFilter) {
            const double *src = bufs[static_cast<size_t>(node.input)].data();
            double f = evaluate(node.e0, hz, e0, t), qv = evaluate(node.e1, hz, e0, t), drive = evaluate(node.e2, hz, e0, t);
            f = !(f > 10) ? 10 : f > sr * 0.45 ? sr * 0.45 : f;
            qv = !(qv > 0.3) ? 0.3 : qv > 50 ? 50 : qv;
            drive = !(drive > 0) ? 0 : drive > 20 ? 20 : drive;
            const double g = std::tan(3.141592653589793 * f / sr), kk = 1 / qv, a1 = 1 / (1 + g * (g + kk)), a2 = g * a1, a3 = g * a2, push = 1 + drive;
            const int mode = node.shape;
            double c1 = st.y1, c2 = st.y2;
            for (int i = 0; i < kBlock; ++i) {
              const double x = drive > 0 ? std::tanh(src[i] * push) : src[i];
              const double v3 = x - c2, v1 = a1 * c1 + a2 * v3, v2 = c2 + a2 * c1 + a3 * v3;
              c1 = 2 * v1 - c1; c2 = 2 * v2 - c2;
              out[i] = mode == 0 ? v2 : mode == 1 ? v1 : x - kk * v1 - v2;
            }
            st.y1 = c1; st.y2 = c2;
          } else if (node.op == kShape) {
            const double *src = bufs[static_cast<size_t>(node.input)].data();
            const int kind = node.shape;
            double drive = evaluate(node.e0, hz, e0, t);
            drive = !(drive > 0) ? 0 : drive > 100 ? 100 : drive;
            for (int i = 0; i < kBlock; ++i) {
              const double x = src[i] * drive;
              out[i] = kind == 0 ? std::tanh(x) : kind == 1 ? std::sin(x * 3.141592653589793 / 2) : x > 1 ? 1 : x < -1 ? -1 : x;
            }
          } else if (node.op == kString) {
            double *line = st.line.data();
            const size_t size = st.line.size();
            const double *src = bufs[static_cast<size_t>(node.input)].data();
            double f = evaluate(node.e0, hz, e0, t), decay = evaluate(node.e1, hz, e0, t), damp = evaluate(node.e2, hz, e0, t);
            f = !(f > kStringLowHz) ? kStringLowHz : f > sr * 0.25 ? sr * 0.25 : f;
            decay = !(decay > 0.01) ? 0.01 : decay;
            damp = !(damp > 0) ? 0 : damp > 0.95 ? 0.95 : damp;
            const double c = damp * 0.9, fb = std::pow(0.001, 1 / (f * decay));
            double back = sr / f - c / (1 - c);
            const double most = static_cast<double>(size) - 2;
            back = back < 2 ? 2 : back > most ? most : back;
            size_t at = st.at;
            double y1 = st.y1;
            for (int i = 0; i < kBlock; ++i) {
              double r = static_cast<double>(at) - back;
              if (r < 0) r += static_cast<double>(size);
              const size_t j = static_cast<size_t>(r), j1 = j + 1 == size ? 0 : j + 1;
              const double read = line[j] + (line[j1] - line[j]) * (r - static_cast<double>(j));
              y1 = read * (1 - c) + y1 * c;
              line[at] = src[i] + fb * y1;
              out[i] = read;
              at = at + 1 == size ? 0 : at + 1;
            }
            st.at = at; st.y1 = y1;
          } else {
            const double *src = bufs[static_cast<size_t>(node.input)].data();
            double f = evaluate(node.e0, hz, e0, t);
            f = !(f > 10) ? 10 : f > sr * 0.45 ? sr * 0.45 : f;
            const double qv = evaluate(node.e1, hz, e0, t), g = evaluate(node.e2, hz, e0, t);
            const double alpha = sr / (kTau * f), beta = alpha * alpha, d = 0.5 * alpha;
            const double b0 = 1 / (beta + d / qv), b1 = b0 * (1 - 2 * beta), b2 = b0 * (beta - d / qv), drive = d * b0;
            double y1 = st.y1, y2 = st.y2;
            for (int i = 0; i < kBlock; ++i) { const double v = drive * src[i] - b1 * y1 - b2 * y2; y2 = y1; y1 = v; out[i] = v * g; }
            st.y1 = y1; st.y2 = y2;
          }
        }

        for (int i = 0; i < kBlock; ++i) { sumL[i] = 0; sumR[i] = 0; }
        for (size_t o = 0; o < layer.outs.size(); o += 3) {
          const double *src = bufs[static_cast<size_t>(layer.outs[o])].data();
          const double gl = layer.outs[o + 1], gr = layer.outs[o + 2];
          if (stereo) for (int i = 0; i < kBlock; ++i) { sumL[i] += src[i] * gl; sumR[i] += src[i] * gr; }
          else { const double g = (gl + gr) / 2; for (int i = 0; i < kBlock; ++i) sumL[i] += src[i] * g; }
        }
        const double g = 1 - std::exp(-kTau * cutoff / sr), k = layer.feedback, scale = level * note.gain, de = (e1 - e0) / kBlock;
        for (int ch = 0; ch < (stereo ? 2 : 1); ++ch) {
          double *s = ch == 0 ? note.l : note.r;
          const double *in = ch == 0 ? sumL : sumR;
          double *bus = ch == 0 ? busL : busR;
          double e = e0, s0 = s[0], s1 = s[1], s2 = s[2], s3 = s[3];
          for (int i = 0; i < kBlock; ++i) {
            const double x = in[i] - k * s3;
            s0 += g * (x - s0); s1 += g * (s0 - s1); s2 += g * (s1 - s2); s3 += g * (s2 - s3);
            e += de;
            bus[i] += s3 * e * scale;
          }
          s[0] = s0; s[1] = s1; s[2] = s2; s[3] = s3;
        }
        note.age += dt;
      }
    }

    const bool wetOn = q < 2 && mix > 0;
    const double dry = 1 - mix;
    for (int i = 0; i < kBlock; ++i) {
      const double yl = busL[i] - dc[0] + dcPole * dc[1];
      dc[0] = busL[i]; dc[1] = yl;
      double yr = yl;
      if (stereo) { yr = busR[i] - dc[2] + dcPole * dc[3]; dc[2] = busR[i]; dc[3] = yr; }
      double wl = 0, wr = 0;
      if (wetOn) {
        double junction = 0;
        for (int j = 0; j < 8; ++j) junction += lineLp[j];
        junction *= 0.25;
        for (int j = 0; j < 8; ++j) {
          std::vector<double> &line = lines[j];
          const size_t at = linePos[j];
          const double read = line[at] * feedback;
          line[at] = (j % 2 == 0 ? yl : yr) + junction - lineLp[j];
          lineLp[j] = read * (1 - damp) + lineLp[j] * damp;
          if (j % 2 == 0) wl += lineLp[j]; else wr += lineLp[j];
          linePos[j] = at + 1 == line.size() ? 0 : at + 1;
        }
        if (stereo) { wl *= 0.35; wr *= 0.35; } else { wl = (wl + wr) * 0.175; }
      }
      pendL[i] = std::tanh(yl * dry + wl * mix);
      if (stereo) pendR[i] = std::tanh(yr * dry + wr * mix);
    }

    if (!evenLoudness.load(std::memory_order_relaxed)) return;
    double square = 0;
    for (int i = 0; i < kBlock; ++i) square += stereo ? (pendL[i] * pendL[i] + pendR[i] * pendR[i]) / 2 : pendL[i] * pendL[i];
    square /= kBlock;
    if (square > 1e-8) {
      power += follow * (square - power);
      const double wanted = kTargetRms / std::sqrt(power);
      makeupTarget += follow * ((wanted < kMaxMakeup ? wanted : kMaxMakeup) - makeupTarget);
    }
    const double dg = (makeupTarget - makeup) / kBlock;
    for (int i = 0; i < kBlock; ++i) {
      makeup += dg;
      const double l = pendL[i] * makeup;
      pendL[i] = l > 0.98 ? 0.98 : l < -0.98 ? -0.98 : l;
      if (stereo) { const double r = pendR[i] * makeup; pendR[i] = r > 0.98 ? 0.98 : r < -0.98 ? -0.98 : r; }
    }
  }
};

namespace {
// Reads a program with every access checked. `ok` goes false at the first thing that cannot be played.
struct Reader {
  const std::vector<double> &p;
  size_t at = 8;
  bool ok = true;
  explicit Reader(const std::vector<double> &program) : p(program) {}
  double num() {
    if (!ok || at >= p.size() || !std::isfinite(p[at])) { ok = false; return 0; }
    return p[at++];
  }
  // A whole number in [lo, hi].
  int count(int lo, int hi) {
    const double v = num();
    if (!ok || v < lo || v > hi || v != std::floor(v)) { ok = false; return lo; }
    return static_cast<int>(v);
  }
  // An expression: its length, then tokens that never underflow or overflow the stack and leave one value.
  // `earlier` is how many nodes come before the one this expression belongs to: the ones it may read.
  bool extended = false;
  int earlier = 0;
  size_t expr() {
    const size_t start = at;
    const int len = count(1, kMaxExpr);
    int depth = 0;
    for (int i = 0; ok && i < len; ++i) {
      const int t = count(0, 15);
      if (t == kPush) { num(); ++i; ++depth; }
      else if (t == kHz || t == kEnv || t == kAge) ++depth;
      else if (t == kVel || t == kRand) { if (!extended) ok = false; ++depth; }
      else if (t == kNode) { if (!extended) ok = false; count(0, earlier - 1); ++i; ++depth; }
      else if (t == kCtl) { if (!extended) ok = false; count(0, 15); ++i; ++depth; }
      else if (t == kSin) { if (depth < 1) ok = false; }
      else if (t >= kAdd && t <= kPow) { if (depth < 2) ok = false; --depth; }
      else ok = false;
      if (depth > kStack) ok = false;
      if (i >= len) ok = false;
    }
    if (depth != 1) ok = false;
    return start;
  }
};

void fillShape(std::vector<double> &t, int shape, const std::vector<double> &harmonics, double hz, double sr) {
  t.assign(kTable + 1, 0.0);
  const double *s = sine().v;
  if (shape == 4) {
    for (size_t h = 0; h + 1 < harmonics.size(); h += 2) {
      if (harmonics[h] * hz > 0.45 * sr) continue;
      const long k = static_cast<long>(harmonics[h]);
      for (int i = 0; i <= kTable; ++i) t[static_cast<size_t>(i)] += harmonics[h + 1] * s[(i * k) % kTable];
    }
    return;
  }
  const double ratio = std::floor(0.4 * sr / (hz > 1 ? hz : 1));
  const int top = ratio < 1 ? 1 : ratio > kMaxHarmonics ? kMaxHarmonics : static_cast<int>(ratio);
  for (int k = 1; k <= top; ++k) {
    double amp = 0;
    if (shape == 1) amp = (2 / 3.141592653589793) / k;
    else if (k % 2 == 1) amp = shape == 2 ? (4 / 3.141592653589793) / k : (8 / (3.141592653589793 * 3.141592653589793)) * (((k - 1) / 2) % 2 == 1 ? -1 : 1) / (static_cast<double>(k) * k);
    if (amp == 0) continue;
    for (int i = 0; i <= kTable; ++i) t[static_cast<size_t>(i)] += amp * s[(i * k) % kTable];
  }
}

bool load(satie_synth &s) {
  const std::vector<double> &p = s.p;
  if (p.size() < 8 || p[0] != kMagic || (p[1] != kVersion && p[1] != kExtended)) return false;
  s.extended = p[1] == kExtended;
  for (int i = 2; i < 8; ++i) if (!std::isfinite(p[static_cast<size_t>(i)])) return false;
  if (p[2] < 0 || p[2] > 4294967295.0 || p[4] < 0 || p[4] >= 1 || p[5] <= 0 || p[6] < 0 || p[6] > 1) return false;
  if (p[7] < 0 || p[7] > kMaxLayers || p[7] != std::floor(p[7])) return false;
  s.rng = static_cast<uint32_t>(p[2]);
  if (s.rng == 0) s.rng = 1;
  s.feedback = p[4];
  s.mix = p[6];
  Reader r(p);
  r.extended = s.extended;
  size_t most = 0;
  const int layerCount = static_cast<int>(p[7]);
  s.layers.resize(static_cast<size_t>(layerCount));
  for (Layer &layer : s.layers) {
    layer.level = r.num(); layer.attack = r.num(); layer.decay = r.num(); layer.sustain = r.num(); layer.release = r.num();
    layer.cutoff = r.num(); layer.feedback = r.num();
    layer.pitchPeriod = r.num(); layer.pitchDepth = r.num(); layer.cutPeriod = r.num(); layer.cutDepth = r.num();
    layer.levelPeriod = r.num(); layer.levelDepth = r.num();
    layer.unison = r.count(1, 16);
    // Times that would divide by nothing, and a filter that would run away, are refused.
    if (!r.ok || layer.attack <= 0 || layer.decay <= 0 || layer.release <= 0 || layer.cutoff <= 0 || layer.feedback < 0 || layer.feedback >= 3.9
        || layer.pitchPeriod <= 0 || layer.cutPeriod <= 0 || layer.levelPeriod <= 0) return false;
    for (int n = r.count(0, kMaxNotes); r.ok && n > 0; --n) { layer.holds.push_back(r.num()); layer.holds.push_back(r.num()); }
    for (int n = r.count(0, s.extended ? kMaxEvents : 256); r.ok && n > 0; --n) {
      double e[5];
      for (double &v : e) v = r.num();
      // An event that returns after no time at all would start notes without end.
      if (!r.ok || e[3] <= 0.001 || e[1] < 0 || e[2] <= 0) return false;
      layer.events.insert(layer.events.end(), e, e + 5);
      layer.next.push_back(e[1]);
    }
    const int nodeCount = r.count(1, kMaxNodes);
    for (int i = 0; r.ok && i < nodeCount; ++i) {
      NodeDef node;
      node.op = r.count(kOsc, s.extended ? kString : kReson);
      r.earlier = i;
      node.unison = r.count(0, 15);
      if (node.op == kOsc) {
        node.shape = r.count(0, 4);
        node.fm = r.count(-1, i - 1);
        node.pm = r.count(-1, i - 1);
        if (node.shape == 4) for (int h = r.count(1, kMaxHarmonics); r.ok && h > 0; --h) {
          const int harmonic = r.count(1, 128);
          node.harmonics.push_back(harmonic);
          node.harmonics.push_back(r.num());
        }
        node.e0 = r.expr(); node.e1 = r.expr();
      } else if (node.op == kNoise) node.e0 = r.expr();
      else if (node.op == kMix) {
        for (int m = r.count(1, kMaxMix); r.ok && m > 0; --m) { node.mixNodes.push_back(r.count(0, i - 1)); node.mixGains.push_back(r.expr()); }
      } else if (node.op == kDelay) {
        node.input = r.count(0, i - 1);
        node.maxMs = r.num();
        if (!(node.maxMs > 0 && node.maxMs <= kMaxDelayMs)) return false;
        node.e0 = r.expr();
      } else if (node.op == kLfo) {
        node.shape = r.count(0, 4);
        node.e0 = r.expr();
      } else if (node.op == kEnvNode) {
        node.curve = r.num();
        if (!(node.curve >= 0.25 && node.curve <= 8)) return false;
        node.e0 = r.expr(); node.e1 = r.expr(); node.e2 = r.expr(); node.e3 = r.expr();
      } else if (node.op == kFilter) {
        node.input = r.count(0, i - 1);
        node.shape = r.count(0, 2);
        node.e0 = r.expr(); node.e1 = r.expr(); node.e2 = r.expr();
      } else if (node.op == kShape) {
        node.input = r.count(0, i - 1);
        node.shape = r.count(0, 2);
        node.e0 = r.expr();
      } else {
        // A resonator or a string: an input and three expressions.
        node.input = r.count(0, i - 1);
        node.e0 = r.expr(); node.e1 = r.expr(); node.e2 = r.expr();
      }
      layer.nodes.push_back(std::move(node));
    }
    for (int n = r.count(1, kMaxNodes); r.ok && n > 0; --n) { layer.outs.push_back(r.count(0, nodeCount - 1)); layer.outs.push_back(r.num()); layer.outs.push_back(r.num()); }
    if (!r.ok) return false;
    if (layer.nodes.size() > most) most = layer.nodes.size();

    // Everything a note of this layer will need: the pool, the delay lines, a table for every pitch it can play.
    layer.pool.resize(kMaxNotes);
    for (Note &note : layer.pool) {
      note.states.resize(layer.nodes.size());
      for (size_t k = 0; k < layer.nodes.size(); ++k) {
        if (layer.nodes[k].op == kDelay) note.states[k].line.assign(static_cast<size_t>(std::ceil(layer.nodes[k].maxMs * s.sr / 1000)) + 2, 0.0);
        else if (layer.nodes[k].op == kString) note.states[k].line.assign(static_cast<size_t>(std::ceil(s.sr / kStringLowHz)) + 4, 0.0);
      }
    }
    std::vector<double> pitches;
    for (size_t h = 0; h < layer.holds.size(); h += 2) pitches.push_back(layer.holds[h]);
    for (size_t e = 0; e < layer.events.size(); e += 5) pitches.push_back(layer.events[e]);
    for (const NodeDef &node : layer.nodes) {
      if (node.op != kOsc || node.shape == 0) continue;
      for (double midi : pitches) {
        if (!(midi > -200 && midi < 400)) return false;
        const long key = pitchKey(midi);
        bool have = false;
        for (const WaveTable &w : layer.tables) if (w.shape == node.shape && w.key == key) { have = true; break; }
        if (have) continue;
        layer.tables.push_back(WaveTable{node.shape, key, {}});
        fillShape(layer.tables.back().v, node.shape, node.harmonics, midiHz(midi), s.sr);
      }
    }
  }
  if (r.at != p.size()) return false;
  s.bufs.assign(most, std::vector<double>(kBlock, 0.0));
  for (int j = 0; j < 8; ++j) {
    const double n = std::floor(kReverbSeconds[j] * s.sr + 0.5);
    s.lines[j].assign(static_cast<size_t>(n < 8 ? 8 : n), 0.0);
  }
  const double cutoff = p[5] < s.sr * 0.45 ? p[5] : s.sr * 0.45;
  const double d = 2 - std::cos(kTau * cutoff / s.sr);
  s.damp = d - std::sqrt(d * d - 1);
  s.dcPole = std::exp(-kTau * 10 / s.sr);
  s.follow = 1 - std::exp(-(kBlock / s.sr) / 4);
  return true;
}
} // namespace

extern "C" {
uint32_t satie_synth_program_version(void) { return kVersion; }

satie_synth *satie_synth_create(const double *program, size_t count, double sample_rate, uint32_t channels) {
  if (!program || count < 8 || count > kMaxProgram || !(sample_rate >= 4000 && sample_rate <= 384000) || (channels != 1 && channels != 2)) return nullptr;
  std::unique_ptr<satie_synth> s(new (std::nothrow) satie_synth());
  if (!s) return nullptr;
  s->p.assign(program, program + count);
  s->sr = sample_rate;
  s->channels = static_cast<int>(channels);
  return load(*s) ? s.release() : nullptr;
}

void satie_synth_destroy(satie_synth *synth) { delete synth; }

void satie_synth_reset(satie_synth *synth) {
  if (!synth) return;
  satie_synth &s = *synth;
  s.rng = static_cast<uint32_t>(s.p[2]);
  if (s.rng == 0) s.rng = 1;
  for (Layer &layer : s.layers) {
    layer.count = 0;
    layer.begun = false;
    layer.cursor = 0;
    for (size_t e = 0, n = 0; e < layer.events.size(); e += 5, ++n) layer.next[n] = layer.events[e + 1];
  }
  for (int j = 0; j < 8; ++j) {
    std::memset(s.lines[j].data(), 0, s.lines[j].size() * sizeof(double));
    s.linePos[j] = 0;
    s.lineLp[j] = 0;
  }
  for (double &v : s.dc) v = 0;
  for (double &v : s.smooth) v = 1;
  s.power = kStartRms * kStartRms;
  s.makeup = s.makeupTarget = kTargetRms / kStartRms;
  s.pendAt = kBlock;
}

void satie_synth_set(satie_synth *synth, uint32_t control, double value) {
  if (!synth || !std::isfinite(value)) return;
  if (control == SATIE_SYNTH_PITCH) synth->pitch.store(value, std::memory_order_relaxed);
  else if (control == SATIE_SYNTH_BRIGHTNESS) synth->brightness.store(value, std::memory_order_relaxed);
  else if (control == SATIE_SYNTH_TEMPO) synth->tempo.store(value, std::memory_order_relaxed);
  else if (control == SATIE_SYNTH_EVEN_LOUDNESS) synth->evenLoudness.store(value != 0 ? 1 : 0, std::memory_order_relaxed);
  else if (control == SATIE_SYNTH_QUALITY) synth->quality.store(value < 1 ? 0 : value < 2 ? 1 : 2, std::memory_order_relaxed);
  else if (control >= SATIE_SYNTH_KNOB && control < SATIE_SYNTH_KNOB + 16) synth->knobs[control - SATIE_SYNTH_KNOB].store(value, std::memory_order_relaxed);
}

void satie_synth_render(satie_synth *synth, float *left, float *right, uint32_t frames) {
  if (!synth || !left) return;
  const bool stereo = synth->channels == 2 && right;
  for (uint32_t i = 0; i < frames; ++i) {
    if (synth->pendAt == kBlock) { synth->block(); synth->pendAt = 0; }
    left[i] = static_cast<float>(synth->pendL[synth->pendAt]);
    if (stereo) right[i] = static_cast<float>(synth->pendR[synth->pendAt]);
    ++synth->pendAt;
  }
}
}
