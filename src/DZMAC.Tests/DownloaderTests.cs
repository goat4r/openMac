using Dzmac.Core;

namespace Dzmac.Tests
{
    [TestClass]
    public class DownloaderTests
    {
        [TestMethod]
        public void ParsePreservesIndentedAddressLinesAndSeparatesAssignments()
        {
            const string text = "00-11-22   (hex)\t\tExample, Inc.\r\n"
                + "001122     (base 16)\t\tExample, Inc.\r\n"
                + "\t\t\tNo. 10 Example Road\r\n\t\t\tExample City  10101\r\n\t\t\tUS\r\n\r\n"
                + "00-11-23   (hex)\t\tAnother Vendor\r\n"
                + "001123     (base 16)\t\tAnother Vendor\r\n\r\n";
            var records = Downloader.Parse(text);

            Assert.AreEqual(2, records.Count);
            Assert.AreEqual("001122", records[0].Oui);
            Assert.AreEqual("Example, Inc.", records[0].VendorName);
            Assert.AreEqual("No. 10 Example Road, Example City  10101, US", records[0].PostalAddress);
            Assert.IsNull(records[1].PostalAddress);
        }

        [TestMethod]
        public void TryExtractSha256ShouldReadHashFromManifestText()
        {
            const string expected = "2CF24DBA5FB0A30E26E83B2AC5B9E29E1B161E5C1FA7425E73043362938B9824";
            var manifest = $"{expected}  oui.txt";

            var result = Downloader.TryExtractSha256(manifest, out var hash);

            Assert.IsTrue(result);
            Assert.AreEqual(expected, hash);
        }

        [TestMethod]
        public void TryExtractSha256ShouldFailWhenManifestHasNoHash()
        {
            var result = Downloader.TryExtractSha256("not-a-hash", out var hash);

            Assert.IsFalse(result);
            Assert.AreEqual(string.Empty, hash);
        }

        [TestMethod]
        public void TryExtractSha256ShouldNormalizeLowercaseHash()
        {
            const string lower = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824";
            var manifest = $"{lower}  oui.txt";

            var result = Downloader.TryExtractSha256(manifest, out var hash);

            Assert.IsTrue(result);
            Assert.AreEqual(lower.ToUpperInvariant(), hash);
        }

        [TestMethod]
        public void ComputeSha256ShouldReturnDeterministicValue()
        {
            var hash = Downloader.ComputeSha256("hello");

            Assert.AreEqual("2CF24DBA5FB0A30E26E83B2AC5B9E29E1B161E5C1FA7425E73043362938B9824", hash);
        }

        [TestMethod]
        public void ComputeSha256ForBytesShouldReturnDeterministicValue()
        {
            var hash = Downloader.ComputeSha256("hello"u8.ToArray());

            Assert.AreEqual("2CF24DBA5FB0A30E26E83B2AC5B9E29E1B161E5C1FA7425E73043362938B9824", hash);
        }

        [TestMethod]
        public void TryExtractSha256ShouldReturnFirstHashWhenManifestContainsMultiple()
        {
            const string first = "2CF24DBA5FB0A30E26E83B2AC5B9E29E1B161E5C1FA7425E73043362938B9824";
            const string second = "AABBCCDDEEFF00112233445566778899AABBCCDDEEFF00112233445566778899";
            var manifest = $"{first}  oui.txt\n{second}  other.txt";

            var result = Downloader.TryExtractSha256(manifest, out var hash);

            Assert.IsTrue(result);
            Assert.AreEqual(first, hash);
        }

        [TestMethod]
        public void TryExtractSha256ShouldNotMatchHashEmbeddedInLongerHexString()
        {
            // A 65-character hex string should not match the 64-char \b boundary pattern
            var tooLong = "2CF24DBA5FB0A30E26E83B2AC5B9E29E1B161E5C1FA7425E73043362938B98240";
            var manifest = $"prefix{tooLong}suffix";

            var result = Downloader.TryExtractSha256(manifest, out _);

            Assert.IsFalse(result);
        }

        [TestMethod]
        public void TryExtractSha256ShouldFailOnEmptyManifest()
        {
            var result = Downloader.TryExtractSha256(string.Empty, out var hash);

            Assert.IsFalse(result);
            Assert.AreEqual(string.Empty, hash);
        }
    }
}