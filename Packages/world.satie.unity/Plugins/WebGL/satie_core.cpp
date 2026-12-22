// Generated from packages/satie-core/src/core.cpp by scripts/build-unity-package.mts. Do not edit.
// ---- satie/core.h ----
#ifndef SATIE_CORE_H
#define SATIE_CORE_H

#include <stddef.h>
#include <stdint.h>

#if defined(_WIN32) && defined(SATIE_SHARED)
#define SATIE_API __declspec(dllexport)
#elif defined(__GNUC__)
#define SATIE_API __attribute__((visibility("default")))
#else
#define SATIE_API
#endif

#ifdef __cplusplus
extern "C" {
#endif

/* Experimental ABI 7. See docs/contract.md for ownership and thread rules.
 * Each ABI adds to the one before and changes no layout. ABI 2: SATIE_STATE, a
 * surface bank in a trigger's slot, control slot 2, the latency call. ABI 3:
 * object output. ABI 4: SATIE_MONITOR and satie_get_levels, for a host's mixer.
 * ABI 5: streaming mono input, room-send audition and exclusive rewind.
 * ABI 6: satie_attach_synth, and control slots 4 and 5 on a source that has one.
 * ABI 7: SATIE_TRIGGER_GAIN (a trigger with its own level and its emitting body),
 * SATIE_OCCLUSION (an occlusion the host measured, with what the material lets through),
 * and the contact layer in satie/contacts.h.
 * Version 1 bundles render as they did. */
typedef struct satie_runtime satie_runtime;
typedef enum satie_result {
    SATIE_OK = 0,
    SATIE_INVALID_ARGUMENT = 1,
    SATIE_INVALID_BUNDLE = 2,
    SATIE_CAPACITY = 3,
    SATIE_OUT_OF_ORDER = 4,
    SATIE_OUT_OF_MEMORY = 5
} satie_result;

typedef enum satie_command_kind {
    SATIE_TRIGGER = 1,
    SATIE_POSITION = 2,
    SATIE_LISTENER = 3,
    SATIE_CONTROL = 4,
    SATIE_STOP_SOURCE = 5,
    SATIE_START_SOURCE = 6,
    /* Scene profile (bundle version 2): slot = state index + 1, or 0 for no state. */
    SATIE_STATE = 7,
    /* Development audition (ABI 4): value[0] = a linear gain, 0 to 4, on everything
     * the source plays, its room send included; smoothed, 1 at create. A host's mixer
     * uses it for mute, solo and a trial level. It is not part of the scene. */
    SATIE_MONITOR = 8,
    /* ABI 5: audition a source's send to its declared room, value[0] = 0..4.
     * Requires a scene-profile source with a room. Smoothed by the renderer. */
    SATIE_ROOM_SEND = 9,
    /* ABI 7: SATIE_TRIGGER with the occurrence's own level. value[0..2] = xyz as a trigger,
     * value[3] = a linear gain 0..1 on this one occurrence (a physical impact's level),
     * value[4] = the emitting body, a whole number 1..16777215, or 0 for none. With a body, the
     * source's cooldown is kept per body (as the web runtime keys it), so two crates landing
     * together both sound; without one it is the source's own, as SATIE_TRIGGER. A plain
     * SATIE_TRIGGER is unchanged: full level, no body. */
    SATIE_TRIGGER_GAIN = 10,
    /* ABI 7: an occlusion the host measured for a positioned source (its own raycast).
     * value[0] = amount 0 clear to 1 behind a wall, value[1] = the share of level the blocking
     * material lets through, 0..1 (1 when only an amount is known; never taken below -18 dB).
     * The source's authored occlusion is a floor: the larger amount is heard. The level is the
     * deeper of the amount's own cut and the material's, never both. Dry path only: the room
     * send keeps the authored amount. Refused on a flat source and on one whose occlusion a
     * signal drives (the binding owns it). Scene profile only. */
    SATIE_OCCLUSION = 11
} satie_command_kind;

/* Copyable, pointer-free message. Frames use the runtime's output sample clock.
 * value: trigger/position = xyz; listener = xyz + unit right vector;
 * control = raw physical measurement in value[0], slot 0 gain / 1 pitch / 2 emission (dB SPL)
 *   / 3 occlusion (0 clear to 1 behind a wall).
 *   On a source with a synthesizer attached (ABI 6): slot 4 brightness (0.05 to 8) and slot 5 tempo
 *   (0.1 to 4), each a multiplier where 1 is as written: the raw measurement when satie_synth_follow
 *   bound the slot, else the multiplier itself. Slot 1 moves the notes, not a playback rate.
 * trigger slot = surface bank + 1 for an event with banks; 0 = its own takes or first bank.
 * Trigger position is frozen per occurrence. Position updates move loops only.
 * sequence is strictly increasing per source for trigger deduplication (nonzero).
 */
typedef struct satie_command {
    uint64_t frame;
    uint32_t kind;
    uint32_t source;
    uint32_t slot;
    uint32_t sequence;
    float value[6];
} satie_command;

typedef struct satie_stats {
    uint64_t frame;
    uint32_t active_voices;
    uint32_t late_commands;
    uint32_t duplicate_events;
    uint32_t dropped_voices;
    uint32_t clipped_samples;
} satie_stats;

/* One slot of the voice table in object output. A slot is a stable index: the
 * host keeps one spatialized audio source per slot for the life of the runtime. */
typedef struct satie_voice {
    uint32_t active;     /* 1 while a sound plays in the slot */
    uint32_t generation; /* rises each time the slot starts a new sound: jump, do not glide */
    uint32_t source;
    uint32_t flat;       /* 1 = mixed into the ambient stream, not on its own stream */
    float position[3];   /* where the sound is now, in the host's own coordinates */
    float reserved;
} satie_voice;

SATIE_API uint32_t satie_abi_version(void);
/* Copies and validates the entire bundle. No retained caller pointers.
 * Call off the audio thread; never concurrently with destroy. */
SATIE_API satie_runtime *satie_create(const uint8_t *bundle, size_t size,
                                      uint32_t output_sample_rate, uint32_t max_voices,
                                      satie_result *result);
SATIE_API void satie_destroy(satie_runtime *runtime);
/* ABI 6: a loop source plays a synthesizer program (satie/synth.h) instead of its recorded take: the
 * same place, level, room and gates, with no audio file behind it and no loop point. The source keeps
 * its take in the bundle for a host that does not attach. Stereo for a flat source, one channel for a
 * positioned one. The program is copied and checked; SATIE_INVALID_BUNDLE refuses one this engine cannot
 * play. Call off the audio thread, after create and before the first render or enqueue. */
SATIE_API satie_result satie_attach_synth(satie_runtime *runtime, uint32_t source,
                                          const double *program, size_t count);
/* ABI 6: how an attached synthesizer's brightness (slot 4) or tempo (slot 5) starts and what moves it.
 * `rest` is the multiplier it starts at and returns to on rewind. With `bound` nonzero, a SATIE_CONTROL
 * on the slot carries a raw measurement mapped from [in_min, in_max] to [out_min, out_max] along `curve`,
 * as a bundle's own bindings are; otherwise it carries the multiplier. Same thread rule as attach. */
SATIE_API satie_result satie_synth_follow(satie_runtime *runtime, uint32_t source, uint32_t slot,
                                          float rest, uint32_t bound, float in_min, float in_max,
                                          float out_min, float out_max, float curve);
SATIE_API uint32_t satie_source_count(const satie_runtime *runtime);
/* Frames the output is delayed by (the scene profile's limiter lookahead; 0
 * without one). A host that schedules against its own clock adds this. */
SATIE_API uint32_t satie_latency_frames(const satie_runtime *runtime);
/* Exactly one producer. Nondecreasing frame order, FIFO for equal frames.
 * Rejection does not mutate queue/order state. Capacity is 1024 commands. */
SATIE_API satie_result satie_enqueue(satie_runtime *runtime, const satie_command *command);
/* Exactly one consumer. Writes interleaved stereo; frames 1..4096.
 * Invalid calls leave output untouched. No allocations, locks or I/O. */
SATIE_API satie_result satie_render(satie_runtime *runtime, float *stereo, uint32_t frames);
/* ABI 5: replace source 0's asset with live mono PCM at the output sample rate.
 * Requires exactly one positioned loop source, starting at zero, in a version 2
 * bundle. The bundle supplies the room, distance, occlusion and limiter model.
 * Input and output must not overlap. Nonfinite input becomes silence; finite
 * input is bounded to +/-16. Input pitch is unchanged. Choose this output for
 * the runtime's whole life; do not mix with render or render_objects. */
SATIE_API satie_result satie_render_input(satie_runtime *runtime, const float *mono,
                                         float *stereo, uint32_t frames);
/* Reset to the loaded seed, parameters, empty queues and sample zero without
 * allocation. Exclusive access REQUIRED: neither a producer nor consumer may
 * run concurrently. Retains the chosen output mode and allocated object blocks.
 * Suitable for a DAW adapter that both enqueues and renders on its audio thread. */
SATIE_API satie_result satie_rewind(satie_runtime *runtime);
/* Object output (ABI 3, scene profile). The core decides what sounds, when and
 * how loud, and leaves direction to the host: each positioned voice renders to
 * its own mono stream, already levelled and distance-attenuated, for one of the
 * host's spatialized sources (with the host's own rolloff off); beds and flat
 * voices render to one stereo ambient stream. A runtime renders one way for its
 * whole life: satie_render or satie_render_objects, never both.
 *
 * enable_objects allocates the blocks: call it off the audio thread, before the
 * first render. render_objects is the consumer call (frames 1..4096). The block
 * pointers stay valid for the runtime's life and hold the last rendered block:
 * `frames` mono samples per voice slot, `frames` interleaved stereo for ambient.
 * get_voices is consumer-thread only, like get_stats. */
SATIE_API satie_result satie_enable_objects(satie_runtime *runtime);
SATIE_API uint32_t satie_voice_capacity(const satie_runtime *runtime);
SATIE_API satie_result satie_render_objects(satie_runtime *runtime, uint32_t frames);
SATIE_API const float *satie_voice_block(const satie_runtime *runtime, uint32_t slot);
SATIE_API const float *satie_ambient_block(const satie_runtime *runtime);
SATIE_API satie_result satie_get_voices(const satie_runtime *runtime, satie_voice *voices,
                                        uint32_t capacity);
/* The peak each source reached in the last render call, linear, before the limiter
 * and before any direction (ABI 4). `capacity` is at least satie_source_count.
 * Audio-consumer thread ONLY, like get_stats. */
SATIE_API satie_result satie_get_levels(const satie_runtime *runtime, float *peaks,
                                        uint32_t capacity);
/* Audio-consumer thread ONLY, or after it has stopped and joined. */
SATIE_API satie_result satie_get_stats(const satie_runtime *runtime, satie_stats *stats);

#ifdef __cplusplus
}
#endif
#endif

