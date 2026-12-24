#pragma once

#include <stdint.h>
#include <stddef.h>

#if defined(_WIN32)
  #define XA_API __declspec(dllexport)
#else
  #define XA_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef struct xa_engine xa_engine;
typedef struct xa_bus xa_bus;
typedef struct xa_track xa_track;
typedef struct xa_sample xa_sample;
typedef struct xa_decoder xa_decoder;

typedef enum xa_backend {
    XA_BACKEND_AUTO = 0,
    XA_BACKEND_WASAPI = 1,
    XA_BACKEND_PIPEWIRE = 2,
    XA_BACKEND_PULSEAUDIO = 3,
    XA_BACKEND_ALSA = 4,
    XA_BACKEND_COREAUDIO = 5,
    XA_BACKEND_NULL = 6,
    XA_BACKEND_ASIO = 7
} xa_backend;

typedef enum xa_share_mode {
    XA_SHARE_SHARED = 0,
    XA_SHARE_LOW_LATENCY = 1,
    XA_SHARE_EXCLUSIVE = 2
} xa_share_mode;

typedef enum xa_easing {
    XA_EASE_LINEAR = 0,
    XA_EASE_IN = 1,
    XA_EASE_OUT = 2,
    XA_EASE_IN_OUT = 3,
    XA_EASE_EXPONENTIAL = 4
} xa_easing;

typedef enum xa_filter_type {
    XA_FILTER_BYPASS = 0,
    XA_FILTER_LOW_PASS = 1,
    XA_FILTER_HIGH_PASS = 2,
    XA_FILTER_BAND_PASS = 3,
    XA_FILTER_PEAK_EQ = 4,
    XA_FILTER_LOW_SHELF = 5,
    XA_FILTER_HIGH_SHELF = 6
} xa_filter_type;

typedef enum xa_event_type {
    XA_EVENT_NONE = 0,
    XA_EVENT_TRACK_ENDED = 1,
    XA_EVENT_TRACK_LOOPED = 2,
    XA_EVENT_TRACK_MARKER = 3,
    XA_EVENT_DEVICE_CHANGED = 4,
    XA_EVENT_DEVICE_LOST = 5
} xa_event_type;

typedef struct xa_engine_options {
    int32_t backend;
    int32_t share_mode;
    uint32_t sample_rate;           // 0 = device native / 48000 default
    uint32_t target_period_ms;      // e.g. 4
    int32_t allow_fallback;         // non-zero: fallback Exclusive -> LowLatency -> Shared
    int32_t enable_master_limiter;  // non-zero: soft limiter on master bus
    const char* device_id;          // NULL or empty = default device
} xa_engine_options;

typedef struct xa_device_info {
    char id[256];
    char name[256];
    int32_t is_default;
    int32_t backend;
    uint32_t preferred_sample_rate;
    uint32_t channels;
} xa_device_info;

typedef struct xa_engine_info {
    int32_t active_backend;
    int32_t active_share_mode;
    uint32_t sample_rate;
    uint32_t channels;
    uint32_t period_frames;
    double buffer_period_ms;
    double output_latency_ms;
} xa_engine_info;

typedef struct xa_clock_snapshot {
    double raw_position_seconds;
    double mixed_position_seconds;
    double heard_position_seconds;
    double smoothed_position_seconds;
    double output_latency_seconds;
    double effective_rate;
    uint64_t chunk_frames;
    int64_t chunks;
    uint32_t sample_rate;
    int32_t is_playing;
    int32_t is_pre_roll;
} xa_clock_snapshot;

typedef struct xa_tap_levels {
    float left_peak;
    float right_peak;
    float rms;
} xa_tap_levels;

typedef struct xa_event {
    int32_t type;
    uint64_t target_id;
    int32_t marker_id;
    double position_seconds;
} xa_event;

