// Generated from packages/satie-core/src/contacts.cpp by scripts/build-unity-package.mts. Do not edit.
// The contact layer for native hosts: src/engine/integration/ContactAudio.ts in C++.
// Keep the two in step: tests/contacts.test.ts runs one recorded sequence of reports through
// both and requires the same decisions. The numbers come from contact_law.gen.hpp, which is
// generated from the web runtime's table (scripts/export-contact-law.mts).
// ---- satie/contacts.h ----
#ifndef SATIE_CONTACTS_H
#define SATIE_CONTACTS_H
/*
 * The contact layer: the law between a physics engine and sound, for native hosts (ABI 7).
 *
 * It is src/engine/integration/ContactAudio.ts in C++, with the same numbers (src/contact_law.gen.hpp
 * is generated from the web runtime's table). A host adapter reports what its solver resolved: an
 * impact with its closing speed, two things still touching with their sliding and rolling speed, a
 * foot coming down. This layer decides what is heard: which bank, how loud, what is too slow or too
 * soon to sound, what merges when a pile collapses, when a slide or a roll starts and stops.
 *
 * It decides; it does not play. After each update the host drains the decisions and sends them the
 * way it sends everything else: an event becomes SATIE_TRIGGER_GAIN on each answering source, a
 * signal becomes SATIE_CONTROL on each bound source. A satie_contacts object is independent of any
 * satie_runtime, so a loader that plays samples itself can use it too.
 *
 * One thread (the game's physics thread). Declaring and registering allocate; reporting, updating
 * and draining do not, once every event, signal, material and body is declared. Speeds are metres
 * per second, times seconds on the host's simulation clock, positions the host's own coordinates.
 */
