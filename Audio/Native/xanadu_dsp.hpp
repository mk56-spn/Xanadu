#pragma once

#include "xanadu_audio.h"
#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <vector>

#if !defined(_WIN32)
  #include <dlfcn.h>
#else
  #include <windows.h>
#endif

namespace xa {

static constexpr double kPi = 3.14159265358979323846;

inline float clampf(float v, float lo, float hi) {
    return v < lo ? lo : (v > hi ? hi : v);
}

inline double clampd(double v, double lo, double hi) {
    return v < lo ? lo : (v > hi ? hi : v);
}

inline float eval_easing(float t, xa_easing easing) {
    t = clampf(t, 0.0f, 1.0f);
    switch (easing) {
        case XA_EASE_IN: return t * t;
        case XA_EASE_OUT: return 1.0f - (1.0f - t) * (1.0f - t);
        case XA_EASE_IN_OUT: return t < 0.5f ? 2.0f * t * t : 1.0f - 2.0f * (1.0f - t) * (1.0f - t);
        case XA_EASE_EXPONENTIAL: return t <= 0.0f ? 0.0f : std::pow(2.0f, 10.0f * (t - 1.0f));
        case XA_EASE_LINEAR:
        default: return t;
    }
}

struct SmoothParam {
    float current = 1.0f;
    float start = 1.0f;
    float target = 1.0f;
    uint64_t elapsed = 0;
    uint64_t duration = 0;
    xa_easing easing = XA_EASE_LINEAR;

    void set_immediate(float v) {
        current = start = target = v;
        elapsed = duration = 0;
    }

    void slide_to(float new_target, double duration_seconds, uint32_t sample_rate, xa_easing ease) {
        if (duration_seconds <= 0.0 || sample_rate == 0) {
            set_immediate(new_target);
            return;
        }
        start = current;
        target = new_target;
        elapsed = 0;
        duration = static_cast<uint64_t>(std::max(1.0, duration_seconds * sample_rate));
        easing = ease;
    }

    inline bool is_ramping() const { return elapsed < duration; }

    inline float next() {
        if (elapsed >= duration) {
            current = target;
            return current;
        }
        elapsed++;
        float t = static_cast<float>(elapsed) / static_cast<float>(duration);
        float k = eval_easing(t, easing);
        current = start + (target - start) * k;
        return current;
    }

    inline void advance(uint32_t frames) {
        if (elapsed >= duration) {
            current = target;
            return;
        }
        elapsed = std::min(duration, elapsed + frames);
        float t = static_cast<float>(elapsed) / static_cast<float>(duration);
        float k = eval_easing(t, easing);
        current = start + (target - start) * k;
    }
};

struct StereoBiquad {
    xa_filter_type type = XA_FILTER_BYPASS;
    SmoothParam cutoff;
    SmoothParam q;
    SmoothParam gain_db;

    double b0 = 1.0, b1 = 0.0, b2 = 0.0, a1 = 0.0, a2 = 0.0;
    double z1_l = 0.0, z2_l = 0.0;
    double z1_r = 0.0, z2_r = 0.0;

    StereoBiquad() {
        cutoff.set_immediate(20000.0f);
        q.set_immediate(0.70710678f);
        gain_db.set_immediate(0.0f);
    }

    void reset_state() {
        z1_l = z2_l = z1_r = z2_r = 0.0;
    }

    void configure(xa_filter_type new_type, float new_cutoff, float new_q, float new_gain_db,
                   double duration_seconds, uint32_t sample_rate, xa_easing easing) {
        if (type == XA_FILTER_BYPASS && new_type != XA_FILTER_BYPASS) {
            reset_state();
        }
        type = new_type;
        cutoff.slide_to(clampf(new_cutoff, 20.0f, 22000.0f), duration_seconds, sample_rate, easing);
        q.slide_to(clampf(new_q, 0.1f, 20.0f), duration_seconds, sample_rate, easing);
        gain_db.slide_to(clampf(new_gain_db, -24.0f, 24.0f), duration_seconds, sample_rate, easing);
        update_coeffs(sample_rate);
    }

