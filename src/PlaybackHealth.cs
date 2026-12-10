using System;
using Windows.Graphics;
using Windows.Media.Playback;

namespace WinMira
{
    internal enum PlaybackCondition { Normal, Slow, Stalled }

    internal sealed class PlaybackHealth
    {
        int started, lastProgress;
        long lastPosition;
        bool sawProgress;

        public void Reset(int now)
        {
            started = lastProgress = now;
            lastPosition = 0;
            sawProgress = false;
        }

        public PlaybackCondition Observe(int now, MediaPlaybackState state, TimeSpan position)
        {
            if (position.Ticks != lastPosition)
            {
                lastPosition = position.Ticks;
                lastProgress = now;
                sawProgress = true;
            }
            if (state == MediaPlaybackState.Opening || state == MediaPlaybackState.None)
                return unchecked(now - started) >= 20000 ? PlaybackCondition.Stalled : PlaybackCondition.Normal;

            if (state == MediaPlaybackState.Paused)
            {
                lastProgress = now;
                return PlaybackCondition.Normal;
            }

            // Some live sources do not expose a moving playback clock. A zero clock alone cannot detect a stall.
            if (state == MediaPlaybackState.Playing && !sawProgress)
            {
                lastProgress = now;
                return PlaybackCondition.Normal;
            }

            int quiet = unchecked(now - lastProgress);
            if (quiet >= 15000) return PlaybackCondition.Stalled;
            return quiet >= 5000 ? PlaybackCondition.Slow : PlaybackCondition.Normal;
        }

        public static bool Reduce(SizeInt32 size, int bitrate, out SizeInt32 suggestedSize, out int suggestedRate)
        {
            suggestedSize = size;
            suggestedRate = bitrate;
            if (size.Width <= 0 || size.Height <= 0) return false;
            double factor = Math.Min(1, Math.Min(1280d / Math.Max(size.Width, size.Height), 720d / Math.Min(size.Width, size.Height)));
            if (factor < 1)
                suggestedSize = new SizeInt32 { Width = Math.Max(2, 2 * (int)Math.Floor(size.Width * factor / 2)),
                    Height = Math.Max(2, 2 * (int)Math.Floor(size.Height * factor / 2)) };
            suggestedRate = bitrate > 0 ? Math.Min(bitrate, 4500000) : 4500000;
            return factor < 1 || suggestedRate != bitrate;
        }
    }
}
