using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Dzmac.Core.Automation;

namespace Dzmac.Core
{
    internal sealed class SavedAddress
    {
        internal SavedAddress(string? name, string? address)
        {
            Name = (name ?? string.Empty).Trim();
            if (Name.Length is < 1 or > SavedAddresses.NameLimit || Name.Any(char.IsControl))
                throw new FormatException("Enter a name with 1 to 40 characters on one line.");
            Address = MacAddress.UnicastText(address)
                ?? throw new FormatException("Enter a complete address for one device, such as 02-11-22-33-44-55.");
        }

        public string Name { get; }
        public string Address { get; }
    }

    internal sealed class SavedAddresses
    {
        internal const int Limit = 50;
        internal const int NameLimit = 40;
        private const int MaximumBytes = 64 * 1024;
        private readonly string _path;
        private bool _damaged;

        internal SavedAddresses(string? path = null)
        {
            _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "OpenMAC", "saved-addresses.json");
        }

        internal IReadOnlyList<SavedAddress> Entries { get; private set; } = Array.Empty<SavedAddress>();

        // Return a warning only on the first read of a damaged file. Keep any valid entries.
        internal bool Load()
        {
            var entries = new List<SavedAddress>();
            var damaged = false;
            try
            {
                var json = AutomationStore.ReadText(_path, MaximumBytes);
                var serializer = new JavaScriptSerializer { RecursionLimit = 5, MaxJsonLength = MaximumBytes };
                if (serializer.DeserializeObject(json) is not object[] items) throw new InvalidDataException();
                foreach (var item in items)
                {
                    if (entries.Count == Limit)
                    {
                        damaged = true;
                        break;
                    }
                    if (item is not IDictionary<string, object> fields || !fields.TryGetValue("Name", out var name)
                        || !fields.TryGetValue("Address", out var address))
                    {
                        damaged = true;
                        continue;
                    }
                    try
                    {
                        var entry = new SavedAddress(name as string, address as string);
                        CheckUnique(entries, entry.Name);
                        entries.Add(entry);
                    }
                    catch (FormatException) { damaged = true; }
                }
            }
            catch (Exception ex) when (ex is FileNotFoundException || ex is DirectoryNotFoundException) { }
            catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is InvalidOperationException
                || ex is FormatException || ex is OverflowException)
            {
                damaged = true;
            }

            Entries = entries;
            var warn = damaged && !_damaged;
            _damaged = damaged;
            return warn;
        }

        internal void Add(string name, string address)
        {
            if (Entries.Count >= Limit) throw new FormatException("Delete a saved address before adding another. You can keep up to 50.");
            var entry = new SavedAddress(name, address);
            CheckUnique(Entries, entry.Name);
            Save(new List<SavedAddress>(Entries) { entry });
        }

        internal void Rename(int index, string name)
        {
            var updated = new List<SavedAddress>(Entries);
            var entry = new SavedAddress(name, updated[index].Address);
            CheckUnique(updated.Where((_, i) => i != index), entry.Name);
            updated[index] = entry;
            Save(updated);
        }

        internal void Delete(int index)
        {
            var updated = new List<SavedAddress>(Entries);
            updated.RemoveAt(index);
            Save(updated);
        }

        private static void CheckUnique(IEnumerable<SavedAddress> entries, string name)
        {
            if (entries.Any(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new FormatException("That name is already in use. Choose another name.");
        }

        private void Save(List<SavedAddress> entries)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            AutomationStore.WriteAtomic(_path, new JavaScriptSerializer().Serialize(entries), _damaged ? _path + ".bak" : null);
            _damaged = false;
            Entries = entries;
        }
    }
}
