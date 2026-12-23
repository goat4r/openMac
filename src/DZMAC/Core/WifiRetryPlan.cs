using Dzmac.Core.Automation;

namespace Dzmac.Core
{
    internal sealed class WifiRetryPlan
    {
        private WifiRetryPlan(MacAddress requested)
        {
            Requested = requested;
            Target = new MacAddress(TmacMacChange.ApplyFirstOctet02(requested.ToString(), use02: true));
        }

        internal MacAddress Requested { get; }
        internal MacAddress Target { get; }

        internal static MacChangeOptions RetryOptions(MacChangeOptions original) => new MacChangeOptions
        {
            Restart = original.Restart,
            Persistent = original.Persistent,
            Source = original.Source,
            Action = original.Action,
            Progress = original.Progress,
            // The button only authorises the exact address shown.
            AllowPrefixRetry = false
        };

        internal static WifiRetryPlan? Create(MacOperationResult result)
        {
            if (result.Success || result.IgnoredLocalAddress ||
                result.Code is not (MacResultCodes.HardwareLocked or MacResultCodes.NotApplied) ||
                result.Requested is not { } requested || LinkAddressVerification.IsLocallyAdministeredUnicast(requested) ||
                result.RefusalKind != AdapterKind.WiFi)
                return null;

            return new WifiRetryPlan(requested);
        }
    }
}
