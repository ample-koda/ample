/* Frame and time arithmetic of the plugin, without overflow for any song a person can play. */
#ifndef AMPLET_TIME_H
#define AMPLET_TIME_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

/* frames to microseconds, rounded down; -1 for a rate of 0 or less or a negative count */
int64_t amp_frames_to_us(int64_t frames, int rate);

/* microseconds to frames, rounded down; -1 for a rate of 0 or less or a negative time */
int64_t amp_us_to_frames(int64_t microseconds, int rate);

/* position as a fraction 0..1 (clamped); 0 when the total is not known */
double amp_position_fraction(int64_t frame, int64_t total);

/* the frame of a fraction 0..1 (clamped) of the total */
int64_t amp_fraction_to_frame(double fraction, int64_t total);

#ifdef __cplusplus
}
#endif

#endif
