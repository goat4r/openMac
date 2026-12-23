using System;
using System.IO;
using Dzmac.Cli;
using Dzmac.Core;

namespace Dzmac.Tests
{
    [TestClass]
    public class CliRestartVerificationTests
    {
        private static readonly MacAddress Hardware = new MacAddress("525400AABBCC");
        private static readonly MacAddress Vendor = new MacAddress("001E03A2709D");
        private static readonly MacAddress Laa = new MacAddress("020EE155B767");

        private static (int Exit, string Error) Run(string name, MacAddress? requested, MacAddress? removed, Func<MacAddress?> read)
        {
            using var error = new StringWriter();
            var exit = CliHandler.VerifyRestartedAddress(name, requested, removed, read, error, _ => { });
            return (exit, error.ToString());
        }

        [TestMethod]
        public void AppliedAddressExitsZeroQuietly()
        {
            var (exit, error) = Run("Wi-Fi", Laa, null, () => Laa);
            Assert.AreEqual(0, exit);
            Assert.AreEqual(string.Empty, error);
        }

        [TestMethod]
        public void IgnoredVendorAddressFailsWithTheWifiHint()
        {
            var (exit, error) = Run("Wi-Fi", Vendor, null, () => Hardware);
            Assert.AreEqual(1, exit);
            StringAssert.Contains(error, "Wi-Fi is using 52-54-00-AA-BB-CC instead of 00-1E-03-A2-70-9D");
            StringAssert.Contains(error, "-r02");
        }

        [TestMethod]
        public void IgnoredLocallyAdministeredAddressFailsWithoutTheHint()
        {
            var (exit, error) = Run("Wi-Fi", Laa, null, () => Hardware);
            Assert.AreEqual(1, exit);
            Assert.IsFalse(error.Contains("-r02"), error);
        }

        [TestMethod]
        public void TheWifiHintIsDroppedOnceTheAdapterIgnoredSuchAnAddress()
        {
            using var error = new StringWriter();
            Assert.AreEqual(1, CliHandler.VerifyRestartedAddress("Wi-Fi", Vendor, null, () => Hardware, error, _ => { }, ignoredLocalAddress: true));
            Assert.IsFalse(error.ToString().Contains("-r02"), error.ToString());
        }

        [TestMethod]
        public void SilentConnectionWarnsButDoesNotFail()
        {
            var (exit, error) = Run("Wi-Fi", Laa, null, () => null);
            Assert.AreEqual(0, exit);
            StringAssert.Contains(error, "could not be confirmed");
        }

        [TestMethod]
        public void RestoreFailsOnlyWhenTheOldOverrideIsStillLive()
        {
            Assert.AreEqual(0, Run("Wi-Fi", null, Laa, () => Hardware).Exit);

            var (exit, error) = Run("Wi-Fi", null, Laa, () => Laa);
            Assert.AreEqual(1, exit);
            StringAssert.Contains(error, "still using 02-0E-E1-55-B7-67");
        }
    }
}