    void update_coeffs(uint32_t sample_rate) {
        if (type == XA_FILTER_BYPASS || sample_rate == 0) {
            b0 = 1.0; b1 = b2 = a1 = a2 = 0.0;
            return;
        }
        double fs = static_cast<double>(sample_rate);
        double fc = clampd(static_cast<double>(cutoff.current), 20.0, fs * 0.45);
        double Q = clampd(static_cast<double>(q.current), 0.1, 20.0);
        double dB = static_cast<double>(gain_db.current);

        double w0 = 2.0 * kPi * fc / fs;
        double cosw = std::cos(w0);
        double sinw = std::sin(w0);
        double alpha = sinw / (2.0 * Q);
        double A = std::pow(10.0, dB / 40.0);

        double a0 = 1.0;
        switch (type) {
            case XA_FILTER_LOW_PASS:
                b0 = (1.0 - cosw) * 0.5;
                b1 = 1.0 - cosw;
                b2 = (1.0 - cosw) * 0.5;
                a0 = 1.0 + alpha;
                a1 = -2.0 * cosw;
                a2 = 1.0 - alpha;
                break;
            case XA_FILTER_HIGH_PASS:
                b0 = (1.0 + cosw) * 0.5;
                b1 = -(1.0 + cosw);
                b2 = (1.0 + cosw) * 0.5;
                a0 = 1.0 + alpha;
                a1 = -2.0 * cosw;
                a2 = 1.0 - alpha;
                break;
            case XA_FILTER_BAND_PASS:
                b0 = alpha;
                b1 = 0.0;
                b2 = -alpha;
                a0 = 1.0 + alpha;
                a1 = -2.0 * cosw;
                a2 = 1.0 - alpha;
                break;
            case XA_FILTER_PEAK_EQ:
                b0 = 1.0 + alpha * A;
                b1 = -2.0 * cosw;
                b2 = 1.0 - alpha * A;
                a0 = 1.0 + alpha / A;
                a1 = -2.0 * cosw;
                a2 = 1.0 - alpha / A;
                break;
            case XA_FILTER_LOW_SHELF: {
                double sq = 2.0 * std::sqrt(A) * alpha;
                b0 = A * ((A + 1.0) - (A - 1.0) * cosw + sq);
                b1 = 2.0 * A * ((A - 1.0) - (A + 1.0) * cosw);
                b2 = A * ((A + 1.0) - (A - 1.0) * cosw - sq);
                a0 = (A + 1.0) + (A - 1.0) * cosw + sq;
                a1 = -2.0 * ((A - 1.0) + (A + 1.0) * cosw);
                a2 = (A + 1.0) + (A - 1.0) * cosw - sq;
                break;
            }
            case XA_FILTER_HIGH_SHELF: {
                double sq = 2.0 * std::sqrt(A) * alpha;
                b0 = A * ((A + 1.0) + (A - 1.0) * cosw + sq);
                b1 = -2.0 * A * ((A - 1.0) + (A + 1.0) * cosw);
                b2 = A * ((A + 1.0) + (A - 1.0) * cosw - sq);
                a0 = (A + 1.0) - (A - 1.0) * cosw + sq;
                a1 = 2.0 * ((A - 1.0) - (A + 1.0) * cosw);
                a2 = (A + 1.0) - (A - 1.0) * cosw - sq;
                break;
            }
            default:
                b0 = 1.0; b1 = b2 = a1 = a2 = 0.0;
                return;
        }
        double inv_a0 = 1.0 / a0;
        b0 *= inv_a0; b1 *= inv_a0; b2 *= inv_a0;
        a1 *= inv_a0; a2 *= inv_a0;
    }

