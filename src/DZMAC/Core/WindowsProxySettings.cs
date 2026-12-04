using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Dzmac.Core
{
    internal static class WindowsProxySettings
    {
        private const uint PerConnectionOption = 75;
        private const uint ProxySettingsChanged = 95;
        private const uint ConnectionFlags = 1;
        private const uint ConnectionProxyServer = 2;
        private const uint ConnectionUiFlags = 10;

        private const uint Direct = 1;
        private const uint ManualProxy = 2;
        private const uint AutomaticScript = 4;
        private const uint AutoDetect = 8;

        internal readonly struct Snapshot
        {
            public Snapshot(uint flags, string server)
            {
                Flags = flags;
                Server = server;
            }

            public uint Flags { get; }
            public string Server { get; }
            public bool Enabled => (Flags & ManualProxy) != 0;
            public bool HasAutomaticScript => (Flags & AutomaticScript) != 0;
            public bool UsesAutoDetection => (Flags & AutoDetect) != 0;
        }

        public static Snapshot Read()
        {
            var optionSize = Marshal.SizeOf<ConnectionOption>();
            var options = Marshal.AllocHGlobal(2 * optionSize);
            var proxyOption = IntPtr.Add(options, optionSize);
            var server = IntPtr.Zero;
            try
            {
                Marshal.StructureToPtr(new ConnectionOption { Option = ConnectionUiFlags }, options, false);
                Marshal.StructureToPtr(new ConnectionOption { Option = ConnectionProxyServer }, proxyOption, false);
                var list = MakeOptionList(options, 2);
                var size = list.Size;
                var success = InternetQueryOption(IntPtr.Zero, PerConnectionOption, ref list, ref size);
                var error = Marshal.GetLastWin32Error();
                server = Marshal.PtrToStructure<ConnectionOption>(proxyOption).Value.Text;
                if (!success)
                {
                    throw new Win32Exception(error);
                }

                var flags = Marshal.PtrToStructure<ConnectionOption>(options).Value.Flags;
                return new Snapshot(flags, Marshal.PtrToStringUni(server) ?? string.Empty);
            }
            finally
            {
                if (server != IntPtr.Zero)
                {
                    GlobalFree(server);
                }
                Marshal.FreeHGlobal(options);
            }
        }

        public static bool IsManaged()
        {
            const string perUserPolicy = @"SOFTWARE\Policies\Microsoft\Windows\CurrentVersion\Internet Settings";
            const string editPolicy = @"SOFTWARE\Policies\Microsoft\Internet Explorer\Control Panel";
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,
                Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
            return IsPolicyValue(machine, perUserPolicy, "ProxySettingsPerUser", 0)
                || IsPolicyValue(machine, editPolicy, "Proxy", 1)
                || IsPolicyValue(Registry.CurrentUser, editPolicy, "Proxy", 1);
        }

        private static bool IsPolicyValue(RegistryKey hive, string path, string name, int expected)
        {
            using var key = hive.OpenSubKey(path);
            return key?.GetValue(name) is int value && value == expected;
        }

        // False means the setting was saved but other WinINet instances could not be notified.
        public static bool Save(Snapshot expected, bool enabled, string server)
        {
            if (IsManaged())
            {
                throw new InvalidOperationException("Windows policy manages the proxy settings.");
            }

            var current = Read();
            if (current.Flags != expected.Flags || current.Server != expected.Server)
            {
                throw new InvalidOperationException("The Windows proxy setting changed. Reopen the editor to see the latest values.");
            }

            var requested = PrepareChange(current, enabled, server);
            if (requested.Flags == current.Flags && requested.Server == current.Server)
            {
                return true;
            }

            var changeServer = requested.Server != current.Server;
            var optionCount = changeServer ? 2 : 1;
            var optionSize = Marshal.SizeOf<ConnectionOption>();
            var options = Marshal.AllocHGlobal(optionCount * optionSize);
            var proxyString = IntPtr.Zero;
            try
            {
                Marshal.StructureToPtr(new ConnectionOption
                {
                    Option = ConnectionFlags,
                    Value = new OptionValue { Flags = requested.Flags },
                }, options, false);
                if (changeServer)
                {
                    proxyString = Marshal.StringToHGlobalUni(requested.Server);
                    Marshal.StructureToPtr(new ConnectionOption
                    {
                        Option = ConnectionProxyServer,
                        Value = new OptionValue { Text = proxyString },
                    }, IntPtr.Add(options, optionSize), false);
                }

                var list = MakeOptionList(options, (uint)optionCount);
                if (!InternetSetConnectionOptions(IntPtr.Zero, PerConnectionOption, ref list, list.Size))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
            }
            finally
            {
                Marshal.FreeHGlobal(proxyString);
                Marshal.FreeHGlobal(options);
            }

            return InternetSetOption(IntPtr.Zero, ProxySettingsChanged, IntPtr.Zero, 0);
        }

        internal static Snapshot PrepareChange(Snapshot current, bool enabled, string server)
        {
            var value = enabled && server != current.Server ? server.Trim() : current.Server;
            if (enabled && (string.IsNullOrWhiteSpace(value) || (value != current.Server && !IsServerEndpoint(value))))
            {
                throw new InvalidDataException("Enter a proxy address and port. Use host:port or [IPv6]:port.");
            }

            if (enabled == current.Enabled)
            {
                return new Snapshot(current.Flags, value);
            }

            var flags = enabled ? current.Flags | ManualProxy : current.Flags & ~ManualProxy;
            return new Snapshot(flags == 0 ? Direct : flags, value);
        }

        internal static string FormatPresetEndpoint(string server, int port)
        {
            var host = server.Trim();
            if (!host.StartsWith("[", StringComparison.Ordinal)
                && IPAddress.TryParse(host, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                host = $"[{ip}]";
            }

            return $"{host}:{port.ToString(CultureInfo.InvariantCulture)}";
        }

        private static bool IsServerEndpoint(string value)
        {
            var colon = value.LastIndexOf(':');
            if (colon < 1 || value.IndexOfAny(new[] { '/', '\\', '?', '#', '@', ';', '=' }) >= 0
                || !int.TryParse(value.Substring(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                || port < 1 || port > 65535)
            {
                return false;
            }

            var host = value.Substring(0, colon);
            if (host.StartsWith("[", StringComparison.Ordinal) && host.EndsWith("]", StringComparison.Ordinal))
            {
                return Uri.CheckHostName(host) == UriHostNameType.IPv6;
            }

            var hostType = Uri.CheckHostName(host);
            return hostType == UriHostNameType.Dns || hostType == UriHostNameType.IPv4;
        }

        private static ConnectionOptionList MakeOptionList(IntPtr options, uint count) =>
            new ConnectionOptionList { Size = (uint)Marshal.SizeOf<ConnectionOptionList>(), Count = count, Options = options };

        [StructLayout(LayoutKind.Sequential)]
        private struct ConnectionOptionList
        {
            public uint Size;
            public IntPtr Connection;
            public uint Count;
            public uint ErrorIndex;
            public IntPtr Options;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ConnectionOption
        {
            public uint Option;
            public OptionValue Value;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct OptionValue
        {
            [FieldOffset(0)] public uint Flags;
            [FieldOffset(0)] public IntPtr Text;
            // FILETIME consists of two DWORDs in the native union, including on 32-bit Windows.
            [FieldOffset(4)] private uint _fileTimeHigh;
        }

        [DllImport("wininet.dll", EntryPoint = "InternetQueryOptionW", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool InternetQueryOption(IntPtr internet, uint option, ref ConnectionOptionList list, ref uint size);

        [DllImport("wininet.dll", EntryPoint = "InternetSetOptionW", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool InternetSetConnectionOptions(IntPtr internet, uint option, ref ConnectionOptionList list, uint size);

        [DllImport("wininet.dll", EntryPoint = "InternetSetOptionW", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool InternetSetOption(IntPtr internet, uint option, IntPtr buffer, uint size);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern IntPtr GlobalFree(IntPtr memory);
    }
}
