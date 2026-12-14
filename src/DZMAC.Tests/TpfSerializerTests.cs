using Dzmac.Core.Presets;

namespace Dzmac.Tests;

[TestClass]
public class TpfSerializerTests
{
    [TestMethod]
    public void SaveAndLoad_RoundTripsSupportedSubset()
    {
        var file = new TpfFile
        {
            Version = 1,
            Reserved = 0,
            SelectedPresetIndex = 1
        };

        file.Presets.Add(new TpfPreset
        {
            Name = "Random MAC",
            MacMode = TpfMacMode.Random
        });

        file.Presets.Add(new TpfPreset
        {
            Name = "Static IPv4",
            MacMode = TpfMacMode.Custom,
            CustomMac = "00-11-22-33-44-55",
            Ipv4 = new TpfIpv4Settings
            {
                Enabled = true,
                IsStatic = true,
                Address = "192.168.1.10",
                SubnetMask = "255.255.255.0",
                GatewayEnabled = true,
                DefaultGateway = "192.168.1.1",
                GatewayMetric = 5,
                DnsEnabled = true,
                PrimaryDnsServer = "1.1.1.1"
            }
        });

        var bytes = TpfSerializer.Save(file);
        var loaded = TpfSerializer.Load(bytes);

        Assert.AreEqual(2, loaded.Presets.Count);
        Assert.AreEqual("Random MAC", loaded.Presets[0].Name);
        Assert.AreEqual(TpfMacMode.Custom, loaded.Presets[1].MacMode);
        Assert.AreEqual("00-11-22-33-44-55", loaded.Presets[1].CustomMac);
        Assert.IsNotNull(loaded.Presets[1].Ipv4);
        Assert.AreEqual("192.168.1.10", loaded.Presets[1].Ipv4!.Address);
        Assert.AreEqual("1.1.1.1", loaded.Presets[1]!.Ipv4!.PrimaryDnsServer);
    }

    [TestMethod]
    public void Load_RecoversFromResidualBytesBetweenPresets()
    {
        var file = new TpfFile();
        file.Presets.Add(new TpfPreset { Name = "Random MAC Address", MacMode = TpfMacMode.Random });
        file.Presets.Add(new TpfPreset { Name = "Original MAC Address", MacMode = TpfMacMode.Original });
        file.Presets.Add(new TpfPreset
        {
            Name = "Sample Network",
            MacMode = TpfMacMode.Random,
            Ipv4 = new TpfIpv4Settings
            {
                Enabled = true,
                IsStatic = true,
                Address = "192.168.1.2",
                SubnetMask = "255.255.255.0",
                GatewayEnabled = true,
                DefaultGateway = "192.168.1.1",
                GatewayMetric = 0,
                DnsEnabled = true,
                PrimaryDnsServer = "192.168.1.1"
            }
        });

        var bytes = TpfSerializer.Save(file);
        var name2 = System.Text.Encoding.Unicode.GetBytes("Original MAC Address");
        var index = FindUtf16Sequence(bytes, name2);
        Assert.IsTrue(index > 0, "Failed to locate second preset name in payload.");

        var withResidual = new byte[bytes.Length + 6];
        Array.Copy(bytes, 0, withResidual, 0, index - 4);
        withResidual[index - 4] = 0xFF;
        withResidual[index - 3] = 0xFF;
        withResidual[index - 2] = 0xFF;
        withResidual[index - 1] = 0xFF;
        withResidual[index] = 0x00;
        withResidual[index + 1] = 0x00;
        Array.Copy(bytes, index - 4, withResidual, index + 2, bytes.Length - (index - 4));

        var loaded = TpfSerializer.Load(withResidual);

        Assert.AreEqual(3, loaded.Presets.Count);
        Assert.AreEqual("Random MAC Address", loaded.Presets[0].Name);
        Assert.AreEqual("Original MAC Address", loaded.Presets[1].Name);
        Assert.AreEqual("Sample Network", loaded.Presets[2].Name);
        CollectionAssert.AreEqual(withResidual, TpfSerializer.Save(loaded));
    }