#include <stddef.h>
#include <stdint.h>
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
#ifdef __cplusplus
extern "C" {
#endif

typedef struct satie_contacts satie_contacts;
/* "No such thing": a body the layer does not know, a material nobody named, an undeclared event. */
#define SATIE_CONTACT_NONE 0xFFFFFFFFu

typedef enum satie_foot_kind { SATIE_FOOT_STEP = 0, SATIE_FOOT_LAND = 1 } satie_foot_kind;

/* One sound to fire. `event` and `surface` index what the host declared; surface -1 = no surface text. */
typedef struct satie_contact_event {
    uint32_t event;
    int32_t surface;
    uint32_t body;     /* the body that sounds: the emitter for the core's cooldown */
    uint32_t sequence; /* rises by one per fired sound */
    float gain;        /* 0..1, the trigger's gain */
    float position[3];
    double time;
} satie_contact_event;

/* One signal value to publish; `signal` indexes what the host declared. */
typedef struct satie_contact_signal {
    uint32_t signal;
    float value;
} satie_contact_signal;

/* One impact at or above the gate speed, for the game's own consequences (a crate that breaks).
 * One per registered body of the pair, whether or not it sounds, before debounce. */
typedef struct satie_contact_hit {
    uint32_t body, other; /* other = SATIE_CONTACT_NONE when it is not registered */
    float speed;
    float reserved;
} satie_contact_hit;

typedef struct satie_contact_stats {
    uint32_t impacts, fired, below_speed, debounced, merged, fallbacks, undeclared, steps;
    uint32_t overflow; /* decisions dropped because the host did not drain (capacity 1024 each) */
} satie_contact_stats;

SATIE_API satie_contacts *satie_contacts_create(void);
SATIE_API void satie_contacts_destroy(satie_contacts *contacts);

/* An event the scene answers and the surface texts it has banks for ("metal hard"), in the host's
 * order. Returns its index; declaring a name again replaces its surfaces and keeps the index. */
SATIE_API uint32_t satie_contacts_event(satie_contacts *contacts, const char *name,
                                        const char *const *surfaces, uint32_t count);
/* A signal the scene follows. Returns its index. */
SATIE_API uint32_t satie_contacts_signal(satie_contacts *contacts, const char *name);
/* A material by name, for the reports that carry one. Any name is accepted; one the law's table
 * does not know counts as hard enough to ring and of average roughness. */
SATIE_API uint32_t satie_contacts_material(satie_contacts *contacts, const char *name);
/* Register or replace a body; the handle of an id never changes. `sounds` 0: it is hit but does not
 * sound itself (the ground, a wall). `full_impact_speed` and `full_roll_speed` 0: the law's.
 * `wheeled`: it rolls on wheels, so travel along the ground is a roll and only a skid is a slide.
 * `impact_event` (may be NULL): an event of its own fired with every impact, at the same level.
 * A sounding body's slide and roll signals are published at rest at once. */
SATIE_API uint32_t satie_contacts_body(satie_contacts *contacts, const char *id, const char *material,
                                       uint32_t sounds, uint32_t wheeled, float full_impact_speed,
                                       float full_roll_speed, const char *impact_event);
SATIE_API void satie_contacts_remove_body(satie_contacts *contacts, uint32_t body);

/* One resolved collision; `speed` is the closing speed along the contact normal. `other` is the
 * other body's handle when it is registered, else SATIE_CONTACT_NONE with `other_material`. Queued
 * until update. */
SATIE_API satie_result satie_contacts_impact(satie_contacts *contacts, uint32_t body, uint32_t other,
                                             uint32_t other_material, float x, float y, float z,
                                             double speed, double time);
/* Each step while two things stay in contact; when the calls stop, the loops release.
 * `skid_speed` is read for a wheeled body only (negative = not known, taken as 0). */
SATIE_API satie_result satie_contacts_touching(satie_contacts *contacts, uint32_t body, uint32_t other,
                                               uint32_t other_material, double slide_speed,
                                               double roll_speed, double skid_speed, double time);
/* A foot coming down: the surface picks the bank, the motion the level. `normal_speed` negative =
 * not known. Decided at once; returns 1 when a sound was queued for the next drain. */
SATIE_API uint32_t satie_contacts_footstep(satie_contacts *contacts, uint32_t body, uint32_t kind,
                                           uint32_t surface, float x, float y, float z, double speed,
                                           double normal_speed, double time);
/* Once per simulation step, after the reports: decides the queued impacts, eases and releases the loops. */
SATIE_API satie_result satie_contacts_update(satie_contacts *contacts, double time);

/* Drain what was decided, oldest first. Each returns how many it wrote and removes them. */
SATIE_API uint32_t satie_contacts_events(satie_contacts *contacts, satie_contact_event *out, uint32_t capacity);
SATIE_API uint32_t satie_contacts_signals(satie_contacts *contacts, satie_contact_signal *out, uint32_t capacity);
SATIE_API uint32_t satie_contacts_hits(satie_contacts *contacts, satie_contact_hit *out, uint32_t capacity);
/* The next warning as "<kind>: <sentence>" (kinds: event-undeclared, material-fallback,
 * signal-undeclared, body-unknown), each distinct problem once. Returns its length, 0 when none. */
SATIE_API uint32_t satie_contacts_warning(satie_contacts *contacts, char *text, uint32_t capacity);
SATIE_API satie_result satie_contacts_get_stats(const satie_contacts *contacts, satie_contact_stats *stats);

#ifdef __cplusplus
}
#endif
#endif

// ---- end of satie/contacts.h ----
// ---- contact_law.gen.hpp ----
// GENERATED from src/engine/integration/ContactMaterials.ts by scripts/export-contact-law.mts.
// Do not edit: change the table there and run `npx tsx scripts/export-contact-law.mts`.
// packages/satie-core/tests/contact-law.test.ts fails when this file is stale.

