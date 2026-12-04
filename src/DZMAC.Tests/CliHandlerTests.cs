using System.Reflection;
using Dzmac.Cli;
using Dzmac.Core.Presets;

namespace Dzmac.Tests
{
    [TestClass]
    public class CliHandlerTests
    {
        private static readonly MethodInfo TryParseMethod = typeof(CliHandler).GetMethod(
            "TryParse",
            BindingFlags.NonPublic | BindingFlags.Static) ?? throw new InvalidOperationException("CliHandler.TryParse not found.");

        [TestMethod]
        public void TryParseShouldAcceptAFileWithoutSelectingAPreset()
        {
            var args = new object?[] { new[] { "-n", "Ethernet", "-f", "office.tpf", "-d6", "2001:db8::53" }, null, null };
            Assert.IsTrue((bool)TryParseMethod.Invoke(null, args)!, (string)args[2]!);
            var options = args[1]!;
            Assert.IsNull(options.GetType().GetProperty("PresetName")!.GetValue(options));
            Assert.IsTrue((bool)options.GetType().GetProperty("HasIpv6")!.GetValue(options)!);
        }

        [TestMethod]
        [DataRow(true, new[] { "-n", "Ethernet 2", "-s" })]
        [DataRow(true, new[] { "-N", "No Such Adapter", "-m", "ZZ:11:22:33:44:55", "-s" })]
        [DataRow(true, new[] { "-n", "Ethernet 2", "-f", "missing.tpf", "-p", "No Such Preset", "-s" })]
        [DataRow(false, new[] { "-pxy", "127.0.0.1:38801", "-s" })]
        [DataRow(false, new[] { "-n", "-m", "02:1A:2B:3C:4D:61" })]
        [DataRow(false, new[] { "-list" })]
        public void NamesConnectionShouldMatchWhenTmacRecordsOriginalAddresses(bool expected, string[] command)
        {
            Assert.AreEqual(expected, CliHandler.NamesConnection(command));
        }

        [TestMethod]
        public void PresetDnsRetriesWhileAJustEnabledConnectionStarts()
        {
            var calls = 0;
            Assert.IsTrue(NetworkPresetSettings.RetryWhileStarting(() => ++calls == 3, attempts: 5, delayMs: 1));
            Assert.AreEqual(3, calls);

            calls = 0;
            Assert.IsFalse(NetworkPresetSettings.RetryWhileStarting(() => { calls++; return false; }, attempts: 4, delayMs: 1));
            Assert.AreEqual(4, calls);
        }

