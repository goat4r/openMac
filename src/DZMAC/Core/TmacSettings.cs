using System;
using System.IO;
using System.Text;

namespace Dzmac.Core
{
    internal sealed class TmacSettings
    {
        private const int MaximumUrlBytes = 65536;
        private const short DefaultUpdateInterval = 30;
        // Serialized for TMAC file compatibility. OpenMAC checks its configured HTTPS feed.
        private static readonly byte[] NativeDefaultUpdateUrl = Encoding.Unicode.GetBytes("http://go.technitium.com/fwlink/?id=11");
        private double _releaseStamp = 40179.0;
        private double _nextCheck = DateTime.Now.ToOADate();
        private short _updateInterval = DefaultUpdateInterval;
        private byte[] _updateUrl = NativeDefaultUpdateUrl;

        public TmacSettings(bool automaticUpdatesEnabled, bool showTrayIcon, bool animateTrayIcon,
            bool checkFileAssociation, bool showSpeedInKBytes)
        {
            AutomaticUpdatesEnabled = automaticUpdatesEnabled;
            ShowTrayIcon = showTrayIcon;
            AnimateTrayIcon = animateTrayIcon;
            CheckFileAssociation = checkFileAssociation;
            ShowSpeedInKBytes = showSpeedInKBytes;
        }

        public bool AutomaticUpdatesEnabled { get; }
        public bool ShowTrayIcon { get; }
        public bool AnimateTrayIcon { get; }
        public bool CheckFileAssociation { get; }
        public bool ShowSpeedInKBytes { get; }

        public bool IsAutomaticUpdateDue(DateTime localNow)
            => AutomaticUpdatesEnabled && localNow >= DateTime.FromOADate(_nextCheck);

        public TmacSettings WithNextUpdateCheck(DateTime checkedAt)
        {
            var updated = (TmacSettings)MemberwiseClone();
            var days = _updateInterval > 0 ? _updateInterval : DefaultUpdateInterval;
            updated._nextCheck = checkedAt.AddDays(days).ToOADate();
            return updated;
        }

        public TmacSettings WithPreferences(bool automaticUpdatesEnabled, bool showTrayIcon, bool animateTrayIcon,
            bool checkFileAssociation, bool showSpeedInKBytes)
            => new TmacSettings(automaticUpdatesEnabled, showTrayIcon, animateTrayIcon, checkFileAssociation, showSpeedInKBytes)
            {
                _releaseStamp = _releaseStamp,
                _nextCheck = _nextCheck,
                _updateInterval = _updateInterval,
                _updateUrl = _updateUrl,
            };

        public static string LocalPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenMAC", "tmacv6.set");

        public static TmacSettings Load(string path)
        {
            using var file = File.OpenRead(path);
            return Read(file);
        }

        internal static TmacSettings Read(Stream stream)
        {
            using var reader = new BinaryReader(stream, Encoding.Unicode, leaveOpen: true);
            var version = reader.ReadByte();
            if (version != 1 && version != 2)
            {
                throw new InvalidDataException($"TMAC settings version {version} is unsupported.");
            }

            var automaticUpdates = reader.ReadBoolean();
            var showTrayIcon = reader.ReadBoolean();
            var animateTrayIcon = reader.ReadBoolean();
            var checkAssociation = reader.ReadBoolean();
            var speedInKBytes = version == 1 || reader.ReadBoolean();

            if (reader.ReadByte() != 1)
            {
                throw new InvalidDataException("Unsupported TMAC update settings record.");
            }

            var releaseStamp = reader.ReadDouble();
            var nextCheck = reader.ReadDouble();
            CheckDate(releaseStamp);
            CheckDate(nextCheck);
            var updateInterval = reader.ReadInt16();
            var urlLength = reader.ReadInt32();
            if (urlLength < 0 || urlLength > MaximumUrlBytes || (urlLength & 1) != 0 || urlLength != stream.Length - stream.Position)
            {
                throw new InvalidDataException("The TMAC settings file has an invalid updater URL length.");
            }

            return new TmacSettings(automaticUpdates, showTrayIcon, animateTrayIcon, checkAssociation, speedInKBytes)
            {
                _releaseStamp = releaseStamp,
                _nextCheck = nextCheck,
                _updateInterval = updateInterval,
                _updateUrl = reader.ReadBytes(urlLength),
            };
        }

        public void Save(string path)
        {
            var destination = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            var staged = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    Write(stream);
                }

                if (File.Exists(destination))
                {
                    File.Replace(staged, destination, null);
                }
                else
                {
                    File.Move(staged, destination);
                }
            }
            finally
            {
                File.Delete(staged);
            }
        }

        internal void Write(Stream stream)
        {
            using var writer = new BinaryWriter(stream, Encoding.Unicode, leaveOpen: true);
            writer.Write((byte)2);
            writer.Write(AutomaticUpdatesEnabled);
            writer.Write(ShowTrayIcon);
            writer.Write(AnimateTrayIcon);
            writer.Write(CheckFileAssociation);
            writer.Write(ShowSpeedInKBytes);
            writer.Write((byte)1);
            writer.Write(_releaseStamp);
            writer.Write(_nextCheck);
            writer.Write(_updateInterval);
            writer.Write(_updateUrl.Length);
            writer.Write(_updateUrl);
        }

        private static void CheckDate(double value)
        {
            try
            {
                _ = DateTime.FromOADate(value);
            }
            catch (ArgumentException ex)
            {
                throw new InvalidDataException("The TMAC settings file contains an invalid updater timestamp.", ex);
            }
        }
    }
}
