#define STB_VORBIS_HEADER_ONLY
#include "third_party/stb_vorbis.c"

#define MA_ENABLE_ONLY_SPECIFIC_BACKENDS
#if defined(_WIN32)
  #define MA_ENABLE_WASAPI
  #define MA_ENABLE_DSOUND
  #define MA_ENABLE_WINMM
#elif defined(__APPLE__)
  #define MA_ENABLE_COREAUDIO
#else
  #define MA_ENABLE_PULSEAUDIO
  #define MA_ENABLE_ALSA
  #define MA_ENABLE_JACK
#endif
#define MA_ENABLE_NULL
#define MINIAUDIO_IMPLEMENTATION
#include "third_party/miniaudio.h"

#undef STB_VORBIS_HEADER_ONLY
#include "third_party/stb_vorbis.c"

#include "third_party/signalsmith-stretch/signalsmith-stretch.h"

#include "xanadu_audio.h"
#include "xanadu_dsp.hpp"
#include "xanadu_queue.hpp"
#include "xanadu_decoder.hpp"

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstring>
#include <memory>
#include <mutex>
#include <string>
#include <vector>

namespace {

inline double now_seconds() {
    using clock = std::chrono::steady_clock;
    return std::chrono::duration<double>(clock::now().time_since_epoch()).count();
}

ma_backend to_ma_backend(int32_t backend) {
    switch (backend) {
        case XA_BACKEND_WASAPI: return ma_backend_wasapi;
        case XA_BACKEND_PULSEAUDIO: return ma_backend_pulseaudio;
        case XA_BACKEND_PIPEWIRE: return ma_backend_pulseaudio; // PipeWire uses pulse/alsa low-quantum on Linux
        case XA_BACKEND_ALSA: return ma_backend_alsa;
        case XA_BACKEND_COREAUDIO: return ma_backend_coreaudio;
        case XA_BACKEND_NULL: return ma_backend_null;
        default: return ma_backend_null;
    }
}

int32_t from_ma_backend(ma_backend backend) {
    switch (backend) {
        case ma_backend_wasapi: return XA_BACKEND_WASAPI;
        case ma_backend_pulseaudio: return XA_BACKEND_PULSEAUDIO;
        case ma_backend_alsa: return XA_BACKEND_ALSA;
        case ma_backend_coreaudio: return XA_BACKEND_COREAUDIO;
        case ma_backend_null: return XA_BACKEND_NULL;
        default: return XA_BACKEND_AUTO;
    }
}

struct EventQueue {
    static constexpr uint32_t kCap = 1024;
    static constexpr uint32_t kMask = kCap - 1;
    xa_event ring[kCap]{};
    std::atomic<uint64_t> write_idx{0};
    std::atomic<uint64_t> read_idx{0};

    void push(const xa_event& ev) {
        uint64_t w = write_idx.load(std::memory_order_relaxed);
        uint64_t r = read_idx.load(std::memory_order_acquire);
        if (w - r >= kCap) return; // drop oldest-overflow safely without blocking audio thread
        ring[w & kMask] = ev;
        write_idx.store(w + 1, std::memory_order_release);
    }

    bool pop(xa_event* out) {
        uint64_t r = read_idx.load(std::memory_order_relaxed);
        uint64_t w = write_idx.load(std::memory_order_acquire);
        if (r >= w) return false;
        *out = ring[r & kMask];
        read_idx.store(r + 1, std::memory_order_release);
        return true;
    }
};

struct ClockSeqData {
    std::atomic<uint64_t> seq{0};
    double raw_position_seconds = 0.0;
    double steady_line_sec = 0.0;
    double pll_line_sec = 0.0;
    double pll_rate_scale = 1.0;
    double effective_rate = 1.0;
    uint64_t chunk_frames = 0;
    int64_t chunks = 0;
    int32_t is_playing = 0;
    int32_t is_pre_roll = 0;
};

struct Marker {
    int32_t id;
    double position_seconds;
    bool fired;
};

struct Voice {
    xa_sample* sample = nullptr;
    double frame_pos = 0.0;
    xa::SmoothParam volume, pitch, pan;
    uint64_t id = 0;
    bool loop = false;
    uint64_t track_id = 0;         // while not 0, the voice waits for track_seconds of that track
    double track_seconds = 0.0;
    int32_t cut_group = 0;
    int32_t priority = 0;
    uint64_t start_frame = 0;      // engine frame when voice starts (for PlayAt)
    uint64_t birth_order = 0;
    bool active = false;
    bool fading_out = false;
    uint32_t fade_remaining = 0;
    uint32_t fade_total = 0;

    bool waits(uint64_t now) const { return track_id != 0 || start_frame > now; }

    void fade_out(uint32_t frames) {
        // One already on its way out goes no slower than it was.
        if (fading_out && fade_remaining <= frames) return;
        fade_total = fading_out ? static_cast<uint32_t>(static_cast<uint64_t>(fade_total) * frames / std::max<uint32_t>(1, fade_remaining)) : frames;
        fade_remaining = frames;
        fading_out = true;
    }
};

} // namespace

struct xa_sample {
    xa_engine* engine = nullptr;
    std::vector<float> pcm_stereo; // interleaved stereo at engine sample rate
    uint64_t frame_count = 0;
    uint32_t sample_rate = 48000;
    uint32_t channels = 2;
    std::atomic<uint64_t> last_trigger_frame{0};
    std::atomic<bool> has_triggered{false};
};

struct xa_bus {
    xa_engine* engine = nullptr;
    std::string name;
    bool is_master = false;
    xa::SmoothParam volume;
    xa::SmoothParam pan;
    std::atomic<bool> muted{false};
    xa::StereoBiquad filter;
    xa::TapBuffer tap;

    uint32_t max_voices = 64;
    std::vector<Voice> voices;
    uint64_t voice_birth_counter = 0;
    std::vector<float> mix_buf;

    // Lowered while another bus is heard
    xa_bus* duck_by = nullptr;
    float duck_gain = 1.0f;
    double duck_attack = 0.0, duck_hold = 0.0, duck_release = 0.0; // frames
    double duck_quiet = 1e18;     // frames since the other was heard
    double duck_depth = 0.0;      // 0 = not lowered, 1 = all the way

    xa_bus() {
        volume.set_immediate(1.0f);
        pan.set_immediate(0.0f);
    }
};

struct xa_track {
    xa_engine* engine = nullptr;
    xa_bus* bus = nullptr;
    uint64_t id = 0;

    xa::UnifiedDecoder decoder;
    uint32_t sample_rate = 48000;
    uint64_t total_frames = 0;

    // Transport state (protected by engine->mix_mutex)
    bool playing = false;
    bool ends_silent = false;        // stops playing where its volume has gone to
    int64_t pre_roll_frames = 0;     // > 0 means counting down before frame 0
    double cursor_frames = 0.0;      // decoder frame position, running on through the silence after the end
    xa::FrameQueue queue;
    bool source_ended = false;
    double end_frame = 0.0;          // where the decoder ran out
    // The last loop the decoder took. What is heard may still be before it.
    bool looped = false;
    double looped_from = 0.0, looped_to = 0.0;

    // Loop state
    bool loop_enabled = false;
    uint64_t loop_start_frame = 0;
    uint64_t loop_end_frame = 0;

    // Gain / Pan / Rate / Filter
    xa::SmoothParam volume;
    xa::SmoothParam pan;
    xa::SmoothParam rate;
    xa::StereoBiquad filter;
    xa::TapBuffer tap;

    // Pitch-preserving time-stretch (Signalsmith Stretch)
    double tempo = 1.0;
    double semitones = 0.0;
    bool stretch_active = false;
    signalsmith::stretch::SignalsmithStretch<float> stretcher;
    bool stretcher_configured = false;
    double stretch_in_accum = 0.0;

    // Linear fractional resampler state for Rate != 1.0
    std::vector<float> decode_buf;
    std::vector<float> stretch_in_l, stretch_in_r;
    std::vector<float> stretch_out_l, stretch_out_r;
    std::vector<float> track_buf;
    // Where the block being mixed begins, for the voices that wait for a time in it
    bool block_plays = false;
    uint32_t block_pre_roll = 0;     // frames of it before the song's first
    double block_from = 0.0, block_speed = 1.0;
    double resample_frac = 0.0;

    // Markers
    std::vector<Marker> markers;
    int32_t next_marker_id = 1;

    // Steady-line & optional 2nd-order PLL clock snapshots
    ClockSeqData clock;
    double steady_line_sec = 0.0;
    double pll_line_sec = 0.0;
    double pll_rate_scale = 1.0;
    int64_t steady_chunks = 0;

    xa_track() {
        volume.set_immediate(1.0f);
        pan.set_immediate(0.0f);
        rate.set_immediate(1.0f);
    }

    double speed() const { return std::max(0.1, tempo * static_cast<double>(rate.current)); }

