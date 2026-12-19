// <copyright file="GitHubReleases.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Net.Http;
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.Json;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Threading.Tasks;

    internal sealed record PluginRelease(PluginManifest Manifest, string DownloadUrl, long Size, string Digest);

    /// <summary>Anonymous GitHub requests for repositories explicitly entered by the user.</summary>
    internal static class GitHubReleases
    {
        internal const long MaxZipBytes = 100L * 1024 * 1024;

        private static readonly HttpClient Http = new()
        {
            DefaultRequestHeaders = { { "User-Agent", "GameHelper/" + PluginManifest.Host.ToString(3) } },
        };

        internal static string Normalize(string? url)
        {
            var match = Regex.Match(url?.Trim() ?? "",
                @"\Ahttps://github\.com/([a-z0-9][a-z0-9-]{0,38}/[a-z0-9_.-]{1,100}?)(?:\.git)?/?\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var repo = match.Groups[1].Value;
            if (!match.Success || repo.Split('/')[1] is "." or "..")
            {
                throw new InvalidDataException("Expected https://github.com/owner/repository.");
            }

            return "https://github.com/" + repo;
        }

        internal static async Task<PluginRelease> CheckAsync(string repository, string? expectedName)
        {
            var url = Normalize(repository);
            var repo = url["https://github.com/".Length..];
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var token = timeout.Token;
            var json = await GetTextAsync($"https://api.github.com/repos/{repo}/releases/latest", 1024 * 1024, token);
            using var document = JsonDocument.Parse(json);
            var release = document.RootElement;
            var tag = release.GetProperty("tag_name").GetString()!;
            var version = PluginManifest.ParseVersion(tag.StartsWith('v') ? tag[1..] : tag);
            // Generated releases attach the manifest. Older releases keep it in the tagged tree.
            var files = release.GetProperty("assets").EnumerateArray().ToArray();
            var attached = files.Any(a => a.GetProperty("name").GetString() == PluginManifest.FileName);
            var manifestUrl = attached
                ? $"{url}/releases/download/{tag}/{PluginManifest.FileName}"
                : $"https://raw.githubusercontent.com/{repo}/refs/tags/{tag}/{PluginManifest.FileName}";
            var manifest = PluginManifest.Parse(await GetTextAsync(manifestUrl, PluginManifest.MaxBytes, token));
            if (!url.Equals(manifest.Repository, StringComparison.OrdinalIgnoreCase) ||
                (expectedName != null && !expectedName.Equals(manifest.Name, StringComparison.OrdinalIgnoreCase)) ||
                version.ToString() != manifest.Version)
            {
                throw new InvalidDataException("Release tag, plugin name or repository does not match plugin.json.");
            }

            manifest.CheckCompatibility();
            var assets = files
                .Where(a => a.GetProperty("name").GetString()!.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (assets.Length != 1)
            {
                throw new InvalidDataException("Expected one release ZIP.");
            }

            var asset = assets[0];
            var size = asset.GetProperty("size").GetInt64();
            var digest = asset.GetProperty("digest").GetString();
            if (size is <= 0 or > MaxZipBytes || digest == null ||
                !Regex.IsMatch(digest, @"\Asha256:[0-9a-f]{64}\z"))
            {
                throw new InvalidDataException("Invalid package size or missing GitHub SHA-256 digest.");
            }

            var name = Uri.EscapeDataString(asset.GetProperty("name").GetString()!);
            return new PluginRelease(manifest, $"{url}/releases/download/{tag}/{name}", size, digest[7..]);
        }

        internal static async Task<string> StageAsync(PluginRelease release)
        {
            var staging = PluginPackage.NewStagingDirectory();
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
                using var zip = new FileStream(staging + ".zip", FileMode.CreateNew,
                    FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
                await DownloadAsync(release.DownloadUrl, zip, release.Size, timeout.Token);
                zip.Position = 0;
                var hash = await SHA256.HashDataAsync(zip, timeout.Token);
                if (zip.Length != release.Size || !Convert.ToHexStringLower(hash).Equals(release.Digest, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("Release archive failed SHA-256 verification.");
                }

                zip.Position = 0;
                PluginPackage.Extract(zip, staging, release.Manifest);
                return staging;
            }
            catch
            {
                PluginPackage.Clean(staging);
                throw;
            }
        }

        private static async Task<string> GetTextAsync(string url, int limit, CancellationToken token)
        {
            using var buffer = new MemoryStream();
            await DownloadAsync(url, buffer, limit, token);
            return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
        }

        private static async Task DownloadAsync(string url, Stream target, long limit, CancellationToken token)
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(token);
            var buffer = new byte[81920];
            int read;
            while ((read = await source.ReadAsync(buffer, token)) > 0)
            {
                if (target.Position + read > limit)
                {
                    throw new InvalidDataException("GitHub response exceeds the size limit.");
                }

                await target.WriteAsync(buffer.AsMemory(0, read), token);
            }
        }
    }
}