typedef struct xa_play_options {
    float volume;
    float pitch;
    float pan;
    int32_t cut_group;         // 0 = none
    int32_t priority;          // higher = less likely to be stolen
    double delay_seconds;      // 0 = immediate; > 0 = sample-accurate future frame
    double dedup_window_ms;    // 0 = disabled; > 0 = suppress re-trigger of same sample within window
    uint64_t id;               // 0 = none; the name xa_engine_set_voice and xa_engine_stop_voice know the voice by
    int32_t loop;              // != 0 = the sample's end is followed by its start until the voice is stopped
    double fade_in_seconds;    // the volume rises from 0 over this long
    uint64_t track_id;         // 0 = none; else the voice starts at track_seconds of this track, whatever its speed, pauses and seeks
    double track_seconds;
} xa_play_options;

typedef struct xa_sample_info {
    uint64_t frame_count;
    uint32_t sample_rate;
    uint32_t channels;
    double duration_seconds;
} xa_sample_info;

// --- Device Enumeration ---
XA_API int32_t xa_enumerate_devices(int32_t backend, xa_device_info* out_devices, int32_t max_devices);

// --- Engine Lifecycle ---
XA_API xa_engine* xa_engine_create(const xa_engine_options* options);
XA_API void xa_engine_destroy(xa_engine* engine);
XA_API void xa_engine_get_info(xa_engine* engine, xa_engine_info* out_info);
XA_API int32_t xa_engine_switch_device(xa_engine* engine, const char* device_id, int32_t share_mode);
XA_API void xa_engine_set_master_limiter(xa_engine* engine, int32_t enabled);
XA_API uint32_t xa_engine_step(xa_engine* engine, uint32_t frame_count, float* out_interleaved_stereo);
XA_API int32_t xa_engine_poll_event(xa_engine* engine, xa_event* out_event);
XA_API xa_bus* xa_engine_get_master_bus(xa_engine* engine);

// --- Bus API ---
XA_API xa_bus* xa_bus_create(xa_engine* engine, const char* name, float volume, uint32_t max_voices);
XA_API void xa_bus_destroy(xa_bus* bus);
XA_API void xa_bus_set_volume(xa_bus* bus, float volume, double duration_seconds, int32_t easing);
XA_API float xa_bus_get_volume(xa_bus* bus);
XA_API void xa_bus_set_pan(xa_bus* bus, float pan, double duration_seconds, int32_t easing);
XA_API float xa_bus_get_pan(xa_bus* bus);
XA_API void xa_bus_set_muted(xa_bus* bus, int32_t muted);
XA_API int32_t xa_bus_get_muted(xa_bus* bus);
XA_API void xa_bus_set_max_voices(xa_bus* bus, uint32_t max_voices);
XA_API uint32_t xa_bus_get_max_voices(xa_bus* bus);
XA_API uint32_t xa_bus_get_active_voices(xa_bus* bus);
XA_API void xa_bus_set_filter(xa_bus* bus, int32_t filter_type, float cutoff_hz, float q, float gain_db, double duration_seconds, int32_t easing);
XA_API void xa_bus_play_sample(xa_bus* bus, xa_sample* sample, const xa_play_options* options);
// Lowers `bus` to `gain` while anything is heard on `by`: down in attack_seconds, and up again in release_seconds once `by` has been
// quiet for hold_seconds. `by` null ends it.
XA_API void xa_bus_set_duck(xa_bus* bus, xa_bus* by, float gain, double attack_seconds, double hold_seconds, double release_seconds);
// Changes a voice by its id, in `duration_seconds`. Returns 0 when it isn't there any more.
XA_API int32_t xa_engine_set_voice(xa_engine* engine, uint64_t id, float volume, float pitch, float pan, double duration_seconds);
// Fades a voice out and ends it; one that hasn't begun never does.
XA_API void xa_engine_stop_voice(xa_engine* engine, uint64_t id, double fade_seconds);
XA_API void xa_bus_stop_all(xa_bus* bus);
XA_API void xa_bus_stop_cut_group(xa_bus* bus, int32_t cut_group);
XA_API void xa_bus_get_tap_levels(xa_bus* bus, xa_tap_levels* out_levels);
XA_API uint32_t xa_bus_read_tap_mono(xa_bus* bus, float* out_samples, uint32_t count);