    [TestMethod]
    public void Save_LegacyFilePreservesTrailingDataOnSelectionChangeAndDetectsUnsupportedDataLossOnEdit()
    {
        var file = new TpfFile { SelectedPresetIndex = 1 };
        file.Presets.AddRange(TpfDefaults.CreateDefaultPresets());
        var supported = TpfSerializer.Save(file);
        var payload = supported.Concat(new byte[] { 0xFF, 0x00, 0x01 }).ToArray();
        var loaded = TpfSerializer.Load(payload);
        loaded.SelectedPresetIndex = 2;
        payload[3] = 2;

        Assert.IsFalse(TpfSerializer.WouldDiscardSourceData(loaded));
        CollectionAssert.AreEqual(payload, TpfSerializer.Save(loaded));

        loaded.Presets[0].Name = "Edited preset";
        Assert.IsTrue(TpfSerializer.WouldDiscardSourceData(loaded));
        var rewritten = TpfSerializer.Load(TpfSerializer.Save(loaded));
        Assert.AreEqual("Edited preset", rewritten.Presets[0].Name);
        Assert.AreEqual((byte)2, rewritten.SelectedPresetIndex);
        Assert.IsFalse(TpfSerializer.WouldDiscardSourceData(rewritten));
    }

    [TestMethod]
    public void Save_NativeTmacSelectionDoesNotReplaceFirstRecordVersion()
    {
        var original = CreateNativeFile(("Profile A", 1001), ("Profile B", 1002));
        var loaded = TpfSerializer.Load(original);
        Assert.IsTrue(loaded.SourceUsesTmacLayout);
        Assert.AreEqual((byte)0, loaded.SelectedPresetIndex);
        Assert.AreEqual(2, loaded.Presets.Count);
        Assert.AreEqual("Profile B", loaded.Presets[1].Name);
        CollectionAssert.AreEqual(original, TpfSerializer.Save(loaded));
        loaded.SelectedPresetIndex = 1;
        CollectionAssert.AreEqual(original, TpfSerializer.Save(loaded));
    }

    [TestMethod]
    public void Save_NativeRenameAndDeletePreserveRemainingHiddenFields()
    {
        var loaded = TpfSerializer.Load(CreateNativeFile(("Profile A", 1001), ("Profile B", 1002)));
        loaded.Presets[1].Name = "Bureau réseau";

        Assert.IsFalse(TpfSerializer.WouldDiscardSourceData(loaded));
        CollectionAssert.AreEqual(
            CreateNativeFile(("Profile A", 1001), ("Bureau réseau", 1002)),
            TpfSerializer.Save(loaded));

        loaded.Presets.RemoveAt(0);
        Assert.IsFalse(TpfSerializer.WouldDiscardSourceData(loaded));
        var removed = TpfSerializer.Save(loaded);
        CollectionAssert.AreEqual(CreateNativeFile(("Bureau réseau", 1002)), removed);
        Assert.AreEqual("Bureau réseau", TpfSerializer.Load(removed).Presets.Single().Name);

        loaded.Presets.Clear();
        CollectionAssert.AreEqual(CreateNativeFile(), TpfSerializer.Save(loaded));
    }

    [TestMethod]
    public void Save_NativeRecordsWithMacEditsWarnBeforeConversion()
    {
        var loaded = TpfSerializer.Load(CreateNativeFile(("Profile A", 1001)));
        loaded.Presets[0].MacMode = TpfMacMode.Random;
        Assert.IsTrue(TpfSerializer.WouldDiscardSourceData(loaded));
    }

    [TestMethod]
    public void Save_ExportAndImportOfNativeRecordsPreserveTheirWireFormat()
    {
        var a = TpfSerializer.Load(CreateNativeFile(("Profile A", 1001)));
        var b = TpfSerializer.Load(CreateNativeFile(("Profile B", 1002), ("Profile C", 1003)));
        var export = new TpfFile();
        export.Presets.Add(b.Presets[1]);
        export.Presets.Add(a.Presets[0]);
        Assert.IsFalse(TpfSerializer.WouldDiscardSourceData(export));
        CollectionAssert.AreEqual(CreateNativeFile(("Profile C", 1003), ("Profile A", 1001)), TpfSerializer.Save(export));

        a.Presets.Add(b.Presets[0]);
        Assert.IsFalse(TpfSerializer.WouldDiscardSourceData(a));
        CollectionAssert.AreEqual(CreateNativeFile(("Profile A", 1001), ("Profile B", 1002)), TpfSerializer.Save(a));

        export.Presets.Add(new TpfPreset { Name = "Local profile", MacMode = TpfMacMode.Original });
        Assert.IsFalse(TpfSerializer.WouldDiscardSourceData(export));
        CollectionAssert.AreEqual(
            CreateNativeFile(("Profile C", 1003), ("Profile A", 1001), ("Local profile", 0)),
            TpfSerializer.Save(export));
    }

