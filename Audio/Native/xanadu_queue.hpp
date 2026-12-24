#pragma once

#include <algorithm>
#include <cstddef>
#include <cstring>
#include <vector>

namespace xa {

// Decoded stereo frames on their way to being played. It keeps the last ones taken, so that a reader that took too many
// (the resampler's lookahead, what the stretcher holds) can give them back: seeking a long mp3 back decodes it from its start.
struct FrameQueue {
    // More than the stretcher ever holds: 60 ms and 60 ms at the highest speed, at 96 kHz.
    static constexpr size_t kHistory = 32768;

    std::vector<float> data;
    size_t next = 0;

    size_t pending() const { return data.size() / 2 - next; }

    void clear() {
        data.clear();
        next = 0;
    }

    // Room for `frames` more at the end, for the caller to fill.
    float* append(size_t frames) {
        if (next > 2 * kHistory) {
            data.erase(data.begin(), data.begin() + static_cast<std::ptrdiff_t>((next - kHistory) * 2));
            next = kHistory;
        }
        size_t end = data.size();
        data.resize(end + frames * 2);
        return data.data() + end;
    }

    void take(float* dst, size_t frames) {
        std::memcpy(dst, data.data() + next * 2, frames * 2 * sizeof(float));
        next += frames;
    }

    void give_back(size_t frames) { next -= std::min(next, frames); }
};

} // namespace xa