    // Frames the stretcher has taken and not yet let out: its input latency is in the song's time, its output latency in ours.
    double held_frames() const {
        return stretch_active ? stretcher.inputLatency() + stretcher.outputLatency() * speed() : 0.0;
    }

    // The frame that is played next.
    double position_frames() const {
        double at = cursor_frames - static_cast<double>(queue.pending()) - held_frames();
        if (looped && looped_from > looped_to) {
            while (at < looped_to) at += looped_from - looped_to;
        }
        if (source_ended) at = std::min(at, end_frame);
        return std::max(at, 0.0);
    }
};

struct xa_decoder {
    xa::UnifiedDecoder inner;
};

struct xa_engine {
    ma_context context{};
    bool context_init = false;
    ma_device device{};
    bool device_init = false;
    bool is_null_backend = false;

    xa_engine_options options{};
    int32_t active_backend = XA_BACKEND_NULL;
    int32_t active_share_mode = XA_SHARE_SHARED;
    uint32_t sample_rate = 48000;
    uint32_t channels = 2;
    uint32_t period_frames = 256;
    double buffer_period_ms = 0.0;
    double output_latency_ms = 0.0;

    std::atomic<bool> master_limiter_enabled{true};
    xa::MasterLimiter limiter;

    std::mutex mix_mutex;
    xa_bus master_bus;
    std::vector<xa_bus*> buses;
    std::vector<xa_track*> tracks;
    std::atomic<uint64_t> next_track_id{1};
    uint64_t total_engine_frames = 0;

    EventQueue events;
    std::atomic<bool> device_lost_flag{false};
    std::atomic<bool> shutting_down{false};

    void mix_block(float* out_stereo, uint32_t frames, bool real_time);
};

