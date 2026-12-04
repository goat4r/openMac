using System;

namespace Dzmac.Core
{
    internal static class TrafficDisplay
    {
        private static readonly string[] CountUnits = { "byte", "KB", "MB", "GB", "TB", "PB", "EB" };
        private static readonly string[] ByteRateUnits = { "B/s", "KB/s", "MB/s", "GB/s", "TB/s" };
        private static readonly string[] BitRateUnits = { "bps", "kbps", "mbps", "gbps", "tbps" };

        internal static long IntervalBytes(uint current, uint previous)
            => previous == 0 ? 0 : Math.Max(0, (long)current - previous);

        internal static long PlotRate(long bitsPerSecond) => bitsPerSecond < 10 ? 0 : bitsPerSecond;

        /// <summary>
        ///     Rounds the upper plot limit outward using MSChart's 1, 2, 5, 10 decimal step progression
        ///     for a zero-anchored axis with an initial division count derived from <paramref name="plotHeight"/>.
        /// </summary>
        internal static double ComputeAutoScaleMax(double maxSample, int plotHeight)
        {
            if (maxSample <= 0d || double.IsNaN(maxSample) || double.IsInfinity(maxSample))
            {
                return 1d;
            }

            const double eps = 0.00002d;
            // Five independent native ranges uniquely select three divisions in the
            // compact 86px plot. Include the chart's text layout in the label height.
            const double labelHeight = 16d;
            var requested = Math.Max(1, Math.Min(10, (int)Math.Truncate(plotHeight / (1.5d * labelHeight))));

            for (var trial = requested; trial >= 1; trial--)
            {
                var raw = maxSample / trial;
                if (raw < 1e-31d)
                {
                    return maxSample;
                }

                var exponent = Math.Truncate(Math.Log10(raw));
                if (raw < 1d)
                {
                    exponent -= 1d;
                }

                var decade = Math.Pow(10d, exponent);
                var mantissa = raw / decade;
                var factor = mantissa >= 7.071068d ? 10d
                    : mantissa >= 3.162278d ? 5d
                    : mantissa >= 1.414214d ? 2d
                    : 1d;
                var step = factor * decade;

                var ratio = maxSample / step;
                var upper = Math.Truncate(ratio + 1d);
                if (Math.Abs((ratio + 1d) - upper) < eps)
                {
                    upper -= 1d;
                }

                var upperBound = Math.Max(maxSample, upper * step);
                var count = upperBound / step;
                if (count <= requested || trial == 1)
                {
                    return upperBound;
                }
            }

            return maxSample;
        }

        internal static string FormatBitRate(long bitsPerSecond) =>
            FormatScaled(Math.Max(0, bitsPerSecond), 1000, BitRateUnits);

        internal static string FormatTotal(long bytes) =>
            $"{FormatScaled(bytes, 1024, CountUnits)} ({bytes} bytes)";

        internal static string FormatRate(long bitsPerSecond, long sampledBytes, bool inBytes)
        {
            var speed = inBytes
                ? FormatScaled(bitsPerSecond / 8d, 1024, ByteRateUnits)
                : FormatBitRate(bitsPerSecond);
            return $"{speed} ({sampledBytes} bytes)";
        }

        private static string FormatScaled(double value, int scale, string[] units)
        {
            var unit = 0;
            // TMAC promotes units at 1,000 and uses a binary divisor for byte displays.
            while (value >= 1000d && unit < units.Length - 1)
            {
                value /= scale;
                unit++;
            }

            return $"{value:0.##} {units[unit]}";
        }
    }
}