namespace satie_contact_law {
inline constexpr char impact_event[] = "impact";
inline constexpr char default_material[] = "default";
inline constexpr char tier_separator[] = " ";
inline constexpr char soft_tier[] = "soft";
inline constexpr char hard_tier[] = "hard";
inline constexpr char slide_suffix[] = "_slide";
inline constexpr char roll_suffix[] = "_roll";
inline constexpr char step_event[] = "step";
inline constexpr char land_event[] = "land";
inline constexpr double min_impact_speed = 1.78;
inline constexpr double full_impact_speed = 8.13;
inline constexpr double body_debounce_s = 0.05;
inline constexpr double merge_above = 4.0;
inline constexpr double hard_impact_speed = 4.0;
inline constexpr double soft_below = 0.4;
inline constexpr double loop_floor = 0.1;
inline constexpr double loop_hold_s = 0.1;
inline constexpr double full_slide_speed = 3.0;
inline constexpr double full_roll_speed = 4.0;
inline constexpr double loop_smooth_s = 0.08;
inline constexpr double walk_step_gain = 0.55;
inline constexpr double walk_speed = 1.4;
inline constexpr double run_speed = 5.0;
inline constexpr double full_land_speed = 6.0;
inline constexpr double min_land_gain = 0.3;
struct Material {
    const char *name;
    double hardness, roughness;
};
inline constexpr Material materials[] = {
    {"concrete", 0.95, 0.7},
    {"stone", 0.95, 0.7},
    {"flagstone", 0.9, 0.6},
    {"gravel", 0.6, 1.0},
    {"sand", 0.2, 0.8},
    {"dirt", 0.35, 0.7},
    {"grass", 0.2, 0.5},
    {"mud", 0.1, 0.3},
    {"wood", 0.6, 0.4},
    {"metal", 0.9, 0.2},
    {"carpet", 0.1, 0.5},
    {"tile", 0.9, 0.1},
    {"water", 0.05, 0.0},
    {"snow", 0.1, 0.4},
    {"glass", 0.9, 0.05},
    {"plastic", 0.5, 0.2},
    {"fabric", 0.05, 0.3},
};
inline constexpr Material unknown_material = {"", 0.7, 0.5};
} // namespace satie_contact_law

// ---- end of contact_law.gen.hpp ----
#include <algorithm>
#include <cmath>
#include <cstring>
#include <limits>
#include <new>
#include <string>
#include <unordered_set>
#include <vector>

namespace {
namespace law = satie_contact_law;
constexpr uint32_t none = SATIE_CONTACT_NONE;
constexpr size_t queue_capacity = 1024;
constexpr size_t max_names = 4096;
constexpr double never_touched = -std::numeric_limits<double>::infinity();

// What an event fires with for one wanted surface, worked out when the tables change so that a
// report compares numbers and never builds a string.
struct Resolved {
    uint32_t event = none;
    int32_t surface = -1;
    bool undeclared = false, fell_back = false;
    std::string key, message; // the warning, said once per distinct key
};
struct Event {
    std::string name;
    std::vector<std::string> surfaces;
};
struct Material {
    std::string name;
    double hardness = law::unknown_material.hardness, roughness = law::unknown_material.roughness;
};
struct Loop {
    double slide_target = 0, roll_target = 0, slide = 0, roll = 0, sent_slide = 0, sent_roll = 0;
    double touched_at = never_touched;
};
struct Body {
    std::string id, impact_event, slide_name, roll_name;
    uint32_t material = none;
    bool registered = false, sounds = true, wheeled = false, has_loop = false, has_last = false, warned_removed = false;
    double full_impact_speed = 0, full_roll_speed = 0, last_impact = 0;
    Resolved impact[2], own; // soft, hard; and its own event
    uint32_t slide_signal = none, roll_signal = none;
    Loop loop;
};
struct Pending {
    uint32_t body = none, event = none;
    int32_t surface = -1;
    double gain = 0, time = 0;
    float x = 0, y = 0, z = 0;
    bool live = false;
};
double ease(double current, double target, double k) noexcept {
    const double next = current + (target - current) * k;
    return std::abs(target - next) < 0.005 ? target : next;
}
template <typename T> uint32_t drain(std::vector<T> &queue, T *out, uint32_t capacity) {
    if (!out || !capacity)
        return 0;
    const size_t n = std::min<size_t>(capacity, queue.size());
    std::copy(queue.begin(), queue.begin() + long(n), out);
    queue.erase(queue.begin(), queue.begin() + long(n)); // erase moves; it never allocates
    return uint32_t(n);
}
} // namespace