namespace {

// How late a sound may be asked for on a track's time and still be heard.
constexpr double kLateSeconds = 0.1;
// What counts as heard on a bus that lowers another: -60 dB.
constexpr float kHeard = 0.001f;

inline void compute_pan_gains(float pan, float& gain_l, float& gain_r) {
    float p = xa::clampf(pan, -1.0f, 1.0f);
    // Constant-power panning
    float angle = (p + 1.0f) * 0.25f * static_cast<float>(xa::kPi);
    gain_l = std::cos(angle) * 1.41421356f;
    gain_r = std::sin(angle) * 1.41421356f;
    if (std::fabs(p) < 1e-6f) {
        gain_l = gain_r = 1.0f;
    }
}

float voice_volume(float volume) { return std::isfinite(volume) ? xa::clampf(volume, 0.0f, 4.0f) : 0.0f; }
float voice_pitch(float pitch) { return std::isfinite(pitch) ? xa::clampf(pitch, 0.1f, 8.0f) : 1.0f; }
float voice_pan(float pan) { return std::isfinite(pan) ? xa::clampf(pan, -1.0f, 1.0f) : 0.0f; }

// Calls `with` for each active voice called `id`.
template <typename F>
bool with_voice(xa_engine* engine, uint64_t id, F with) {
    bool found = false;
    auto look = [&](xa_bus* bus) {
        for (auto& v : bus->voices) {
            if (!v.active || v.id != id) continue;
            with(v);
            found = true;
        }
    };
    look(&engine->master_bus);
    for (xa_bus* b : engine->buses) look(b);
    return found;
}

void publish_track_clock(xa_track* tr, uint32_t chunk_frames, bool real_time) {
    double raw_sec = tr->pre_roll_frames > 0
        ? -static_cast<double>(tr->pre_roll_frames) / static_cast<double>(tr->sample_rate)
        : tr->position_frames() / static_cast<double>(tr->sample_rate);
    double eff_rate = static_cast<double>(tr->rate.current) * tr->tempo;

    double line_sec = 0.0;
    double pll_sec = 0.0;
    double pll_scale = tr->pll_rate_scale;
    if (real_time && tr->playing) {
        double arrived = now_seconds();
        double chunk_sec = static_cast<double>(chunk_frames) / static_cast<double>(tr->sample_rate);
        double due = tr->steady_line_sec + chunk_sec;
        if (tr->steady_chunks == 0 || std::fabs(arrived - due) > 4.0 * chunk_sec) {
            line_sec = arrived;
            pll_sec = arrived;
        } else {
            line_sec = due + 0.05 * (arrived - due);
            double pll_due = tr->pll_line_sec + chunk_sec * tr->pll_rate_scale;
            double pll_err = arrived - pll_due;
            if (std::fabs(pll_err) > 4.0 * chunk_sec) {
                pll_sec = arrived;
            } else if (tr->steady_chunks < 24) {
                // Fast initial acquisition so OS buffer pre-fill settles before tracking begins.
                pll_sec = pll_due + 0.15 * pll_err;
            } else {
                constexpr double kPllKp = 0.003;
                constexpr double kPllKi = 0.000005;
                pll_sec = pll_due + kPllKp * pll_err;
                tr->pll_rate_scale = xa::clampd(
                    tr->pll_rate_scale + kPllKi * (pll_err / std::max(1e-4, chunk_sec)),
                    0.995, 1.005);
            }
        }
        tr->steady_line_sec = line_sec;
        tr->pll_line_sec = pll_sec;
        pll_scale = tr->pll_rate_scale;
        tr->steady_chunks++;
    } else if (!tr->playing) {
        tr->steady_chunks = 0;
    }

    uint64_t seq = tr->clock.seq.load(std::memory_order_relaxed);
    tr->clock.seq.store(seq + 1, std::memory_order_release);
    tr->clock.raw_position_seconds = raw_sec;
    tr->clock.steady_line_sec = line_sec;
    tr->clock.pll_line_sec = pll_sec;
    tr->clock.pll_rate_scale = pll_scale;
    tr->clock.effective_rate = eff_rate;
    tr->clock.chunk_frames = chunk_frames;
    tr->clock.chunks = tr->steady_chunks;
    tr->clock.is_playing = tr->playing ? 1 : 0;
    tr->clock.is_pre_roll = (tr->pre_roll_frames > 0) ? 1 : 0;
    tr->clock.seq.store(seq + 2, std::memory_order_release);
}

void loop_decoder(xa_track* tr) {
    tr->looped = true;
    tr->looped_from = tr->cursor_frames;
    tr->looped_to = static_cast<double>(tr->loop_start_frame);
    tr->decoder.seek(tr->loop_start_frame);
    tr->cursor_frames = tr->looped_to;
    xa_event ev{XA_EVENT_TRACK_LOOPED, tr->id, 0, tr->looped_to / tr->sample_rate};
    tr->engine->events.push(ev);
    for (auto& m : tr->markers) {
        if (m.position_seconds >= ev.position_seconds) m.fired = false;
    }
}

// Read decoded stereo frames with sample-accurate A-B looping and EOF handling.
uint32_t read_track_decoded(xa_track* tr, float* dst_stereo, uint32_t frames, bool& ended_now) {
    ended_now = false;
    uint32_t written = 0;
    while (written < frames) {
        uint32_t want = frames - written;
        if (tr->loop_enabled && tr->loop_end_frame > tr->loop_start_frame) {
            uint64_t cur = static_cast<uint64_t>(std::max(0.0, tr->cursor_frames));
            if (cur >= tr->loop_end_frame) {
                loop_decoder(tr);
                cur = tr->loop_start_frame;
            }
            uint64_t until_loop = tr->loop_end_frame - cur;
            if (want > until_loop) want = static_cast<uint32_t>(until_loop);
        }

        uint64_t got = tr->decoder.read_frames(dst_stereo + written * 2, want);
        if (got == 0) {
            if (tr->loop_enabled && tr->loop_end_frame > tr->loop_start_frame) {
                loop_decoder(tr);
                continue;
            }
            ended_now = true;
            break;
        }
        tr->cursor_frames += static_cast<double>(got);
        written += static_cast<uint32_t>(got);

        if (tr->loop_enabled && tr->loop_end_frame > tr->loop_start_frame &&
            static_cast<uint64_t>(tr->cursor_frames) >= tr->loop_end_frame) {
            loop_decoder(tr);
        }
    }
    if (written < frames) {
        std::memset(dst_stereo + written * 2, 0, (frames - written) * 2 * sizeof(float));
    }
    return written;
}

// The song's next frames, silence after its end.
void read_source(xa_track* tr, float* dst_stereo, uint32_t frames) {
    size_t pending = tr->queue.pending();
    if (pending < frames) {
        uint32_t need = frames - static_cast<uint32_t>(pending);
        bool ended = false;
        uint32_t got = read_track_decoded(tr, tr->queue.append(need), need, ended);
        if (ended) {
            if (!tr->source_ended) tr->end_frame = tr->cursor_frames;
            tr->source_ended = true;
            tr->cursor_frames += static_cast<double>(need - got);
        }
    }
    tr->queue.take(dst_stereo, frames);
}

// The source's next frames into the stretcher's two input buffers.
void read_stretch_input(xa_track* tr, uint32_t frames) {
    tr->decode_buf.resize(frames * 2);
    read_source(tr, tr->decode_buf.data(), frames);
    tr->stretch_in_l.resize(frames);
    tr->stretch_in_r.resize(frames);
    for (uint32_t i = 0; i < frames; ++i) {
        tr->stretch_in_l[i] = tr->decode_buf[i * 2];
        tr->stretch_in_r[i] = tr->decode_buf[i * 2 + 1];
    }
}

// Fills the stretcher ahead, so that the next frame it lets out is the source's next one and not the start of its latency.
void prime_stretcher(xa_track* tr) {
    tr->stretch_in_accum = 0.0;
    int frames = tr->stretcher.outputSeekLength(static_cast<float>(tr->speed()));
    read_stretch_input(tr, static_cast<uint32_t>(frames));
    float* in_ptrs[2] = { tr->stretch_in_l.data(), tr->stretch_in_r.data() };
    tr->stretcher.outputSeek(in_ptrs, frames);
}

// Changes tempo and pitch where the song is: what the stretcher held goes back to the queue, to be played the new way.
void set_stretch(xa_track* tr, double tempo, double semitones) {
    if (tr->tempo == tempo && tr->semitones == semitones) return;
    tr->queue.give_back(static_cast<size_t>(std::llround(tr->held_frames())));
    tr->tempo = tempo;
    tr->semitones = semitones;
    tr->stretch_active = std::fabs(tempo - 1.0) > 1e-6 || std::fabs(semitones) > 1e-6;
    if (!tr->stretch_active) return;
    if (!tr->stretcher_configured) {
        tr->stretcher.presetDefault(2, static_cast<float>(tr->sample_rate));
        tr->stretcher_configured = true;
    }
    tr->stretcher.setTransposeSemitones(static_cast<float>(semitones));
    prime_stretcher(tr);
}

// Goes to `seconds` of the song. Below 0 is silence before its start.
void go_to(xa_track* tr, double seconds) {
    uint64_t frame = static_cast<uint64_t>(std::llround(std::max(0.0, seconds) * tr->sample_rate));
    tr->pre_roll_frames = static_cast<int64_t>(std::llround(std::max(0.0, -seconds) * tr->sample_rate));
    tr->decoder.seek(frame);
    tr->cursor_frames = static_cast<double>(frame);
    tr->queue.clear();
    tr->resample_frac = 0.0;
    tr->source_ended = tr->looped = false;
    if (tr->stretch_active) prime_stretcher(tr);
    for (auto& m : tr->markers) {
        m.fired = m.position_seconds < seconds;
    }
    tr->steady_chunks = 0;
}

void render_track(xa_track* tr, uint32_t frames, bool real_time) {
    tr->track_buf.resize(frames * 2);
    std::memset(tr->track_buf.data(), 0, frames * 2 * sizeof(float));

    tr->block_plays = tr->playing;
    tr->block_pre_roll = static_cast<uint32_t>(std::min<int64_t>(tr->pre_roll_frames, UINT32_MAX));
    tr->block_from = tr->position_frames();
    tr->block_speed = tr->speed();

    if (!tr->playing) {
        tr->volume.advance(frames);
        tr->pan.advance(frames);
        tr->rate.advance(frames);
        tr->tap.push(tr->track_buf.data(), frames);
        publish_track_clock(tr, frames, real_time);
        return;
    }

    double prev_pos_sec = tr->pre_roll_frames > 0
        ? -static_cast<double>(tr->pre_roll_frames) / tr->sample_rate
        : tr->position_frames() / tr->sample_rate;

    // Handle negative pre-roll sample-accurately
    uint32_t audio_offset = 0;
    uint32_t audio_frames = frames;
    if (tr->pre_roll_frames > 0) {
        if (tr->pre_roll_frames >= static_cast<int64_t>(frames)) {
            tr->pre_roll_frames -= frames;
            audio_frames = 0;
        } else {
            audio_offset = static_cast<uint32_t>(tr->pre_roll_frames);
            audio_frames = frames - audio_offset;
            tr->pre_roll_frames = 0;
        }
    }

    if (audio_frames > 0) {
        float* dst = tr->track_buf.data() + audio_offset * 2;
        double cur_rate = static_cast<double>(tr->rate.current);
        bool rate_active = std::fabs(cur_rate - 1.0) > 1e-5 || tr->rate.is_ramping();

        if (!tr->stretch_active && !rate_active) {
            // Fast 1:1 zero-latency bypass path
            read_source(tr, dst, audio_frames);
        } else if (!tr->stretch_active && rate_active) {
            // Resampling speed/pitch (Nightcore / DT without pitch preservation)
            uint32_t need_in = static_cast<uint32_t>(std::ceil(audio_frames * std::max(cur_rate, static_cast<double>(tr->rate.target)))) + 8;
            tr->decode_buf.resize(need_in * 2);
            read_source(tr, tr->decode_buf.data(), need_in);
            double pos = tr->resample_frac;
            for (uint32_t i = 0; i < audio_frames; ++i) {
                double r = static_cast<double>(tr->rate.next());
                uint32_t idx = std::min(static_cast<uint32_t>(pos), need_in - 2);
                float frac = static_cast<float>(pos - idx);
                const float* at = tr->decode_buf.data() + idx * 2;
                dst[i * 2] = at[0] + (at[2] - at[0]) * frac;
                dst[i * 2 + 1] = at[1] + (at[3] - at[1]) * frac;
                pos += r;
            }
            uint32_t consumed = std::min(need_in, static_cast<uint32_t>(pos));
            tr->resample_frac = pos - consumed;
            tr->queue.give_back(need_in - consumed);
        } else {
            // Signalsmith Stretch path (Tempo + Semitones, optionally combined with Rate)
            double exact_in = static_cast<double>(audio_frames) * tr->speed() + tr->stretch_in_accum;
            uint32_t in_frames = static_cast<uint32_t>(std::floor(exact_in));
            tr->stretch_in_accum = exact_in - static_cast<double>(in_frames);
            read_stretch_input(tr, in_frames);

            tr->stretch_out_l.resize(audio_frames);
            tr->stretch_out_r.resize(audio_frames);
            float* in_ptrs[2] = { tr->stretch_in_l.data(), tr->stretch_in_r.data() };
            float* out_ptrs[2] = { tr->stretch_out_l.data(), tr->stretch_out_r.data() };
            tr->stretcher.process(in_ptrs, static_cast<int>(in_frames), out_ptrs, static_cast<int>(audio_frames));

            for (uint32_t i = 0; i < audio_frames; ++i) {
                dst[i * 2] = tr->stretch_out_l[i];
                dst[i * 2 + 1] = tr->stretch_out_r[i];
            }
            tr->rate.advance(audio_frames);
        }
    }

    // Apply track Biquad filter
    tr->filter.process(tr->track_buf.data(), frames, tr->sample_rate);

    // Apply track volume & pan with sample-accurate ramping
    for (uint32_t i = 0; i < frames; ++i) {
        float vol = tr->volume.next();
        float p = tr->pan.next();
        float gl, gr;
        compute_pan_gains(p, gl, gr);
        tr->track_buf[i * 2] *= vol * gl;
        tr->track_buf[i * 2 + 1] *= vol * gr;
    }

    if (tr->ends_silent && !tr->volume.is_ramping()) tr->playing = false;

    // Update track tap
    tr->tap.push(tr->track_buf.data(), frames);

    // Check markers
    double cur_pos_sec = tr->pre_roll_frames > 0
        ? -static_cast<double>(tr->pre_roll_frames) / tr->sample_rate
        : tr->position_frames() / tr->sample_rate;
    for (auto& m : tr->markers) {
        if (!m.fired && prev_pos_sec < m.position_seconds && cur_pos_sec >= m.position_seconds) {
            m.fired = true;
            xa_event ev{XA_EVENT_TRACK_MARKER, tr->id, m.id, cur_pos_sec};
            tr->engine->events.push(ev);
        }
    }

    if (tr->source_ended && tr->position_frames() >= tr->end_frame) {
        tr->playing = false;
        xa_event ev{XA_EVENT_TRACK_ENDED, tr->id, 0, cur_pos_sec};
        tr->engine->events.push(ev);
    }

    // Mix into target bus
    if (tr->bus && !tr->bus->muted.load(std::memory_order_relaxed)) {
        float* bus_dst = tr->bus->mix_buf.data();
        for (uint32_t i = 0; i < frames * 2; ++i) {
            bus_dst[i] += tr->track_buf[i];
        }
    }

    publish_track_clock(tr, frames, real_time);
}

// The frame of this block at which a voice that waits for a time in a track begins; `frames` when it isn't in it.
uint32_t begin_on_track(Voice& v, xa_engine* engine, uint32_t frames) {
    for (xa_track* tr : engine->tracks) {
        if (tr->id != v.track_id) continue;
        if (!tr->block_plays) return frames;
        double rate = tr->sample_rate, at = v.track_seconds * rate, wait;
        if (tr->block_pre_roll > 0) wait = tr->block_pre_roll + (at < 0.0 ? at : at / tr->block_speed);
        else wait = (at - tr->block_from) / tr->block_speed;
        // Asked for too late, or skipped by a seek: a little late is still heard, more isn't.
        if (wait < -kLateSeconds * engine->sample_rate) {
            v.active = false;
            return frames;
        }
        return static_cast<uint32_t>(std::min<double>(std::llround(std::max(0.0, wait)), frames));
    }
    // Its track is gone, and the time with it.
    v.active = false;
    return frames;
}

void render_bus_voices(xa_bus* bus, uint32_t frames, uint64_t engine_frame) {
    bool muted = bus->muted.load(std::memory_order_relaxed);
    float* dst = bus->mix_buf.data();

    for (auto& v : bus->voices) {
        if (!v.active || !v.sample) continue;

        uint32_t offset = 0;
        if (v.track_id != 0) {
            offset = begin_on_track(v, bus->engine, frames);
            if (offset >= frames) continue;
            v.track_id = 0;
            v.start_frame = engine_frame + offset;
        } else if (v.start_frame > engine_frame) {
            uint64_t wait = v.start_frame - engine_frame;
            if (wait >= frames) continue;
            offset = static_cast<uint32_t>(wait);
        }

        const float* pcm = v.sample->pcm_stereo.data();
        uint64_t max_frames = v.sample->frame_count;
        float pan_l, pan_r;
        compute_pan_gains(v.pan.current, pan_l, pan_r);

        for (uint32_t i = offset; i < frames; ++i) {
            uint64_t idx = static_cast<uint64_t>(v.frame_pos);
            if (idx >= max_frames) {
                if (!v.loop) {
                    v.active = false;
                    break;
                }
                v.frame_pos = std::fmod(v.frame_pos, static_cast<double>(max_frames));
                idx = static_cast<uint64_t>(v.frame_pos);
            }
            float gain = v.volume.next();
            if (v.pan.is_ramping()) compute_pan_gains(v.pan.next(), pan_l, pan_r);
            if (v.fading_out) {
                if (v.fade_remaining == 0) {
                    v.active = false;
                    break;
                }
                gain *= static_cast<float>(v.fade_remaining) / static_cast<float>(std::max<uint32_t>(1, v.fade_total));
                v.fade_remaining--;
            }

            if (!muted) {
                float frac = static_cast<float>(v.frame_pos - static_cast<double>(idx));
                uint64_t after = idx + 1 < max_frames ? idx + 1 : v.loop ? 0 : idx;
                float sl = pcm[idx * 2] + (pcm[after * 2] - pcm[idx * 2]) * frac;
                float sr = pcm[idx * 2 + 1] + (pcm[after * 2 + 1] - pcm[idx * 2 + 1]) * frac;
                dst[i * 2] += sl * pan_l * gain;
                dst[i * 2 + 1] += sr * pan_r * gain;
            }
            v.frame_pos += static_cast<double>(v.pitch.next());
        }
    }
}

// Lowers a bus, whose own volume is in already, while the one it is lowered by is heard.
void duck_bus(xa_bus* bus, uint32_t frames) {
    const float* key = bus->duck_by->mix_buf.data();
    for (uint32_t i = 0; i < frames; ++i) {
        bool heard = std::max(std::fabs(key[i * 2]), std::fabs(key[i * 2 + 1])) > kHeard;
        bus->duck_quiet = heard ? 0.0 : bus->duck_quiet + 1.0;
        bus->duck_depth = bus->duck_quiet <= bus->duck_hold
            ? std::min(1.0, bus->duck_depth + 1.0 / bus->duck_attack)
            : std::max(0.0, bus->duck_depth - 1.0 / bus->duck_release);
        float gain = 1.0f + (bus->duck_gain - 1.0f) * static_cast<float>(bus->duck_depth);
        bus->mix_buf[i * 2] *= gain;
        bus->mix_buf[i * 2 + 1] *= gain;
    }
}

void finalize_bus(xa_bus* bus, uint32_t frames, uint32_t sample_rate) {
    bool muted = bus->muted.load(std::memory_order_relaxed);
    if (muted) {
        bus->volume.advance(frames);
        bus->pan.advance(frames);
        std::memset(bus->mix_buf.data(), 0, frames * 2 * sizeof(float));
        return;
    }

    bus->filter.process(bus->mix_buf.data(), frames, sample_rate);
    for (uint32_t i = 0; i < frames; ++i) {
        float vol = bus->volume.next();
        float p = bus->pan.next();
        float gl, gr;
        compute_pan_gains(p, gl, gr);
        bus->mix_buf[i * 2] *= vol * gl;
        bus->mix_buf[i * 2 + 1] *= vol * gr;
    }
}

void xa_device_data_callback(ma_device* device, void* output, const void* /*input*/, ma_uint32 frame_count) {
    auto* engine = static_cast<xa_engine*>(device->pUserData);
    if (!engine || !output) return;
    engine->mix_block(static_cast<float*>(output), frame_count, true);
}

void xa_device_notification_callback(const ma_device_notification* notification) {
    if (!notification || !notification->pDevice) return;
    auto* engine = static_cast<xa_engine*>(notification->pDevice->pUserData);
    if (!engine || engine->shutting_down.load(std::memory_order_relaxed)) return;

    if (notification->type == ma_device_notification_type_rerouted) {
        xa_event ev{XA_EVENT_DEVICE_CHANGED, 0, 0, 0.0};
        engine->events.push(ev);
    } else if (notification->type == ma_device_notification_type_stopped) {
        engine->device_lost_flag.store(true, std::memory_order_release);
        xa_event ev{XA_EVENT_DEVICE_LOST, 0, 0, 0.0};
        engine->events.push(ev);
    }
}

bool open_playback_device(xa_engine* engine, const char* device_id, int32_t share_mode) {
    if (engine->device_init) {
        ma_device_uninit(&engine->device);
        engine->device_init = false;
    }

    ma_device_id selected_id{};
    bool has_selected = false;
    if (device_id && *device_id) {
        ma_device_info* infos = nullptr;
        ma_uint32 count = 0;
        if (ma_context_get_devices(&engine->context, &infos, &count, nullptr, nullptr) == MA_SUCCESS) {
            for (ma_uint32 i = 0; i < count; ++i) {
                if (std::strcmp(infos[i].name, device_id) == 0) {
                    selected_id = infos[i].id;
                    has_selected = true;
                    break;
                }
            }
        }
    }

    auto try_open = [&](int32_t mode) -> bool {
        ma_device_config cfg = ma_device_config_init(ma_device_type_playback);
        cfg.playback.format = ma_format_f32;
        cfg.playback.channels = 2;
        cfg.playback.pDeviceID = has_selected ? &selected_id : nullptr;
        cfg.playback.shareMode = (mode == XA_SHARE_EXCLUSIVE) ? ma_share_mode_exclusive : ma_share_mode_shared;
        cfg.sampleRate = engine->options.sample_rate;
        cfg.dataCallback = xa_device_data_callback;
        cfg.notificationCallback = xa_device_notification_callback;
        cfg.pUserData = engine;
        cfg.performanceProfile = (mode == XA_SHARE_SHARED)
            ? ma_performance_profile_conservative
            : ma_performance_profile_low_latency;
        if (engine->options.target_period_ms > 0) {
            cfg.periodSizeInMilliseconds = engine->options.target_period_ms;
        }
        cfg.periods = (mode == XA_SHARE_SHARED) ? 3 : 2;
        cfg.wasapi.noAutoConvertSRC = (mode == XA_SHARE_EXCLUSIVE) ? MA_TRUE : MA_FALSE;

        if (ma_device_init(&engine->context, &cfg, &engine->device) != MA_SUCCESS) {
            return false;
        }
        if (ma_device_start(&engine->device) != MA_SUCCESS) {
            ma_device_uninit(&engine->device);
            return false;
        }
        engine->device_init = true;
        engine->active_share_mode = mode;
        engine->active_backend = from_ma_backend(engine->context.backend);
        engine->sample_rate = engine->device.sampleRate > 0 ? engine->device.sampleRate : 48000;
        engine->channels = engine->device.playback.channels > 0 ? engine->device.playback.channels : 2;
        engine->period_frames = engine->device.playback.internalPeriodSizeInFrames > 0
            ? engine->device.playback.internalPeriodSizeInFrames
            : 256;
        uint32_t periods = engine->device.playback.internalPeriods > 0
            ? engine->device.playback.internalPeriods
            : 2;
        engine->buffer_period_ms = static_cast<double>(engine->period_frames) * 1000.0 / engine->sample_rate;
        engine->output_latency_ms = engine->buffer_period_ms * static_cast<double>(periods);
        return true;
    };

    if (try_open(share_mode)) return true;
    if (engine->options.allow_fallback) {
        if (share_mode == XA_SHARE_EXCLUSIVE && try_open(XA_SHARE_LOW_LATENCY)) return true;
        if (share_mode != XA_SHARE_SHARED && try_open(XA_SHARE_SHARED)) return true;
    }
    return false;
}

} // namespace

