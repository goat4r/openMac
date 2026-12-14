using System.Net;
using System.Net.Http;
using System.Text;
using Dzmac.Core;

namespace Dzmac.Tests
{
    [TestClass]
    public class TmacOuiDatabaseTests
    {
        [TestMethod]
        public void BundledVendorNamesAreAvailableForDisplayWithNoInstalledDatabaseOrCache()
        {
            WithDatabase((csv, database) =>
            {
                var absentDatabase = database + ".absent";
                var address = new MacAddress("00000C000001");
                using var vendors = new VendorList(csv, absentDatabase);
                var display = vendors.FindAdapterDisplayVendor(address, allowWildcard: false);
                Assert.AreEqual("Cisco Systems, Inc", display?.VendorName);
                Assert.IsNotNull(display?.PostalAddress);
                Assert.AreEqual(0, vendors.Count);
                Assert.IsFalse(vendors.TryGetValue("00000C", out _));
                Assert.ThrowsException<DzmacException>(() => vendors.GetRandom());
                Assert.IsFalse(File.Exists(csv));

                File.WriteAllText(csv, "00000C,Updated cache vendor");
                using var updated = new VendorList(csv, absentDatabase);
                Assert.AreEqual("Updated cache vendor", updated.FindAdapterDisplayVendor(address, false)?.VendorName);
                Assert.AreEqual(1, updated.Count);
            });
        }

        [TestMethod]
        public void RandomSelectionFallsBackToTheBundledDatabaseWithNoCacheOrInstalledCopy()
        {
            WithDatabase((csv, database) =>
            {
                var original = File.ReadAllBytes(database);
                using var vendors = new VendorList(csv, database + ".absent", database);

                Assert.AreEqual(2, vendors.Count);
                StringAssert.Matches(vendors.GetRandom().Oui, new System.Text.RegularExpressions.Regex("^(001122|008001)$"));
                Assert.IsFalse(File.Exists(csv));
                CollectionAssert.AreEqual(original, File.ReadAllBytes(database));

                File.WriteAllText(csv, "00000C,Cache vendor");
                using var cached = new VendorList(csv, database + ".absent", database);
                Assert.AreEqual(1, cached.Count);
                Assert.AreEqual("00000C", cached.GetRandom().Oui);
            });
        }

        [TestMethod]
        public void OpenMacSnapshotWinsOverInstalledCopyForLookupAndDisplay()
        {
            WithDatabase((csv, installed) =>
            {
                var bundled = installed + ".bundled";
                try
                {
                    TmacOuiDatabase.Write(bundled, new[] { new Vendor("001122", "New IEEE name") });
                    using var vendors = new VendorList(csv, installed, bundled);
                    Assert.AreEqual("New IEEE name", vendors.Get("001122").VendorName);
                    Assert.AreEqual("New IEEE name", vendors.GetDisplayList().Single().VendorName);
                    File.WriteAllText(csv, "001122,User cache");
                    using var cached = new VendorList(csv, installed, bundled);
                    Assert.AreEqual("User cache", cached.GetDisplayList().Single().VendorName);
                }
                finally { File.Delete(bundled); }
            });
        }

        [TestMethod]
        public void ReadsNativeRecordsWithoutCreatingCsvCache()
        {
            WithDatabase((csv, database) =>
            {
                var original = File.ReadAllBytes(database);
                using var vendors = new VendorList(csv, database);

                Assert.AreEqual(2, vendors.Count);
                Assert.AreEqual("Example Network Devices", vendors.Get("001122").VendorName);
                Assert.AreEqual("Example Network Devices  (Address: Postal address)", vendors.Get("001122").Details);
                Assert.AreEqual("Café Systems", vendors.Get("008001").VendorName);
                Assert.IsFalse(File.Exists(csv));
                CollectionAssert.AreEqual(original, File.ReadAllBytes(database));
            });
        }

        [TestMethod]
        public void ExistingCsvTakesPrecedence()
        {
            WithDatabase((csv, database) =>
            {
                File.WriteAllText(csv, "001122,Updated Devices");
                using var vendors = new VendorList(csv, database);

                Assert.AreEqual(1, vendors.Count);
                Assert.AreEqual("Updated Devices", vendors.Get("001122").VendorName);
                Assert.IsNull(vendors.Get("001122").PostalAddress);
            });
        }

        [TestMethod]
        public void MalformedNativeFileLeavesVendorListEmpty()
        {
            WithDatabase((csv, database) =>
            {
                var original = File.ReadAllBytes(database);
                original[0] = 42;
                File.WriteAllBytes(database, original);
                using var vendors = new VendorList(csv, database);

                Assert.IsTrue(vendors.IsEmpty);
                Assert.IsFalse(File.Exists(csv));
            });
        }

        [TestMethod]
        public void EnrichesLegacyCsvWhenTheSameVendorHasAnAddress()
        {
            WithDatabase((csv, database) =>
            {
                const string legacy = "001122,EXAMPLE NETWORK DEVICES\n";
                File.WriteAllText(csv, legacy);
                using var vendors = new VendorList(csv, database);

                Assert.AreEqual(1, vendors.Count);
                Assert.AreEqual("EXAMPLE NETWORK DEVICES  (Address: Postal address)", vendors.Get("001122").Details);
                Assert.AreEqual(legacy, File.ReadAllText(csv));
            });
        }

