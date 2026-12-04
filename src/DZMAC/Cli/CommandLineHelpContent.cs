using System.IO;

namespace Dzmac.Cli
{
    internal static class CommandLineHelpContent
    {
        public static string Text { get; } = ReadHelp();

        private static string ReadHelp()
        {
            using var stream = typeof(CommandLineHelpContent).Assembly.GetManifestResourceStream("OpenMAC.CLIHelp.txt")
                ?? throw new FileNotFoundException("The embedded command line help is missing.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
