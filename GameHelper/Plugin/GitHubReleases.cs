// <copyright file="GitHubReleases.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Net.Http.Headers;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Threading.Tasks;
    using Newtonsoft.Json.Linq;

    /// <summary>Latest release of a repository and the archive asset chosen from it.</summary>
    internal sealed record ReleaseInfo(string Tag, string Title, string AssetName, string AssetUrl, long AssetSize);

    /// <summary>Talks to the public GitHub REST API (no token, no git).</summary>
    internal static class GitHubReleases
    {
        // Accepted archive kinds, in order of preference when a release carries several.
        private static readonly string[] ArchiveExtensions = { ".zip", ".7z", ".rar", ".tar.gz", ".tgz", ".tar" };

        private static readonly Regex RepoUrl = new(
            @"^https?://(?:www\.)?github\.com/(?<owner>[A-Za-z0-9](?:[A-Za-z0-9-]{0,38}))/(?<repo>[A-Za-z0-9._-]+?)(?:\.git)?/?(?:[/?#].*)?$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly HttpClient Http = CreateClient();

        /// <summary>
        ///     Parses a github.com repository URL. Only github.com is accepted.
        /// </summary>
        public static bool TryParseRepoUrl(string? url, out string owner, out string repo, out string normalized)
        {
            owner = repo = normalized = string.Empty;
            if (string.IsNullOrWhiteSpace(url))
            {
                return false;
            }

            var m = RepoUrl.Match(url.Trim());
            if (!m.Success)
            {
                return false;
            }

            owner = m.Groups["owner"].Value;
            repo = m.Groups["repo"].Value;
            if (repo is "." or "..")
            {
                return false;
            }

            normalized = $"https://github.com/{owner}/{repo}";
            return true;
        }

        /// <summary>Returns true if the file name has an archive extension the updater can extract.</summary>
        public static bool IsSupportedArchive(string fileName) =>
            ArchiveExtensions.Any(ext => fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

        /// <summary>Largest release archive the updater downloads.</summary>
        public const long MaxDownloadBytes = 200L * 1024 * 1024;

        /// <summary>
        ///     Fetches the latest (non-draft, non-prerelease) release and picks its archive asset: one whose name
        ///     starts with a <paramref name="preferredNames" /> entry (plugin / repository name) first, then by
        ///     archive type.
        /// </summary>
        public static async Task<ReleaseInfo> GetLatestReleaseAsync(string owner, string repo, CancellationToken ct, params string?[] preferredNames)
        {
            using var response = await Http.GetAsync($"https://api.github.com/repos/{owner}/{repo}/releases/latest", ct)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new InvalidOperationException("No published release in this repository (or the repository does not exist / is private).");
            }

            if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
            {
                throw new InvalidOperationException("GitHub API rate limit reached (60 requests per hour without a token). Try again later.");
            }

            response.EnsureSuccessStatusCode();
            var json = JObject.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            var tag = (string?)json["tag_name"] ?? string.Empty;
            var title = (string?)json["name"] ?? tag;

            var assets = (json["assets"] as JArray)?
                .Select(a => (Name: (string?)a["name"] ?? string.Empty,
                              Url: (string?)a["browser_download_url"] ?? string.Empty,
                              Size: (long?)a["size"] ?? 0))
                .Where(a => a.Url.Length > 0 && IsSupportedArchive(a.Name))
                .ToList() ?? new();

            if (assets.Count == 0)
            {
                throw new InvalidOperationException(
                    $"Release {tag} has no archive asset (.zip, .7z, .rar, .tar.gz, .tgz, .tar).");
            }

            var names = preferredNames.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()).ToArray();
            var best = assets
                .OrderBy(a => names.Any(n => a.Name.StartsWith(n, StringComparison.OrdinalIgnoreCase)) ? 0 : 1)
                .ThenBy(a => Array.FindIndex(ArchiveExtensions, ext => a.Name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
                .First();
            return new ReleaseInfo(tag, title, best.Name, best.Url, best.Size);
        }

        /// <summary>
        ///     Reads plugin.json from the repository root at <paramref name="tag" /> (raw.githubusercontent.com,
        ///     not the rate-limited API). Returns null when the repository has no manifest there.
        /// </summary>
        public static async Task<PluginManifest?> TryGetManifestAsync(string owner, string repo, string tag, CancellationToken ct)
        {
            var url = $"https://raw.githubusercontent.com/{owner}/{repo}/{Uri.EscapeDataString(tag)}/{PluginManifest.FileName}";
            using var response = await Http.GetAsync(url, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return PluginManifest.TryParse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }

        /// <summary>
        ///     Downloads a release asset into <paramref name="filePath" />, refusing anything larger than
        ///     <see cref="MaxDownloadBytes" /> (checked on the declared length and on the bytes actually received).
        /// </summary>
        public static async Task DownloadAsync(string url, string filePath, CancellationToken ct)
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxDownloadBytes)
            {
                throw TooLarge();
            }

            await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var target = File.Create(filePath);
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > MaxDownloadBytes)
                {
                    throw TooLarge();
                }

                await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            }

            static InvalidOperationException TooLarge() =>
                new($"The release archive is larger than {MaxDownloadBytes / (1024 * 1024)} MB; not downloading it.");
        }

        /// <summary>
        ///     Downloads a small text file (catalog, manifest). Returns null when the server answers with an
        ///     error status or the body exceeds <paramref name="maxBytes" />.
        /// </summary>
        public static async Task<string?> GetTextAsync(string url, long maxBytes, CancellationToken ct)
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > maxBytes)
            {
                return null;
            }

            await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[16384];
            int read;
            while ((read = await source.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > maxBytes)
                {
                    return null;
                }

                buffer.Write(chunk, 0, read);
            }

            return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length).TrimStart('\uFEFF');
        }

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            // GitHub requires a User-Agent; keep it generic (no user / machine details).
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GameHelper", PluginCompatibility.GameHelperVersion.ToString()));
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            return client;
        }
    }
}
