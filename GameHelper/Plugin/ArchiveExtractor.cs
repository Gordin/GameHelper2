// <copyright file="ArchiveExtractor.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using System.IO;
    using System.Linq;
    using SharpCompress.Archives;
    using SharpCompress.Common;
    using SharpCompress.Readers;

    /// <summary>Extracts zip / tar / tar.gz / tgz / 7z / rar archives and finds the plugin inside.</summary>
    internal static class ArchiveExtractor
    {
        /// <summary>Most files an archive may contain.</summary>
        public const int MaxEntries = 10_000;

        /// <summary>Most bytes an archive may unpack to in total (also caps each single file).</summary>
        public const long MaxExtractedBytes = 1024L * 1024 * 1024;

        /// <summary>Extracts every file entry of <paramref name="archivePath" /> into <paramref name="destination" />.</summary>
        public static void Extract(string archivePath, string destination)
        {
            Directory.CreateDirectory(destination);
            var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
            var budget = new ExtractBudget();

            // Compressed tar (tar.gz / tgz) is only readable through the forward-only reader API;
            // 7z is only readable through the random-access archive API (it is not a streamable
            // format). zip, rar and plain tar work with both - use the archive API for them.
            var isCompressedTar = archivePath.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) ||
                                  archivePath.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase);
            if (isCompressedTar)
            {
                using var stream = File.OpenRead(archivePath);
                using var streamReader = ReaderFactory.OpenReader(stream);
                ExtractEntries(streamReader, destination, root, budget);
                return;
            }

            using var archive = ArchiveFactory.OpenArchive(archivePath);
            if (archive.IsSolid || archive.Type == ArchiveType.SevenZip)
            {
                // Solid archives must be decoded sequentially.
                using var archiveReader = archive.ExtractAllEntries();
                ExtractEntries(archiveReader, destination, root, budget);
                return;
            }

            foreach (var entry in archive.Entries)
            {
                if (entry.IsDirectory || string.IsNullOrEmpty(entry.Key))
                {
                    continue;
                }

                var target = SafeTarget(destination, root, entry.Key);
                budget.Add(entry.Size);
                using (var output = new LimitedWriteStream(File.Create(target), budget))
                {
                    entry.WriteTo(output);
                }
            }
        }

        private static string SafeTarget(string destination, string root, string key)
        {
            // Zip-slip guard: refuse entries that would land outside the destination.
            var target = Path.GetFullPath(Path.Join(destination, key));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Archive entry escapes the target folder: {key}");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            return target;
        }

        private static void ExtractEntries(IReader reader, string destination, string root, ExtractBudget budget)
        {
            while (reader.MoveToNextEntry())
            {
                var entry = reader.Entry;
                if (entry.IsDirectory || string.IsNullOrEmpty(entry.Key))
                {
                    continue;
                }

                var target = SafeTarget(destination, root, entry.Key);
                budget.Add(entry.Size);
                using var output = new LimitedWriteStream(File.Create(target), budget);
                reader.WriteEntryTo(output);
            }
        }

        /// <summary>
        ///     Finds the plugin folder inside an extracted archive. Accepted layouts:
        ///     <c>&lt;Name&gt;/&lt;Name&gt;.dll</c> anywhere in the tree (preferred), or DLLs directly in the
        ///     top folder (after unwrapping a single wrapper directory), picked by <paramref name="nameHints" />.
        /// </summary>
        /// <returns>(plugin name, directory to stage) or null when no plugin DLL is recognised.</returns>
        public static (string PluginName, string Directory)? FindPlugin(string extractedRoot, params string[] nameHints)
        {
            // 1) A folder whose name matches a DLL in it: Plugins layout "Name/Name.dll".
            var matches = Directory.EnumerateFiles(extractedRoot, "*.dll", SearchOption.AllDirectories)
                .Where(dll => string.Equals(
                    Path.GetFileName(Path.GetDirectoryName(dll)),
                    Path.GetFileNameWithoutExtension(dll),
                    StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (matches.Count == 1)
            {
                var dir = Path.GetDirectoryName(matches[0])!;
                return (Path.GetFileName(dir), dir);
            }

            if (matches.Count > 1)
            {
                var hinted = matches.FirstOrDefault(m => nameHints.Any(h =>
                    !string.IsNullOrWhiteSpace(h) &&
                    string.Equals(Path.GetFileNameWithoutExtension(m), h, StringComparison.OrdinalIgnoreCase)));
                if (hinted != null)
                {
                    var dir = Path.GetDirectoryName(hinted)!;
                    return (Path.GetFileName(dir), dir);
                }
            }

            // 2) DLLs at the top level (unwrap a single wrapper folder first).
            var top = extractedRoot;
            while (Directory.GetFiles(top).Length == 0 && Directory.GetDirectories(top) is { Length: 1 } only)
            {
                top = only[0];
            }

            var topDlls = Directory.GetFiles(top, "*.dll");
            var pick = topDlls.FirstOrDefault(d => nameHints.Any(h =>
                           !string.IsNullOrWhiteSpace(h) &&
                           string.Equals(Path.GetFileNameWithoutExtension(d), h, StringComparison.OrdinalIgnoreCase)))
                       ?? (topDlls.Length == 1 ? topDlls[0] : null);
            return pick == null ? null : (Path.GetFileNameWithoutExtension(pick), top);
        }

        /// <summary>Counts files and bytes against the extraction limits (declared sizes are only a first check).</summary>
        private sealed class ExtractBudget
        {
            private int entries;
            private long declared;

            public long Written { get; private set; }

            public void Add(long declaredSize)
            {
                if (++this.entries > MaxEntries)
                {
                    throw new InvalidOperationException($"The archive has more than {MaxEntries} files; not extracting it.");
                }

                this.declared += Math.Max(0, declaredSize);
                if (this.declared > MaxExtractedBytes)
                {
                    throw TooLarge();
                }
            }

            public void Write(int count)
            {
                this.Written += count;
                if (this.Written > MaxExtractedBytes)
                {
                    throw TooLarge();
                }
            }

            private static InvalidOperationException TooLarge() =>
                new($"The archive unpacks to more than {MaxExtractedBytes / (1024 * 1024)} MB; not extracting it.");
        }

        /// <summary>A write-only file stream that enforces <see cref="ExtractBudget" /> on the bytes actually written.</summary>
        private sealed class LimitedWriteStream : Stream
        {
            private readonly Stream inner;
            private readonly ExtractBudget budget;

            public LimitedWriteStream(Stream inner, ExtractBudget budget)
            {
                this.inner = inner;
                this.budget = budget;
            }

            public override bool CanRead => false;

            public override bool CanSeek => false;

            public override bool CanWrite => true;

            public override long Length => this.inner.Length;

            public override long Position
            {
                get => this.inner.Position;
                set => throw new NotSupportedException();
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                this.budget.Write(count);
                this.inner.Write(buffer, offset, count);
            }

            public override void Write(ReadOnlySpan<byte> buffer)
            {
                this.budget.Write(buffer.Length);
                this.inner.Write(buffer);
            }

            public override void Flush() => this.inner.Flush();

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    this.inner.Dispose();
                }

                base.Dispose(disposing);
            }
        }
    }
}
