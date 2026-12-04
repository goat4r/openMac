using System.Text;
using Dzmac.Core.Presets;

namespace Dzmac.Tests;

[TestClass]
public class LegacyCpfReaderTests
{
    // Unmodified presets.tpf from the publisher's TMAC v4.5 setup.
    private static byte[] FactoryV45() => Convert.FromBase64String(
        "AQAAACMAU2FtcGxlIE5ldHdvcmsgQ29uZmlndXJhdGlvbiBQcmVzZXQHAAABAAEAAAAAAAAABwAwLjAuMC4w" +
        "AQABAAAAAAAAAAcAMC4wLjAuMAEAAQAAAAAAAAAAAAEAAQAAAAAAAAAAAAEAAQAAAAAAAAAAAA==");

    [DataTestMethod]
    [DataRow(0)]
    [DataRow(1)]
    public void ImportRecognizesCompleteLegacyRecordsWithTpfExtension(int version)
    {
        var data = FactoryV45();
        if (version == 1)
        {
            data[3] = 1;
            data = data.Concat(new byte[6]).ToArray(); // empty v1 proxy server and port
        }
        var imported = ImportTpf(data, out var isLegacy);
        Assert.IsTrue(isLegacy);
        var record = imported.Presets.Single();
        Assert.AreEqual("Sample Network Configuration Preset", record.Name);
        Assert.AreEqual(TpfMacMode.Random, record.MacMode);
        Assert.IsTrue(TmacTpfLayout.ReadIpv4(record.NativeRecord!).UseDhcp);
    }

    [TestMethod]
    public void ImportPrefersModernTpfAndRequiresCompleteLegacyEnvelope()
    {
        var modern = TpfSerializer.Save(TpfDefaults.CreateDefaultFile());
        var parsed = ImportTpf(modern, out var isLegacy);
        Assert.IsFalse(isLegacy);
        Assert.AreEqual(3, parsed.Presets.Count);

        var factory = FactoryV45();
        foreach (var invalid in new[] { factory.Take(factory.Length - 1).ToArray(), factory.Concat(new byte[1]).ToArray() })
        {
            Assert.AreEqual(0, ImportTpf(invalid, out isLegacy).Presets.Count);
            Assert.IsFalse(isLegacy);
        }
        ImportTpf(modern.Take(modern.Length - 1).ToArray(), out isLegacy);
        Assert.IsFalse(isLegacy);
    }

