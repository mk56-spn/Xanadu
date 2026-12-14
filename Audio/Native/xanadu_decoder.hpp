#pragma once

#include "xanadu_dsp.hpp"
#include "third_party/miniaudio.h"
#include <cstdint>
#include <cstring>
#include <string>
#include <vector>

namespace xa {

// Unified decoder supporting miniaudio (WAV/FLAC/MP3/OGG Vorbis) and dynamic libopusfile (Opus).
struct UnifiedDecoder {
    bool is_opus = false;
    bool initialized = false;

    // Backing memory copy for memory-backed streams (keeps lifetime owned by decoder)
    std::vector<uint8_t> owned_memory;

    // Miniaudio decoder
    ma_decoder ma_dec{};

    // Opus decoder (always 48 kHz stereo native, resampled if target_rate != 48000)
    OpusRuntime::OggOpusFile* opus = nullptr;
    ma_resampler opus_resampler{};
    bool opus_resampler_init = false;
    std::vector<float> opus_scratch;

    uint32_t sample_rate = 48000;
    uint32_t channels = 2;
    uint64_t total_frames = 0;
    uint64_t lead_in_frames = 0;

    ~UnifiedDecoder() { uninit(); }

    void uninit() {
        if (!initialized) return;
        if (is_opus) {
            if (opus_resampler_init) {
                ma_resampler_uninit(&opus_resampler, nullptr);
                opus_resampler_init = false;
            }
            if (opus) {
                OpusRuntime::get().free_file(opus);
                opus = nullptr;
            }
        } else {
            ma_decoder_uninit(&ma_dec);
        }
        owned_memory.clear();
        initialized = false;
        is_opus = false;
        lead_in_frames = 0;
    }

    void apply_mp3_decoder_delay_if_needed() {
        lead_in_frames = 0;
        if (ma_dec.pBackendVTable == &g_ma_decoding_backend_vtable_mp3 && ma_dec.pBackend != nullptr) {
            auto* mp3 = reinterpret_cast<ma_mp3*>(ma_dec.pBackend);
            if (mp3->dr.delayInPCMFrames == 0) {
                uint32_t native_rate = mp3->dr.sampleRate > 0 ? mp3->dr.sampleRate : sample_rate;
                uint64_t delay = static_cast<uint64_t>(std::llround(529.0 * sample_rate / native_rate));
                if (delay > 0 && (total_frames == 0 || delay < total_frames)) {
                    if (ma_decoder_seek_to_pcm_frame(&ma_dec, delay) == MA_SUCCESS) {
                        lead_in_frames = delay;
                        if (total_frames > delay) total_frames -= delay;
                    }
                }
            }
        }
    }

    static bool looks_like_opus_path(const char* path) {
        if (!path) return false;
        size_t len = std::strlen(path);
        if (len < 5) return false;
        const char* ext = path + len - 5;
        return (ext[0] == '.' &&
                (ext[1] == 'o' || ext[1] == 'O') &&
                (ext[2] == 'p' || ext[2] == 'P') &&
                (ext[3] == 'u' || ext[3] == 'U') &&
                (ext[4] == 's' || ext[4] == 'S'));
    }

    static bool looks_like_opus_bytes(const uint8_t* data, size_t size) {
        if (!data || size < 36) return false;
        if (std::memcmp(data, "OggS", 4) != 0) return false;
        for (size_t i = 28; i + 8 <= std::min<size_t>(size, 96); ++i) {
            if (std::memcmp(data + i, "OpusHead", 8) == 0) return true;
        }
        return false;
    }

    bool init_opus_common(uint32_t target_rate, uint32_t target_channels) {
        sample_rate = target_rate > 0 ? target_rate : 48000;
        channels = target_channels > 0 ? target_channels : 2;
        int64_t native_total = OpusRuntime::get().pcm_total(opus, -1);
        if (native_total > 0) {
            total_frames = static_cast<uint64_t>(
                static_cast<double>(native_total) * sample_rate / 48000.0);
        } else {
            total_frames = 0;
        }
        if (sample_rate != 48000) {
            ma_resampler_config rc = ma_resampler_config_init(
                ma_format_f32, 2, 48000, sample_rate, ma_resample_algorithm_linear);
            if (ma_resampler_init(&rc, nullptr, &opus_resampler) != MA_SUCCESS) {
                OpusRuntime::get().free_file(opus);
                opus = nullptr;
                return false;
            }
            opus_resampler_init = true;
        }
        is_opus = true;
        initialized = true;
        return true;
    }

    bool open_file(const char* path, uint32_t target_rate, uint32_t target_channels) {
        uninit();
        if (!path || !*path) return false;

        if (looks_like_opus_path(path) && OpusRuntime::get().loaded) {
            int err = 0;
            opus = OpusRuntime::get().open_file(path, &err);
            if (opus) return init_opus_common(target_rate, target_channels);
        }

        ma_decoder_config cfg = ma_decoder_config_init(ma_format_f32, target_channels, target_rate);
        if (ma_decoder_init_file(path, &cfg, &ma_dec) != MA_SUCCESS) {
            // Fallback: try Opus even if extension wasn't .opus
            if (OpusRuntime::get().loaded) {
                int err = 0;
                opus = OpusRuntime::get().open_file(path, &err);
                if (opus) return init_opus_common(target_rate, target_channels);
            }
            return false;
        }

        sample_rate = ma_dec.outputSampleRate;
        channels = ma_dec.outputChannels;
        ma_uint64 len = 0;
        if (ma_decoder_get_length_in_pcm_frames(&ma_dec, &len) == MA_SUCCESS) {
            total_frames = len;
        } else {
            total_frames = 0;
        }
        apply_mp3_decoder_delay_if_needed();
        is_opus = false;
        initialized = true;
        return true;
    }

