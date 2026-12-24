#include "amplet_time.h"

int64_t amp_frames_to_us(int64_t frames, int rate)
{
    if (rate <= 0 || frames < 0) return -1;
    int64_t whole = frames / rate;
    int64_t rest = frames % rate;
    return whole * 1000000 + rest * 1000000 / rate;
}

int64_t amp_us_to_frames(int64_t microseconds, int rate)
{
    if (rate <= 0 || microseconds < 0) return -1;
    int64_t whole = microseconds / 1000000;
    int64_t rest = microseconds % 1000000;
    return whole * rate + rest * rate / 1000000;
}

double amp_position_fraction(int64_t frame, int64_t total)
{
    if (total <= 0) return 0.0;
    if (frame <= 0) return 0.0;
    if (frame >= total) return 1.0;
    return (double)frame / (double)total;
}

int64_t amp_fraction_to_frame(double fraction, int64_t total)
{
    if (total <= 0 || !(fraction > 0.0)) return 0;
    if (fraction >= 1.0) return total;
    return (int64_t)(fraction * (double)total);
}