    [TestMethod]
    public void Save_NativeIpv6AndProxyEditsPreserveUntouchedSectionsAndOtherRecords()
    {
        var original = CreateNativeFile(("Profile A", 1001), ("Profile B", 1002));
        var file = TpfSerializer.Load(original);
        var preset = file.Presets[0];
        preset.EditedIpv6 = new TpfIpv6Settings
        {
            Included = true,
            Addresses = new[]
            {
                new TpfIpv6Entry(System.Net.IPAddress.Parse("2001:db8::10"), 64),
                new TpfIpv6Entry(System.Net.IPAddress.Parse("2001:db8::11"), 96),
            },
            Gateways = Array.Empty<TpfIpv6Entry>(),
            Dns = new[] { "2001:db8::53" },
        };

        var ipv6Edited = TpfSerializer.Save(file);
        var oldLayout = TmacTpfLayout.ReadRecords(original)![0];
        var ipv6Layout = TmacTpfLayout.ReadRecords(ipv6Edited)![0];
        CollectionAssert.AreEqual(original.Take(oldLayout.Ipv4End).ToArray(), ipv6Edited.Take(ipv6Layout.Ipv4End).ToArray());
        CollectionAssert.AreEqual(original.Skip(oldLayout.ProxyStart).ToArray(), ipv6Edited.Skip(ipv6Layout.ProxyStart).ToArray());
        var ipv6 = TmacTpfLayout.ReadIpv6(TpfSerializer.Load(ipv6Edited).Presets[0].NativeRecord!);
        Assert.IsTrue(ipv6.Included);
        Assert.IsFalse(ipv6.UseDhcp);
        CollectionAssert.AreEqual(new[] { 64, 96 }, ipv6.Addresses!.Select(entry => entry.Value).ToArray());
        Assert.AreEqual(0, ipv6.Gateways!.Length);
        CollectionAssert.AreEqual(new[] { "2001:db8::53" }, ipv6.Dns);

        preset.EditedProxy = new TpfProxySettings { Included = true, Enabled = true, Server = "proxy.example", Port = 8080 };
        var bothEdited = TpfSerializer.Save(file);
        var layout = TmacTpfLayout.ReadRecords(bothEdited)![0];
        CollectionAssert.AreEqual(ipv6Edited.Take(ipv6Layout.ProxyStart).ToArray(), bothEdited.Take(layout.ProxyStart).ToArray());
        CollectionAssert.AreEqual(original.Skip(oldLayout.End).ToArray(), bothEdited.Skip(layout.End).ToArray());
        var reloaded = TpfSerializer.Load(bothEdited);
        var proxy = TmacTpfLayout.ReadProxy(reloaded.Presets[0].NativeRecord!);
        Assert.IsTrue(proxy.Included && proxy.Enabled);
        Assert.AreEqual("proxy.example", proxy.Server);
        Assert.AreEqual(8080, proxy.Port);
        CollectionAssert.AreEqual(bothEdited, TpfSerializer.Save(reloaded));
    }