    void process(float* interleaved, uint32_t frames, uint32_t sample_rate) {
        if (type == XA_FILTER_BYPASS) return;
        bool ramping = cutoff.is_ramping() || q.is_ramping() || gain_db.is_ramping();
        if (!ramping) {
            for (uint32_t i = 0; i < frames; ++i) {
                double xl = interleaved[i * 2];
                double yl = b0 * xl + z1_l;
                z1_l = b1 * xl - a1 * yl + z2_l;
                z2_l = b2 * xl - a2 * yl;
                interleaved[i * 2] = static_cast<float>(yl);

                double xr = interleaved[i * 2 + 1];
                double yr = b0 * xr + z1_r;
                z1_r = b1 * xr - a1 * yr + z2_r;
                z2_r = b2 * xr - a2 * yr;
                interleaved[i * 2 + 1] = static_cast<float>(yr);
            }
            return;
        }
        for (uint32_t i = 0; i < frames; ++i) {
            cutoff.next();
            q.next();
            gain_db.next();
            if ((i & 15u) == 0) {
                update_coeffs(sample_rate);
            }
            double xl = interleaved[i * 2];
            double yl = b0 * xl + z1_l;
            z1_l = b1 * xl - a1 * yl + z2_l;
            z2_l = b2 * xl - a2 * yl;
            interleaved[i * 2] = static_cast<float>(yl);

            double xr = interleaved[i * 2 + 1];
            double yr = b0 * xr + z1_r;
            z1_r = b1 * xr - a1 * yr + z2_r;
            z2_r = b2 * xr - a2 * yr;
            interleaved[i * 2 + 1] = static_cast<float>(yr);
        }
        update_coeffs(sample_rate);
    }
};

// Zero-latency transparent soft limiter / ceiling protector for master bus.
struct MasterLimiter {
    float envelope = 1.0f;

    void process(float* interleaved, uint32_t frames, uint32_t sample_rate) {
        const float ceiling = 0.98f;
        const float release_coeff = std::exp(-1.0f / std::max(1.0f, 0.050f * sample_rate));
        const float attack_coeff = std::exp(-1.0f / std::max(1.0f, 0.0005f * sample_rate));

        for (uint32_t i = 0; i < frames; ++i) {
            float l = interleaved[i * 2];
            float r = interleaved[i * 2 + 1];
            float peak = std::max(std::fabs(l), std::fabs(r));
            float desired = peak > ceiling ? (ceiling / peak) : 1.0f;
            if (desired < envelope) {
                envelope = attack_coeff * envelope + (1.0f - attack_coeff) * desired;
            } else {
                envelope = release_coeff * envelope + (1.0f - release_coeff) * desired;
            }
            float out_l = l * envelope;
            float out_r = r * envelope;
            // Soft safety clamp for instantaneous transients > ceiling
            if (std::fabs(out_l) > ceiling) out_l = std::copysign(ceiling * std::tanh(std::fabs(out_l) / ceiling), out_l);
            if (std::fabs(out_r) > ceiling) out_r = std::copysign(ceiling * std::tanh(std::fabs(out_r) / ceiling), out_r);
            interleaved[i * 2] = out_l;
            interleaved[i * 2 + 1] = out_r;
        }
    }
};

// Lock-free tap ring buffer for real-time metering and live FFT.
struct TapBuffer {
    static constexpr uint32_t kCapacity = 16384; // power of two
    static constexpr uint32_t kMask = kCapacity - 1;

    float mono_ring[kCapacity]{};
    std::atomic<uint64_t> write_pos{0};
    std::atomic<float> left_peak{0.0f};
    std::atomic<float> right_peak{0.0f};
    std::atomic<float> rms{0.0f};

    void push(const float* interleaved, uint32_t frames) {
        uint64_t wp = write_pos.load(std::memory_order_relaxed);
        float lp = 0.0f, rp = 0.0f;
        double sum_sq = 0.0;
        for (uint32_t i = 0; i < frames; ++i) {
            float l = interleaved[i * 2];
            float r = interleaved[i * 2 + 1];
            float al = std::fabs(l);
            float ar = std::fabs(r);
            if (al > lp) lp = al;
            if (ar > rp) rp = ar;
            float m = 0.5f * (l + r);
            sum_sq += static_cast<double>(m) * static_cast<double>(m);
            mono_ring[(wp + i) & kMask] = m;
        }
        write_pos.store(wp + frames, std::memory_order_release);
        left_peak.store(lp, std::memory_order_relaxed);
        right_peak.store(rp, std::memory_order_relaxed);
        float cur_rms = frames > 0 ? static_cast<float>(std::sqrt(sum_sq / frames)) : 0.0f;
        rms.store(cur_rms, std::memory_order_relaxed);
    }

