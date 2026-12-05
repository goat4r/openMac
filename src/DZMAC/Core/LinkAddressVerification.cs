using System;
using System.Diagnostics;
using System.Threading;

namespace Dzmac.Core
{
    internal enum RestoreOutcome
    {
        /// <summary>The connection reports an address other than the removed override.</summary>
        Restored,

        /// <summary>The connection still reports the removed override after the wait.</summary>
        StillChanged,

        /// <summary>The connection reported no address during the wait, so the result can't be confirmed.</summary>
        Unconfirmed
    }

    /// <summary>
    ///     Reports MAC changes and restores from the live link address instead of the registry write or the
    ///     restart call's return value. TMAC trusted the restart API, which reported failed restores that had
    ///     worked; a driver that keeps the old address after a restart would otherwise be reported as restored.
    /// </summary>
    internal static class LinkAddressVerification
    {
        internal const int DefaultTimeoutMs = 15000;
        internal const int DefaultPollIntervalMs = 250;

        /// <summary>
        ///     Returns the first address the connection reports, waiting while it reports none. A connection that
        ///     was just enabled can take a moment to appear with its address.
        /// </summary>
        internal static MacAddress? WaitForReportedAddress(Func<MacAddress?> readLiveAddress, int timeoutMs,
            int pollIntervalMs = DefaultPollIntervalMs, Action<int>? sleep = null)
        {
            if (readLiveAddress is null)
            {
                throw new ArgumentNullException(nameof(readLiveAddress));
            }

            sleep ??= Thread.Sleep;
            var elapsed = Stopwatch.StartNew();
            var waitedMs = 0;
            while (true)
            {
                var live = readLiveAddress();
                if (live is not null && !live.Equals(NetworkAdapter.UnknownMacAddress))
                {
                    return live;
                }

                if (waitedMs >= timeoutMs || elapsed.ElapsedMilliseconds >= timeoutMs)
                {
                    return null;
                }

                sleep(pollIntervalMs);
                waitedMs += pollIntervalMs;
            }
        }

        /// <summary>
        ///     Whether the address is a locally administered unicast address (second hex digit 2, 6, A or E), the only
        ///     kind many Wi-Fi drivers accept as an override.
        /// </summary>
        internal static bool IsLocallyAdministeredUnicast(MacAddress address) =>
            "26AE".IndexOf(char.ToUpperInvariant(address.ToString()[1])) >= 0;

        /// <summary>
        ///     Polls until the connection reports <paramref name="expected" /> or the timeout passes, and returns the
        ///     last address it reported (null if it reported none).
        /// </summary>
        internal static MacAddress? WaitForAddress(MacAddress expected, Func<MacAddress?> readLiveAddress,
            int timeoutMs = DefaultTimeoutMs, int pollIntervalMs = DefaultPollIntervalMs, Action<int>? sleep = null)
        {
            if (expected is null)
            {
                throw new ArgumentNullException(nameof(expected));
            }

            if (readLiveAddress is null)
            {
                throw new ArgumentNullException(nameof(readLiveAddress));
            }

            sleep ??= Thread.Sleep;
            var elapsed = Stopwatch.StartNew();
            var waitedMs = 0;
            MacAddress? lastSeen = null;
            while (true)
            {
                var live = readLiveAddress();
                if (live is not null && !live.Equals(NetworkAdapter.UnknownMacAddress))
                {
                    lastSeen = live;
                    if (live.Equals(expected))
                    {
                        return live;
                    }
                }

                if (waitedMs >= timeoutMs || elapsed.ElapsedMilliseconds >= timeoutMs)
                {
                    return lastSeen;
                }

                sleep(pollIntervalMs);
                waitedMs += pollIntervalMs;
            }
        }

        internal static RestoreOutcome Classify(MacAddress? removedOverride, MacAddress? liveAddress)
        {
            if (liveAddress is null || liveAddress.Equals(NetworkAdapter.UnknownMacAddress))
            {
                return RestoreOutcome.Unconfirmed;
            }

            return removedOverride is not null && liveAddress.Equals(removedOverride)
                ? RestoreOutcome.StillChanged
                : RestoreOutcome.Restored;
        }

        /// <summary>
        ///     Polls the live address until it differs from the removed override or the timeout passes.
        /// </summary>
        internal static (RestoreOutcome Outcome, MacAddress? LiveAddress) WaitForRestore(MacAddress? removedOverride,
            Func<MacAddress?> readLiveAddress, int timeoutMs = DefaultTimeoutMs, int pollIntervalMs = DefaultPollIntervalMs,
            Action<int>? sleep = null)
        {
            if (readLiveAddress is null)
            {
                throw new ArgumentNullException(nameof(readLiveAddress));
            }

            sleep ??= Thread.Sleep;
            var elapsed = Stopwatch.StartNew();
            var waitedMs = 0;
            MacAddress? lastSeen = null;
            while (true)
            {
                var live = readLiveAddress();
                if (live is not null && !live.Equals(NetworkAdapter.UnknownMacAddress))
                {
                    lastSeen = live;
                }

                var outcome = Classify(removedOverride, live);
                if (outcome == RestoreOutcome.Restored)
                {
                    return (outcome, live);
                }

                if (waitedMs >= timeoutMs || elapsed.ElapsedMilliseconds >= timeoutMs)
                {
                    return (Classify(removedOverride, lastSeen), lastSeen);
                }

                sleep(pollIntervalMs);
                waitedMs += pollIntervalMs;
            }
        }
    }
}
