using System;
using System.Configuration;
using System.Text.RegularExpressions;

namespace Dzmac.Core
{
    /// <summary>
    ///     OpenMAC's public project destinations, all derived from one GitHub repository ("owner/name").
    ///     Build-Setup.ps1 -GitHubRepository writes the value to OpenMAC.exe.config.
    /// </summary>
    internal static class OpenMacProject
    {
        internal const string RepositoryKey = "OpenMAC.GitHubRepository";
        internal const string DefaultRepository = "goat4r/openMac";
        private static readonly Regex RepositoryPattern = new Regex(
            @"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})/[A-Za-z0-9._-]{1,100}$", RegexOptions.CultureInvariant);

        internal static bool IsValidRepository(string? repository) =>
            repository != null && RepositoryPattern.IsMatch(repository) && !repository.EndsWith("/.", StringComparison.Ordinal)
            && !repository.EndsWith("/..", StringComparison.Ordinal);

        /// <summary>The configured repository, or the default when the setting is missing or malformed.</summary>
        internal static string Repository
        {
            get
            {
                var configured = ConfigurationManager.AppSettings[RepositoryKey]?.Trim();
                return IsValidRepository(configured) ? configured! : DefaultRepository;
            }
        }

        internal static Uri HomePage(string repository) => new Uri("https://github.com/" + repository);

        internal static Uri ReleasesPage(string repository) => new Uri("https://github.com/" + repository + "/releases");

        internal static Uri IssuesPage(string repository) => new Uri("https://github.com/" + repository + "/issues");

        internal static Uri LatestReleaseApi(string repository) =>
            new Uri("https://api.github.com/repos/" + repository + "/releases/latest");
    }
}
