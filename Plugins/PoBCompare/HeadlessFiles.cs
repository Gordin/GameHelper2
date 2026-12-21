// <copyright file="HeadlessFiles.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Net.Http;
    using System.Security.Cryptography;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>Release helpers are executable code. Trust reviewed content, never a downloaded manifest.</summary>
    internal static class HeadlessFiles
    {
        private const string Upstream = "https://raw.githubusercontent.com/PathOfBuildingCommunity/PathOfBuilding-PoE2/";
        // Exact upstream bytes, reviewed against v0.27.0 (also unchanged since v0.24.0).
        private static readonly (string Path, string Hash)[] Files =
        [
            ("src/HeadlessWrapper.lua", "c23402983ee99e683108f3da7182a67837fd76bf3594ae5cb91906ce691e16ad"),
            ("src/_SimpleGraphic.def.lua", "2466cf30b4ebd7633a499374aacba812dc8093c679c6158e47fa8e023e5957fe"),
            ("LICENSE.md", "b61f62cf2b8e301ef2a4a3c5f7de9460fea53327edf9f260b7c746502fc6bf97"),
        ];

        private static bool Verified(byte[] bytes, string hash) =>
            Convert.ToHexStringLower(SHA256.HashData(bytes)) == hash;

        private static HttpClient Client() => new()
        {
            Timeout = TimeSpan.FromSeconds(10),
            MaxResponseContentBufferSize = 512 * 1024,
        };

        // A failed download never displaces a good file. Each replacement is verified
        // independently because all accepted releases share the same exact content.
        public static async Task EnsureAsync(string cache, string version, CancellationToken token)
        {
            Directory.CreateDirectory(cache);
            using var client = Client();
            foreach (var (path, hash) in Files)
            {
                var target = Path.Combine(cache, Path.GetFileName(path));
                if (File.Exists(target) && Verified(await File.ReadAllBytesAsync(target, token), hash)) continue;
                var bytes = await client.GetByteArrayAsync(Upstream + "v" + version + "/" + path, token);
                if (!Verified(bytes, hash)) throw new InvalidDataException($"PoB {version} / {path} (SHA-256)");
                await ReplaceAsync(target, bytes, token);
            }
        }

        private sealed record Check(string Version, DateTime CheckedUtc, bool Changed);

        // Only compare upstream development files. Never install or execute them.
        public static async Task<bool> CheckAsync(string cache, string version, CancellationToken token)
        {
            var manifest = Path.Combine(cache, "manifest.json");
            if (File.Exists(manifest))
            {
                try
                {
                    var last = JsonSerializer.Deserialize<Check>(await File.ReadAllBytesAsync(manifest, token));
                    if (last?.Version == version && last.CheckedUtc <= DateTime.UtcNow &&
                        last.CheckedUtc > DateTime.UtcNow.AddDays(-1)) return last.Changed;
                }
                catch (JsonException) { }
            }

            using var client = Client();
            var changed = false;
            foreach (var (path, hash) in Files.Take(2))
                changed |= !Verified(await client.GetByteArrayAsync(Upstream + "master/" + path, token), hash);
            await ReplaceAsync(manifest, JsonSerializer.SerializeToUtf8Bytes(new Check(version, DateTime.UtcNow, changed)), token);
            return changed;
        }

        private static async Task ReplaceAsync(string target, byte[] bytes, CancellationToken token)
        {
            var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(temp, bytes, token);
                File.Move(temp, target, true);
            }
            finally
            {
                File.Delete(temp);
            }
        }

        public static byte[] ReadScript(string cache, int index)
        {
            var (path, hash) = Files[index];
            var bytes = File.ReadAllBytes(Path.Combine(cache, Path.GetFileName(path)));
            if (!Verified(bytes, hash)) throw new InvalidDataException(path + " (SHA-256)");
            return bytes;
        }
    }
}