struct satie_contacts {
    std::vector<Event> events;
    std::vector<std::string> signals;
    std::vector<Material> materials;
    std::vector<Body> bodies;
    std::vector<uint32_t> loop_order; // bodies in the order their loops began, as the web layer walks them
    std::vector<Resolved> foot[2];    // per foot kind: one per material, then one for "no surface"
    std::vector<Pending> pending;
    size_t pending_count = 0;
    std::vector<satie_contact_event> out_events;
    std::vector<satie_contact_signal> out_signals;
    std::vector<satie_contact_hit> out_hits;
    std::vector<std::string> warnings;
    std::unordered_set<std::string> warned;
    satie_contact_stats stats{};
    bool dirty = true, has_update = false, warned_unknown_body = false;
    double last_update = 0;
    uint32_t sequence = 0;

    satie_contacts() {
        pending.resize(queue_capacity);
        out_events.reserve(queue_capacity);
        out_signals.reserve(queue_capacity);
        out_hits.reserve(queue_capacity);
    }
    uint32_t find_event(const std::string &name) const {
        for (size_t i = 0; i < events.size(); ++i)
            if (events[i].name == name)
                return uint32_t(i);
        return none;
    }
    uint32_t find_signal(const std::string &name) const {
        for (size_t i = 0; i < signals.size(); ++i)
            if (signals[i] == name)
                return uint32_t(i);
        return none;
    }
    static std::string surface_text(const std::string &material, bool hard) {
        return material + law::tier_separator + (hard ? law::hard_tier : law::soft_tier);
    }
    // The text an event fires with: the first candidate the event declares, else its first declared
    // surface, so every contact resolves to a sound and the gap is reported.
    Resolved resolve(const std::string &event, const std::vector<std::string> &candidates) const {
        Resolved r;
        r.event = find_event(event);
        if (r.event == none) {
            r.undeclared = true;
            r.key = std::string("event") + '\0' + event;
            r.message = "event-undeclared: the scene declares no event \"" + event + "\", so nothing can sound for it.";
            return r;
        }
        const auto &declared = events[r.event].surfaces;
        if (declared.empty())
            return r;
        const std::string wanted = candidates.empty() ? std::string() : candidates[0];
        std::string used = declared[0];
        r.surface = 0;
        r.fell_back = true;
        for (size_t i = 0; i < candidates.size(); ++i) {
            const auto found = std::find(declared.begin(), declared.end(), candidates[i]);
            if (found == declared.end())
                continue;
            r.surface = int32_t(found - declared.begin());
            r.fell_back = i > 0;
            used = candidates[i];
            break;
        }
        if (r.fell_back) {
            r.key = std::string("fallback") + '\0' + event + '\0' + wanted;
            r.message = "material-fallback: the event \"" + event + "\" has no bank for \"" + wanted + "\"; it plays \"" + used + "\".";
        }
        return r;
    }
    // Everything a report looks up, rebuilt when an event, a signal, a material or a body changed.
    void rebuild() {
        if (!dirty)
            return;
        for (auto &b : bodies) {
            if (!b.registered)
                continue;
            const std::string &m = materials[b.material].name;
            for (int hard = 0; hard < 2; ++hard)
                b.impact[hard] = resolve(law::impact_event, {surface_text(m, hard != 0), surface_text(m, hard == 0),
                                                             surface_text(law::default_material, hard != 0),
                                                             surface_text(law::default_material, hard == 0)});
            b.own = b.impact_event.empty() ? Resolved{} : resolve(b.impact_event, {});
            b.slide_signal = find_signal(b.slide_name);
            b.roll_signal = find_signal(b.roll_name);
        }
        for (int kind = 0; kind < 2; ++kind) {
            const std::string event = kind == SATIE_FOOT_LAND ? law::land_event : law::step_event;
            foot[kind].clear();
            for (const auto &m : materials)
                foot[kind].push_back(resolve(event, {m.name, m.name}));
            foot[kind].push_back(resolve(event, {}));
        }
        dirty = false;
    }
    void warn(const std::string &key, const std::string &message) {
        if (warned.count(key))
            return;
        warned.insert(key);
        warnings.push_back(message);
    }
    // Counts and reports what a resolution found. False: nothing can sound.
    bool use(const Resolved &r) {
        if (r.undeclared) {
            if (stats.undeclared != UINT32_MAX)
                ++stats.undeclared;
            warn(r.key, r.message);
            return false;
        }
        if (r.fell_back) {
            ++stats.fallbacks;
            warn(r.key, r.message);
        }
        return true;
    }
    Body *known(uint32_t handle) {
        if (handle < bodies.size() && bodies[handle].registered)
            return &bodies[handle];
        if (handle < bodies.size()) { // a body that was removed: named, once
            auto &gone = bodies[handle];
            if (!gone.warned_removed) {
                gone.warned_removed = true;
                warnings.push_back("body-unknown: a contact was reported for \"" + gone.id + "\", which was removed; it is ignored.");
            }
            return nullptr;
        }
        if (!warned_unknown_body) {
            warned_unknown_body = true;
            warnings.push_back("body-unknown: a contact was reported for a body that is not registered; it is ignored.");
        }
        return nullptr;
    }
    Body *registered(uint32_t handle) {
        return handle < bodies.size() && bodies[handle].registered ? &bodies[handle] : nullptr;
    }
    const Material &material_of(uint32_t handle) const {
        static const Material unknown{};
        return handle < materials.size() ? materials[handle] : unknown;
    }
    void begin_loop(uint32_t handle, double touched_at) {
        auto &b = bodies[handle];
        b.has_loop = true;
        b.loop = Loop{};
        b.loop.touched_at = touched_at;
        loop_order.push_back(handle);
    }
    void send_signal(uint32_t signal, double value) {
        if (out_signals.size() >= queue_capacity) {
            ++stats.overflow;
            return;
        }
        out_signals.push_back({signal, float(value)});
    }
    double publish(const Body &b, bool roll, double value, double sent) {
        if (std::abs(value - sent) < 0.01 && !(value == 0 && sent != 0))
            return sent;
        const uint32_t signal = roll ? b.roll_signal : b.slide_signal;
        if (signal == none) {
            const std::string &name = roll ? b.roll_name : b.slide_name;
            if (!warned.count(name)) // the key is the name alone: no other warning uses a bare signal name
                warn(name, "signal-undeclared: the scene follows no signal \"" + name + "\", so this body's loop is not driven.");
            return value;
        }
        send_signal(signal, value);
        return value;
    }
    void push(uint32_t body, const Resolved &r, double gain, float x, float y, float z, double time) {
        if (pending_count >= pending.size()) {
            ++stats.overflow;
            return;
        }
        pending[pending_count++] = {body, r.event, r.surface, gain, time, x, y, z, true};
    }
    void queue(uint32_t handle, uint32_t other_material, bool other_known, float x, float y, float z, double speed, double time) {
        auto &b = bodies[handle];
        if (b.has_last && time - b.last_impact < law::body_debounce_s) {
            ++stats.debounced;
            return;
        }
        b.has_last = true;
        b.last_impact = time;
        const double hardness = other_known ? material_of(other_material).hardness : law::unknown_material.hardness;
        const bool hard = !(speed < law::hard_impact_speed || hardness < law::soft_below);
        const double full = b.full_impact_speed > 0 ? b.full_impact_speed : law::full_impact_speed;
        const double gain = std::min(1.0, (speed / full) * (speed / full));
        const Resolved &bank = b.impact[hard ? 1 : 0];
        if (use(bank))
            push(handle, bank, gain, x, y, z, time);
        if (!b.impact_event.empty() && use(b.own))
            push(handle, b.own, gain, x, y, z, time);
    }
    void fire(const Pending &hit) {
        ++stats.fired;
        if (out_events.size() >= queue_capacity) {
            ++stats.overflow;
            return;
        }
        out_events.push_back({hit.event, hit.surface, hit.body, sequence++, float(hit.gain), {hit.x, hit.y, hit.z}, hit.time});
    }
    void flush() {
        const size_t count = pending_count;
        if (!count)
            return;
        if (double(count) > law::merge_above) {
            // A pile collapsing: one sound per bank, at the loudest hit, with the summed level.
            for (size_t i = 0; i < count; ++i) {
                auto &lead = pending[i];
                if (!lead.live)
                    continue;
                double sum = lead.gain;
                size_t loudest = i;
                for (size_t j = i + 1; j < count; ++j) {
                    auto &next = pending[j];
                    if (!next.live || next.event != lead.event || next.surface != lead.surface)
                        continue;
                    sum += next.gain;
                    next.live = false;
                    ++stats.merged;
                    if (next.gain > pending[loudest].gain)
                        loudest = j;
                }
                if (loudest != i) {
                    const auto &from = pending[loudest];
                    lead.body = from.body;
                    lead.x = from.x;
                    lead.y = from.y;
                    lead.z = from.z;
                    lead.time = from.time;
                }
                lead.gain = std::min(1.0, sum);
            }
        }
        for (size_t i = 0; i < count; ++i)
            if (pending[i].live)
                fire(pending[i]);
        pending_count = 0;
    }
    static double loop_amount(double value) noexcept {
        return value < law::loop_floor ? 0 : std::min(1.0, value);
    }
};