void xa_engine::mix_block(float* out_stereo, uint32_t frames, bool real_time) {
    std::lock_guard<std::mutex> lock(mix_mutex);

    // Clear bus buffers
    master_bus.mix_buf.resize(frames * 2);
    std::memset(master_bus.mix_buf.data(), 0, frames * 2 * sizeof(float));
    for (xa_bus* b : buses) {
        b->mix_buf.resize(frames * 2);
        std::memset(b->mix_buf.data(), 0, frames * 2 * sizeof(float));
    }

    // Render all tracks into their target buses
    for (xa_track* tr : tracks) {
        render_track(tr, frames, real_time);
    }

    // Render voices on each bus and sum child buses into master
    render_bus_voices(&master_bus, frames, total_engine_frames);
    for (xa_bus* b : buses) {
        render_bus_voices(b, frames, total_engine_frames);
        finalize_bus(b, frames, sample_rate);
    }
    for (xa_bus* b : buses) {
        if (b->duck_by) duck_bus(b, frames);
        b->tap.push(b->mix_buf.data(), frames);
        for (uint32_t i = 0; i < frames * 2; ++i) {
            master_bus.mix_buf[i] += b->mix_buf[i];
        }
    }

    // Finalize master bus DSP + optional soft-limiter
    bool master_muted = master_bus.muted.load(std::memory_order_relaxed);
    if (master_muted) {
        master_bus.volume.advance(frames);
        master_bus.pan.advance(frames);
        std::memset(master_bus.mix_buf.data(), 0, frames * 2 * sizeof(float));
    } else {
        master_bus.filter.process(master_bus.mix_buf.data(), frames, sample_rate);
        for (uint32_t i = 0; i < frames; ++i) {
            float vol = master_bus.volume.next();
            float p = master_bus.pan.next();
            float gl, gr;
            compute_pan_gains(p, gl, gr);
            master_bus.mix_buf[i * 2] *= vol * gl;
            master_bus.mix_buf[i * 2 + 1] *= vol * gr;
        }
        if (master_limiter_enabled.load(std::memory_order_relaxed)) {
            limiter.process(master_bus.mix_buf.data(), frames, sample_rate);
        }
    }
    master_bus.tap.push(master_bus.mix_buf.data(), frames);

    if (out_stereo) {
        std::memcpy(out_stereo, master_bus.mix_buf.data(), frames * 2 * sizeof(float));
    }
    total_engine_frames += frames;
}