        [TestMethod]
        public void PostalAddressesSurviveCacheRefreshAndReload()
        {
            WithDatabase((csv, _) =>
            {
                using (var vendors = new VendorList(csv))
                {
                    vendors.ReplaceAll(new[]
                    {
                        new Vendor("001122", "Example, Inc.", "1 Network Lane, Paris"),
                        new Vendor("001123", "Example Without Address"),
                    });
                }
                using var reloaded = new VendorList(csv);

                Assert.AreEqual("Example, Inc.", reloaded.Get("001122").VendorName);
                Assert.AreEqual("1 Network Lane, Paris", reloaded.Get("001122").PostalAddress);
                Assert.IsNull(reloaded.Get("001123").PostalAddress);
            });
        }

        [TestMethod]
        public void NativeRefreshWritesVersionOneAndKeepsLegacyCsv()
        {
            WithDatabase((csv, database) =>
            {
                File.Delete(database);
                const string legacy = "001122,Legacy Device\n";
                File.WriteAllText(csv, legacy);
                using var vendors = new VendorList(database);
                Assert.AreEqual("Legacy Device", vendors.Get("001122").VendorName);
                Assert.IsFalse(File.Exists(database));

                vendors.ReplaceAll(new[]
                {
                    new Vendor("008001", "Café Systems", "Rue de l’École, Paris"),
                    new Vendor("001122", "Updated Device"),
                });

                Assert.AreEqual(legacy, File.ReadAllText(csv));
                using (var reader = new BinaryReader(File.OpenRead(database)))
                {
                    Assert.AreEqual((byte)1, reader.ReadByte());
                    Assert.AreEqual(0d, reader.ReadDouble());
                    Assert.AreEqual(2, reader.ReadInt32());
                    Assert.AreEqual(0xffff8001u, reader.ReadUInt32());
                    Assert.AreEqual((ushort)8, reader.ReadUInt16());
                    Assert.AreEqual("00-80-01", Encoding.ASCII.GetString(reader.ReadBytes(8)));
                }

                using var reloaded = new VendorList(database);
                Assert.AreEqual("Rue de l’École, Paris", reloaded.Get("008001").PostalAddress);
                Assert.AreEqual("Updated Device", reloaded.Get("001122").VendorName);
                Assert.IsNull(reloaded.Get("001122").PostalAddress);
            });
        }

        [TestMethod]
        public async Task IeeeLastModifiedSurvivesRestartAndNotModifiedKeepsCache()
        {
            var database = Path.Combine(Path.GetTempPath(), "openmac-refresh-" + Guid.NewGuid().ToString("N") + ".db");
            var lastModified = new DateTimeOffset(2025, 12, 20, 15, 58, 42, TimeSpan.Zero);
            var requestCount = 0;
            using var client = new HttpClient(new StubHandler(request =>
            {
                Assert.AreEqual("standards-oui.ieee.org", request.RequestUri.Host);
                if (++requestCount == 1)
                {
                    Assert.IsNull(request.Headers.IfModifiedSince);
                    var content = new StringContent("001122 (base 16) Example Devices\r\n\t\t\tUS\r\n");
                    content.Headers.LastModified = lastModified;
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
                }

                Assert.AreEqual(lastModified, request.Headers.IfModifiedSince);
                return new HttpResponseMessage(HttpStatusCode.NotModified);
            }));

            try
            {
                using (var vendors = new VendorList(database))
                {
                    Assert.IsTrue(await vendors.RefreshAsync(CancellationToken.None, client));
                    Assert.AreEqual("Example Devices", vendors.Get("001122").VendorName);
                }

                var original = File.ReadAllBytes(database);
                using var reloaded = new VendorList(database);
                Assert.IsFalse(await reloaded.RefreshAsync(CancellationToken.None, client));
                Assert.AreEqual(2, requestCount);
                Assert.AreEqual("US", reloaded.Get("001122").PostalAddress);
                CollectionAssert.AreEqual(original, File.ReadAllBytes(database));
            }
            finally
            {
                File.Delete(database);
            }
        }

        [TestMethod]
        public void FailedNativeRefreshPreservesPriorCache()
        {
            WithDatabase((_, database) =>
            {
                using var vendors = new VendorList(database);
                var original = File.ReadAllBytes(database);

                Assert.ThrowsException<InvalidDataException>(() => vendors.ReplaceAll(new[]
                {
                    new Vendor("001122", "New vendor", new string('x', ushort.MaxValue + 1)),
                }));

                CollectionAssert.AreEqual(original, File.ReadAllBytes(database));
                Assert.AreEqual("Example Network Devices", vendors.Get("001122").VendorName);
            });
        }

        private static void WithDatabase(Action<string, string> check)
        {
            var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "openmac-oui-" + Guid.NewGuid().ToString("N")));
            var csv = Path.Combine(folder.FullName, "oui.csv");
            var database = Path.Combine(folder.FullName, "oui.db");
            try
            {
                using (var writer = new BinaryWriter(File.Create(database)))
                {
                    writer.Write((byte)1);
                    writer.Write(0d);
                    writer.Write(3);
                    WriteRecord(writer, 0x001122, "00-11-22", "Example Network Devices");
                    WriteRecord(writer, 0xffff8001, "00-80-01", "Café Systems");
                    WriteRecord(writer, 0x001122, "00-11-22", "Duplicate");
                }

                check(csv, database);
            }
            finally
            {
                File.Delete(csv);
                File.Delete(database);
                folder.Delete();
            }
        }

        private static void WriteRecord(BinaryWriter writer, uint key, string prefix, string vendor)
        {
            writer.Write(key);
            foreach (var field in new[] { prefix, vendor, "Postal address" })
            {
                var bytes = Encoding.UTF8.GetBytes(field);
                writer.Write((ushort)bytes.Length);
                writer.Write(bytes);
            }
        }

        private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(respond(request));
        }
    }
}
