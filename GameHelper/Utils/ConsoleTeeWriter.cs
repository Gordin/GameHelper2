// <copyright file="ConsoleTeeWriter.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Utils
{
    using System;
    using System.IO;
    using System.Text;
    using System.Threading;

    /// <summary>
    ///     Forwards everything to the original console writer and records each completed line
    ///     (a write that ends with a newline) as one log record. Partial lines are buffered per thread.
    /// </summary>
    internal sealed class ConsoleTeeWriter : TextWriter
    {
        private const int MaxPendingChars = 16 * 1024;

        private readonly TextWriter original;
        private readonly bool isError;
        private readonly ThreadLocal<StringBuilder> pending = new(() => new StringBuilder());

        internal ConsoleTeeWriter(TextWriter original, bool isError)
        {
            this.original = original;
            this.isError = isError;
        }

        /// <inheritdoc />
        public override Encoding Encoding => this.original.Encoding;

        /// <inheritdoc />
        public override void Write(char value) => this.Append(value.ToString());

        /// <inheritdoc />
        public override void Write(string? value) => this.Append(value);

        /// <inheritdoc />
        public override void Write(char[] buffer, int index, int count) => this.Append(new string(buffer, index, count));

        /// <inheritdoc />
        public override void Write(ReadOnlySpan<char> buffer) => this.Append(new string(buffer));

        /// <inheritdoc />
        public override void Flush()
        {
            try
            {
                this.original.Flush();
            }
            catch
            {
                // No usable console.
            }
        }

        private void Append(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            try
            {
                this.original.Write(text);
            }
            catch
            {
                // Release builds (WinExe) may have no usable console handle.
            }

            var buffer = this.pending.Value!;
            buffer.Append(text);
            if (text[^1] == '\n' || buffer.Length > MaxPendingChars)
            {
                var record = buffer.ToString().TrimEnd('\r', '\n');
                buffer.Clear();
                if (record.Length > 0)
                {
                    Log.WriteConsoleRecord(this.isError, record);
                }
            }
        }
    }
}
