// <copyright file="PluginLog.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using System.IO;

    /// <summary>Diagnostics for plugin authors, the loader and the updater.</summary>
    public sealed class PluginLog
    {
        private static readonly object Gate = new();
        private readonly Func<string> source;

        internal PluginLog(Func<string> source) => this.source = source;

        internal static string FilePath { get; } = Path.GetFullPath("logs/plugins.log");

        public void Info(string message) => Write(message, null, this.source());

        public void Warning(string message) => Write("Warning: " + message, null, this.source());

        public void Error(string message, Exception? exception = null) => Write(message, exception, this.source());

        internal static void Write(string message, Exception? exception = null, string source = "Plugins")
        {
            try
            {
                lock (Gate)
                {
                    var line = $"{DateTimeOffset.Now:u} [{source}] {message} {exception}";
                    Console.WriteLine(line);
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                    if (File.Exists(FilePath) && new FileInfo(FilePath).Length >= 5 * 1024 * 1024)
                    {
                        File.Move(FilePath, FilePath + ".old", true);
                    }

                    File.AppendAllText(FilePath, line + Environment.NewLine);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A failed log write must never interrupt a plugin swap.
            }
        }
    }
}
