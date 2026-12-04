using System.Globalization;
using Dzmac.Core;

namespace Dzmac.Tests
{
    [TestClass]
    public class TrafficDisplayTests
    {
        [TestMethod]
        public void SamplesUnsignedOctetsAndSuppressesSubTenBpsOnGraphOnly()
        {
            Assert.AreEqual(0L, TrafficDisplay.IntervalBytes(100, 0));
            Assert.AreEqual(3583L, TrafficDisplay.IntervalBytes(0x8000_0DFF, 0x8000_0000));
            Assert.AreEqual(0L, TrafficDisplay.IntervalBytes(10, uint.MaxValue));
            Assert.AreEqual(0L, TrafficDisplay.PlotRate(8));
            Assert.AreEqual(10L, TrafficDisplay.PlotRate(10));
            Assert.AreEqual("8 bps (1 bytes)", TrafficDisplay.FormatRate(8, 1, inBytes: false));
        }

        [TestMethod]
        public void FormatsTheReferenceReceivedAndSentReadouts()
        {
            var originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                Assert.AreEqual("4.25 MB (4454340 bytes)", TrafficDisplay.FormatTotal(4454340));
                Assert.AreEqual("1.1 MB (1148396 bytes)", TrafficDisplay.FormatTotal(1148396));
                Assert.AreEqual("28.66 kbps (3583 bytes)", TrafficDisplay.FormatRate(28664, 3583, inBytes: false));
                Assert.AreEqual("285.53 kbps (35691 bytes)", TrafficDisplay.FormatRate(285528, 35691, inBytes: false));
                Assert.AreEqual("0 byte (0 bytes)", TrafficDisplay.FormatTotal(0));
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        [TestMethod]
        public void FormatsByteRateIndependentlyOfTheSampleSize()
        {
            Assert.AreEqual("1 KB/s (2048 bytes)", TrafficDisplay.FormatRate(8192, 2048, inBytes: true));
            Assert.AreEqual("0 B/s (0 bytes)", TrafficDisplay.FormatRate(0, 0, inBytes: true));
        }

        [TestMethod]
        public void ByteDisplaysPromoteAtOneThousandUsingBinaryUnits()
        {
            var originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                Assert.AreEqual("999 byte (999 bytes)", TrafficDisplay.FormatTotal(999));
                Assert.AreEqual("0.98 KB (1000 bytes)", TrafficDisplay.FormatTotal(1000));
                Assert.AreEqual("0.99 KB/s (1018 bytes)", TrafficDisplay.FormatRate(8144, 1018, true));
                Assert.AreEqual("0.98 MB (1024000 bytes)", TrafficDisplay.FormatTotal(1024000));
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        [TestMethod]
        public void RoundsChartScaleOutwardUsingDecimalSteps()
        {
            Assert.AreEqual(2_000_000d, TrafficDisplay.ComputeAutoScaleMax(1_628_000d, 85));
            Assert.AreEqual(4_000d, TrafficDisplay.ComputeAutoScaleMax(4_000d, 85));
            Assert.AreEqual(1_500_000d, TrafficDisplay.ComputeAutoScaleMax(1_500_000d, 85));
            Assert.AreEqual(1_500_000d, TrafficDisplay.ComputeAutoScaleMax(1_300_000d, 85));
            Assert.AreEqual(1d, TrafficDisplay.ComputeAutoScaleMax(0d, 85));
            Assert.AreEqual(1d, TrafficDisplay.ComputeAutoScaleMax(double.NaN, 85));
        }
    }
}