// ---- end of satie/core.h ----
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
// ---- spsc_queue.hpp ----

#include <array>
#include <atomic>
#include <cstdint>
#include <type_traits>

namespace satie {
#if defined(_MSC_VER)
// Cache-line separation intentionally pads the queue. Keep /W4 /WX elsewhere.
#pragma warning(push)
#pragma warning(disable : 4324)
#endif
// One producer, one consumer. Publication uses release/acquire; neither side
// reads a slot until it owns it. Unsigned subtraction tolerates index wrap.
template <class T, uint32_t Capacity> class SpscQueue {
    static_assert(std::is_trivially_copyable_v<T>);
    static_assert(Capacity > 0 && (Capacity & (Capacity - 1)) == 0);
    static_assert(Capacity < (1u << 31));
    static_assert(std::atomic<uint32_t>::is_always_lock_free);
    alignas(64) std::atomic<uint32_t> write_{0};
    alignas(64) std::atomic<uint32_t> read_{0};
    std::array<T, Capacity> slots_{};

  public:
    bool push(const T &value) noexcept {
        const auto w = write_.load(std::memory_order_relaxed);
        if (w - read_.load(std::memory_order_acquire) == Capacity)
            return false;
        slots_[w & (Capacity - 1)] = value;
        write_.store(w + 1, std::memory_order_release);
        return true;
    }
    const T *front() const noexcept {
        const auto r = read_.load(std::memory_order_relaxed);
        if (r == write_.load(std::memory_order_acquire))
            return nullptr;
        return &slots_[r & (Capacity - 1)];
    }
    void pop() noexcept {
        read_.store(read_.load(std::memory_order_relaxed) + 1, std::memory_order_release);
    }
};
#if defined(_MSC_VER)
#pragma warning(pop)
#endif
} // namespace satie

// ---- end of spsc_queue.hpp ----
#include <algorithm>
#include <array>
#include <cmath>
#include <cstring>
#include <limits>
#include <memory>
#include <new>
#include <vector>

static_assert(sizeof(satie_command) == 48, "Command ABI layout changed");
static_assert(sizeof(satie_stats) == 32, "Statistics ABI layout changed");
static_assert(sizeof(satie_voice) == 32, "Voice ABI layout changed");

