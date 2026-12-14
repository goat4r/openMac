using System;
using System.IO;

namespace Dzmac.Core.Presets
{
    /// <summary>
    ///     How OpenMAC reads preset files. Unlike TMAC 6.0.7 it reads TMAC 4.5's legacy presets, refuses damaged
    ///     files with a readable message and saves presets that hold IPv6 gateways.
    /// </summary>
    internal static class TmacPresetRules
    {
        /// <summary>Import / Open: native TPF files, legacy TMAC 4.5 files (.tpf or .cpf) and .cpf network presets.</summary>
        public static TpfFile LoadForImport(string path)
        {
            try
            {
                return LegacyCpfImporter.LoadForImport(path, out _);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is EndOfStreamException || ex is NotSupportedException)
            {
                throw new AppException($"{Path.GetFileName(path)} is not a preset file OpenMAC can read. {ex.Message}", ex);
            }
        }

        public static TpfFile LoadNativeTpf(byte[] bytes)
        {
            try
            {
                return TpfSerializer.Load(bytes);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is EndOfStreamException)
            {
                throw new AppException("The preset file is damaged or is not a TPF preset file. " + ex.Message, ex);
            }
        }

        /// <summary>OpenMAC saves every preset it can hold, so there is nothing to refuse.</summary>
        public static void ThrowIfTmacCannotSave(TpfFile file)
        {
        }
    }
}
