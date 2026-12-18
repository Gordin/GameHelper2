// <copyright file="Log.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Utils
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Threading;

    /// <summary>
    ///     Thread-safe file log (<c>logs\gamehelper.log</c>). Records are queued and written by a background
    ///     thread; every record is also echoed to the original console writer. Logging never throws.
    /// </summary>
    public static class Log
    {
        private const long StartupRotateBytes = 5L * 1024 * 1024;
        private const long RuntimeRotateBytes = 20L * 1024 * 1024;
        private const int MaxQueuedRecords = 10_000;
        private const int MaxRepeatKeys = 10_000;
        private const int FlushIntervalMs = 500;

        private static readonly TimeSpan RepeatWindow = TimeSpan.FromSeconds(10);
        private static readonly UTF8Encoding Utf8 = new(false);
        private static readonly string LogFilePath = Path.GetFullPath(Path.Join("logs", "gamehelper.log"));
        private static readonly string OlderLogFilePath = Path.GetFullPath(Path.Join("logs", "gamehelper.1.log"));

        private static readonly object QueueGate = new();
        private static readonly object WriteGate = new();
        private static readonly object RepeatGate = new();
        private static readonly Dictionary<string, RepeatState> Repeats = new();
        private static readonly Queue<string> PendingRecords = new();

        private static readonly TextWriter OriginalOut;
        private static readonly TextWriter OriginalError;

        private static int droppedRecords;
        private static FileStream? stream;
        private static volatile bool fileDisabled;
        private static bool teeInstalled;

        static Log()
        {
            OriginalOut = Console.Out;
            OriginalError = Console.Error;
            try
            {
                RotateOnStartup();
                var writer = new Thread(WriterLoop) { IsBackground = true, Name = "GameHelper log writer" };
                writer.Start();
                AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
            }
            catch (Exception ex)
            {
                DisableFile(ex);
            }
        }

        /// <summary>Gets the absolute path of the current log file.</summary>
        public static string FilePath => LogFilePath;

        /// <summary>Writes an informational record.</summary>
        /// <param name="message">The text.</param>
        /// <param name="source">Optional origin shown in brackets (e.g. a class or plugin name).</param>
        public static void Info(string message, string? source = null) => Write("INF", source, message, null, true);

        /// <summary>Writes a warning record.</summary>
        /// <param name="message">The text.</param>
        /// <param name="source">Optional origin shown in brackets.</param>
        public static void Warning(string message, string? source = null) => Write("WRN", source, message, null, true);

        /// <summary>Writes an error record; the exception (if any) follows on the next lines.</summary>
        /// <param name="message">The text.</param>
        /// <param name="exception">Optional exception, written in full.</param>
        /// <param name="source">Optional origin shown in brackets.</param>
        public static void Error(string message, Exception? exception = null, string? source = null) =>
            Write("ERR", source, message, exception, true);

        /// <summary>Synchronously writes every pending record (used by the crash handler and at exit).</summary>
        public static void Flush()
        {
            try
            {
                SweepRepeats(force: true);
                DrainQueue();
            }
            catch
            {
                // Logging never throws.
            }
        }

        /// <summary>
        ///     Replaces <see cref="Console.Out" /> and <see cref="Console.Error" /> with writers that forward to
        ///     the originals and also record each written line in the log file.
        /// </summary>
        internal static void InstallConsoleTee()
        {
            if (teeInstalled)
            {
                return;
            }

            teeInstalled = true;
            try
            {
                Console.SetOut(new ConsoleTeeWriter(OriginalOut, isError: false));
                Console.SetError(new ConsoleTeeWriter(OriginalError, isError: true));
            }
            catch (Exception ex)
            {
                ReportToConsole("Installing the console log tee failed: " + ex.Message);
            }
        }

        /// <summary>Records a console line in the file only (the console already received it).</summary>
        internal static void WriteConsoleRecord(bool isError, string text) =>
            Write(isError ? "ERR" : "INF", "console", text, null, false);

        private static void Write(string level, string? source, string message, Exception? exception, bool echo)
        {
            try
            {
                var now = DateTime.Now;
                var text = Format(now, level, source, message, exception);
                if (echo)
                {
                    Echo(level, text);
                }

                if (fileDisabled || IsSuppressed(level, source, message, exception, now))
                {
                    return;
                }

                Enqueue(text);
            }
            catch
            {
                // Logging never throws.
            }
        }

        private static string Format(DateTime time, string level, string? source, string message, Exception? exception)
        {
            var sb = new StringBuilder(message.Length + 48);
            sb.Append(time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
              .Append(" [").Append(level).Append(']');
            if (!string.IsNullOrEmpty(source))
            {
                sb.Append(" [").Append(source).Append(']');
            }

            sb.Append(' ').Append(message);
            if (exception != null)
            {
                sb.Append(Environment.NewLine).Append(exception);
            }

            return sb.ToString();
        }

        private static void Echo(string level, string text)
        {
            try
            {
                (level == "INF" ? OriginalOut : OriginalError).WriteLine(text);
            }
            catch
            {
                // Release builds (WinExe) may have no usable console handle.
            }
        }

        private static void ReportToConsole(string text)
        {
            try
            {
                OriginalError.WriteLine(text);
            }
            catch
            {
                // No usable console.
            }
        }

        private static bool IsSuppressed(string level, string? source, string message, Exception? exception, DateTime now)
        {
            var key = level + '\u0001' + source + '\u0001' + message +
                      (exception == null ? string.Empty : '\u0001' + exception.GetType().FullName + '\u0001' + exception.Message);
            lock (RepeatGate)
            {
                if (Repeats.TryGetValue(key, out var state))
                {
                    if (now - state.First < RepeatWindow)
                    {
                        state.Count++;
                        return true;
                    }

                    EnqueueRepeatSummary(state, now);
                    Repeats[key] = new RepeatState(level, source, message, now);
                    return false;
                }

                if (Repeats.Count >= MaxRepeatKeys)
                {
                    // Evict finished windows first; if still full, write every pending count before forgetting it.
                    SweepRepeats(false);
                    if (Repeats.Count >= MaxRepeatKeys)
                    {
                        SweepRepeats(true);
                    }
                }

                Repeats[key] = new RepeatState(level, source, message, now);
                return false;
            }
        }

        // Writes "(repeated N times)" for entries whose window is over (all of them when forced).
        private static void SweepRepeats(bool force)
        {
            var now = DateTime.Now;
            lock (RepeatGate)
            {
                List<string>? expired = null;
                foreach (var pair in Repeats)
                {
                    if (force || now - pair.Value.First >= RepeatWindow)
                    {
                        EnqueueRepeatSummary(pair.Value, now);
                        (expired ??= new List<string>()).Add(pair.Key);
                    }
                }

                if (expired != null)
                {
                    foreach (var key in expired)
                    {
                        Repeats.Remove(key);
                    }
                }
            }
        }

        private static void EnqueueRepeatSummary(RepeatState state, DateTime now)
        {
            if (state.Count > 0)
            {
                Enqueue(Format(now, state.Level, state.Source, $"(repeated {state.Count} times): {state.Message}", null));
            }
        }

        private static void Enqueue(string text)
        {
            lock (QueueGate)
            {
                if (PendingRecords.Count >= MaxQueuedRecords)
                {
                    PendingRecords.Dequeue();
                    droppedRecords++;
                }

                PendingRecords.Enqueue(text);
            }
        }

        private static void WriterLoop()
        {
            while (true)
            {
                Thread.Sleep(FlushIntervalMs);
                try
                {
                    SweepRepeats(force: false);
                    DrainQueue();
                }
                catch
                {
                    // Logging never throws.
                }
            }
        }

        private static void DrainQueue()
        {
            lock (WriteGate)
            {
                string[] batch;
                int dropped;
                lock (QueueGate)
                {
                    if (PendingRecords.Count == 0 && droppedRecords == 0)
                    {
                        return;
                    }

                    batch = PendingRecords.ToArray();
                    PendingRecords.Clear();
                    dropped = droppedRecords;
                    droppedRecords = 0;
                }

                if (fileDisabled)
                {
                    return;
                }

                var sb = new StringBuilder();
                if (dropped > 0)
                {
                    sb.Append(Format(DateTime.Now, "WRN", "Log", $"{dropped} log records were dropped (queue full).", null))
                      .Append(Environment.NewLine);
                }

                foreach (var line in batch)
                {
                    sb.Append(line).Append(Environment.NewLine);
                }

                WriteToFile(sb.ToString());
            }
        }

        private static void WriteToFile(string text)
        {
            try
            {
                if (stream == null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LogFilePath)!);
                    stream = new FileStream(
                        LogFilePath,
                        FileMode.OpenOrCreate,
                        FileAccess.Write,
                        FileShare.ReadWrite | FileShare.Delete);
                }

                // Another GameHelper process may have appended since the last batch.
                stream.Seek(0, SeekOrigin.End);
                var bytes = Utf8.GetBytes(text);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
                if (stream.Length > RuntimeRotateBytes)
                {
                    RotateRuntime();
                }
            }
            catch (Exception ex)
            {
                DisableFile(ex);
            }
        }

        private static void RotateOnStartup()
        {
            try
            {
                var info = new FileInfo(LogFilePath);
                if (info.Exists && info.Length > StartupRotateBytes)
                {
                    File.Move(LogFilePath, OlderLogFilePath, true);
                }
            }
            catch
            {
                // In use by another instance: keep appending.
            }
        }

        // Called with WriteGate held and the stream open.
        private static void RotateRuntime()
        {
            stream?.Dispose();
            stream = null;
            try
            {
                // Another instance may have rotated already; only move a file that is still large.
                var info = new FileInfo(LogFilePath);
                if (info.Exists && info.Length > RuntimeRotateBytes)
                {
                    File.Move(LogFilePath, OlderLogFilePath, true);
                }
            }
            catch (Exception ex)
            {
                DisableFile(ex);
            }
        }

        private static void DisableFile(Exception ex)
        {
            var wasDisabled = fileDisabled;
            fileDisabled = true;
            try
            {
                stream?.Dispose();
            }
            catch
            {
                // Already failing.
            }

            stream = null;
            if (!wasDisabled)
            {
                ReportToConsole($"Logging to {LogFilePath} stopped for this session: {ex.Message}");
            }
        }

        private sealed class RepeatState
        {
            public RepeatState(string level, string? source, string message, DateTime first)
            {
                this.Level = level;
                this.Source = source;
                this.Message = message;
                this.First = first;
            }

            public string Level { get; }

            public string? Source { get; }

            public string Message { get; }

            public DateTime First { get; }

            public int Count { get; set; }
        }
    }
}
