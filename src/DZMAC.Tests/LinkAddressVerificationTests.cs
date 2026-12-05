using System.Collections.Generic;
using Dzmac.Core;

namespace Dzmac.Tests
{
    [TestClass]
    public class LinkAddressVerificationTests
    {
        private static readonly MacAddress Override = new MacAddress("02AE9C234611");
        private static readonly MacAddress Hardware = new MacAddress("525400AABBCC");
        private static readonly MacAddress Unknown = new MacAddress("000000000000");

        [TestMethod]
        public void ClassifyReportsRestoredOnlyWhenTheLiveAddressLeftTheOverride()
        {
            Assert.AreEqual(RestoreOutcome.Restored, LinkAddressVerification.Classify(Override, Hardware));
            Assert.AreEqual(RestoreOutcome.StillChanged, LinkAddressVerification.Classify(Override, new MacAddress("02AE9C234611")));
            Assert.AreEqual(RestoreOutcome.Unconfirmed, LinkAddressVerification.Classify(Override, null));
            Assert.AreEqual(RestoreOutcome.Unconfirmed, LinkAddressVerification.Classify(Override, Unknown));
            Assert.AreEqual(RestoreOutcome.Restored, LinkAddressVerification.Classify(null, Hardware), "no recorded override");
        }

        [TestMethod]
        public void WaitReturnsAsSoonAsTheConnectionReportsItsHardwareAddress()
        {
            var reads = new Queue<MacAddress?>(new MacAddress?[] { null, Override, Hardware, Override });
            var slept = 0;

            var (outcome, live) = LinkAddressVerification.WaitForRestore(Override, () => reads.Dequeue(), 15000, 250, ms => slept += ms);

            Assert.AreEqual(RestoreOutcome.Restored, outcome);
            Assert.AreEqual(Hardware, live);
            Assert.AreEqual(500, slept, "two polls before the restored address appeared");
            Assert.AreEqual(1, reads.Count, "stops polling once restored");
        }

        [TestMethod]
        public void WaitReportsStillChangedWhenTheDriverKeepsTheOverride()
        {
            var reads = 0;
            var (outcome, live) = LinkAddressVerification.WaitForRestore(Override, () => { reads++; return Override; }, 1000, 250, _ => { });

            Assert.AreEqual(RestoreOutcome.StillChanged, outcome);
            Assert.AreEqual(Override, live);
            Assert.AreEqual(5, reads, "polls through the whole timeout");
        }

        [TestMethod]
        public void WaitKeepsTheLastReportedAddressWhenTheConnectionDropsOut()
        {
            var reads = new Queue<MacAddress?>(new MacAddress?[] { Override, null, null, null, null });
            var (outcome, live) = LinkAddressVerification.WaitForRestore(Override, () => reads.Dequeue(), 1000, 250, _ => { });

            Assert.AreEqual(RestoreOutcome.StillChanged, outcome);
            Assert.AreEqual(Override, live);
        }

        [TestMethod]
        public void ChangeVerificationWaitsForAConnectionThatHasNotReportedItsAddressYet()
        {
            var reads = new Queue<MacAddress?>(new MacAddress?[] { null, Unknown, Override, Hardware });
            var slept = 0;

            var live = LinkAddressVerification.WaitForReportedAddress(() => reads.Dequeue(), 5000, 250, ms => slept += ms);

            Assert.AreEqual(Override, live, "the first real address is returned, whatever it is");
            Assert.AreEqual(500, slept);
        }

        [TestMethod]
        public void ChangeVerificationReturnsAWrongAddressAtOnceAndGivesUpOnSilence()
        {
            var slept = 0;
            Assert.AreEqual(Hardware, LinkAddressVerification.WaitForReportedAddress(() => Hardware, 5000, 250, ms => slept += ms));
            Assert.AreEqual(0, slept, "a driver that ignored the change is reported without waiting");

            Assert.IsNull(LinkAddressVerification.WaitForReportedAddress(() => null, 1000, 250, ms => slept += ms));
            Assert.AreEqual(1000, slept);
        }

        [TestMethod]
        public void WaitForAddressStopsOnTheRequestedAddressOrReturnsTheLastOneSeen()
        {
            var reads = new Queue<MacAddress?>(new MacAddress?[] { null, Hardware, Override, Hardware });
            Assert.AreEqual(Override, LinkAddressVerification.WaitForAddress(Override, () => reads.Dequeue(), 5000, 250, _ => { }));
            Assert.AreEqual(1, reads.Count);

            Assert.AreEqual(Hardware, LinkAddressVerification.WaitForAddress(Override, () => Hardware, 1000, 250, _ => { }));
            Assert.IsNull(LinkAddressVerification.WaitForAddress(Override, () => null, 1000, 250, _ => { }));
        }

        [TestMethod]
        public void LocallyAdministeredUnicastFollowsTheWifiFirstOctetRule()
        {
            foreach (var accepted in new[] { "02", "06", "0A", "0E", "3E", "F2" })
            {
                Assert.IsTrue(LinkAddressVerification.IsLocallyAdministeredUnicast(new MacAddress(accepted + "1B2C3D4E5F")), accepted);
            }

            foreach (var rejected in new[] { "00", "01", "03", "3C", "98", "FF" })
            {
                Assert.IsFalse(LinkAddressVerification.IsLocallyAdministeredUnicast(new MacAddress(rejected + "1B2C3D4E5F")), rejected);
            }
        }

        [TestMethod]
        public void WaitIsUnconfirmedWhenTheConnectionNeverReportsAnAddress()
        {
            var (outcome, live) = LinkAddressVerification.WaitForRestore(Override, () => null, 1000, 250, _ => { });

            Assert.AreEqual(RestoreOutcome.Unconfirmed, outcome);
            Assert.IsNull(live);
        }
    }
}