    private static TpfFile ImportTpf(byte[] bytes, out bool isLegacy)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".tpf");
        try
        {
            File.WriteAllBytes(path, bytes);
            return LegacyCpfImporter.LoadForImport(path, out isLegacy);
        }
        finally { File.Delete(path); }
    }

    [DataTestMethod]
    [DataRow(0)]
    [DataRow(1)]
    public void Read_DecodesStoredFieldsInOrder(int version)
    {
        using var stream = new MemoryStream(CreatePreset(version));
        var file = LegacyCpfReader.Read(stream);

        Assert.AreEqual((byte)version, file.Version);
        var preset = file.Presets.Single();
        Assert.AreEqual("Example profile", preset.Name);
        Assert.AreEqual((byte)0x08, preset.Flags);
        Assert.AreEqual(string.Empty, preset.CustomAddress);
        CollectionAssert.AreEqual(new[] { "192.0.2.10", "192.0.2.11" }, preset.Addresses);
        CollectionAssert.AreEqual(new[] { "255.255.255.0" }, preset.SubnetMasks);
        CollectionAssert.AreEqual(new[] { "192.0.2.1" }, preset.Gateways);
        CollectionAssert.AreEqual(new[] { "10" }, preset.Metrics);
        Assert.AreEqual(0, preset.DnsServers.Length);
        Assert.AreEqual(version == 1 ? "proxy.example" : null, preset.ProxyServer);
        Assert.AreEqual(version == 1 ? 8080 : (int?)null, preset.ProxyPort);
        Assert.AreEqual(stream.Length, stream.Position);
    }

    [TestMethod]
    public void Read_RejectsUnsupportedVersionTruncationAndTrailingData()
    {
        var original = CreatePreset(1);
        using var truncated = new MemoryStream(original, 0, original.Length - 1);
        Assert.ThrowsException<EndOfStreamException>(() => LegacyCpfReader.Read(truncated));

        using var trailing = new MemoryStream(original.Concat(new byte[] { 0 }).ToArray());
        Assert.ThrowsException<InvalidDataException>(() => LegacyCpfReader.Read(trailing));

        original[3] = 2;
        using var unsupported = new MemoryStream(original);
        Assert.ThrowsException<InvalidDataException>(() => LegacyCpfReader.Read(unsupported));
    }

    [DataTestMethod]
    [DataRow(0x00, null, false, false, false, false, false, false)]
    [DataRow(0x7E, "proxy.example", false, true, true, true, true, true)]
    [DataRow(0x7A, "", false, true, true, true, true, false)]
    [DataRow(0x79, "proxy.example", true, false, false, false, true, true)]
    [DataRow(0x02, "proxy.example", false, false, false, false, false, false)]
    public void ImportSummary_FollowsTmacV6BranchPrecedence(
        int flags, string? proxy, bool dhcp, bool addresses, bool gateways, bool dns, bool importsProxy, bool proxyEnabled)
    {
        var preset = new LegacyCpfPreset { Flags = (byte)flags, ProxyServer = proxy };

        Assert.AreEqual(dhcp, preset.ImportsDhcp);
        Assert.AreEqual(addresses, preset.ImportsAddresses);
        Assert.AreEqual(gateways, preset.ImportsGateways);
        Assert.AreEqual(dns, preset.ImportsDnsServers);
        Assert.AreEqual(importsProxy, preset.ImportsProxy);
        Assert.AreEqual(proxyEnabled, preset.ImportedProxyIsEnabled);
    }

    [TestMethod]
    public void Convert_LegacyNetworkGroupsBecomeEditableNativePresets()
    {
        var manual = new LegacyCpfPreset
        {
            Name = "Manual",
            Flags = 0x7A,
            Addresses = new[] { "192.0.2.10", "192.0.2.11" },
            SubnetMasks = new[] { "255.255.255.0", "255.255.255.0" },
            Gateways = new[] { "192.0.2.1", "" },
            Metrics = new[] { "10", "" },
            DnsServers = new[] { "", "192.0.2.53" },
            ProxyServer = "proxy.example",
            ProxyPort = 8080,
        };
        var automatic = new LegacyCpfPreset
        {
            Name = "DHCP",
            Flags = 0x79,
            Addresses = new[] { "Ignored" },
            ProxyServer = "",
        };
        var result = LegacyCpfImporter.ConvertNetworkPresets(new LegacyCpfFile(1, new[] { manual, automatic }));

        Assert.IsTrue(result.SourceNativeRecordsCaptured);
        var first = result.Presets[0];
        var firstIpv4 = TmacTpfLayout.ReadIpv4(first.NativeRecord!);
        Assert.IsTrue(firstIpv4.Included);
        Assert.IsFalse(firstIpv4.UseDhcp);
        Assert.AreEqual(TpfMacMode.Original, first.MacMode);
        CollectionAssert.AreEqual(new[] { "192.0.2.10", "192.0.2.11" }, firstIpv4.Addresses!.Select(entry => entry.Address).ToArray());
        CollectionAssert.AreEqual(new[] { ("192.0.2.1", 10) }, firstIpv4.Gateways);
        CollectionAssert.AreEqual(new[] { "192.0.2.53" }, firstIpv4.Dns);
        var firstProxy = TmacTpfLayout.ReadProxy(first.NativeRecord!);
        Assert.IsTrue(firstProxy.Included && firstProxy.Enabled);
        Assert.AreEqual("proxy.example", firstProxy.Server);
        Assert.AreEqual(8080, firstProxy.Port);

        var second = result.Presets[1];
        var secondIpv4 = TmacTpfLayout.ReadIpv4(second.NativeRecord!);
        Assert.IsTrue(secondIpv4.Included && secondIpv4.UseDhcp);
        Assert.IsNull(secondIpv4.Addresses);
        var secondProxy = TmacTpfLayout.ReadProxy(second.NativeRecord!);
        Assert.IsTrue(secondProxy.Included);
        Assert.IsFalse(secondProxy.Enabled);
    }

    [DataTestMethod]
    [DataRow(0x02, "", (byte)TpfMacMode.Original)]
    [DataRow(0x06, "", (byte)TpfMacMode.Random)]
    [DataRow(0x02, "52-54-00-AA-BB-CC", (byte)TpfMacMode.Custom)]
    [DataRow(0x20, "", (byte)TpfMacMode.Excluded)]
    [DataRow(0x24, "", (byte)TpfMacMode.Excluded)]
    [DataRow(0x22, "", (byte)TpfMacMode.Original)]
    [DataRow(0x26, "", (byte)TpfMacMode.Random)]
    [DataRow(0x22, "52-54-00-AA-BB-CC", (byte)TpfMacMode.Custom)]
    public void Convert_PreservesTheHistoricalWritersMacSelection(int flags, string custom, byte expected)
    {
        var record = new LegacyCpfPreset { Name = "Writer sample", Flags = (byte)flags, CustomAddress = custom };
        var native = LegacyCpfImporter.ConvertNetworkPresets(new LegacyCpfFile(0, new[] { record }));
        var saved = TpfSerializer.Load(TpfSerializer.Save(native)).Presets.Single();
        Assert.AreEqual((TpfMacMode)expected, saved.MacMode);
        Assert.AreEqual(expected == (byte)TpfMacMode.Custom ? custom : string.Empty, saved.CustomMac);
        var ipv4 = TmacTpfLayout.ReadIpv4(saved.NativeRecord!);
        Assert.AreEqual((flags & 0x20) != 0, ipv4.Included);
    }

    [TestMethod]
    public void Convert_MismatchedAddressAndMaskListsGivePresetSpecificError()
    {
        using var stream = new MemoryStream(CreatePreset(1));
        var file = LegacyCpfReader.Read(stream);

        var error = Assert.ThrowsException<InvalidDataException>(() => LegacyCpfImporter.ConvertNetworkPresets(file));
        StringAssert.Contains(error.Message, "Example profile");
        StringAssert.Contains(error.Message, "address and subnet mask");
    }

    private static byte[] CreatePreset(int version)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((version << 24) | 1);
        WriteString(writer, "Example profile");
        writer.Write((byte)0x08);
        WriteString(writer, string.Empty);

        WriteArray(writer, "192.0.2.10", "192.0.2.11");
        WriteArray(writer, "255.255.255.0");
        WriteArray(writer, "192.0.2.1");
        WriteArray(writer, "10");
        writer.Write((ushort)0);

        if (version == 1)
        {
            WriteString(writer, "proxy.example");
            writer.Write(8080);
        }

        return stream.ToArray();
    }

    private static void WriteArray(BinaryWriter writer, params string[] values)
    {
        writer.Write((ushort)1);
        writer.Write(values.Length);
        writer.Write(0);
        foreach (var value in values)
        {
            WriteString(writer, value);
        }
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        var bytes = Encoding.ASCII.GetBytes(value);
        writer.Write((ushort)bytes.Length);
        writer.Write(bytes);
    }
}