    bool open_memory(const uint8_t* data, size_t size, uint32_t target_rate, uint32_t target_channels) {
        uninit();
        if (!data || size == 0) return false;
        owned_memory.assign(data, data + size);

        if (looks_like_opus_bytes(owned_memory.data(), owned_memory.size()) && OpusRuntime::get().loaded) {
            int err = 0;
            opus = OpusRuntime::get().open_memory(owned_memory.data(), owned_memory.size(), &err);
            if (opus) return init_opus_common(target_rate, target_channels);
        }

        ma_decoder_config cfg = ma_decoder_config_init(ma_format_f32, target_channels, target_rate);
        if (ma_decoder_init_memory(owned_memory.data(), owned_memory.size(), &cfg, &ma_dec) != MA_SUCCESS) {
            if (OpusRuntime::get().loaded) {
                int err = 0;
                opus = OpusRuntime::get().open_memory(owned_memory.data(), owned_memory.size(), &err);
                if (opus) return init_opus_common(target_rate, target_channels);
            }
            owned_memory.clear();
            return false;
        }

        sample_rate = ma_dec.outputSampleRate;
        channels = ma_dec.outputChannels;
        ma_uint64 len = 0;
        if (ma_decoder_get_length_in_pcm_frames(&ma_dec, &len) == MA_SUCCESS) {
            total_frames = len;
        } else {
            total_frames = 0;
        }
        apply_mp3_decoder_delay_if_needed();
        is_opus = false;
        initialized = true;
        return true;
    }

    bool seek(uint64_t frame) {
        if (!initialized) return false;
        if (is_opus) {
            int64_t native_frame = static_cast<int64_t>(
                static_cast<double>(frame) * 48000.0 / std::max<uint32_t>(1, sample_rate));
            return OpusRuntime::get().pcm_seek(opus, native_frame) == 0;
        }
        return ma_decoder_seek_to_pcm_frame(&ma_dec, frame + lead_in_frames) == MA_SUCCESS;
    }

    uint64_t read_frames(float* out, uint64_t frames) {
        if (!initialized || !out || frames == 0) return 0;
        if (!is_opus) {
            ma_uint64 read = 0;
            ma_result res = ma_decoder_read_pcm_frames(&ma_dec, out, frames, &read);
            if (res != MA_SUCCESS && res != MA_AT_END) return 0;
            return read;
        }

        // Opus path (native 48 kHz stereo)
        uint64_t total_out = 0;
        if (!opus_resampler_init && channels == 2) {
            while (total_out < frames) {
                int chunk = static_cast<int>(std::min<uint64_t>(frames - total_out, 4096));
                int r = OpusRuntime::get().read_float_stereo(opus, out + total_out * 2, chunk * 2);
                if (r <= 0) break;
                total_out += static_cast<uint64_t>(r);
            }
            return total_out;
        }

        // Resample or downmix to mono
        opus_scratch.resize(4096 * 2);
        std::vector<float> stereo_out;
        if (channels == 1) stereo_out.resize(frames * 2);
        float* target_stereo = (channels == 2) ? out : stereo_out.data();

        while (total_out < frames) {
            uint64_t need_out = frames - total_out;
            if (!opus_resampler_init) {
                int chunk = static_cast<int>(std::min<uint64_t>(need_out, 4096));
                int r = OpusRuntime::get().read_float_stereo(opus, target_stereo + total_out * 2, chunk * 2);
                if (r <= 0) break;
                total_out += static_cast<uint64_t>(r);
            } else {
                ma_uint64 req_in = 0;
                ma_resampler_get_required_input_frame_count(&opus_resampler, need_out, &req_in);
                int to_read = static_cast<int>(std::min<uint64_t>(std::max<uint64_t>(req_in, 256), 4096));
                int r = OpusRuntime::get().read_float_stereo(opus, opus_scratch.data(), to_read * 2);
                if (r <= 0) break;
                ma_uint64 in_count = static_cast<ma_uint64>(r);
                ma_uint64 out_count = need_out;
                ma_resampler_process_pcm_frames(&opus_resampler, opus_scratch.data(), &in_count,
                                                target_stereo + total_out * 2, &out_count);
                total_out += out_count;
                if (out_count == 0 && in_count == 0) break;
            }
        }

        if (channels == 1) {
            for (uint64_t i = 0; i < total_out; ++i) {
                out[i] = 0.5f * (stereo_out[i * 2] + stereo_out[i * 2 + 1]);
            }
        }
        return total_out;
    }
};

} // namespace xa