    void get_levels(xa_tap_levels* out) const {
        out->left_peak = left_peak.load(std::memory_order_relaxed);
        out->right_peak = right_peak.load(std::memory_order_relaxed);
        out->rms = rms.load(std::memory_order_relaxed);
    }

    uint32_t read_latest_mono(float* out, uint32_t count) const {
        if (!out || count == 0) return 0;
        uint32_t n = std::min(count, kCapacity);
        uint64_t wp = write_pos.load(std::memory_order_acquire);
        uint64_t avail = std::min<uint64_t>(wp, n);
        uint32_t pad = n - static_cast<uint32_t>(avail);
        if (pad > 0) std::memset(out, 0, pad * sizeof(float));
        uint64_t start = wp - avail;
        for (uint32_t i = 0; i < avail; ++i) {
            out[pad + i] = mono_ring[(start + i) & kMask];
        }
        return n;
    }
};

// Optional runtime loader for libopusfile so Opus works with zero link-time dependency.
struct OpusRuntime {
    struct OggOpusFile;
    using fn_open_file = OggOpusFile* (*)(const char*, int*);
    using fn_open_memory = OggOpusFile* (*)(const unsigned char*, size_t, int*);
    using fn_read_float_stereo = int (*)(OggOpusFile*, float*, int);
    using fn_pcm_seek = int (*)(OggOpusFile*, int64_t);
    using fn_pcm_total = int64_t (*)(const OggOpusFile*, int);
    using fn_free = void (*)(OggOpusFile*);

    fn_open_file open_file = nullptr;
    fn_open_memory open_memory = nullptr;
    fn_read_float_stereo read_float_stereo = nullptr;
    fn_pcm_seek pcm_seek = nullptr;
    fn_pcm_total pcm_total = nullptr;
    fn_free free_file = nullptr;
    bool loaded = false;

    static const OpusRuntime& get() {
        static OpusRuntime instance;
        return instance;
    }

private:
    OpusRuntime() {
#if defined(_WIN32)
        HMODULE h = LoadLibraryA("opusfile.dll");
        if (!h) h = LoadLibraryA("libopusfile-0.dll");
        if (!h) return;
        open_file = reinterpret_cast<fn_open_file>(GetProcAddress(h, "op_open_file"));
        open_memory = reinterpret_cast<fn_open_memory>(GetProcAddress(h, "op_open_memory"));
        read_float_stereo = reinterpret_cast<fn_read_float_stereo>(GetProcAddress(h, "op_read_float_stereo"));
        pcm_seek = reinterpret_cast<fn_pcm_seek>(GetProcAddress(h, "op_pcm_seek"));
        pcm_total = reinterpret_cast<fn_pcm_total>(GetProcAddress(h, "op_pcm_total"));
        free_file = reinterpret_cast<fn_free>(GetProcAddress(h, "op_free"));
#else
        void* h = dlopen("libopusfile.so.0", RTLD_LAZY | RTLD_LOCAL);
        if (!h) h = dlopen("libopusfile.so", RTLD_LAZY | RTLD_LOCAL);
        if (!h) h = dlopen("libopusfile.0.dylib", RTLD_LAZY | RTLD_LOCAL);
        if (!h) return;
        open_file = reinterpret_cast<fn_open_file>(dlsym(h, "op_open_file"));
        open_memory = reinterpret_cast<fn_open_memory>(dlsym(h, "op_open_memory"));
        read_float_stereo = reinterpret_cast<fn_read_float_stereo>(dlsym(h, "op_read_float_stereo"));
        pcm_seek = reinterpret_cast<fn_pcm_seek>(dlsym(h, "op_pcm_seek"));
        pcm_total = reinterpret_cast<fn_pcm_total>(dlsym(h, "op_pcm_total"));
        free_file = reinterpret_cast<fn_free>(dlsym(h, "op_free"));
#endif
        loaded = open_file && open_memory && read_float_stereo && pcm_seek && pcm_total && free_file;
    }
};

} // namespace xa