    [TestMethod]
    public void Save_NativeIpv4ListsRoundTripAndRebaseTheOpenFile()
    {
        var original = CreateNativeFile(("Profile A", 1001), ("Profile B", 1002));
        var file = TpfSerializer.Load(original);
        var preset = file.Presets[0];
        preset.EditedNativeIpv4 = new TpfNativeIpv4Settings
        {
            Included = true,
            Addresses = new[] { ("192.0.2.10", "255.255.255.0"), ("192.0.2.11", "255.255.255.0") },
            Gateways = new[] { ("192.0.2.1", 7), ("192.0.2.2", 11) },
            Dns = new[] { "192.0.2.53", "192.0.2.54" },
        };

        var path = Path.GetTempFileName();
        try
        {
            TpfSerializer.Save(path, file);
            Assert.IsNull(preset.EditedNativeIpv4);
            Assert.IsNull(preset.Ipv4);
            var saved = File.ReadAllBytes(path);
            var oldLayout = TmacTpfLayout.ReadRecords(original)![0];
            var newLayout = TmacTpfLayout.ReadRecords(saved)![0];
            CollectionAssert.AreEqual(original.Take(oldLayout.Ipv4Start).ToArray(), saved.Take(newLayout.Ipv4Start).ToArray());
            CollectionAssert.AreEqual(original.Skip(oldLayout.Ipv4End).ToArray(), saved.Skip(newLayout.Ipv4End).ToArray());
            var settings = TmacTpfLayout.ReadIpv4(preset.NativeRecord!);
            CollectionAssert.AreEqual(new[] { "192.0.2.10", "192.0.2.11" }, settings.Addresses!.Select(entry => entry.Address).ToArray());
            CollectionAssert.AreEqual(new[] { 7, 11 }, settings.Gateways!.Select(entry => entry.Metric).ToArray());
            CollectionAssert.AreEqual(new[] { "192.0.2.53", "192.0.2.54" }, settings.Dns);
            CollectionAssert.AreEqual(saved, TpfSerializer.Save(file));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void Save_NativeIpv4ChangesPreserveTheOtherNativeSections()
    {
        var original = CreateNativeFile(("Profile A", 1001), ("Profile B", 1002));
        var file = TpfSerializer.Load(original);
        file.Presets[0].Ipv4 = new TpfIpv4Settings
        {
            Enabled = true,
            IsStatic = true,
            Address = "192.0.2.10",
            SubnetMask = "255.255.255.0",
            GatewayEnabled = true,
            DefaultGateway = "192.0.2.1",
            GatewayMetric = 10,
            DnsEnabled = true,
            PrimaryDnsServer = "192.0.2.53"
        };

        Assert.IsFalse(TpfSerializer.WouldDiscardSourceData(file));
        var updated = TpfSerializer.Save(file);
        var oldLayout = TmacTpfLayout.ReadRecords(original)![0];
        var newLayout = TmacTpfLayout.ReadRecords(updated)![0];
        CollectionAssert.AreEqual(original.Take(oldLayout.Ipv4Start).ToArray(), updated.Take(newLayout.Ipv4Start).ToArray());
        CollectionAssert.AreEqual(original.Skip(oldLayout.Ipv4End).ToArray(), updated.Skip(newLayout.Ipv4End).ToArray());

        var ipv4 = TpfSerializer.Load(updated).Presets[0].Ipv4!;
        Assert.IsTrue(ipv4.IsStatic);
        Assert.AreEqual("192.0.2.10", ipv4.Address);
        Assert.AreEqual("255.255.255.0", ipv4.SubnetMask);
        Assert.AreEqual("192.0.2.1", ipv4.DefaultGateway);
        Assert.AreEqual(10, ipv4.GatewayMetric);
        Assert.AreEqual("192.0.2.53", ipv4.PrimaryDnsServer);

        file.Presets[0].Ipv4 = new TpfIpv4Settings { Enabled = true };
        var dhcp = TpfSerializer.Save(file);
        var dhcpLayout = TmacTpfLayout.ReadRecords(dhcp)![0];
        CollectionAssert.AreEqual(new byte[] { 1, 1, 255, 255, 255, 255, 255, 255 },
            dhcp.Skip(dhcpLayout.Ipv4Start).Take(dhcpLayout.Ipv4End - dhcpLayout.Ipv4Start).ToArray());
        var dhcpSettings = TpfSerializer.Load(dhcp).Presets[0].Ipv4!;
        Assert.IsTrue(dhcpSettings.Enabled);
        Assert.IsFalse(dhcpSettings.IsStatic);
    }

    [TestMethod]
    public void Save_NativeIpv4WithAnExplicitEmptyCollectionRequiresAConversionWarning()
    {
        var original = CreateNativeFile(("Profile A", 1001));
        var file = TpfSerializer.Load(original);
        file.Presets[0].Ipv4 = new TpfIpv4Settings
        {
            Enabled = true,
            IsStatic = true,
            Address = "192.0.2.10",
            SubnetMask = "255.255.255.0"
        };
        var source = TpfSerializer.Save(file);
        var layout = TmacTpfLayout.ReadRecords(source)![0];
        var gatewayCountOffset = layout.Ipv4End - 4;
        source[gatewayCountOffset] = 0;
        source[gatewayCountOffset + 1] = 0;

        var loaded = TpfSerializer.Load(source);
        Assert.AreEqual("192.0.2.10", loaded.Presets[0].Ipv4!.Address);
        CollectionAssert.AreEqual(source, TpfSerializer.Save(loaded));

        loaded.Presets[0].Ipv4!.Address = "192.0.2.11";
        Assert.IsTrue(TpfSerializer.WouldDiscardSourceData(loaded));
    }

    [TestMethod]
    public void Preview_NativeMultiEntryAndAdditionalFieldsPreserveTheStoredBytes()
    {
        var header = CreateNativeFile(("Profile A", 0));
        var layout = TmacTpfLayout.ReadRecords(header)![0];
        using var tail = new MemoryStream();
        using var writer = new BinaryWriter(tail);
        writer.Write((byte)1);
        writer.Write((byte)0);
        writer.Write((short)2);
        WriteText("192.0.2.10");
        WriteText("255.255.255.0");
        WriteText("192.0.2.11");
        WriteText("255.255.255.0");
        writer.Write((short)1);
        WriteText("192.0.2.1");
        writer.Write(9);
        writer.Write((short)1);
        WriteText("192.0.2.53");

        writer.Write((byte)1);
        writer.Write((byte)0);
        writer.Write((short)2);
        writer.Write(System.Net.IPAddress.Parse("2001:db8::10").GetAddressBytes());
        writer.Write(64);
        writer.Write(System.Net.IPAddress.Parse("2001:db8::11").GetAddressBytes());
        writer.Write(96);
        writer.Write((short)1);
        writer.Write(System.Net.IPAddress.Parse("2001:db8::1").GetAddressBytes());
        writer.Write(7);
        writer.Write((short)1);
        WriteText("2001:db8::53");
        writer.Write((byte)1);
        writer.Write((byte)1);
        WriteText("proxy.example");
        writer.Write(8080);

        var bytes = header.Take(layout.Ipv4Start).Concat(tail.ToArray()).ToArray();
        var file = TpfSerializer.Load(bytes);
        var properties = TpfPresetFormatter.ToProperties(file.Presets.Single()).ToLookup(pair => pair.Key, pair => pair.Value);
        Assert.AreEqual("Manual", properties["IPv4 (stored)"].Single());
        CollectionAssert.AreEqual(new[] { "192.0.2.10 (255.255.255.0)", "192.0.2.11 (255.255.255.0)" },
            properties["IPv4 address"].ToArray());
        Assert.AreEqual("192.0.2.1 (metric 9)", properties["IPv4 gateway"].Single());
        Assert.AreEqual("192.0.2.53", properties["IPv4 DNS server"].Single());
        Assert.AreEqual("Manual", properties["IPv6 (stored)"].Single());
        CollectionAssert.AreEqual(new[] { "2001:db8::10/64", "2001:db8::11/96" }, properties["IPv6 address"].ToArray());
        Assert.AreEqual("2001:db8::1 (metric 7)", properties["IPv6 gateway"].Single());
        Assert.AreEqual("2001:db8::53", properties["IPv6 DNS server"].Single());
        Assert.AreEqual("Enabled", properties["HTTP proxy (stored)"].Single());
        Assert.AreEqual("proxy.example", properties["Proxy server"].Single());
        Assert.AreEqual("8080", properties["Proxy port"].Single());
        CollectionAssert.AreEqual(bytes, TpfSerializer.Save(file));

        void WriteText(string value)
        {
            var encoded = System.Text.Encoding.Unicode.GetBytes(value);
            writer.Write(encoded.Length);
            writer.Write(encoded);
        }
    }

    [TestMethod]
    public void NamedCliPreset_ReadsNativeNetworkGroupsWithoutWritingThePreset()
    {
        var native = TpfSerializer.Load(CreateNativeFile(("Office", 0), ("Home", 0)));
        var preset = native.Presets[0];
        preset.EditedNativeIpv4 = new TpfNativeIpv4Settings
        {
            Included = true,
            Addresses = new[] { ("192.0.2.10", "255.255.255.0"), ("192.0.2.11", "255.255.255.0") },
            Dns = new[] { "192.0.2.53", "192.0.2.54" },
        };
        preset.EditedIpv6 = new TpfIpv6Settings
        {
            Included = true,
            Addresses = new[] { new TpfIpv6Entry(System.Net.IPAddress.Parse("2001:db8::10"), 64) },
        };
        preset.EditedProxy = new TpfProxySettings
        {
            Included = true,
            Enabled = true,
            Server = "192.0.2.80",
            Port = 8080,
        };
        var bytes = TpfSerializer.Save(native);
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, bytes);
            var config = NetworkPresetSettings.Read(path, "office");
            Assert.AreEqual(2, config.Ipv4!.Addresses!.Length);
            CollectionAssert.AreEqual(new[] { "192.0.2.53", "192.0.2.54" }, config.Ipv4.Dns);
            Assert.AreEqual(64, config.Ipv6!.Addresses![0].Value);
            Assert.AreEqual(8080, config.Proxy!.Port);
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(path));
            Assert.ThrowsException<InvalidDataException>(() => NetworkPresetSettings.Read(path, "missing"));
            Assert.IsTrue(NetworkPresetSettings.Read(path, "Home").RestoreOriginalMac);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void NamedCliPresetAcceptsTheFactoryOriginalMacPreset()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, TpfSerializer.Save(TpfDefaults.CreateDefaultFile()));
            var original = NetworkPresetSettings.Read(path, "Original MAC Address");
            Assert.IsTrue(original.RestoreOriginalMac);
            Assert.IsNull(original.Ipv4);
            Assert.IsNull(original.Ipv6);
            Assert.IsNull(original.Proxy);
            Assert.IsFalse(NetworkPresetSettings.Read(path, "Sample Network").RestoreOriginalMac);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void NamedCliPresetCarriesEachExplicitMacSelection()
    {
        var path = Path.GetTempFileName();
        try
        {
            var file = TpfSerializer.CreateNativeFile(new[]
            {
                new TpfPreset { Name = "Lab custom MAC", MacMode = TpfMacMode.Custom, CustomMac = "02-1A-2B-3C-4D-5E" },
                new TpfPreset { Name = "Lab random MAC", MacMode = TpfMacMode.Random },
                new TpfPreset { Name = "Lab random 02 MAC", MacMode = TpfMacMode.RandomWith02 },
            });
            File.WriteAllBytes(path, TpfSerializer.Save(file));

            var custom = NetworkPresetSettings.Read(path, "Lab custom MAC");
            Assert.AreEqual(TpfMacMode.Custom, custom.MacMode);
            Assert.IsFalse(custom.RestoreOriginalMac);
            Assert.IsNull(custom.Ipv4);
            Assert.AreEqual("021A2B3C4D5E", custom.CreateMacTarget(() => throw new AssertFailedException("No vendor needed."))!.ToString());

            var random = NetworkPresetSettings.Read(path, "Lab random MAC");
            Assert.AreEqual("3021", random.CreateMacTarget(() => "30215B")!.ToString().Substring(0, 4));

            var random02 = NetworkPresetSettings.Read(path, "Lab random 02 MAC");
            // TMAC stores the 02 selection with exactly 0x02 as the first octet; the override is not retried later.
            Assert.AreEqual("02215B", random02.CreateMacTarget(() => "30215B")!.ToString().Substring(0, 6));

            File.WriteAllBytes(path, TpfSerializer.Save(TpfDefaults.CreateDefaultFile()));
            var factoryRandom = NetworkPresetSettings.Read(path, "Random MAC Address");
            Assert.AreEqual(TpfMacMode.Random, factoryRandom.MacMode);
            // The window applies MAC selections itself; its network-only path still rejects a MAC-only preset.
            Assert.ThrowsException<InvalidDataException>(() => NetworkPresetSettings.FromPreset(file.Presets[0]));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void NamedCliPreset_RejectsAnAmbiguousName()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, CreateNativeFile(("Office", 0), ("office", 0)));
            var error = Assert.ThrowsException<InvalidDataException>(() => NetworkPresetSettings.Read(path, "Office"));
            StringAssert.Contains(error.Message, "More than one preset");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void CreateNativeFile_RoundTripsAProfileWithMacOmittedAndAllNetworkGroups()
    {
        var draft = new TpfPreset
        {
            Name = "Office network",
            MacMode = TpfMacMode.Excluded,
            EditedNativeIpv4 = new TpfNativeIpv4Settings
            {
                Included = true,
                Addresses = new[] { ("192.0.2.5", "255.255.255.0"), ("192.0.2.6", "255.255.255.0") },
            },
            EditedIpv6 = new TpfIpv6Settings { Included = true, UseDhcp = true },
            EditedProxy = new TpfProxySettings { Included = true, Enabled = true, Server = "192.0.2.80", Port = 8080 },
        };

        var staged = NetworkPresetSettings.FromPreset(draft);
        Assert.AreEqual(2, staged.Ipv4!.Addresses!.Length);
        Assert.IsTrue(staged.Ipv6!.UseDhcp);
        Assert.AreEqual(8080, staged.Proxy!.Port);

        var file = TpfSerializer.CreateNativeFile(new[] { draft });
        var bytes = TpfSerializer.Save(file);
        var reopened = TpfSerializer.Load(bytes);
        Assert.IsTrue(reopened.SourceNativeRecordsCaptured);
        var preset = reopened.Presets.Single();
        Assert.AreEqual(TpfMacMode.Excluded, preset.MacMode);
        Assert.IsFalse(TpfPresetFormatter.ToProperties(preset).Any(pair => pair.Key == "MAC Address"));
        Assert.AreEqual(2, TmacTpfLayout.ReadIpv4(preset.NativeRecord!).Addresses!.Length);
        Assert.IsTrue(TmacTpfLayout.ReadIpv6(preset.NativeRecord!).UseDhcp);
        Assert.AreEqual(8080, TmacTpfLayout.ReadProxy(preset.NativeRecord!).Port);
        CollectionAssert.AreEqual(bytes, TpfSerializer.Save(reopened));
    }

    [TestMethod]
    public void Save_OmittingMacInANativeProfilePreservesItsNetworkBytes()
    {
        var bytes = CreateNativeFile(("Office", 8080), ("Home", 3128));
        var file = TpfSerializer.Load(bytes);
        var preset = file.Presets[0];
        Assert.AreEqual(TpfMacMode.Original, preset.MacMode);
        var modeOffset = preset.NativeRecord!.Layout.SettingsStart;
        preset.MacMode = TpfMacMode.Excluded;

        Assert.IsFalse(TpfSerializer.WouldDiscardSourceData(file));
        var actual = TpfSerializer.Save(file);
        bytes[modeOffset] = 0;
        CollectionAssert.AreEqual(bytes, actual);
        Assert.AreEqual(TpfMacMode.Excluded, TpfSerializer.Load(actual).Presets[0].MacMode);
    }

    private static byte[] CreateNativeFile(params (string Name, int StoredPort)[] records)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write((byte)1);
        writer.Write((short)records.Length);
        foreach (var record in records)
        {
            writer.Write((byte)1);
            var nameBytes = System.Text.Encoding.Unicode.GetBytes(record.Name);
            writer.Write(nameBytes.Length);
            writer.Write(nameBytes);
            writer.Write((byte)2);
            writer.Write(0);
            for (var family = 0; family < 2; family++)
            {
                writer.Write((ushort)0);
                writer.Write((short)-1);
                writer.Write((short)-1);
                writer.Write((short)-1);
            }

            writer.Write((ushort)0);
            writer.Write(0);
            writer.Write(record.StoredPort);
        }

        return buffer.ToArray();
    }