        [TestMethod]
        public void TryParseShouldReadQuotedPresetNameAndFile()
        {
            var args = new object?[] { new[] { "-n", "Ethernet", "-f", "sample file.tpf", "-p", "Office network" }, null, null };
            Assert.IsTrue((bool)TryParseMethod.Invoke(null, args)!, (string)args[2]!);
            var options = args[1]!;
            Assert.AreEqual("sample file.tpf", options.GetType().GetProperty("PresetFile")!.GetValue(options));
            Assert.AreEqual("Office network", options.GetType().GetProperty("PresetName")!.GetValue(options));
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void TryParseShouldAcceptNamedPresetPrecedenceAndRestart(bool presetFirst)
        {
            var preset = new[] { "-f", "office.tpf", "-p", "Office network" };
            var manual = new[] { "-i", "192.0.2.15/255.255.255.0", "-d6", "2001:db8::53", "-pxy", "192.0.2.1:8080" };
            var fields = presetFirst ? preset.Concat(manual) : manual.Concat(preset);
            var command = new[] { "-n", "Ethernet" }.Concat(fields).Concat(new[] { "-re", "-s" }).ToArray();
            var args = new object?[] { command, null, null };

            Assert.IsTrue((bool)TryParseMethod.Invoke(null, args)!, (string)args[2]!);
            var options = args[1]!;
            Assert.AreEqual("Office network", options.GetType().GetProperty("PresetName")!.GetValue(options));
            Assert.IsTrue((bool)options.GetType().GetProperty("ResetAdapter")!.GetValue(options)!);
        }

        [TestMethod]
        public void TryParseShouldLoadOrderedIpv6Settings()
        {
            var args = new object?[]
            {
                new[] { "-n", "Ethernet 2", "-i6", "2001:db8::4/64,2001:db8::5/96",
                    "-g6", "fe80::1/2", "-d6", "2001:db8::53,2001:db8::54", "-rn6" },
                null, null
            };

            Assert.IsTrue((bool)TryParseMethod.Invoke(null, args)!, (string)args[2]!);
            var options = args[1]!;
            var ipv6 = (TpfIpv6Settings)options.GetType().GetProperty("Ipv6")!.GetValue(options)!;
            Assert.IsTrue(ipv6.Included);
            Assert.AreEqual(96, ipv6.Addresses![1].Value);
            Assert.AreEqual("fe80::1", ipv6.Gateways![0].Address.ToString());
            CollectionAssert.AreEqual(new[] { "2001:db8::53", "2001:db8::54" }, ipv6.Dns);
            Assert.IsTrue((bool)options.GetType().GetProperty("RenewDhcpV6")!.GetValue(options)!);
        }

        [TestMethod]
        [DataRow("-i6", "2001:db8::4/129")]
        [DataRow("-g6", "fe80::1/65536")]
        [DataRow("-d6", "192.0.2.1")]
        [DataRow("-d6", "2001:db8::53,")]
        [DataRow("-pxy", "192.0.2.1:0")]
        [DataRow("-pxy", "192.0.2.1:65536")]
        [DataRow("-pxy", "host.example:8080")]
        public void TryParseShouldRejectInvalidNetworkValues(string option, string value)
        {
            var args = new object?[] { new[] { option, value }, null, null };
            Assert.IsFalse((bool)TryParseMethod.Invoke(null, args)!);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void TryParseShouldNormalizeProxyEndpoint(bool includeAdapter)
        {
            var command = includeAdapter
                ? new[] { "-n", "Ethernet", "-pxy", "192.0.2.1:08080" }
                : new[] { "-pxy", "192.0.2.1:08080", "-s" };
            var args = new object?[] { command, null, null };
            Assert.IsTrue((bool)TryParseMethod.Invoke(null, args)!, (string)args[2]!);
            Assert.AreEqual("192.0.2.1:8080", args[1]!.GetType().GetProperty("ProxyEndpoint")!.GetValue(args[1]));
        }

        [TestMethod]
        public void TryParseShouldDisableManualProxyWithoutAnEndpoint()
        {
            var args = new object?[] { new[] { "-pxy", "-s" }, null, null };
            Assert.IsTrue((bool)TryParseMethod.Invoke(null, args)!, (string)args[2]!);
            var options = args[1]!;
            Assert.AreEqual(string.Empty, options.GetType().GetProperty("ProxyEndpoint")!.GetValue(options));
            Assert.IsNull(options.GetType().GetProperty("ConnectionName")!.GetValue(options));
        }

        [TestMethod]
        public void TryParseShouldRejectDhcpWithStaticIpv6Entries()
        {
            var args = new object?[] { new[] { "-h6", "-i6", "2001:db8::4/64" }, null, null };
            Assert.IsFalse((bool)TryParseMethod.Invoke(null, args)!);
        }

        [TestMethod]
        public void TryParseShouldAcceptBothAddressFamiliesAndProxy()
        {
            var args = new object?[]
            {
                new[] { "-n", "Ethernet", "-d", "192.0.2.53", "-d6", "2001:db8::53", "-pxy", "192.0.2.1:8080" },
                null, null
            };
            Assert.IsTrue((bool)TryParseMethod.Invoke(null, args)!, (string)args[2]!);
            var options = args[1]!;
            Assert.IsTrue((bool)options.GetType().GetProperty("HasIpv4")!.GetValue(options)!);
            Assert.IsTrue((bool)options.GetType().GetProperty("HasIpv6")!.GetValue(options)!);
            Assert.AreEqual("192.0.2.1:8080", options.GetType().GetProperty("ProxyEndpoint")!.GetValue(options));
        }

        [TestMethod]
        [DataRow("-d", "192.0.2.53")]
        [DataRow("-d6", "2001:db8::53")]
        [DataRow("-p", "Office network")]
        public void TryParseShouldRequireAConnectionWhenProxyHasAdapterOptions(string option, string value)
        {
            var args = new object?[] { new[] { "-pxy", "192.0.2.1:8080", option, value }, null, null };
            Assert.IsFalse((bool)TryParseMethod.Invoke(null, args)!);
        }

        [TestMethod]
        public void TryParseShouldRejectMixedIpv6AndAdapterStateOperations()
        {
            var args = new object?[] { new[] { "-rn6", "-re" }, null, null };
            Assert.IsFalse((bool)TryParseMethod.Invoke(null, args)!);
        }

        [TestMethod]
        public void TryParseShouldRejectMissingConnectionNameValueWhenNextTokenIsAnotherOption()
        {
            var args = new object?[] { new[] { "-n", "-m" }, null, null };

            var parsed = (bool)TryParseMethod.Invoke(null, args)!;

            Assert.IsFalse(parsed);
            Assert.AreEqual("Missing value for option '-n'.", (string)args[2]!);
        }

        [TestMethod]
        public void TryParseShouldRejectMissingIpv4ValueWhenNextTokenIsAnotherOption()
        {
            var args = new object?[] { new string?[] { "-i", "-g", "10.0.0.1/1" }, null, null };

            var parsed = (bool)TryParseMethod.Invoke(null, args)!;

            Assert.IsFalse(parsed);
            Assert.AreEqual("Missing value for option '-i'.", (string)args[2]!);
        }
    }
}