namespace {
constexpr uint32_t max_sources = 256, max_assets = 1024, max_variants = 8;
// Scene profile (bundle version 2): surface banks, scene states and a control-rate grid.
constexpr uint32_t max_banks = 16, max_states = 64, control_period = 64;
constexpr uint64_t never = UINT64_MAX;
// Limiter (scene profile): the mix is delayed by the lookahead so the gain is
// already down when a peak arrives. Sized for 2 ms at the highest output rate.
constexpr uint32_t max_lookahead = 512;
constexpr float limiter_threshold = 0.8912509f; // -1 dBFS
// The sound of the place (scene profile). Every constant here is the browser
// runtime's: spatial/WorldAcoustics.ts for the muffle, dsp/FdnCoefficients.ts and
// dsp/fdn-processor.js for the room, dsp/ReverbBus.ts for the trim.
constexpr uint32_t max_rooms = 8, fdn_order = 8;
constexpr std::array<uint32_t, fdn_order> fdn_primes{1123, 1187, 1289, 1381, 1433, 1531, 1613, 1699};
constexpr float two_pi = 6.28318530717958647692f;
constexpr float occlusion_open_hz = 20000, occlusion_closed_hz = 400;
// The least a blocking material may let through: 18 dB (spatial/OcclusionProbe.ts OCCLUSION_MAX_LOSS_DB,
// core/Acoustics.ts OCCLUSION_PATH_GAIN_MIN). Geometry alone never takes a voice away.
constexpr float occlusion_path_gain_min = 0.12589254f;
// Bodies whose last trigger a source remembers, for a cooldown kept per emitting body.
constexpr uint32_t max_emitters = 8;
constexpr float air_reference_m = 8, air_halving_m = 18, air_min_hz = 250;
constexpr float reverb_bus_trim = 0.8f;
constexpr size_t max_bundle_bytes = 128u * 1024u * 1024u;
constexpr float half_pi = 1.57079632679489661923f;
struct InvalidBundle {};
struct Reader {
    const uint8_t *p;
    size_t remaining;
    uint32_t u32() {
        if (remaining < 4)
            throw InvalidBundle{};
        const uint32_t v =
            uint32_t(p[0]) | uint32_t(p[1]) << 8 | uint32_t(p[2]) << 16 | uint32_t(p[3]) << 24;
        p += 4;
        remaining -= 4;
        return v;
    }
    float f32() {
        const auto bits = u32();
        float value;
        static_assert(sizeof(value) == sizeof(bits));
        std::memcpy(&value, &bits, sizeof(value));
        if (!std::isfinite(value))
            throw InvalidBundle{};
        return value;
    }
};
struct Vec {
    float x = 0, y = 0, z = 0;
};
struct Asset {
    uint32_t frames = 0, channels = 0;
    std::vector<float> pcm;
};
struct Binding {
    bool enabled = false;
    float in_min = 0, in_max = 1, out_min = 1, out_max = 1, curve = 1;
    float map(float v) const noexcept {
        const float span = in_max - in_min;
        const float t = span == 0 ? (v >= in_min ? 1.f : 0.f) : (v - in_min) / span;
        return out_min + (out_max - out_min) * std::pow(std::clamp(t, 0.f, 1.f), curve);
    }
};
struct Bank {
    uint32_t count = 0, last_variant = UINT32_MAX;
    std::array<uint32_t, max_variants> assets{};
};
// One declared room: a feedback delay network whose decay is a number.
struct Room {
    float rt60 = 1, damping = 0, coefficient = 0, input = 0;
    std::array<std::vector<float>, fdn_order> lines;
    std::array<uint32_t, fdn_order> at{};
    std::array<float, fdn_order> lowpass{}, gains{}, mix{};
    void prepare(uint32_t rate) {
        for (uint32_t i = 0; i < fdn_order; ++i) {
            // Scaled to the output rate and kept odd, so the lengths stay coprime in practice.
            uint32_t n = std::max<uint32_t>(3, uint32_t(std::lround(double(fdn_primes[i]) * rate / 48000.0)));
            if (n % 2 == 0)
                ++n;
            lines[i].assign(n, 0.f);
            gains[i] = std::clamp(std::pow(10.f, -3.f * float(n) / (rt60 * float(rate))), 0.f, 0.9999f);
        }
        // Damping 0 is a bypass at any rate; otherwise a corner from 24 kHz down to 900 Hz.
        const float cutoff = damping <= 0 ? float(rate) : 24000.f * std::pow(900.f / 24000.f, std::min(1.f, damping));
        coefficient = cutoff >= float(rate) / 2 ? 0.f : std::clamp(std::exp(-two_pi * cutoff / float(rate)), 0.f, 0.9999f);
    }
    // One frame: the room's input in, its stereo return out (left from the even lines, right from the odd).
    void step(float &left, float &right) noexcept {
        float sum_left = 0, sum_right = 0;
        for (uint32_t i = 0; i < fdn_order; ++i) {
            const float v = lines[i][at[i]];
            const float damped = (1 - coefficient) * v + coefficient * lowpass[i];
            lowpass[i] = std::abs(damped) < 1e-20f ? 0.f : damped;
            mix[i] = lowpass[i] * gains[i];
            (i % 2 == 0 ? sum_left : sum_right) += (i & 2u) == 0 ? v : -v;
        }
        for (uint32_t len = 1; len < fdn_order; len <<= 1)
            for (uint32_t i = 0; i < fdn_order; i += len << 1)
                for (uint32_t j = i; j < i + len; ++j) {
                    const float x = mix[j], y = mix[j + len];
                    mix[j] = x + y;
                    mix[j + len] = x - y;
                }
        const float scale = 0.35355339059f; // 1 / sqrt(8): the Hadamard mix preserves energy.
        for (uint32_t i = 0; i < fdn_order; ++i) {
            lines[i][at[i]] = input + mix[i] * scale;
            at[i] = at[i] + 1 == lines[i].size() ? 0 : at[i] + 1;
        }
        const float norm = 1.41421356237f / float(fdn_order) * reverb_bus_trim;
        left += sum_left * norm;
        right += sum_right * norm;
        input = 0;
    }
};
struct Source {
    uint32_t mode = 0, flags = 0, count = 0;
    std::array<uint32_t, max_variants> assets{};
    float gain_min = 1, gain_max = 1, pitch_min = 1, pitch_max = 1;
    Vec position;
    // Slot 0 gain, 1 pitch; scene profile only: 2 emission in dB SPL, 3 occlusion 0..1.
    std::array<Binding, 4> bindings{};
    uint32_t rng = 1, last_variant = UINT32_MAX, last_sequence = 0;
    float gain = 1, target_gain = 1, pitch = 1, target_pitch = 1;
    // Scene profile. Immutable after create unless marked consumer-owned.
    float spl = 70, rolloff = 1, radius = 0;
    float every_min = 0, every_max = 0, start_min = 0, start_max = 0;
    float fade_in = 0, cooldown = 0, within = 0;
    // The place: which room the voice feeds (0 = none, else room + 1), how much, and
    // how much of a wall is in the way (consumer-owned once a signal drives it).
    uint32_t room = 0;
    float send = 0, occlusion = 0;
    // What the host measured (SATIE_OCCLUSION): an amount the authored one is a floor under, and
    // the share of level the blocking material passes. Consumer-owned.
    float measured_occlusion = 0, path_gain = 1;
    uint64_t zone_mask = 0;
    bool zone_strict = false, random_start = false;
    uint32_t bank_count = 0;
    std::array<Bank, max_banks> banks{};
    // Consumer-owned.
    uint64_t next_fire = never, last_fire = never;
    // The last trigger of each emitting body (SATIE_TRIGGER_GAIN with a body); the oldest is replaced.
    std::array<uint32_t, max_emitters> emitters{};
    std::array<uint64_t, max_emitters> emitter_fire{};
    float gate = 1;
    // Development audition (SATIE_MONITOR) and the level the source reached in the last
    // render call (satie_get_levels). Neither is part of the scene.
    float monitor = 1, target_monitor = 1, peak = 0;
};
struct Voice {
    bool active = false;
    uint32_t source = 0, asset = 0;
    double cursor = 0;
    float gain = 1, pitch = 1;
    Vec position;
    // Scene profile: the level this voice arrives at, smoothed per frame.
    float level = 1, target_level = 1;
    uint64_t born = 0;
    // The muffle (two equal one-pole stages: the browser's lowpass at Q 0.5) and the room send.
    float lowpass_a = 0, lowpass_b = 0, muffle = 0, send_level = 0, target_send = 0;
};
uint32_t random_u32(uint32_t &state) noexcept {
    state ^= state << 13;
    state ^= state >> 17;
    state ^= state << 5;
    return state;
}
float sample_range(uint32_t &state, float lo, float hi) noexcept {
    return lo + (hi - lo) * (float(random_u32(state) >> 8) / 16777216.f);
}
float move_toward(float from, float to, float step) noexcept {
    return std::abs(to - from) <= step ? to : from + (to > from ? step : -step);
}
bool coordinate(float x) noexcept {
    return std::isfinite(x) && std::abs(x) <= 1000000.f;
}
Vec vector_at(const float *p) noexcept {
    return {p[0], p[1], p[2]};
}
void increment(uint32_t &v) noexcept {
    if (v != UINT32_MAX)
        ++v;
}
} // namespace

struct satie_runtime {
    uint32_t rate = 0, asset_rate = 0;
    float smoothing = 0;
    // Scene profile (bundle version 2). Version 1 bundles never read these.
    uint32_t version = 1, state_count = 0;
    bool calibrated = false;
    // A voice arriving at the window top plays at top_gain_db; an event may arrive
    // at most headroom_db over the top; a voice window_db under it is culled.
    float top_gain_db = -6, headroom_db = 6, window_db = 0, knee_db = 0;
    float window_floor_db = 20, window_attack = 1, window_release = 1;
    // Limiter state. Consumer-owned; fixed storage, so render never allocates.
    bool limiter = false;
    uint32_t lookahead = 0, ring_at = 0;
    float limiter_gain = 1, limiter_attack = 1, limiter_release = 1;
    std::array<float, max_lookahead * 2> delayed{};
    std::array<float, max_lookahead> wanted{};
    // Object output (satie_enable_objects): each positioned voice slot renders to
    // its own mono stream for the host's spatializer; beds and flat voices go to
    // one stereo ambient stream. Storage is allocated once, off the audio thread.
    bool objects = false;
    uint32_t render_mode = 0, block_frames = 0; // Consumer-owned; 1 mix, 2 objects.
    std::vector<float> voice_block, ambient_block, voice_delay, frame_voices;
    std::vector<uint32_t> generation;
    float ref_distance = 1, outside_zone_gain = 0.4f, gate_step = 1;
    float window_top = 20; // Consumer-owned.
    bool window_primed = false;
    std::vector<Room> rooms;
    uint32_t state = 0;    // Consumer-owned; 0 = none, else state index + 1.
    std::vector<Asset> assets;
    std::vector<Source> sources, initial_sources;
    // One slot per source: the synthesizer a loop source plays in place of its take (ABI 6), or null.
    // Set by satie_attach_synth before the first render, then read by both sides and never changed.
    std::vector<satie_synth *> synths;
    // What moves a synthesizer's brightness (index 0) and tempo (index 1), and where each starts.
    struct SynthControls {
        std::array<Binding, 2> bindings{};
        std::array<float, 2> rest{{1.f, 1.f}};
    };
    std::vector<SynthControls> synth_controls;
    static float synth_limit(uint32_t slot, float v) noexcept {
        return slot == 4 ? std::clamp(v, 0.05f, 8.f) : std::clamp(v, 0.1f, 4.f);
    }
    ~satie_runtime() {
        for (auto *synth : synths)
            satie_synth_destroy(synth);
    }
    std::vector<Voice> voices;
    satie::SpscQueue<satie_command, 1024> commands;
    uint64_t last_enqueued_frame = 0; // Producer-owned; never touched by render.
    Vec listener, right{1, 0, 0};
    satie_stats stats{}; // Consumer-owned.
    bool initialized = false;