    [TestMethod]
    public void CreateDefaultFile_ContainsFourExpectedPresets()
    {
        var file = TpfDefaults.CreateDefaultFile();

        Assert.AreEqual(4, file.Presets.Count);
        Assert.AreEqual("Random MAC Address", file.Presets[0].Name);
        Assert.AreEqual(TpfMacMode.Random, file.Presets[0].MacMode);
        Assert.AreEqual("Original MAC Address", file.Presets[1].Name);
        Assert.AreEqual(TpfMacMode.Original, file.Presets[1].MacMode);
        Assert.AreEqual("Sample Network", file.Presets[2].Name);
        Assert.AreEqual(TpfMacMode.Excluded, file.Presets[2].MacMode);
        Assert.AreEqual("Automatic IPv4", file.Presets[3].Name);
        Assert.IsTrue(NetworkPresetSettings.FromPreset(file.Presets[3]).Ipv4!.UseDhcp);
        Assert.AreEqual((byte)0, file.SelectedPresetIndex);
    }

    [TestMethod]
    public void CreateDefaultFile_MatchesOpenMacInstallerSeed()
    {
        var payload = TpfSerializer.Save(TpfDefaults.CreateDefaultFile());

        Assert.AreEqual(391, payload.Length);
        using var sha256 = System.Security.Cryptography.SHA256.Create();
        Assert.AreEqual("E6DE4F3EF59D86E446C13435CA7D95E628983A1B4936F82772EA0D3D3EF8D66F",
            BitConverter.ToString(sha256.ComputeHash(payload)).Replace("-", string.Empty));
    }

