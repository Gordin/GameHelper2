// <copyright file="PluginLog.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System;
    using GameHelper.Utils;

    /// <summary>
    ///     Writes to the GameHelper log (<c>logs\gamehelper.log</c>) with the plugin's name as the source.
    ///     Obtain it through the plugin's <c>Logger</c> property.
    /// </summary>
    public sealed class PluginLog
    {
        private readonly Func<string> sourceName;

        internal PluginLog(Func<string> sourceName)
        {
            this.sourceName = sourceName;
        }

        /// <summary>Writes an informational record.</summary>
        /// <param name="message">The text.</param>
        public void Info(string message) => Log.Info(message, this.Source());

        /// <summary>Writes a warning record.</summary>
        /// <param name="message">The text.</param>
        public void Warning(string message) => Log.Warning(message, this.Source());

        /// <summary>Writes an error record; the exception (if any) follows on the next lines.</summary>
        /// <param name="message">The text.</param>
        /// <param name="exception">Optional exception, written in full.</param>
        public void Error(string message, Exception? exception = null) => Log.Error(message, exception, this.Source());

        private string? Source()
        {
            var name = this.sourceName();
            return string.IsNullOrEmpty(name) ? null : name;
        }
    }
}