    bool outside_zones(const Source &s) const noexcept {
        return s.zone_mask != 0 && state != 0 && !(s.zone_mask >> (state - 1) & 1u);
    }
    // Satie's inverse law from the surface of a sized source: ref / (ref + rolloff * (d - ref)).
    float distance_gain(const Source &s, const Vec &p) const noexcept {
        if (s.flags || s.rolloff <= 0)
            return 1;
        const float dx = p.x - listener.x, dy = p.y - listener.y, dz = p.z - listener.z;
        const float from_surface =
            std::max(std::sqrt(dx * dx + dy * dy + dz * dz) - s.radius, ref_distance);
        return ref_distance / (ref_distance + s.rolloff * (from_surface - ref_distance));
    }
    float received_db(const Source &s, const Vec &p) const noexcept {
        return s.spl + 20.f * std::log10(std::max(1e-5f, distance_gain(s, p)));
    }
    // A wall takes energy as well as brightness: full occlusion halves the level.
    static float occlusion_gain(const Source &s) noexcept {
        return 1.f - 0.5f * std::clamp(s.occlusion, 0.f, 1.f);
    }
    // The amount heard on the dry path: the authored one is a floor the host's measurement adds to.
    static float heard_occlusion(const Source &s) noexcept {
        return std::clamp(std::max(s.occlusion, s.measured_occlusion), 0.f, 1.f);
    }
    // Level of the dry path past an obstruction: the deeper of the amount's own cut and what the
    // material passes, never their product (core/Acoustics.ts obstructionGain). One wall counts once.
    static float obstruction_gain(const Source &s) noexcept {
        return std::min(1.f - 0.5f * heard_occlusion(s), s.path_gain);
    }
    // One-pole coefficient of the muffle: whichever of the wall and the air darkens more.
    float muffle_of(const Source &s, const Vec &p) const noexcept {
        if (s.flags)
            return 0;
        const float dx = p.x - listener.x, dy = p.y - listener.y, dz = p.z - listener.z;
        const float excess = std::max(0.f, std::sqrt(dx * dx + dy * dy + dz * dz) - air_reference_m);
        const float air = std::max(air_min_hz, occlusion_open_hz * std::pow(0.5f, excess / air_halving_m));
        const float wall = occlusion_open_hz * std::pow(occlusion_closed_hz / occlusion_open_hz, heard_occlusion(s));
        const float cutoff = std::min(air, wall);
        // Nothing in the way and nothing far: an exact bypass, not a 20 kHz filter.
        if (cutoff >= occlusion_open_hz * 0.999f || cutoff >= 0.45f * float(rate))
            return 0;
        return std::exp(-two_pi * cutoff / float(rate));
    }
    float cull_of(float received) const noexcept {
        if (window_db <= 0)
            return 1;
        const float above = received - (window_top - window_db);
        if (above <= 0)
            return 0;
        if (above >= knee_db)
            return 1;
        const float t = above / knee_db;
        return t * t * (3 - 2 * t);
    }
    float fade_of(const Source &s, const Voice &v) const noexcept {
        return s.fade_in > 0
                   ? std::clamp(float(double(stats.frame - v.born) / (double(s.fade_in) * rate)), 0.f, 1.f)
                   : 1.f;
    }
    // The send into the voice's room: constant in distance (a diffuse field does not
    // get quieter as you walk away from a source inside it), never over an event at its cap.
    float send_of(const Voice &v) const noexcept {
        const auto &s = sources[v.source];
        if (!s.room || s.flags)
            return 0;
        float base = 1;
        if (calibrated) {
            const auto &p = s.mode == 0 ? s.position : v.position;
            base = std::pow(10.f, (std::min(s.spl - window_top, s.mode == 0 ? 0.f : headroom_db) + top_gain_db) / 20.f) *
                   cull_of(received_db(s, p));
        }
        return base * s.gate * fade_of(s, v) * occlusion_gain(s) * s.send;
    }
    // The level window: a voice arriving at the top plays headroom_db under full
    // scale; an event arriving louder is capped at full scale.
    float level_of(const Voice &v) const noexcept {
        const auto &s = sources[v.source];
        const auto &p = s.mode == 0 ? s.position : v.position;
        const float fade = fade_of(s, v) * obstruction_gain(s);
        if (!calibrated)
            return distance_gain(s, p) * s.gate * fade;
        // A steady voice never plays over the top (the window may still be rising
        // when it starts); an event may, by at most the headroom.
        const float received = received_db(s, p);
        const float over = std::min(received - window_top, s.mode == 0 ? 0.f : headroom_db);
        // Under the window's floor a voice is masked: it fades out over the knee.
        return std::pow(10.f, (over + top_gain_db) / 20.f) * cull_of(received) * s.gate * fade;
    }
    void control_tick() noexcept {
        for (auto &s : sources) {
            const float target = outside_zones(s) ? (s.zone_strict ? 0.f : outside_zone_gain) : 1.f;
            s.gate = move_toward(s.gate, target, gate_step);
        }
        float target = window_floor_db;
        for (const auto &v : voices) {
            if (!v.active)
                continue;
            const auto &s = sources[v.source];
            // What is heard sets the window: a loop a signal has turned down to
            // nothing must not duck the rest of the scene.
            if (s.mode == 0 && s.gate > 0.01f)
                target = std::max(target, received_db(s, s.position) +
                                              20.f * std::log10(std::max(1e-5f, s.gain * v.gain)));
        }
        if (!window_primed) {
            // The first tick places the window where the scene already is. Starting
            // from the floor played every bed too loud for a tenth of a second.
            window_top = target;
            window_primed = true;
            for (auto &v : voices)
                if (v.active) {
                    v.level = v.target_level = level_of(v);
                    v.send_level = v.target_send = send_of(v);
                }
            return;
        }
        window_top += (target - window_top) * (target > window_top ? window_attack : window_release);
        for (auto &v : voices)
            if (v.active) {
                const auto &s = sources[v.source];
                v.target_level = level_of(v);
                v.target_send = send_of(v);
                v.muffle = muffle_of(s, s.mode == 0 ? s.position : v.position);
            }
    }
    uint64_t frames_from(Source &s, float lo, float hi) noexcept {
        // Draw only for a real range, so a constant consumes no random state.
        const float seconds = hi > lo ? sample_range(s.rng, lo, hi) : lo;
        return uint64_t(std::llround(double(seconds) * rate)); // 0.005 s at 48 kHz is frame 240, not 239.
    }
    void start(uint32_t id, Vec position, uint32_t bank = 0, float occurrence_gain = 1) noexcept {
        auto &s = sources[id];
        if (s.mode == 0) {
            for (const auto &v : voices)
                if (v.active && v.source == id)
                    return;
        }
        auto found =
            std::find_if(voices.begin(), voices.end(), [](const Voice &v) { return !v.active; });
        if (found == voices.end()) {
            increment(stats.dropped_voices);
            return;
        }
        // bank 0 is the source's own takes; bank n is surface bank n - 1.
        const bool banked = bank > 0 && bank <= s.bank_count;
        const uint32_t count = banked ? s.banks[bank - 1].count : s.count;
        const auto &pool = banked ? s.banks[bank - 1].assets : s.assets;
        uint32_t &last = banked ? s.banks[bank - 1].last_variant : s.last_variant;
        uint32_t variant = 0;
        if (count > 1) {
            if (last == UINT32_MAX)
                variant = random_u32(s.rng) % count;
            else {
                variant = random_u32(s.rng) % (count - 1);
                if (variant >= last)
                    ++variant;
            }
        }
        last = variant;
        *found = {true,
                  id,
                  pool[variant],
                  0,
                  sample_range(s.rng, s.gain_min, s.gain_max) * occurrence_gain,
                  sample_range(s.rng, s.pitch_min, s.pitch_max),
                  position,
                  1,
                  1,
                  stats.frame};
        if (objects)
            ++generation[size_t(found - voices.begin())];
        if (version >= 2) {
            if (s.random_start)
                found->cursor = double(sample_range(s.rng, 0, 0.9f)) * assets[found->asset].frames;
            found->level = found->target_level = level_of(*found);
            found->send_level = found->target_send = send_of(*found);
            found->muffle = muffle_of(s, s.mode == 0 ? s.position : found->position);
        }
    }
    // A scheduled start: loops once, oneshots again after `every`.
    void fire(uint32_t id) noexcept {
        auto &s = sources[id];
        s.next_fire = never;
        if (s.mode == 1 && s.every_max > 0)
            s.next_fire = stats.frame + std::max<uint64_t>(1, frames_from(s, s.every_min, s.every_max));
        if (s.mode == 1 && s.zone_strict && outside_zones(s))
            return;
        start(id, s.position);
    }
    void apply(const satie_command &c) noexcept {
        if (c.frame < stats.frame)
            increment(stats.late_commands);
        if (c.kind == SATIE_LISTENER) {
            listener = vector_at(c.value);
            right = vector_at(c.value + 3);
            return;
        }
        if (c.kind == SATIE_STATE) {
            state = c.slot;
            return;
        }
        auto &s = sources[c.source];
        switch (c.kind) {
        case SATIE_TRIGGER:
        case SATIE_TRIGGER_GAIN: {
            if (c.sequence <= s.last_sequence) {
                increment(stats.duplicate_events);
                break;
            }
            s.last_sequence = c.sequence;
            const bool levelled = c.kind == SATIE_TRIGGER_GAIN;
            const float occurrence_gain = levelled ? c.value[3] : 1.f;
            const uint32_t emitter = levelled ? uint32_t(c.value[4]) : 0u;
            if (version >= 2) {
                if (s.zone_strict && outside_zones(s))
                    break;
                // With an emitting body the cooldown is that body's; without one, the source's.
                uint32_t memory = max_emitters;
                if (emitter) {
                    memory = 0;
                    for (uint32_t i = 0; i < max_emitters; ++i) {
                        if (s.emitters[i] == emitter) {
                            memory = i;
                            break;
                        }
                        // Else the slot to take: an empty one, or the one that fired longest ago.
                        if (s.emitters[memory] != 0 && (s.emitters[i] == 0 || s.emitter_fire[i] < s.emitter_fire[memory]))
                            memory = i;
                    }
                }
                const uint64_t last = !emitter ? s.last_fire : s.emitters[memory] == emitter ? s.emitter_fire[memory] : never;
                if (s.cooldown > 0 && last != never && double(stats.frame - last) < double(s.cooldown) * rate)
                    break;
                if (s.within > 0) {
                    const Vec p = vector_at(c.value);
                    const float dx = p.x - s.position.x, dy = p.y - s.position.y,
                                dz = p.z - s.position.z;
                    if (dx * dx + dy * dy + dz * dz > s.within * s.within)
                        break;
                }
                if (emitter) {
                    s.emitters[memory] = emitter;
                    s.emitter_fire[memory] = stats.frame;
                } else
                    s.last_fire = stats.frame;
                // Surface bank in slot; an event with banks and no surface plays its first.
                start(c.source, vector_at(c.value), c.slot ? c.slot : (s.bank_count ? 1u : 0u), occurrence_gain);
                break;
            }
            start(c.source, vector_at(c.value), 0, occurrence_gain);
            break;
        }
        case SATIE_POSITION:
            s.position = vector_at(c.value);
            break;
        case SATIE_CONTROL:
            if (c.slot == 0)
                s.target_gain = s.bindings[0].map(c.value[0]);
            else if (c.slot == 1)
                s.target_pitch = s.bindings[1].map(c.value[0]);
            else if (c.slot == 2)
                s.spl = s.bindings[2].map(c.value[0]);
            else if (c.slot == 3)
                s.occlusion = s.bindings[3].map(c.value[0]);
            else {
                const auto &b = synth_controls[c.source].bindings[c.slot - 4];
                satie_synth_set(synths[c.source], c.slot == 4 ? SATIE_SYNTH_BRIGHTNESS : SATIE_SYNTH_TEMPO,
                                synth_limit(c.slot, b.enabled ? b.map(c.value[0]) : c.value[0]));
            }
            break;
        case SATIE_STOP_SOURCE:
            for (auto &v : voices)
                if (v.source == c.source)
                    v.active = false;
            break;
        case SATIE_START_SOURCE:
            start(c.source, s.position);
            break;
        case SATIE_MONITOR:
            s.target_monitor = c.value[0];
            break;
        case SATIE_ROOM_SEND:
            s.send = c.value[0];
            break;
        case SATIE_OCCLUSION:
            s.measured_occlusion = c.value[0];
            s.path_gain = c.value[1] >= 1 ? 1.f : std::max(c.value[1], occlusion_path_gain_min);
            break;
        default:
            break; // Producer validation prevents unknown kinds.
        }
    }
};

