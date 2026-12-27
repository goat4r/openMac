using System;
using System.IO;
using System.Linq;
using Dzmac.Core;
using Dzmac.Core.Automation;

namespace Dzmac.Tests
{
    [TestClass]
    public class ReliabilityFixTests
    {
        [TestMethod]
        public void SecureRandom_StaysInRangeAndCoversIt()
        {
            var seen = new bool[7];
            for (var i = 0; i < 2000; i++)
            {
                var value = SecureRandom.Next(7);
                Assert.IsTrue(value >= 0 && value < 7);
                seen[value] = true;
            }

            Assert.IsTrue(seen.All(hit => hit));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => SecureRandom.Next(0));
        }

        [TestMethod]
        public void PermanentAddress_RejectsZeroAndMulticastAndAcceptsUnicast()
        {
            Assert.IsNull(PermanentAddressReader.ToAddress(new byte[6]));
            Assert.IsNull(PermanentAddressReader.ToAddress(new byte[] { 0x01, 0x00, 0x5E, 0x00, 0x00, 0x01 }));
            Assert.IsNull(PermanentAddressReader.ToAddress(new byte[] { 0x52, 0x54 }));
            Assert.AreEqual("525400AABBCC", PermanentAddressReader.ToAddress(new byte[] { 0x52, 0x54, 0x00, 0xAA, 0xBB, 0xCC, 0, 0 })!.ToString());
        }

        [TestMethod]
        public void PermanentAddress_IgnoresIdentifiersThatAreNotGuids()
        {
            Assert.IsNull(PermanentAddressReader.TryRead(null));
            Assert.IsNull(PermanentAddressReader.TryRead("Ethernet 2"));
        }

        [TestMethod]
        public void Updater_FindsTheSetupChecksumInSha256SumsFormat()
        {
            var listing = "68351868b50aca66dcebc937a73becb8b65ffb877a9a48a434fb662227907789  OpenMAC-1.3.0-portable.zip\n"
                + "09FC7D0B67E2475B6A8FC1A3B37488A72C31F9134D59A38F625DC132B0ECE745 *OpenMAC.Setup.exe\n";
            Assert.AreEqual("09fc7d0b67e2475b6a8fc1a3b37488a72c31f9134d59a38f625dc132b0ece745",
                OpenMacUpdater.FindChecksum(listing, "OpenMAC.Setup.exe"));
            Assert.IsNull(OpenMacUpdater.FindChecksum(listing, "Other.exe"));
            Assert.IsNull(OpenMacUpdater.FindChecksum("not-a-hash  OpenMAC.Setup.exe", "OpenMAC.Setup.exe"));
        }

        [TestMethod]
        public void Updater_LooksForChecksumsBesideTheSetupAndTrustsOnlyGitHubHttps()
        {
            var setup = new Uri("https://github.com/goat4r/openMac/releases/download/v1.3.0/OpenMAC.Setup.exe");
            Assert.AreEqual("https://github.com/goat4r/openMac/releases/download/v1.3.0/SHA256SUMS.txt",
                OpenMacUpdater.ChecksumsUrlFor(setup).AbsoluteUri);
            Assert.IsTrue(OpenMacUpdater.IsTrusted(setup));
            Assert.IsTrue(OpenMacUpdater.IsTrusted(new Uri("https://release-assets.githubusercontent.com/x")));
            Assert.IsFalse(OpenMacUpdater.IsTrusted(new Uri("http://github.com/goat4r/openMac")));
            Assert.IsFalse(OpenMacUpdater.IsTrusted(new Uri("https://example.com/OpenMAC.Setup.exe")));
        }

