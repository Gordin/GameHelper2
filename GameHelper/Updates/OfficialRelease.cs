// <copyright file="OfficialRelease.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Updates
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Net.Http;
    using System.Security.Cryptography;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;

    internal sealed class ReleaseSignatureException : Exception { }

    /// <summary>Trust only stable assets and digests published by the official repository.</summary>
    internal sealed record OfficialRelease(Version Version, long Size, string Digest)
    {
#if LOCAL_UPDATE_TEST
        private const string Api = LocalTestServer.Url;
        private const string Assets = LocalTestServer.Url;
#else
        private const string Api = "https://api.github.com";
        private const string Assets = "https://github.com";
#endif
        private const string Repository = "Gordin/GameHelper2";
        private const long MaxSize = 256 * 1024 * 1024;
        // Never follow a repository rename/transfer when obtaining the trusted digest.
        private static readonly HttpClient Metadata = new(new HttpClientHandler { AllowAutoRedirect = false })
        {
            MaxResponseContentBufferSize = 2 * 1024 * 1024,
        };
        private static readonly HttpClient Client = new();
        internal static readonly Version Current = Version.Parse(typeof(OfficialRelease).Assembly.GetName().Version!.ToString(3));
        internal static readonly string Pending = Path.Combine(Environment.CurrentDirectory, "Updates");
        internal string Name => $"GameHelper2_v{Version}.zip";

        static OfficialRelease()
        {
            Client.DefaultRequestHeaders.UserAgent.ParseAdd($"GameHelper2/{Current}");
            Metadata.DefaultRequestHeaders.UserAgent.ParseAdd($"GameHelper2/{Current}");
        }

        internal static Version ParseName(string name)
        {
            if (name.Length > 17 && Version.TryParse(name[13..^4], out var version)
                && version.Build >= 0 && version.Revision < 0 && name == $"GameHelper2_v{version}.zip"
                && version > Current)
            {
                return version;
            }

            throw new InvalidDataException();
        }

        internal static async Task<OfficialRelease> Fetch(Version? requested = null)
        {
            var endpoint = requested == null ? "latest" : $"tags/v{requested}";
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            using var response = await Metadata.GetAsync($"{Api}/repos/{Repository}/releases/{endpoint}", timeout.Token);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound && requested != null)
            {
                throw new InvalidDataException();
            }

            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
            var root = json.RootElement;
            var tag = root.GetProperty("tag_name").GetString()!;
            if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean()
                || !Version.TryParse(tag[1..], out var version) || tag != $"v{version}"
                || version.Build < 0 || version.Revision >= 0 || (requested != null && version != requested))
            {
                throw new InvalidDataException();
            }

            var assets = root.GetProperty("assets").EnumerateArray()
                .Where(a => a.GetProperty("name").GetString() == $"GameHelper2_{tag}.zip").ToArray();
            if (assets.Length != 1 || !assets[0].TryGetProperty("digest", out var hash)
                || hash.GetString() is not { Length: 71 } digest || !digest.StartsWith("sha256:", StringComparison.Ordinal)
                || !digest[7..].All(Uri.IsHexDigit) || assets[0].GetProperty("size").GetInt64() is not (> 0 and <= MaxSize))
            {
                throw new InvalidDataException();
            }

            var release = new OfficialRelease(version, assets[0].GetProperty("size").GetInt64(), digest[7..]);
            // Existing unsigned releases can report "up to date", but cannot be downloaded or installed.
            if (version > Current || requested != null)
            {
                var prefix = $"GameHelper2_{tag}.manifest";
                async Task<byte[]> Sidecar(string extension, int limit)
                {
                    var name = prefix + extension;
                    var matches = root.GetProperty("assets").EnumerateArray()
                        .Where(a => a.GetProperty("name").GetString() == name).ToArray();
                    if (matches.Length != 1 || matches[0].GetProperty("size").GetInt64() > limit)
                    {
                        throw new ReleaseSignatureException();
                    }

                    using var response = await Client.GetAsync(
                        $"{Assets}/{Repository}/releases/download/{tag}/{name}",
                        HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                    if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                    {
                        throw new ReleaseSignatureException();
                    }

                    response.EnsureSuccessStatusCode();
                    using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
                    var bytes = new byte[limit + 1];
                    var length = await input.ReadAtLeastAsync(bytes, bytes.Length, false, timeout.Token);
                    return length > limit ? throw new ReleaseSignatureException() : bytes[..length];
                }

                var manifest = await Sidecar(".json", 4096);
                var signature = await Sidecar(".sig", 64);
                using var keys = new StreamReader(typeof(OfficialRelease).Assembly.GetManifestResourceStream("GameHelper.ReleaseKeys")!);
                release.Authenticate(manifest, signature, keys.ReadToEnd().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            }

            return release;
        }

        // Match the exact compact UTF-8 bytes from the signing tool. No untrusted JSON parsing,
        // duplicate fields, alternate encodings or selection of a verification key by the server.
        internal void Authenticate(byte[] manifest, byte[] signature, string[] trustedKeys)
        {
            foreach (var encoded in trustedKeys)
            {
                var der = Convert.FromBase64String(encoded);
                using var key = ECDsa.Create();
                key.ImportSubjectPublicKeyInfo(der, out var read);
                if (read != der.Length || key.ExportParameters(false).Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value
                    || signature.Length != 64 || !key.VerifyData(manifest, signature, HashAlgorithmName.SHA256,
                        DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                {
                    continue;
                }

                var expected = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    product = "GameHelper2",
                    version = Version.ToString(),
                    channel = "stable",
                    filename = Name,
                    size = Size,
                    sha256 = Digest.ToUpperInvariant(),
                    keyId = Convert.ToHexString(SHA256.HashData(der)),
                });
                if (manifest.AsSpan().SequenceEqual(expected))
                {
                    return;
                }
            }

            throw new ReleaseSignatureException();
        }

        internal void Verify(Stream stream)
        {
            if (stream.Length != Size || !Convert.ToHexString(SHA256.HashData(stream)).Equals(Digest, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException();
            }

            stream.Position = 0;
        }

        internal async Task Download()
        {
            if (Version <= Current)
            {
                throw new InvalidDataException();
            }

            Directory.CreateDirectory(Pending);
            UpdateInstaller.CheckPath(Pending);
            if (Directory.EnumerateFiles(Pending, "*.zip").Any())
            {
                throw new IOException("Pending ZIP");
            }

            var temp = Path.Combine(Pending, Path.GetRandomFileName());
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            using var source = await Client.GetStreamAsync($"{Assets}/{Repository}/releases/download/v{Version}/{Name}", timeout.Token);
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    var buffer = new byte[81920];
                    int count;
                    while ((count = await source.ReadAsync(buffer, timeout.Token)) > 0)
                    {
                        if (file.Position + count > Size)
                        {
                            throw new InvalidDataException();
                        }

                        await file.WriteAsync(buffer.AsMemory(0, count), timeout.Token);
                    }

                    file.Position = 0;
                    Verify(file);
                }

                File.Move(temp, Path.Combine(Pending, Name));
            }
            finally
            {
                File.Delete(temp);
            }
        }
    }
}