extern "C" {
satie_contacts *satie_contacts_create(void) {
    try {
        return new satie_contacts();
    } catch (...) {
        return nullptr;
    }
}
void satie_contacts_destroy(satie_contacts *c) {
    delete c;
}
uint32_t satie_contacts_event(satie_contacts *c, const char *name, const char *const *surfaces, uint32_t count) {
    if (!c || !name || !*name || (count && !surfaces) || count > max_names)
        return none;
    try {
        Event e;
        e.name = name;
        for (uint32_t i = 0; i < count; ++i) {
            if (!surfaces[i])
                return none;
            e.surfaces.emplace_back(surfaces[i]);
        }
        uint32_t index = c->find_event(e.name);
        if (index == none) {
            if (c->events.size() >= max_names)
                return none;
            index = uint32_t(c->events.size());
            c->events.push_back(std::move(e));
        } else
            c->events[index] = std::move(e);
        c->dirty = true;
        return index;
    } catch (...) {
        return none;
    }
}
uint32_t satie_contacts_signal(satie_contacts *c, const char *name) {
    if (!c || !name || !*name)
        return none;
    try {
        const std::string text = name;
        uint32_t index = c->find_signal(text);
        if (index != none)
            return index;
        if (c->signals.size() >= max_names)
            return none;
        c->signals.push_back(text);
        c->dirty = true;
        return uint32_t(c->signals.size() - 1);
    } catch (...) {
        return none;
    }
}
uint32_t satie_contacts_material(satie_contacts *c, const char *name) {
    if (!c || !name)
        return none;
    try {
        const std::string text = name;
        for (size_t i = 0; i < c->materials.size(); ++i)
            if (c->materials[i].name == text)
                return uint32_t(i);
        if (c->materials.size() >= max_names)
            return none;
        Material m;
        m.name = text;
        for (const auto &known : law::materials)
            if (text == known.name) {
                m.hardness = known.hardness;
                m.roughness = known.roughness;
            }
        c->materials.push_back(std::move(m));
        c->dirty = true;
        return uint32_t(c->materials.size() - 1);
    } catch (...) {
        return none;
    }
}
uint32_t satie_contacts_body(satie_contacts *c, const char *id, const char *material, uint32_t sounds,
                             uint32_t wheeled, float full_impact_speed, float full_roll_speed,
                             const char *impact_event) {
    if (!c || !id || !*id || !material || !*material || !std::isfinite(full_impact_speed) ||
        !std::isfinite(full_roll_speed) || full_impact_speed < 0 || full_roll_speed < 0)
        return none;
    try {
        const std::string text = id;
        const uint32_t m = satie_contacts_material(c, material);
        if (m == none)
            return none;
        uint32_t handle = none;
        for (size_t i = 0; i < c->bodies.size(); ++i)
            if (c->bodies[i].id == text)
                handle = uint32_t(i);
        if (handle == none) {
            if (c->bodies.size() >= max_names)
                return none;
            handle = uint32_t(c->bodies.size());
            c->bodies.emplace_back();
            c->bodies[handle].id = text;
            c->bodies[handle].slide_name = text + law::slide_suffix;
            c->bodies[handle].roll_name = text + law::roll_suffix;
            c->loop_order.reserve(c->bodies.size());
        }
        auto &b = c->bodies[handle];
        b.registered = true;
        b.material = m;
        b.sounds = sounds != 0;
        b.wheeled = wheeled != 0;
        b.full_impact_speed = full_impact_speed;
        b.full_roll_speed = full_roll_speed;
        b.impact_event = impact_event ? impact_event : "";
        c->dirty = true;
        // A loop that follows a signal nobody has published plays at full level. Say "at rest" now.
        if (b.sounds && !b.has_loop) {
            c->begin_loop(handle, never_touched);
            for (const auto *name : {&b.slide_name, &b.roll_name}) {
                const uint32_t signal = c->find_signal(*name);
                if (signal != none)
                    c->send_signal(signal, 0);
            }
        }
        return handle;
    } catch (...) {
        return none;
    }
}
void satie_contacts_remove_body(satie_contacts *c, uint32_t handle) {
    if (!c || handle >= c->bodies.size())
        return;
    auto &b = c->bodies[handle];
    b.registered = false;
    b.has_last = false;
    if (b.has_loop) {
        b.loop.slide_target = 0;
        b.loop.roll_target = 0;
        b.loop.touched_at = never_touched;
    }
}
satie_result satie_contacts_impact(satie_contacts *c, uint32_t body, uint32_t other, uint32_t other_material,
                                   float x, float y, float z, double speed, double time) {
    try {
        if (!c || !std::isfinite(speed) || !std::isfinite(time) || !std::isfinite(x) || !std::isfinite(y) || !std::isfinite(z))
            return SATIE_INVALID_ARGUMENT;
        c->rebuild();
        ++c->stats.impacts;
        Body *self = c->known(body);
        Body *against = other == none ? nullptr : c->registered(other);
        if (!self && !against)
            return SATIE_OK;
        if (speed < law::min_impact_speed) {
            ++c->stats.below_speed;
            return SATIE_OK;
        }
        // The game's own consequences: every registered body of the pair, before debounce.
        for (int side = 0; side < 2; ++side) {
            if (!(side ? against : self))
                continue;
            if (c->out_hits.size() >= queue_capacity) {
                ++c->stats.overflow;
                continue;
            }
            c->out_hits.push_back({side ? other : body, side ? (self ? body : none) : (against ? other : none), float(speed), 0});
        }
        const bool other_named = against || other_material < c->materials.size();
        const uint32_t against_material = against ? against->material : other_material;
        if (self && self->sounds)
            c->queue(body, against_material, other_named, x, y, z, speed, time);
        if (against && against->sounds)
            c->queue(other, self ? self->material : none, self != nullptr, x, y, z, speed, time);
        return SATIE_OK;
    } catch (...) {
        return SATIE_OUT_OF_MEMORY; // a warning's text could not be allocated: the report is dropped, never thrown across the C boundary
    }
}
satie_result satie_contacts_touching(satie_contacts *c, uint32_t body, uint32_t other, uint32_t other_material,
                                     double slide_speed, double roll_speed, double skid_speed, double time) {
    try {
        if (!c || !std::isfinite(slide_speed) || !std::isfinite(roll_speed) || !std::isfinite(skid_speed) || !std::isfinite(time))
            return SATIE_INVALID_ARGUMENT;
        c->rebuild();
        Body *self = c->known(body);
        if (!self)
            return SATIE_OK;
        if (!self->has_loop)
            c->begin_loop(body, time);
        // A named other body gives its own material (unknown when it is not registered); else the report's.
        const Body *against = other == none ? nullptr : c->registered(other);
        const double roughness = other != none ? (against ? c->material_of(against->material).roughness : law::unknown_material.roughness)
                                               : c->material_of(other_material).roughness;
        // A rough surface scrapes at full level, a smooth one at half: the surface shapes the slide.
        const double rough = 0.5 + 0.5 * roughness;
        // On wheels, travel along the ground is the roll; only a skid scrapes.
        const double slide = self->wheeled ? std::max(0.0, skid_speed) : slide_speed;
        const double roll = self->wheeled ? std::max(roll_speed, slide_speed) : roll_speed;
        const double full_roll = self->full_roll_speed > 0 ? self->full_roll_speed : law::full_roll_speed;
        self->loop.slide_target = satie_contacts::loop_amount(slide / law::full_slide_speed * rough);
        self->loop.roll_target = satie_contacts::loop_amount(roll / full_roll);
        self->loop.touched_at = time;
        return SATIE_OK;
    } catch (...) {
        return SATIE_OUT_OF_MEMORY; // a warning's text could not be allocated: the report is dropped, never thrown across the C boundary
    }
}
uint32_t satie_contacts_footstep(satie_contacts *c, uint32_t body, uint32_t kind, uint32_t surface, float x,
                                 float y, float z, double speed, double normal_speed, double time) {
    try {
        if (!c || kind > SATIE_FOOT_LAND || !std::isfinite(speed) || !std::isfinite(normal_speed) || !std::isfinite(time) ||
            !std::isfinite(x) || !std::isfinite(y) || !std::isfinite(z))
            return 0;
        c->rebuild();
        ++c->stats.steps;
        const auto &table = c->foot[kind];
        const Resolved &r = table[surface < c->materials.size() ? surface : table.size() - 1];
        if (!c->use(r))
            return 0;
        double gain;
        if (kind == SATIE_FOOT_LAND)
            gain = normal_speed < 0 ? 1.0
                                    : std::max(law::min_land_gain, std::min(1.0, (normal_speed / law::full_land_speed) *
                                                                                      (normal_speed / law::full_land_speed)));
        else
            gain = law::walk_step_gain + (1 - law::walk_step_gain) *
                                             std::max(0.0, std::min(1.0, (speed - law::walk_speed) / (law::run_speed - law::walk_speed)));
        if (c->out_events.size() >= queue_capacity) {
            ++c->stats.overflow;
            return 0;
        }
        c->out_events.push_back({r.event, r.surface, body, c->sequence++, float(gain), {x, y, z}, time});
        return 1;
    } catch (...) {
        return 0; // a warning's text could not be allocated: the report is dropped, never thrown across the C boundary
    }
}
satie_result satie_contacts_update(satie_contacts *c, double time) {
    try {
        if (!c || !std::isfinite(time))
            return SATIE_INVALID_ARGUMENT;
        c->rebuild();
        c->flush();
        const double dt = c->has_update ? std::max(0.0, time - c->last_update) : 0;
        c->has_update = true;
        c->last_update = time;
        const double k = dt > 0 ? 1 - std::exp(-dt / law::loop_smooth_s) : 0;
        for (const uint32_t handle : c->loop_order) {
            auto &b = c->bodies[handle];
            auto &loop = b.loop;
            if (time - loop.touched_at > law::loop_hold_s) {
                loop.slide_target = 0;
                loop.roll_target = 0;
            }
            loop.slide = ease(loop.slide, loop.slide_target, k);
            loop.roll = ease(loop.roll, loop.roll_target, k);
            loop.sent_slide = c->publish(b, false, loop.slide, loop.sent_slide);
            loop.sent_roll = c->publish(b, true, loop.roll, loop.sent_roll);
        }
        return SATIE_OK;
    } catch (...) {
        return SATIE_OUT_OF_MEMORY; // a warning's text could not be allocated: the report is dropped, never thrown across the C boundary
    }
}
uint32_t satie_contacts_events(satie_contacts *c, satie_contact_event *out, uint32_t capacity) {
    return c ? drain(c->out_events, out, capacity) : 0;
}
uint32_t satie_contacts_signals(satie_contacts *c, satie_contact_signal *out, uint32_t capacity) {
    return c ? drain(c->out_signals, out, capacity) : 0;
}
uint32_t satie_contacts_hits(satie_contacts *c, satie_contact_hit *out, uint32_t capacity) {
    return c ? drain(c->out_hits, out, capacity) : 0;
}
uint32_t satie_contacts_warning(satie_contacts *c, char *text, uint32_t capacity) {
    if (!c || !text || !capacity || c->warnings.empty())
        return 0;
    const std::string &next = c->warnings.front();
    const size_t n = std::min<size_t>(next.size(), capacity - 1);
    std::memcpy(text, next.data(), n);
    text[n] = 0;
    c->warnings.erase(c->warnings.begin());
    return uint32_t(n);
}
satie_result satie_contacts_get_stats(const satie_contacts *c, satie_contact_stats *stats) {
    if (!c || !stats)
        return SATIE_INVALID_ARGUMENT;
    *stats = c->stats;
    return SATIE_OK;
}
} // extern "C"