        [TestMethod]
        public void Updater_Sha256MatchesKnownValue()
        {
            Assert.AreEqual("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                OpenMacUpdater.Sha256Hex(System.Text.Encoding.ASCII.GetBytes("abc")));
        }

        [TestMethod]
        [DoNotParallelize]
        public void StartupLeavesAnActiveChangeForItsOwner()
        {
            var folder = Path.Combine(Path.GetTempPath(), "openmac-pending-" + Guid.NewGuid().ToString("N"));
            var original = ChangeHistory.Folder;
            ChangeHistory.Folder = folder;
            try
            {
                using var operation = OperationLock.Acquire(TimeSpan.FromSeconds(5));
                Assert.IsNotNull(operation);
                using var pending = ChangeHistory.BeginPending(new ChangeRecord { Connection = "Spare" });
                ChangeRecord? warning = null;
                // A separate thread models desktop startup. Mutex acquisition is recursive on the writer's thread.
                var reader = new System.Threading.Thread(() => warning = ChangeHistory.TakeInterruptedChange());
                reader.Start();
                Assert.IsTrue(reader.Join(TimeSpan.FromSeconds(5)));
                Assert.IsNull(warning);
                Assert.IsTrue(File.Exists(ChangeHistory.PendingPath));
            }
            finally
            {
                ChangeHistory.Folder = original;
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [TestMethod]
        public void History_AppendsReadsNewestFirstAndReportsInterruptedChanges()
        {
            var folder = Path.Combine(Path.GetTempPath(), "openmac-history-" + Guid.NewGuid().ToString("N"));
            var original = ChangeHistory.Folder;
            ChangeHistory.Folder = folder;
            try
            {
                ChangeHistory.Append(new ChangeRecord { Connection = "Ethernet 2", Requested = "02-00-00-00-00-01", Success = true, Code = "ok" });
                ChangeHistory.Append(new ChangeRecord { Connection = "Wi-Fi", Requested = "02-00-00-00-00-02", Success = false, Code = "hw_locked", Message = "refused" });
                var records = ChangeHistory.Read();
                Assert.AreEqual(2, records.Count);
                Assert.AreEqual("Wi-Fi", records[0].Connection);
                Assert.IsFalse(records[0].Success);
                Assert.AreEqual("hw_locked", records[0].Code);
                Assert.AreEqual("Ethernet 2", records[1].Connection);

                Assert.IsNull(ChangeHistory.TakeInterruptedChange());
                using (ChangeHistory.BeginPending(new ChangeRecord { Connection = "Ethernet 2", Action = "change" }))
                {
                    Assert.IsTrue(File.Exists(ChangeHistory.PendingPath));
                }

                Assert.IsFalse(File.Exists(ChangeHistory.PendingPath));

                // A marker left behind (process killed mid-change) is reported once.
                ChangeHistory.BeginPending(new ChangeRecord { Connection = "Ethernet 3", Action = "restore" });
                var interrupted = ChangeHistory.TakeInterruptedChange();
                Assert.AreEqual("Ethernet 3", interrupted?.Connection);
                Assert.AreEqual("restore", interrupted?.Action);
                Assert.IsNull(ChangeHistory.TakeInterruptedChange());
            }
            finally
            {
                ChangeHistory.Folder = original;
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, true);
                }
            }
        }

        [DataTestMethod]
        [DataRow("This device is hardware-locked against MAC spoofing. (ERR_HW_LOCKED)", "hw_locked")]
        [DataRow("Hardware initialization timeout. Check Device Manager. (ERR_TIMEOUT)", "timeout")]
        [DataRow("Ethernet 6 was disconnected before the change finished. (ERR_REMOVED)", "not_found")]
        [DataRow("Access Denied. Please run as Administrator. (ERR_REG_DENIED)", "access_denied")]
        [DataRow("System refused to toggle hardware state. Check VPN/AV. (ERR_WMI_FAIL)", "state_change_failed")]
        [DataRow("Verification failed. Reverted to factory settings.", "not_applied")]
        [DataRow("Something else", "failed")]
        public void MacOperations_MapsRotationMessagesToCodes(string message, string expected)
            => Assert.AreEqual(expected, MacOperations.MapErrorCode(message));
    }
}