// ============================================================================
// C API Implementation
// ============================================================================

extern "C" {

XA_API int32_t xa_enumerate_devices(int32_t backend, xa_device_info* out_devices, int32_t max_devices) {
    if (!out_devices || max_devices <= 0) return 0;
    ma_context ctx{};
    ma_backend backends[1];
    ma_uint32 backend_count = 0;
    if (backend != XA_BACKEND_AUTO) {
        backends[0] = to_ma_backend(backend);
        backend_count = 1;
    }
    if (ma_context_init(backend_count > 0 ? backends : nullptr, backend_count, nullptr, &ctx) != MA_SUCCESS) {
        return 0;
    }
    ma_device_info* infos = nullptr;
    ma_uint32 count = 0;
    int32_t written = 0;
    if (ma_context_get_devices(&ctx, &infos, &count, nullptr, nullptr) == MA_SUCCESS) {
        int32_t limit = std::min<int32_t>(static_cast<int32_t>(count), max_devices);
        for (int32_t i = 0; i < limit; ++i) {
            xa_device_info& dst = out_devices[i];
            std::memset(&dst, 0, sizeof(dst));
            std::strncpy(dst.id, infos[i].name, sizeof(dst.id) - 1);
            std::strncpy(dst.name, infos[i].name, sizeof(dst.name) - 1);
            dst.is_default = infos[i].isDefault ? 1 : 0;
            dst.backend = from_ma_backend(ctx.backend);
            dst.preferred_sample_rate = 48000;
            dst.channels = 2;
            written++;
        }
    }
    ma_context_uninit(&ctx);
    return written;
}

XA_API xa_engine* xa_engine_create(const xa_engine_options* options) {
    auto* engine = new xa_engine();
    if (options) {
        engine->options = *options;
    } else {
        engine->options.backend = XA_BACKEND_AUTO;
        engine->options.share_mode = XA_SHARE_LOW_LATENCY;
        engine->options.sample_rate = 48000;
        engine->options.target_period_ms = 4;
        engine->options.allow_fallback = 1;
        engine->options.enable_master_limiter = 1;
        engine->options.device_id = nullptr;
    }
    engine->master_limiter_enabled.store(engine->options.enable_master_limiter != 0);
    engine->master_bus.engine = engine;
    engine->master_bus.name = "Master";
    engine->master_bus.is_master = true;
    engine->master_bus.max_voices = 64;

    if (engine->options.backend == XA_BACKEND_NULL) {
        engine->is_null_backend = true;
        engine->active_backend = XA_BACKEND_NULL;
        engine->active_share_mode = XA_SHARE_SHARED;
        engine->sample_rate = engine->options.sample_rate > 0 ? engine->options.sample_rate : 48000;
        engine->channels = 2;
        engine->period_frames = std::max<uint32_t>(
            64, engine->sample_rate * std::max<uint32_t>(1, engine->options.target_period_ms) / 1000);
        engine->buffer_period_ms = static_cast<double>(engine->period_frames) * 1000.0 / engine->sample_rate;
        engine->output_latency_ms = 0.0;
        return engine;
    }

    ma_backend backends[2];
    ma_uint32 backend_count = 0;
    if (engine->options.backend != XA_BACKEND_AUTO) {
        backends[0] = to_ma_backend(engine->options.backend);
        backend_count = 1;
    }
    if (ma_context_init(backend_count > 0 ? backends : nullptr, backend_count, nullptr, &engine->context) != MA_SUCCESS) {
        if (engine->options.allow_fallback &&
            ma_context_init(nullptr, 0, nullptr, &engine->context) == MA_SUCCESS) {
            engine->context_init = true;
        } else {
            delete engine;
            return nullptr;
        }
    } else {
        engine->context_init = true;
    }

    if (!open_playback_device(engine, engine->options.device_id, engine->options.share_mode)) {
        // Fallback to Null backend if no audio hardware is available and fallback is enabled
        if (engine->options.allow_fallback) {
            engine->is_null_backend = true;
            engine->active_backend = XA_BACKEND_NULL;
            engine->sample_rate = engine->options.sample_rate > 0 ? engine->options.sample_rate : 48000;
            engine->channels = 2;
            engine->period_frames = 256;
            engine->buffer_period_ms = static_cast<double>(engine->period_frames) * 1000.0 / engine->sample_rate;
            engine->output_latency_ms = 0.0;
            return engine;
        }
        ma_context_uninit(&engine->context);
        delete engine;
        return nullptr;
    }

    return engine;
}

XA_API void xa_engine_destroy(xa_engine* engine) {
    if (!engine) return;
    engine->shutting_down.store(true, std::memory_order_release);
    if (engine->device_init) {
        ma_device_uninit(&engine->device);
        engine->device_init = false;
    }
    if (engine->context_init) {
        ma_context_uninit(&engine->context);
        engine->context_init = false;
    }
    {
        std::lock_guard<std::mutex> lock(engine->mix_mutex);
        for (xa_track* tr : engine->tracks) delete tr;
        engine->tracks.clear();
        for (xa_bus* b : engine->buses) delete b;
        engine->buses.clear();
    }
    delete engine;
}

XA_API void xa_engine_get_info(xa_engine* engine, xa_engine_info* out_info) {
    if (!engine || !out_info) return;
    out_info->active_backend = engine->active_backend;
    out_info->active_share_mode = engine->active_share_mode;
    out_info->sample_rate = engine->sample_rate;
    out_info->channels = engine->channels;
    out_info->period_frames = engine->period_frames;
    out_info->buffer_period_ms = engine->buffer_period_ms;
    out_info->output_latency_ms = engine->output_latency_ms;
}

XA_API int32_t xa_engine_switch_device(xa_engine* engine, const char* device_id, int32_t share_mode) {
    if (!engine || engine->is_null_backend || !engine->context_init) return 0;
    bool ok = open_playback_device(engine, device_id, share_mode);
    if (ok) {
        engine->device_lost_flag.store(false, std::memory_order_release);
        xa_event ev{XA_EVENT_DEVICE_CHANGED, 0, 0, 0.0};
        engine->events.push(ev);
    }
    return ok ? 1 : 0;
}

XA_API void xa_engine_set_master_limiter(xa_engine* engine, int32_t enabled) {
    if (!engine) return;
    engine->master_limiter_enabled.store(enabled != 0, std::memory_order_relaxed);
}

XA_API uint32_t xa_engine_step(xa_engine* engine, uint32_t frame_count, float* out_interleaved_stereo) {
    if (!engine || frame_count == 0) return 0;
    engine->mix_block(out_interleaved_stereo, frame_count, false);
    return frame_count;
}

XA_API int32_t xa_engine_poll_event(xa_engine* engine, xa_event* out_event) {
    if (!engine || !out_event) return 0;
    // Automatic hot-plug recovery if the device stopped unexpectedly
    if (engine->device_lost_flag.exchange(false, std::memory_order_acq_rel) && !engine->is_null_backend) {
        open_playback_device(engine, nullptr, engine->active_share_mode);
    }
    return engine->events.pop(out_event) ? 1 : 0;
}

XA_API xa_bus* xa_engine_get_master_bus(xa_engine* engine) {
    return engine ? &engine->master_bus : nullptr;
}

// --- Bus API ---

XA_API xa_bus* xa_bus_create(xa_engine* engine, const char* name, float volume, uint32_t max_voices) {
    if (!engine) return nullptr;
    auto* bus = new xa_bus();
    bus->engine = engine;
    bus->name = name ? name : "Bus";
    bus->volume.set_immediate(xa::clampf(volume, 0.0f, 4.0f));
    bus->max_voices = std::max<uint32_t>(1, max_voices);
    bus->voices.reserve(bus->max_voices);
    std::lock_guard<std::mutex> lock(engine->mix_mutex);
    engine->buses.push_back(bus);
    return bus;
}

XA_API void xa_bus_destroy(xa_bus* bus) {
    if (!bus || bus->is_master || !bus->engine) return;
    xa_engine* engine = bus->engine;
    {
        std::lock_guard<std::mutex> lock(engine->mix_mutex);
        auto it = std::find(engine->buses.begin(), engine->buses.end(), bus);
        if (it != engine->buses.end()) engine->buses.erase(it);
        for (xa_track* tr : engine->tracks) {
            if (tr->bus == bus) tr->bus = &engine->master_bus;
        }
        for (xa_bus* b : engine->buses) {
            if (b->duck_by == bus) b->duck_by = nullptr;
        }
    }
    delete bus;
}

XA_API void xa_bus_set_volume(xa_bus* bus, float volume, double duration_seconds, int32_t easing) {
    if (!bus || !bus->engine) return;
    std::lock_guard<std::mutex> lock(bus->engine->mix_mutex);
    bus->volume.slide_to(xa::clampf(volume, 0.0f, 4.0f), duration_seconds, bus->engine->sample_rate,
                         static_cast<xa_easing>(easing));
}

XA_API float xa_bus_get_volume(xa_bus* bus) {
    return bus ? bus->volume.target : 0.0f;
}

XA_API void xa_bus_set_pan(xa_bus* bus, float pan, double duration_seconds, int32_t easing) {
    if (!bus || !bus->engine) return;
    std::lock_guard<std::mutex> lock(bus->engine->mix_mutex);
    bus->pan.slide_to(xa::clampf(pan, -1.0f, 1.0f), duration_seconds, bus->engine->sample_rate,
                      static_cast<xa_easing>(easing));
}

XA_API float xa_bus_get_pan(xa_bus* bus) {
    return bus ? bus->pan.target : 0.0f;
}

XA_API void xa_bus_set_muted(xa_bus* bus, int32_t muted) {
    if (bus) bus->muted.store(muted != 0, std::memory_order_relaxed);
}

XA_API int32_t xa_bus_get_muted(xa_bus* bus) {
    return (bus && bus->muted.load(std::memory_order_relaxed)) ? 1 : 0;
}

XA_API void xa_bus_set_max_voices(xa_bus* bus, uint32_t max_voices) {
    if (!bus || !bus->engine) return;
    std::lock_guard<std::mutex> lock(bus->engine->mix_mutex);
    bus->max_voices = std::max<uint32_t>(1, max_voices);
}

XA_API uint32_t xa_bus_get_max_voices(xa_bus* bus) {
    return bus ? bus->max_voices : 0;
}

XA_API uint32_t xa_bus_get_active_voices(xa_bus* bus) {
    if (!bus || !bus->engine) return 0;
    std::lock_guard<std::mutex> lock(bus->engine->mix_mutex);
    uint32_t count = 0;
    for (const auto& v : bus->voices) {
        if (v.active) count++;
    }
    return count;
}

XA_API void xa_bus_set_filter(xa_bus* bus, int32_t filter_type, float cutoff_hz, float q, float gain_db,
                              double duration_seconds, int32_t easing) {
    if (!bus || !bus->engine) return;
    std::lock_guard<std::mutex> lock(bus->engine->mix_mutex);
    bus->filter.configure(static_cast<xa_filter_type>(filter_type), cutoff_hz, q, gain_db,
                          duration_seconds, bus->engine->sample_rate, static_cast<xa_easing>(easing));
}

XA_API void xa_bus_play_sample(xa_bus* bus, xa_sample* sample, const xa_play_options* options) {
    if (!bus || !bus->engine || !sample || sample->frame_count == 0) return;
    xa_play_options opt{};
    if (options) {
        opt = *options;
    } else {
        opt.volume = 1.0f;
        opt.pitch = 1.0f;
        opt.pan = 0.0f;
        opt.cut_group = 0;
        opt.priority = 0;
        opt.delay_seconds = 0.0;
        opt.dedup_window_ms = 0.0;
    }
    if (opt.track_id != 0 && !std::isfinite(opt.track_seconds)) return;

    std::lock_guard<std::mutex> lock(bus->engine->mix_mutex);
    uint64_t now_frame = bus->engine->total_engine_frames;
    uint64_t delay_frames = opt.delay_seconds > 0.0
        ? static_cast<uint64_t>(opt.delay_seconds * bus->engine->sample_rate)
        : 0;
    uint64_t trigger_frame = now_frame + delay_frames;

    // Micro-window deduplication
    if (opt.dedup_window_ms > 0.0 && sample->has_triggered.load(std::memory_order_relaxed)) {
        uint64_t window_frames = static_cast<uint64_t>(opt.dedup_window_ms * bus->engine->sample_rate / 1000.0);
        uint64_t last = sample->last_trigger_frame.load(std::memory_order_relaxed);
        if (trigger_frame >= last && (trigger_frame - last) < window_frames) {
            return;
        }
    }
    sample->last_trigger_frame.store(trigger_frame, std::memory_order_relaxed);
    sample->has_triggered.store(true, std::memory_order_relaxed);

    uint32_t fade_frames = std::max<uint32_t>(1, bus->engine->sample_rate * 25 / 10000); // 2.5 ms

    // Cut / choke group fade-out
    if (opt.cut_group != 0) {
        for (auto& v : bus->voices) {
            if (v.active && v.cut_group == opt.cut_group) v.fade_out(fade_frames);
        }
    }

    // Count the voices heard and find a free slot. One that waits for its time takes no other's place, and loses its own to none.
    uint32_t active_count = 0;
    Voice* free_slot = nullptr;
    for (auto& v : bus->voices) {
        if (v.active) {
            if (!v.waits(now_frame)) active_count++;
        } else if (!free_slot) {
            free_slot = &v;
        }
    }

    Voice* slot = nullptr;
    if (active_count < bus->max_voices || opt.track_id != 0 || delay_frames > 0) {
        if (free_slot) {
            slot = free_slot;
        } else {
            bus->voices.emplace_back();
            slot = &bus->voices.back();
        }
    } else {
        // Smart stealing: prefer fading voices, then lowest priority, then oldest
        Voice* victim = nullptr;
        for (auto& v : bus->voices) {
            if (!v.active || v.waits(now_frame)) continue;
            if (!victim) {
                victim = &v;
                continue;
            }
            if (v.fading_out && !victim->fading_out) {
                victim = &v;
            } else if (v.fading_out == victim->fading_out) {
                if (v.priority < victim->priority ||
                    (v.priority == victim->priority && v.birth_order < victim->birth_order)) {
                    victim = &v;
                }
            }
        }
        if (!victim || victim->priority > opt.priority) {
            return; // all active voices have strictly higher priority
        }
        slot = victim;
    }

    slot->sample = sample;
    slot->frame_pos = 0.0;
    slot->volume.set_immediate(opt.fade_in_seconds > 0.0 ? 0.0f : voice_volume(opt.volume));
    slot->volume.slide_to(voice_volume(opt.volume), opt.fade_in_seconds, bus->engine->sample_rate, XA_EASE_LINEAR);
    slot->pitch.set_immediate(voice_pitch(opt.pitch));
    slot->pan.set_immediate(voice_pan(opt.pan));
    slot->id = opt.id;
    slot->loop = opt.loop != 0;
    slot->track_id = opt.track_id;
    slot->track_seconds = opt.track_seconds;
    slot->cut_group = opt.cut_group;
    slot->priority = opt.priority;
    slot->start_frame = trigger_frame;
    slot->birth_order = ++bus->voice_birth_counter;
    slot->active = true;
    slot->fading_out = false;
    slot->fade_remaining = 0;
    slot->fade_total = 0;
}

XA_API void xa_bus_set_duck(xa_bus* bus, xa_bus* by, float gain, double attack_seconds, double hold_seconds, double release_seconds) {
    if (!bus || !bus->engine || by == bus) return;
    std::lock_guard<std::mutex> lock(bus->engine->mix_mutex);
    double rate = bus->engine->sample_rate;
    bus->duck_by = by;
    bus->duck_gain = xa::clampf(gain, 0.0f, 1.0f);
    bus->duck_attack = std::max(1.0, attack_seconds * rate);
    bus->duck_hold = std::max(0.0, hold_seconds * rate);
    bus->duck_release = std::max(1.0, release_seconds * rate);
}

XA_API int32_t xa_engine_set_voice(xa_engine* engine, uint64_t id, float volume, float pitch, float pan, double duration_seconds) {
    if (!engine || id == 0) return 0;
    std::lock_guard<std::mutex> lock(engine->mix_mutex);
    return with_voice(engine, id, [&](Voice& v) {
        v.volume.slide_to(voice_volume(volume), duration_seconds, engine->sample_rate, XA_EASE_LINEAR);
        v.pitch.slide_to(voice_pitch(pitch), duration_seconds, engine->sample_rate, XA_EASE_LINEAR);
        v.pan.slide_to(voice_pan(pan), duration_seconds, engine->sample_rate, XA_EASE_LINEAR);
    }) ? 1 : 0;
}

XA_API void xa_engine_stop_voice(xa_engine* engine, uint64_t id, double fade_seconds) {
    if (!engine || id == 0) return;
    std::lock_guard<std::mutex> lock(engine->mix_mutex);
    uint64_t now = engine->total_engine_frames;
    uint32_t frames = static_cast<uint32_t>(std::max(1.0, fade_seconds * engine->sample_rate));
    with_voice(engine, id, [&](Voice& v) {
        if (v.waits(now)) v.active = false;
        else v.fade_out(frames);
    });
}

XA_API void xa_bus_stop_all(xa_bus* bus) {
    if (!bus || !bus->engine) return;
    std::lock_guard<std::mutex> lock(bus->engine->mix_mutex);
    for (auto& v : bus->voices) v.active = false;
}

XA_API void xa_bus_stop_cut_group(xa_bus* bus, int32_t cut_group) {
    if (!bus || !bus->engine || cut_group == 0) return;
    std::lock_guard<std::mutex> lock(bus->engine->mix_mutex);
    uint32_t fade_frames = std::max<uint32_t>(1, bus->engine->sample_rate * 25 / 10000);
    for (auto& v : bus->voices) {
        if (v.active && v.cut_group == cut_group) v.fade_out(fade_frames);
    }
}

XA_API void xa_bus_get_tap_levels(xa_bus* bus, xa_tap_levels* out_levels) {
    if (!bus || !out_levels) return;
    bus->tap.get_levels(out_levels);
}

XA_API uint32_t xa_bus_read_tap_mono(xa_bus* bus, float* out_samples, uint32_t count) {
    if (!bus) return 0;
    return bus->tap.read_latest_mono(out_samples, count);
}

// --- Sample API ---

namespace {
xa_sample* decode_sample_from_decoder(xa::UnifiedDecoder& dec) {
    auto* sample = new xa_sample();
    sample->sample_rate = dec.sample_rate;
    sample->channels = 2;
    if (dec.total_frames > 0) {
        sample->pcm_stereo.reserve(dec.total_frames * 2);
    }
    float chunk[4096 * 2];
    while (true) {
        uint64_t got = dec.read_frames(chunk, 4096);
        if (got == 0) break;
        sample->pcm_stereo.insert(sample->pcm_stereo.end(), chunk, chunk + got * 2);
    }
    sample->frame_count = sample->pcm_stereo.size() / 2;
    if (sample->frame_count == 0) {
        delete sample;
        return nullptr;
    }
    return sample;
}
} // namespace

XA_API xa_sample* xa_sample_load_file(xa_engine* engine, const char* path) {
    if (!engine || !path) return nullptr;
    xa::UnifiedDecoder dec;
    if (!dec.open_file(path, engine->sample_rate, 2)) return nullptr;
    xa_sample* s = decode_sample_from_decoder(dec);
    if (s) s->engine = engine;
    return s;
}

XA_API xa_sample* xa_sample_load_memory(xa_engine* engine, const uint8_t* data, size_t size) {
    if (!engine || !data || size == 0) return nullptr;
    xa::UnifiedDecoder dec;
    if (!dec.open_memory(data, size, engine->sample_rate, 2)) return nullptr;
    xa_sample* s = decode_sample_from_decoder(dec);
    if (s) s->engine = engine;
    return s;
}

XA_API void xa_sample_destroy(xa_sample* sample) {
    if (!sample) return;
    if (sample->engine && !sample->engine->shutting_down.load(std::memory_order_acquire)) {
        std::lock_guard<std::mutex> lock(sample->engine->mix_mutex);
        auto clear_bus = [&](xa_bus* b) {
            for (auto& v : b->voices) {
                if (v.sample == sample) {
                    v.active = false;
                    v.sample = nullptr;
                }
            }
        };
        clear_bus(&sample->engine->master_bus);
        for (xa_bus* b : sample->engine->buses) {
            clear_bus(b);
        }
    }
    delete sample;
}

XA_API void xa_sample_get_info(xa_sample* sample, xa_sample_info* out_info) {
    if (!sample || !out_info) return;
    out_info->frame_count = sample->frame_count;
    out_info->sample_rate = sample->sample_rate;
    out_info->channels = sample->channels;
    out_info->duration_seconds = sample->sample_rate > 0
        ? static_cast<double>(sample->frame_count) / sample->sample_rate
        : 0.0;
}

// --- Track API ---

namespace {
xa_track* attach_track(xa_engine* engine, xa_bus* bus, xa_track* tr) {
    tr->engine = engine;
    tr->bus = bus ? bus : &engine->master_bus;
    tr->id = engine->next_track_id.fetch_add(1, std::memory_order_relaxed);
    tr->sample_rate = tr->decoder.sample_rate;
    tr->total_frames = tr->decoder.total_frames;
    publish_track_clock(tr, engine->period_frames, false);
    std::lock_guard<std::mutex> lock(engine->mix_mutex);
    engine->tracks.push_back(tr);
    return tr;
}
} // namespace

XA_API xa_track* xa_track_load_file(xa_engine* engine, xa_bus* bus, const char* path) {
    if (!engine || !path) return nullptr;
    auto* tr = new xa_track();
    if (!tr->decoder.open_file(path, engine->sample_rate, 2)) {
        delete tr;
        return nullptr;
    }
    return attach_track(engine, bus, tr);
}

XA_API xa_track* xa_track_load_memory(xa_engine* engine, xa_bus* bus, const uint8_t* data, size_t size) {
    if (!engine || !data || size == 0) return nullptr;
    auto* tr = new xa_track();
    if (!tr->decoder.open_memory(data, size, engine->sample_rate, 2)) {
        delete tr;
        return nullptr;
    }
    return attach_track(engine, bus, tr);
}

XA_API void xa_track_destroy(xa_track* track) {
    if (!track || !track->engine) return;
    xa_engine* engine = track->engine;
    {
        std::lock_guard<std::mutex> lock(engine->mix_mutex);
        auto it = std::find(engine->tracks.begin(), engine->tracks.end(), track);
        if (it != engine->tracks.end()) engine->tracks.erase(it);
    }
    delete track;
}

XA_API uint64_t xa_track_get_id(xa_track* track) {
    return track ? track->id : 0;
}

XA_API double xa_track_get_length_seconds(xa_track* track) {
    if (!track || track->sample_rate == 0) return 0.0;
    return static_cast<double>(track->total_frames) / track->sample_rate;
}

XA_API void xa_track_play(xa_track* track) {
    if (!track || !track->engine) return;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    track->playing = true;
    track->steady_chunks = 0;
    publish_track_clock(track, track->engine->period_frames, false);
}

XA_API void xa_track_play_from(xa_track* track, double start_seconds) {
    if (!track || !track->engine) return;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    go_to(track, start_seconds);
    track->playing = true;
    publish_track_clock(track, track->engine->period_frames, false);
}

XA_API void xa_track_pause(xa_track* track) {
    if (!track || !track->engine) return;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    track->playing = false;
    track->steady_chunks = 0;
    publish_track_clock(track, track->engine->period_frames, false);
}

XA_API void xa_track_stop(xa_track* track) {
    if (!track || !track->engine) return;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    track->playing = false;
    go_to(track, 0.0);
    publish_track_clock(track, track->engine->period_frames, false);
}

XA_API void xa_track_seek(xa_track* track, double seconds) {
    if (!track || !track->engine) return;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    go_to(track, seconds);
    publish_track_clock(track, track->engine->period_frames, false);
}

XA_API void xa_track_set_loop(xa_track* track, double start_seconds, double end_seconds) {
    if (!track || !track->engine) return;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    double s = std::max(0.0, start_seconds);
    double e = std::max(s, end_seconds);
    track->loop_start_frame = static_cast<uint64_t>(std::llround(s * track->sample_rate));
    track->loop_end_frame = static_cast<uint64_t>(std::llround(e * track->sample_rate));
    track->loop_enabled = track->loop_end_frame > track->loop_start_frame;
}

XA_API void xa_track_clear_loop(xa_track* track) {
    if (!track || !track->engine) return;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    track->loop_enabled = false;
}

XA_API void xa_track_set_volume(xa_track* track, float volume, double duration_seconds, int32_t easing) {
    if (!track || !track->engine) return;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    track->volume.slide_to(xa::clampf(volume, 0.0f, 4.0f), duration_seconds, track->sample_rate,
                           static_cast<xa_easing>(easing));
}

XA_API void xa_track_drop_waiting(xa_track* track) {
    if (!track || !track->engine) return;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    auto drop = [&](xa_bus* bus) {
        for (auto& v : bus->voices) {
            if (v.track_id == track->id) v.active = false;
        }
    };
    drop(&track->engine->master_bus);
    for (xa_bus* b : track->engine->buses) drop(b);
}

XA_API void xa_track_fade_out(xa_track* track, double seconds) {
    if (!track || !track->engine) return;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    track->volume.slide_to(0.0f, seconds, track->engine->sample_rate, XA_EASE_LINEAR);
    track->ends_silent = true;
}

XA_API float xa_track_get_volume(xa_track* track) {
    return track ? track->volume.target : 0.0f;
}

XA_API void xa_track_set_pan(xa_track* track, float pan, double duration_seconds, int32_t easing) {
    if (!track || !track->engine) return;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    track->pan.slide_to(xa::clampf(pan, -1.0f, 1.0f), duration_seconds, track->sample_rate,
                        static_cast<xa_easing>(easing));
}

XA_API float xa_track_get_pan(xa_track* track) {
    return track ? track->pan.target : 0.0f;
}

XA_API void xa_track_set_rate(xa_track* track, double rate, double duration_seconds, int32_t easing) {
    if (!track || !track->engine) return;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    float r = static_cast<float>(xa::clampd(rate, 0.25, 4.0));
    if (track->stretch_active && duration_seconds <= 0.0) {
        track->queue.give_back(static_cast<size_t>(std::llround(track->held_frames())));
        track->rate.set_immediate(r);
        prime_stretcher(track);
    } else {
        track->rate.slide_to(r, duration_seconds, track->sample_rate, static_cast<xa_easing>(easing));
    }
    publish_track_clock(track, track->engine->period_frames, false);
}

XA_API double xa_track_get_rate(xa_track* track) {
    return track ? static_cast<double>(track->rate.target) : 1.0;
}

XA_API void xa_track_set_tempo(xa_track* track, double tempo) {
    if (!track || !track->engine) return;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    set_stretch(track, xa::clampd(tempo, 0.25, 4.0), track->semitones);
    publish_track_clock(track, track->engine->period_frames, false);
}

XA_API double xa_track_get_tempo(xa_track* track) {
    return track ? track->tempo : 1.0;
}

XA_API void xa_track_set_semitones(xa_track* track, double semitones) {
    if (!track || !track->engine) return;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    set_stretch(track, track->tempo, xa::clampd(semitones, -24.0, 24.0));
    publish_track_clock(track, track->engine->period_frames, false);
}

XA_API double xa_track_get_semitones(xa_track* track) {
    return track ? track->semitones : 0.0;
}

XA_API void xa_track_set_filter(xa_track* track, int32_t filter_type, float cutoff_hz, float q, float gain_db,
                                double duration_seconds, int32_t easing) {
    if (!track || !track->engine) return;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    track->filter.configure(static_cast<xa_filter_type>(filter_type), cutoff_hz, q, gain_db,
                            duration_seconds, track->sample_rate, static_cast<xa_easing>(easing));
}

XA_API int32_t xa_track_add_marker(xa_track* track, double position_seconds) {
    if (!track || !track->engine) return 0;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    int32_t id = track->next_marker_id++;
    double cur = track->pre_roll_frames > 0
        ? -static_cast<double>(track->pre_roll_frames) / track->sample_rate
        : track->position_frames() / track->sample_rate;
    track->markers.push_back(Marker{id, position_seconds, position_seconds < cur});
    return id;
}

XA_API void xa_track_clear_markers(xa_track* track) {
    if (!track || !track->engine) return;
    std::lock_guard<std::mutex> lock(track->engine->mix_mutex);
    track->markers.clear();
}

XA_API void xa_track_get_clock(xa_track* track, xa_clock_snapshot* out_clock) {
    if (!track || !track->engine || !out_clock) return;
    double raw = 0.0, line = 0.0, pll_line = 0.0, pll_scale = 1.0, eff = 1.0;
    uint64_t chunk_frames = 0;
    int64_t chunks = 0;
    int32_t playing = 0, pre_roll = 0;

    for (int attempt = 0; attempt < 8; ++attempt) {
        uint64_t s1 = track->clock.seq.load(std::memory_order_acquire);
        if ((s1 & 1u) != 0) continue;
        raw = track->clock.raw_position_seconds;
        line = track->clock.steady_line_sec;
        pll_line = track->clock.pll_line_sec;
        pll_scale = track->clock.pll_rate_scale;
        eff = track->clock.effective_rate;
        chunk_frames = track->clock.chunk_frames;
        chunks = track->clock.chunks;
        playing = track->clock.is_playing;
        pre_roll = track->clock.is_pre_roll;
        uint64_t s2 = track->clock.seq.load(std::memory_order_acquire);
        if (s1 == s2) break;
    }

    double out_lat = track->engine->output_latency_ms * 0.001;
    double mixed = raw;
    double smoothed = raw;
    if (playing && !track->engine->is_null_backend && chunks > 0 && chunk_frames > 0) {
        double now = now_seconds();
        double chunk_sec = static_cast<double>(chunk_frames) / std::max<uint32_t>(1, track->sample_rate);
        double rate_mult = pre_roll ? 1.0 : eff;

        double since = xa::clampd(now - line, -chunk_sec, 2.0 * chunk_sec);
        mixed = raw + since * rate_mult;

        double since_pll = xa::clampd((now - pll_line) / std::max(0.5, pll_scale), -chunk_sec, 2.0 * chunk_sec);
        smoothed = raw + since_pll * rate_mult;
    }

    out_clock->raw_position_seconds = raw;
    out_clock->mixed_position_seconds = mixed;
    out_clock->heard_position_seconds = mixed - out_lat * (pre_roll ? 1.0 : eff);
    out_clock->smoothed_position_seconds = smoothed;
    out_clock->output_latency_seconds = out_lat;
    out_clock->effective_rate = eff;
    out_clock->chunk_frames = chunk_frames;
    out_clock->chunks = chunks;
    out_clock->sample_rate = track->sample_rate;
    out_clock->is_playing = playing;
    out_clock->is_pre_roll = pre_roll;
}

XA_API void xa_track_get_tap_levels(xa_track* track, xa_tap_levels* out_levels) {
    if (!track || !out_levels) return;
    track->tap.get_levels(out_levels);
}

XA_API uint32_t xa_track_read_tap_mono(xa_track* track, float* out_samples, uint32_t count) {
    if (!track) return 0;
    return track->tap.read_latest_mono(out_samples, count);
}

// --- Offline Streaming Decoder API ---

XA_API xa_decoder* xa_decoder_open_file(const char* path, uint32_t target_sample_rate, uint32_t target_channels) {
    auto* dec = new xa_decoder();
    if (!dec->inner.open_file(path, target_sample_rate, target_channels)) {
        delete dec;
        return nullptr;
    }
    return dec;
}

XA_API xa_decoder* xa_decoder_open_memory(const uint8_t* data, size_t size, uint32_t target_sample_rate, uint32_t target_channels) {
    auto* dec = new xa_decoder();
    if (!dec->inner.open_memory(data, size, target_sample_rate, target_channels)) {
        delete dec;
        return nullptr;
    }
    return dec;
}

XA_API void xa_decoder_destroy(xa_decoder* decoder) {
    delete decoder;
}

XA_API uint64_t xa_decoder_get_length_frames(xa_decoder* decoder) {
    return decoder ? decoder->inner.total_frames : 0;
}

XA_API uint32_t xa_decoder_get_sample_rate(xa_decoder* decoder) {
    return decoder ? decoder->inner.sample_rate : 0;
}

XA_API uint32_t xa_decoder_get_channels(xa_decoder* decoder) {
    return decoder ? decoder->inner.channels : 0;
}

XA_API uint64_t xa_decoder_read_frames(xa_decoder* decoder, float* out_buffer, uint64_t frame_count) {
    if (!decoder) return 0;
    return decoder->inner.read_frames(out_buffer, frame_count);
}

} // extern "C"