// --- Sample API ---
XA_API xa_sample* xa_sample_load_file(xa_engine* engine, const char* path);
XA_API xa_sample* xa_sample_load_memory(xa_engine* engine, const uint8_t* data, size_t size);
XA_API void xa_sample_destroy(xa_sample* sample);
XA_API void xa_sample_get_info(xa_sample* sample, xa_sample_info* out_info);

// --- Track API ---
XA_API xa_track* xa_track_load_file(xa_engine* engine, xa_bus* bus, const char* path);
XA_API xa_track* xa_track_load_memory(xa_engine* engine, xa_bus* bus, const uint8_t* data, size_t size);
XA_API void xa_track_destroy(xa_track* track);
XA_API uint64_t xa_track_get_id(xa_track* track);
XA_API double xa_track_get_length_seconds(xa_track* track);
XA_API void xa_track_play(xa_track* track);
XA_API void xa_track_play_from(xa_track* track, double start_seconds);
XA_API void xa_track_pause(xa_track* track);
XA_API void xa_track_stop(xa_track* track);
XA_API void xa_track_seek(xa_track* track, double seconds);
XA_API void xa_track_set_loop(xa_track* track, double start_seconds, double end_seconds);
XA_API void xa_track_clear_loop(xa_track* track);
XA_API void xa_track_set_volume(xa_track* track, float volume, double duration_seconds, int32_t easing);
// Ends the voices that still wait for a time in the track.
XA_API void xa_track_drop_waiting(xa_track* track);
// Takes the track to silence and stops it there, for good.
XA_API void xa_track_fade_out(xa_track* track, double seconds);
XA_API float xa_track_get_volume(xa_track* track);
XA_API void xa_track_set_pan(xa_track* track, float pan, double duration_seconds, int32_t easing);
XA_API float xa_track_get_pan(xa_track* track);
XA_API void xa_track_set_rate(xa_track* track, double rate, double duration_seconds, int32_t easing);
XA_API double xa_track_get_rate(xa_track* track);
XA_API void xa_track_set_tempo(xa_track* track, double tempo);
XA_API double xa_track_get_tempo(xa_track* track);
XA_API void xa_track_set_semitones(xa_track* track, double semitones);
XA_API double xa_track_get_semitones(xa_track* track);
XA_API void xa_track_set_filter(xa_track* track, int32_t filter_type, float cutoff_hz, float q, float gain_db, double duration_seconds, int32_t easing);
XA_API int32_t xa_track_add_marker(xa_track* track, double position_seconds);
XA_API void xa_track_clear_markers(xa_track* track);
XA_API void xa_track_get_clock(xa_track* track, xa_clock_snapshot* out_clock);
XA_API void xa_track_get_tap_levels(xa_track* track, xa_tap_levels* out_levels);
XA_API uint32_t xa_track_read_tap_mono(xa_track* track, float* out_samples, uint32_t count);

// --- Offline Streaming Decoder API ---
XA_API xa_decoder* xa_decoder_open_file(const char* path, uint32_t target_sample_rate, uint32_t target_channels);
XA_API xa_decoder* xa_decoder_open_memory(const uint8_t* data, size_t size, uint32_t target_sample_rate, uint32_t target_channels);
XA_API void xa_decoder_destroy(xa_decoder* decoder);
XA_API uint64_t xa_decoder_get_length_frames(xa_decoder* decoder);
XA_API uint32_t xa_decoder_get_sample_rate(xa_decoder* decoder);
XA_API uint32_t xa_decoder_get_channels(xa_decoder* decoder);
XA_API uint64_t xa_decoder_read_frames(xa_decoder* decoder, float* out_buffer, uint64_t frame_count);

#ifdef __cplusplus
}
#endif