extern "C" {
uint32_t satie_abi_version(void) {
    return 7;
}
satie_runtime *satie_create(const uint8_t *bundle, size_t size, uint32_t output_rate,
                            uint32_t voice_count, satie_result *result) {
    if (result)
        *result = SATIE_INVALID_ARGUMENT;
    if (!bundle || size < 28 || size > max_bundle_bytes || output_rate < 8000 ||
        output_rate > 192000 || voice_count < 1 || voice_count > 1024)
        return nullptr;
    try {
        const bool scene = std::memcmp(bundle, "SATIEP02", 8) == 0;
        if (!scene && std::memcmp(bundle, "SATIEP01", 8) != 0)
            throw InvalidBundle{};
        Reader r{bundle + 8, size - 8};
        if (r.u32() != (scene ? 2u : 1u))
            throw InvalidBundle{};
        auto core = std::make_unique<satie_runtime>();
        core->version = scene ? 2 : 1;
        core->asset_rate = r.u32();
        const auto seed = r.u32();
        const auto asset_count = r.u32(), source_count = r.u32();
        if (core->asset_rate < 8000 || core->asset_rate > 192000 || !asset_count ||
            asset_count > max_assets || !source_count || source_count > max_sources)
            throw InvalidBundle{};
        core->rate = output_rate;
        core->smoothing = 1.f - std::exp(-1.f / (0.005f * float(output_rate)));
        if (scene) {
            const auto calibrated = r.u32();
            core->top_gain_db = r.f32();
            core->headroom_db = r.f32();
            core->window_floor_db = r.f32();
            const float attack = r.f32(), release = r.f32();
            core->window_db = r.f32();
            core->knee_db = r.f32();
            core->ref_distance = r.f32();
            core->state_count = r.u32();
            core->outside_zone_gain = r.f32();
            const float gate_fade = r.f32();
            const auto limiter = r.u32();
            if (limiter > 1 || core->top_gain_db < -60 || core->top_gain_db > 24 ||
                core->window_db < 0 || core->window_db > 140 || core->knee_db < 0 ||
                core->knee_db > 60 || (core->window_db > 0 && core->knee_db <= 0))
                throw InvalidBundle{};
            core->limiter = limiter != 0;
            const auto room_count = r.u32();
            if (room_count > max_rooms)
                throw InvalidBundle{};
            core->rooms.resize(room_count);
            for (auto &room : core->rooms) {
                room.rt60 = r.f32();
                room.damping = r.f32();
                if (room.rt60 < 0.05f || room.rt60 > 20 || room.damping < 0 || room.damping > 1)
                    throw InvalidBundle{};
                room.prepare(output_rate);
            }
            core->lookahead = std::min<uint32_t>(max_lookahead, uint32_t(0.002 * output_rate));
            // The gain reaches a peak's level within the lookahead and recovers in about 100 ms.
            // Eight time constants inside the delay: with four, a peak 10 dB over the
            // threshold still left the limiter 4 percent hot.
            core->limiter_attack = 1.f - std::exp(-8.f / float(std::max<uint32_t>(1, core->lookahead)));
            core->limiter_release = 1.f - std::exp(-1.f / (0.1f * float(output_rate)));
            core->wanted.fill(1.f);
            if (calibrated > 1 || core->headroom_db < 0 || core->headroom_db > 60 ||
                core->window_floor_db < 0 || core->window_floor_db > 140 || attack < 0 ||
                attack > 60 || release < 0 || release > 60 || core->ref_distance < 0.01f ||
                core->ref_distance > 100 || core->state_count > max_states ||
                core->outside_zone_gain < 0 || core->outside_zone_gain > 1 || gate_fade < 0 ||
                gate_fade > 60)
                throw InvalidBundle{};
            core->calibrated = calibrated != 0;
            core->window_top = core->window_floor_db;
            const float dt = float(control_period) / float(output_rate);
            core->window_attack = attack > 0 ? 1.f - std::exp(-dt / attack) : 1.f;
            core->window_release = release > 0 ? 1.f - std::exp(-dt / release) : 1.f;
            core->gate_step = gate_fade > 0 ? dt / gate_fade : 1.f;
        }
        core->assets.resize(asset_count);
        core->sources.resize(source_count);
        core->voices.resize(voice_count);
        for (auto &a : core->assets) {
            a.frames = r.u32();
            a.channels = r.u32();
            if (!a.frames || a.channels < 1 || a.channels > 2 ||
                uint64_t(a.frames) * a.channels > r.remaining / 4)
                throw InvalidBundle{};
            a.pcm.resize(size_t(a.frames) * a.channels);
            for (auto &v : a.pcm) {
                v = r.f32();
                if (std::abs(v) > 1.f)
                    throw InvalidBundle{};
            }
        }
        uint32_t index = 0;
        for (auto &s : core->sources) {
            s.mode = r.u32();
            s.flags = r.u32();
            s.count = r.u32();
            // A scene-profile event may hold only surface banks and no takes of its own.
            if (s.mode > 2 || s.flags > 1 || s.count > max_variants ||
                (!s.count && !(scene && s.mode == 2)))
                throw InvalidBundle{};
            for (uint32_t i = 0; i < max_variants; ++i) {
                s.assets[i] = r.u32();
                if (i < s.count && (s.assets[i] >= asset_count ||
                                    (!s.flags && core->assets[s.assets[i]].channels != 1)))
                    throw InvalidBundle{};
                if (i >= s.count && s.assets[i] != 0)
                    throw InvalidBundle{};
            }
            s.gain_min = r.f32();
            s.gain_max = r.f32();
            s.pitch_min = r.f32();
            s.pitch_max = r.f32();
            if (s.gain_min < 0 || s.gain_max < s.gain_min || s.gain_max > 4 ||
                s.pitch_min < 0.125f || s.pitch_max < s.pitch_min || s.pitch_max > 8)
                throw InvalidBundle{};
            s.position = {r.f32(), r.f32(), r.f32()};
            if (!coordinate(s.position.x) || !coordinate(s.position.y) || !coordinate(s.position.z))
                throw InvalidBundle{};
            for (uint32_t slot = 0; slot < 2; ++slot) {
                auto &b = s.bindings[slot];
                const auto enabled = r.u32();
                if (enabled > 1)
                    throw InvalidBundle{};
                b.enabled = enabled != 0;
                b.in_min = r.f32();
                b.in_max = r.f32();
                b.out_min = r.f32();
                b.out_max = r.f32();
                b.curve = r.f32();
                const float low = slot == 0 ? 0.f : 0.125f, high = slot == 0 ? 4.f : 8.f;
                if (!coordinate(b.in_min) || !coordinate(b.in_max) || b.out_min < low ||
                    b.out_min > high || b.out_max < low || b.out_max > high || b.curve < 0.1f ||
                    b.curve > 6.f)
                    throw InvalidBundle{};
            }
            s.gain = s.target_gain = s.bindings[0].enabled ? s.bindings[0].out_min : 1.f;
            s.pitch = s.target_pitch = s.bindings[1].enabled ? s.bindings[1].out_min : 1.f;
            if (scene) {
                auto &b = s.bindings[2];
                const auto enabled = r.u32();
                if (enabled > 1)
                    throw InvalidBundle{};
                b.enabled = enabled != 0;
                b.in_min = r.f32();
                b.in_max = r.f32();
                b.out_min = r.f32();
                b.out_max = r.f32();
                b.curve = r.f32();
                if (!coordinate(b.in_min) || !coordinate(b.in_max) || b.out_min < 0 ||
                    b.out_min > 140 || b.out_max < 0 || b.out_max > 140 || b.curve < 0.1f ||
                    b.curve > 6.f)
                    throw InvalidBundle{};
                // Where each bound property rests before the host publishes its signal.
                const float gain0 = r.f32(), pitch0 = r.f32(), spl0 = r.f32();
                s.spl = r.f32();
                s.rolloff = r.f32();
                s.radius = r.f32();
                s.every_min = r.f32();
                s.every_max = r.f32();
                s.start_min = r.f32();
                s.start_max = r.f32();
                s.fade_in = r.f32();
                s.cooldown = r.f32();
                s.within = r.f32();
                s.room = r.u32();
                s.send = r.f32();
                s.occlusion = r.f32();
                auto &wall = s.bindings[3];
                const auto wall_enabled = r.u32();
                wall.enabled = wall_enabled == 1;
                wall.in_min = r.f32();
                wall.in_max = r.f32();
                wall.out_min = r.f32();
                wall.out_max = r.f32();
                wall.curve = r.f32();
                const float occlusion0 = r.f32();
                if (s.room > core->rooms.size() || s.send < 0 || s.send > 4 || s.occlusion < 0 ||
                    s.occlusion > 1 || wall_enabled > 1 || !coordinate(wall.in_min) ||
                    !coordinate(wall.in_max) || wall.out_min < 0 || wall.out_min > 1 ||
                    wall.out_max < 0 || wall.out_max > 1 || wall.curve < 0.1f || wall.curve > 6.f ||
                    occlusion0 < 0 || occlusion0 > 1)
                    throw InvalidBundle{};
                if (wall.enabled)
                    s.occlusion = occlusion0;
                const auto mask_lo = r.u32(), mask_hi = r.u32();
                const auto strict = r.u32(), random_start = r.u32();
                s.bank_count = r.u32();
                s.zone_mask = uint64_t(mask_lo) | uint64_t(mask_hi) << 32;
                const uint64_t known =
                    core->state_count == 64 ? ~uint64_t(0) : (uint64_t(1) << core->state_count) - 1;
                if (gain0 < 0 || gain0 > 4 || pitch0 < 0.125f || pitch0 > 8 || spl0 < 0 ||
                    spl0 > 140 || s.spl < 0 || s.spl > 140 || s.rolloff < 0 || s.rolloff > 8 ||
                    s.radius < 0 || s.radius > 10000 || s.every_min < 0 ||
                    s.every_max < s.every_min || s.every_max > 86400 || s.start_min < 0 ||
                    s.start_max < s.start_min || s.start_max > 86400 || s.fade_in < 0 ||
                    s.fade_in > 600 || s.cooldown < 0 || s.cooldown > 86400 || s.within < 0 ||
                    s.within > 1000000 || (s.zone_mask & ~known) || strict > 1 ||
                    random_start > 1 || s.bank_count > max_banks ||
                    (s.bank_count && s.mode != 2) || (!s.count && !s.bank_count))
                    throw InvalidBundle{};
                s.zone_strict = strict != 0;
                s.random_start = random_start != 0;
                if (s.bindings[0].enabled)
                    s.gain = s.target_gain = gain0;
                if (s.bindings[1].enabled)
                    s.pitch = s.target_pitch = pitch0;
                if (b.enabled)
                    s.spl = spl0;
                for (uint32_t k = 0; k < s.bank_count; ++k) {
                    auto &bank = s.banks[k];
                    bank.count = r.u32();
                    if (!bank.count || bank.count > max_variants)
                        throw InvalidBundle{};
                    for (uint32_t i = 0; i < max_variants; ++i) {
                        bank.assets[i] = r.u32();
                        if (i < bank.count &&
                            (bank.assets[i] >= asset_count ||
                             (!s.flags && core->assets[bank.assets[i]].channels != 1)))
                            throw InvalidBundle{};
                        if (i >= bank.count && bank.assets[i] != 0)
                            throw InvalidBundle{};
                    }
                }
            }
            s.rng = seed ^ (++index * 0x9e3779b9u);
            if (!s.rng)
                s.rng = 1;
        }
        if (r.remaining != 0)
            throw InvalidBundle{};
        core->initial_sources = core->sources;
        core->synths.assign(core->sources.size(), nullptr);
        core->synth_controls.resize(core->sources.size());
        if (result)
            *result = SATIE_OK;
        return core.release();
    } catch (const std::bad_alloc &) {
        if (result)
            *result = SATIE_OUT_OF_MEMORY;
    } catch (...) {
        if (result)
            *result = SATIE_INVALID_BUNDLE;
    }
    return nullptr;
}
void satie_destroy(satie_runtime *r) {
    delete r;
}
satie_result satie_attach_synth(satie_runtime *r, uint32_t source, const double *program, size_t count) {
    if (!r || !program || source >= r->sources.size() || r->initialized || r->last_enqueued_frame != 0 ||
        r->commands.front())
        return SATIE_INVALID_ARGUMENT;
    const auto &s = r->sources[source];
    // A loop only: an event or a one-shot is a take that starts and ends.
    if (s.mode != 0 || r->synths[source])
        return SATIE_INVALID_ARGUMENT;
    auto *synth = satie_synth_create(program, count, double(r->rate), s.flags ? 2 : 1);
    if (!synth)
        return SATIE_INVALID_BUNDLE;
    // Takes are evened to one loudness when a scene is compiled; a synthesizer evens itself as it plays.
    satie_synth_set(synth, SATIE_SYNTH_EVEN_LOUDNESS, 1);
    r->synths[source] = synth;
    return SATIE_OK;
}
satie_result satie_synth_follow(satie_runtime *r, uint32_t source, uint32_t slot, float rest, uint32_t bound,
                                float in_min, float in_max, float out_min, float out_max, float curve) {
    if (!r || source >= r->sources.size() || !r->synths[source] || (slot != 4 && slot != 5) || r->initialized ||
        r->last_enqueued_frame != 0 || r->commands.front())
        return SATIE_INVALID_ARGUMENT;
    for (const float v : {rest, in_min, in_max, out_min, out_max, curve})
        if (!std::isfinite(v))
            return SATIE_INVALID_ARGUMENT;
    if (rest != satie_runtime::synth_limit(slot, rest) || (bound && !(curve > 0 && curve <= 16)))
        return SATIE_INVALID_ARGUMENT;
    auto &controls = r->synth_controls[source];
    controls.rest[slot - 4] = rest;
    auto &b = controls.bindings[slot - 4];
    b = Binding{};
    if (bound) {
        b.enabled = true;
        b.in_min = in_min;
        b.in_max = in_max;
        b.out_min = out_min;
        b.out_max = out_max;
        b.curve = curve;
    }
    satie_synth_set(r->synths[source], slot == 4 ? SATIE_SYNTH_BRIGHTNESS : SATIE_SYNTH_TEMPO, rest);
    return SATIE_OK;
}
uint32_t satie_source_count(const satie_runtime *r) {
    return r ? uint32_t(r->sources.size()) : 0;
}
uint32_t satie_latency_frames(const satie_runtime *r) {
    return r && r->limiter ? r->lookahead : 0;
}
satie_result satie_enqueue(satie_runtime *r, const satie_command *c) {
    if (!r || !c || c->kind < SATIE_TRIGGER || c->kind > SATIE_OCCLUSION)
        return SATIE_INVALID_ARGUMENT;
    if (c->kind == SATIE_STATE && (r->version < 2 || c->slot > r->state_count))
        return SATIE_INVALID_ARGUMENT;
    for (const auto v : c->value)
        if (!coordinate(v))
            return SATIE_INVALID_ARGUMENT;
    if (c->kind == SATIE_LISTENER) {
        const double norm = double(c->value[3]) * c->value[3] + double(c->value[4]) * c->value[4] +
                            double(c->value[5]) * c->value[5];
        if (std::abs(norm - 1.0) > 0.001)
            return SATIE_INVALID_ARGUMENT;
    } else if (c->kind != SATIE_STATE) {
        if (c->source >= r->sources.size())
            return SATIE_INVALID_ARGUMENT;
        const auto &s = r->sources[c->source];
        // Only immutable descriptor fields are read by the producer.
        if ((c->kind == SATIE_TRIGGER || c->kind == SATIE_TRIGGER_GAIN) &&
            (s.mode != 2 || !c->sequence || c->slot > s.bank_count))
            return SATIE_INVALID_ARGUMENT;
        // The occurrence's gain is 0..1; the emitting body a whole number that a float holds exactly.
        if (c->kind == SATIE_TRIGGER_GAIN &&
            (!(c->value[3] >= 0 && c->value[3] <= 1) || !(c->value[4] >= 0 && c->value[4] <= 16777215.f) ||
             c->value[4] != std::floor(c->value[4])))
            return SATIE_INVALID_ARGUMENT;
        if (c->kind == SATIE_OCCLUSION &&
            (r->version < 2 || s.flags || s.bindings[3].enabled || !(c->value[0] >= 0 && c->value[0] <= 1) ||
             !(c->value[1] >= 0 && c->value[1] <= 1)))
            return SATIE_INVALID_ARGUMENT;
        if (c->kind == SATIE_START_SOURCE && s.mode == 2)
            return SATIE_INVALID_ARGUMENT;
        if (c->kind == SATIE_CONTROL) {
            // Slots 4 and 5 belong to a source's synthesizer: brightness 0.05 to 8, tempo 0.1 to 4.
            if (c->slot == 4 || c->slot == 5) {
                if (!r->synths[c->source])
                    return SATIE_INVALID_ARGUMENT;
                // A bound slot takes any measurement; an unbound one takes the multiplier itself, in range.
                if (!r->synth_controls[c->source].bindings[c->slot - 4].enabled &&
                    c->value[0] != satie_runtime::synth_limit(c->slot, c->value[0]))
                    return SATIE_INVALID_ARGUMENT;
            } else if (c->slot > 3 || !s.bindings[c->slot].enabled)
                return SATIE_INVALID_ARGUMENT;
        }
        if (c->kind == SATIE_MONITOR && !(c->value[0] >= 0 && c->value[0] <= 4))
            return SATIE_INVALID_ARGUMENT;
        if (c->kind == SATIE_ROOM_SEND &&
            (r->version < 2 || !s.room || c->value[0] < 0 || c->value[0] > 4))
            return SATIE_INVALID_ARGUMENT;
    }
    if (c->frame < r->last_enqueued_frame)
        return SATIE_OUT_OF_ORDER;
    if (!r->commands.push(*c))
        return SATIE_CAPACITY;
    r->last_enqueued_frame = c->frame;
    return SATIE_OK;
}
} // extern "C"
namespace {
// One renderer, two outputs. `stereo` set: the finished mix. `stereo` null: object
// output into the runtime's own blocks (voices unpanned, flat voices to ambient).
void render_frames(satie_runtime *r, float *stereo, uint32_t frames, const float *input = nullptr) {
    const bool objects = stereo == nullptr;
    if (!r->initialized) {
        for (uint32_t i = 0; i < r->sources.size(); ++i) {
            auto &s = r->sources[i];
            if (s.mode == 2)
                continue;
            if (r->version >= 2)
                s.next_fire = r->frames_from(s, s.start_min, s.start_max);
            else
                r->start(i, s.position);
        }
        r->initialized = true;
    }
    for (auto &s : r->sources)
        s.peak = 0;
    uint32_t consumed = 0;
    for (uint32_t f = 0; f < frames; ++f, ++r->stats.frame) {
        while (consumed < 1024) {
            const auto *c = r->commands.front();
            if (!c || c->frame > r->stats.frame)
                break;
            r->apply(*c);
            r->commands.pop();
            ++consumed;
        }
        if (r->version >= 2) {
            // Scheduled starts land on their exact frame; the level window, state
            // gates and distance run on a fixed grid of the sample clock, so the
            // render block size never changes the output.
            for (uint32_t i = 0; i < r->sources.size(); ++i)
                if (r->sources[i].next_fire == r->stats.frame)
                    r->fire(i);
            if (r->stats.frame % control_period == 0)
                r->control_tick();
        }
        for (auto &s : r->sources) {
            s.gain += (s.target_gain - s.gain) * r->smoothing;
            s.pitch += (s.target_pitch - s.pitch) * r->smoothing;
            s.monitor += (s.target_monitor - s.monitor) * r->smoothing;
            if (std::abs(s.gain) < 1e-20f)
                s.gain = 0;
        }
        float left = 0, right = 0, object_sum = 0;
        for (uint32_t vi = 0; vi < r->voices.size(); ++vi) {
            auto &v = r->voices[vi];
            if (objects)
                r->frame_voices[vi] = 0;
            if (!v.active)
                continue;
            auto &s = r->sources[v.source];
            const auto &a = r->assets[v.asset];
            const auto i = uint32_t(v.cursor);
            const auto j = i + 1 < a.frames ? i + 1 : (s.mode == 0 ? 0 : i);
            const float t = float(v.cursor - i);
            // A source with a synthesizer takes its samples from it; the take stays in the bundle unplayed.
            satie_synth *const synth = r->synths[v.source];
            float synth_left = 0, synth_right = 0;
            if (synth) {
                satie_synth_set(synth, SATIE_SYNTH_PITCH, double(v.pitch) * s.pitch);
                satie_synth_render(synth, &synth_left, s.flags ? &synth_right : nullptr, 1);
            }
            const float raw = synth ? synth_left
                : input
                ? (std::isfinite(input[f]) ? std::clamp(input[f], -16.f, 16.f) : 0.f)
                : a.pcm[size_t(i) * a.channels] * (1 - t) + a.pcm[size_t(j) * a.channels] * t;
            const float rr = synth ? (s.flags ? synth_right : synth_left)
                             : a.channels == 2
                                 ? a.pcm[size_t(i) * 2 + 1] * (1 - t) + a.pcm[size_t(j) * 2 + 1] * t
                                 : raw;
            float l = raw;
            if (r->version >= 2) {
                v.level += (v.target_level - v.level) * r->smoothing;
                if (!s.flags) {
                    // The muffle, then the room send taken after it: a wall muffles the
                    // reverberant path too.
                    v.lowpass_a = (1 - v.muffle) * raw + v.muffle * v.lowpass_a;
                    v.lowpass_b = (1 - v.muffle) * v.lowpass_a + v.muffle * v.lowpass_b;
                    if (std::abs(v.lowpass_b) < 1e-20f)
                        v.lowpass_a = v.lowpass_b = 0;
                    l = v.lowpass_b;
                    if (s.room) {
                        v.send_level += (v.target_send - v.send_level) * r->smoothing;
                        r->rooms[s.room - 1].input += l * v.gain * s.gain * s.monitor * v.send_level;
                    }
                }
            }
            const float gain = v.gain * s.gain * (r->version >= 2 ? v.level : 1.f) * s.monitor;
            s.peak = std::max(s.peak, std::max(std::abs(l * gain), s.flags ? std::abs(rr * gain) : 0.f));
            if (s.flags) {
                left += l * gain;
                right += rr * gain;
            } else if (objects) {
                // The host's spatializer does direction. Level and distance are already in the gain.
                r->frame_voices[vi] = l * gain;
                object_sum += l * gain;
            } else {
                const auto &p = s.mode == 0 ? s.position : v.position;
                const float dx = p.x - r->listener.x, dy = p.y - r->listener.y,
                            dz = p.z - r->listener.z;
                const float distance = std::sqrt(dx * dx + dy * dy + dz * dz);
                const float pan =
                    distance > 1e-6f
                        ? std::clamp((dx * r->right.x + dy * r->right.y + dz * r->right.z) /
                                         distance,
                                     -1.f, 1.f)
                        : 0;
                const float angle = (pan + 1) * 0.5f * half_pi;
                // Version 1 attenuates here; the scene profile's distance law is inside the level.
                const float attenuated = r->version >= 2 ? l * gain : l * gain / std::max(1.f, distance);
                left += attenuated * std::cos(angle);
                right += attenuated * std::sin(angle);
            }
            v.cursor += input || synth ? 0.0 : double(v.pitch) * s.pitch * r->asset_rate / r->rate;
            if (v.cursor >= a.frames) {
                if (s.mode == 0)
                    v.cursor = std::fmod(v.cursor, double(a.frames));
                else
                    v.active = false;
            }
        }
        // Each room's return is diffuse: it joins the mix unpanned (the ambient stream in object output).
        for (auto &room : r->rooms)
            room.step(left, right);
        if (r->limiter) {
            // Store this frame, read the one from `lookahead` frames ago, and hold the
            // gain at the lowest any frame still inside the delay asks for.
            const uint32_t at = r->ring_at;
            // In object output the true mix is the host's, so the peak is estimated as if
            // every voice were dead ahead; one gain then holds all the streams together.
            const float peak = std::max(std::abs(left + object_sum), std::abs(right + object_sum));
            const float out_left = r->delayed[2 * at], out_right = r->delayed[2 * at + 1];
            if (objects)
                for (uint32_t vi = 0; vi < r->voices.size(); ++vi) {
                    float &slot = r->voice_delay[size_t(vi) * r->lookahead + at];
                    const float out = slot;
                    slot = r->frame_voices[vi];
                    r->frame_voices[vi] = out;
                }
            r->delayed[2 * at] = left;
            r->delayed[2 * at + 1] = right;
            r->wanted[at] = peak > limiter_threshold ? limiter_threshold / peak : 1.f;
            r->ring_at = at + 1 == r->lookahead ? 0 : at + 1;
            float lowest = 1;
            for (uint32_t i = 0; i < r->lookahead; ++i)
                lowest = std::min(lowest, r->wanted[i]);
            r->limiter_gain += (lowest - r->limiter_gain) *
                               (lowest < r->limiter_gain ? r->limiter_attack : r->limiter_release);
            left = out_left * r->limiter_gain;
            right = out_right * r->limiter_gain;
            if (objects)
                for (uint32_t vi = 0; vi < r->voices.size(); ++vi)
                    r->frame_voices[vi] *= r->limiter_gain;
        }
        if (objects) {
            for (uint32_t vi = 0; vi < r->voices.size(); ++vi)
                r->voice_block[size_t(vi) * 4096 + f] = r->frame_voices[vi];
            r->ambient_block[2 * f] = left;
            r->ambient_block[2 * f + 1] = right;
            continue;
        }
        if (std::abs(left) > 1)
            increment(r->stats.clipped_samples);
        if (std::abs(right) > 1)
            increment(r->stats.clipped_samples);
        stereo[2 * f] = std::clamp(left, -1.f, 1.f);
        stereo[2 * f + 1] = std::clamp(right, -1.f, 1.f);
    }
    r->stats.active_voices = 0;
    for (const auto &v : r->voices)
        if (v.active)
            ++r->stats.active_voices;
}
} // namespace
extern "C" {
satie_result satie_render(satie_runtime *r, float *stereo, uint32_t frames) {
    if (!r || !stereo || !frames || frames > 4096 || r->stats.frame > UINT64_MAX - frames ||
        (r->render_mode != 0 && r->render_mode != 1))
        return SATIE_INVALID_ARGUMENT;
    r->render_mode = 1;
    render_frames(r, stereo, frames);
    return SATIE_OK;
}
satie_result satie_render_input(satie_runtime *r, const float *mono, float *stereo, uint32_t frames) {
    if (!r || !mono || !stereo || !frames || frames > 4096 || r->stats.frame > UINT64_MAX - frames ||
        r->version < 2 || r->sources.size() != 1 || r->sources[0].mode != 0 ||
        r->sources[0].flags || r->sources[0].start_max != 0 ||
        (r->render_mode != 0 && r->render_mode != 3) || r->objects)
        return SATIE_INVALID_ARGUMENT;
    r->render_mode = 3;
    render_frames(r, stereo, frames, mono);
    return SATIE_OK;
}
satie_result satie_rewind(satie_runtime *r) {
    if (!r)
        return SATIE_INVALID_ARGUMENT;
    // Element copies into already allocated storage; no allocation or destruction.
    std::copy(r->initial_sources.begin(), r->initial_sources.end(), r->sources.begin());
    std::fill(r->voices.begin(), r->voices.end(), Voice{});
    for (auto *synth : r->synths) {
        if (!synth)
            continue;
        satie_synth_reset(synth);
    }
    for (size_t i = 0; i < r->synths.size(); ++i) {
        if (!r->synths[i])
            continue;
        satie_synth_set(r->synths[i], SATIE_SYNTH_BRIGHTNESS, r->synth_controls[i].rest[0]);
        satie_synth_set(r->synths[i], SATIE_SYNTH_TEMPO, r->synth_controls[i].rest[1]);
    }
    while (r->commands.front())
        r->commands.pop();
    r->last_enqueued_frame = 0;
    r->listener = {};
    r->right = {1, 0, 0};
    r->stats = {};
    r->state = 0;
    r->initialized = r->window_primed = false;
    r->window_top = r->window_floor_db;
    r->ring_at = r->block_frames = 0;
    r->limiter_gain = 1;
    r->delayed.fill(0);
    r->wanted.fill(1);
    for (auto *v : {&r->voice_block, &r->ambient_block, &r->voice_delay, &r->frame_voices})
        std::fill(v->begin(), v->end(), 0.f);
    // Keep generation counters monotonic so object hosts see restarted voices.
    for (auto &room : r->rooms) {
        for (auto &line : room.lines)
            std::fill(line.begin(), line.end(), 0.f);
        room.at.fill(0);
        room.lowpass.fill(0);
        room.mix.fill(0);
        room.input = 0;
    }
    return SATIE_OK;
}
satie_result satie_enable_objects(satie_runtime *r) {
    if (!r || r->version < 2 || r->render_mode != 0 || r->objects)
        return SATIE_INVALID_ARGUMENT;
    try {
        const size_t n = r->voices.size();
        r->voice_block.assign(n * 4096, 0.f);
        r->ambient_block.assign(2 * 4096, 0.f);
        r->voice_delay.assign(n * std::max<uint32_t>(1, r->lookahead), 0.f);
        r->frame_voices.assign(n, 0.f);
        r->generation.assign(n, 0);
    } catch (const std::bad_alloc &) {
        return SATIE_OUT_OF_MEMORY;
    }
    r->objects = true;
    return SATIE_OK;
}
uint32_t satie_voice_capacity(const satie_runtime *r) {
    return r ? uint32_t(r->voices.size()) : 0;
}
satie_result satie_render_objects(satie_runtime *r, uint32_t frames) {
    if (!r || !r->objects || !frames || frames > 4096 || r->stats.frame > UINT64_MAX - frames ||
        r->render_mode == 1)
        return SATIE_INVALID_ARGUMENT;
    r->render_mode = 2;
    render_frames(r, nullptr, frames);
    r->block_frames = frames;
    return SATIE_OK;
}
const float *satie_voice_block(const satie_runtime *r, uint32_t slot) {
    return r && r->objects && slot < r->voices.size() ? r->voice_block.data() + size_t(slot) * 4096
                                                     : nullptr;
}
const float *satie_ambient_block(const satie_runtime *r) {
    return r && r->objects ? r->ambient_block.data() : nullptr;
}
satie_result satie_get_voices(const satie_runtime *r, satie_voice *out, uint32_t capacity) {
    if (!r || !out || !r->objects || capacity < r->voices.size())
        return SATIE_INVALID_ARGUMENT;
    for (size_t i = 0; i < r->voices.size(); ++i) {
        const auto &v = r->voices[i];
        const auto &s = r->sources[v.source];
        const auto &p = s.mode == 0 ? s.position : v.position;
        out[i] = {v.active ? 1u : 0u, r->generation[i], v.source, s.flags ? 1u : 0u, {p.x, p.y, p.z}, 0};
    }
    return SATIE_OK;
}
satie_result satie_get_levels(const satie_runtime *r, float *peaks, uint32_t capacity) {
    if (!r || !peaks || capacity < r->sources.size())
        return SATIE_INVALID_ARGUMENT;
    for (size_t i = 0; i < r->sources.size(); ++i)
        peaks[i] = r->sources[i].peak;
    return SATIE_OK;
}
satie_result satie_get_stats(const satie_runtime *r, satie_stats *stats) {
    if (!r || !stats)
        return SATIE_INVALID_ARGUMENT;
    *stats = r->stats;
    return SATIE_OK;
}
}