    [TestMethod]
    public void CreateDefaultFile_SampleNetworkContainsStaticIpv4Settings()
    {
        var sample = TpfDefaults.CreateDefaultFile().Presets[2];

        Assert.IsNotNull(sample.Ipv4);
        Assert.IsTrue(sample.Ipv4!.Enabled);
        Assert.IsTrue(sample.Ipv4.IsStatic);
        Assert.AreEqual("192.168.1.2", sample.Ipv4.Address);
        Assert.AreEqual("255.255.255.0", sample.Ipv4.SubnetMask);
        Assert.IsTrue(sample.Ipv4.GatewayEnabled);
        Assert.AreEqual("192.168.1.1", sample.Ipv4.DefaultGateway);
        Assert.AreEqual(0, sample.Ipv4.GatewayMetric);
        Assert.IsTrue(sample.Ipv4.DnsEnabled);
        Assert.AreEqual("192.168.1.1", sample.Ipv4.PrimaryDnsServer);
    }

    [TestMethod]
    public void Load_RejectsOversizedPayload()
    {
        var oversized = new byte[(1024 * 1024) + 1];
        oversized[0] = 1;
        oversized[1] = 0;
        oversized[2] = 0;
        oversized[3] = 0;

        Assert.ThrowsException<InvalidDataException>(() => TpfSerializer.Load(oversized));
    }

    [TestMethod]
    public void Load_RejectsPresetWithInvalidCustomMacPayload()
    {
        var file = new TpfFile();
        file.Presets.Add(new TpfPreset
        {
            Name = "Unsafe",
            MacMode = TpfMacMode.Custom,
            CustomMac = "00-11-22-33-44-55 && calc.exe"
        });

        var payload = TpfSerializer.Save(file);
        var loaded = TpfSerializer.Load(payload);

        Assert.AreEqual(0, loaded.Presets.Count);
        Assert.AreEqual(1, loaded.ParseWarnings.Count);
        Assert.IsTrue(TpfSerializer.WouldDiscardSourceData(loaded));
        Assert.AreEqual(4, TpfSerializer.Save(loaded).Length);
    }

    private static int FindUtf16Sequence(byte[] data, byte[] sequence)
    {
        for (var i = 0; i <= data.Length - sequence.Length; i++)
        {
            var found = true;
            for (var j = 0; j < sequence.Length; j++)
            {
                if (data[i + j] != sequence[j])
                {
                    found = false;
                    break;
                }
            }

            if (found)
            {
                return i;
            }
        }

        return -1;
    }
}
