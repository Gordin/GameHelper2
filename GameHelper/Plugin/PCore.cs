// <copyright file="PCore.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using Coroutine;
    using GameHelper.CoroutineEvents;
    using GameHelper.Localization;
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;

    /// <summary>
    ///     Interface for creating plugins.
    /// </summary>
    /// <typeparam name="TSettings">plugin's setting class name.</typeparam>
    public abstract class PCore<TSettings> : IPCore
        where TSettings : IPSettings, new()
    {
        /// <summary>
        ///     Gets or sets the plugin root directory folder.
        /// </summary>
        public string DllDirectory = null!;

        /// <summary>
        ///     Gets or sets the plugin settings.
        /// </summary>
        public TSettings Settings = new();

        private readonly object enabledWorkGate = new();
        private readonly List<ActiveCoroutine> ownedCoroutines = new();
        private PluginLocalization? pluginText;
        private PluginLog? logger;
        private string pluginName = string.Empty;
        private CancellationTokenSource? disableSource;
        private CancellationToken disableToken = new(true);
        private bool enabledWorkActive;

        /// <summary>
        ///     Gets the plugin directory name ("Plugins\&lt;Name&gt;" gives "&lt;Name&gt;"); empty until the
        ///     host sets the location (after the constructor).
        /// </summary>
        public string PluginName => this.pluginName;

        /// <summary>
        ///     Gets a token that is cancelled when the plugin is being disabled (before <see cref="OnDisable" />
        ///     runs); a new token is created on each enable. It is already cancelled while the plugin is not
        ///     enabled. Safe to read from any thread.
        /// </summary>
        protected CancellationToken DisableToken => this.disableToken;

        /// <summary>Gets a log that writes to the GameHelper log file with <see cref="PluginName" /> as the source.</summary>
        protected PluginLog Logger => this.logger ??= new PluginLog(() => this.pluginName);

        /// <summary>
        ///     Gets localized text from the plugin-owned Localization directory.
        /// </summary>
        protected PluginLocalization PluginText => this.pluginText ??= new PluginLocalization(this.DllDirectory);

        /// <inheritdoc />
        public virtual string GetDescription() => this.PluginText.T("plugin.description", string.Empty);

        /// <inheritdoc />
        public virtual IReadOnlyCollection<string> ConflictsWith => Array.Empty<string>();

        /// <inheritdoc />
        public virtual int ConflictPriority => 0;

        /// <inheritdoc />
        public abstract void OnDisable();

        /// <inheritdoc />
        public abstract void OnEnable(bool isGameOpened);

        /// <inheritdoc />
        public abstract void DrawSettings();

        /// <inheritdoc />
        public abstract void DrawUI();

        /// <inheritdoc />
        public abstract void SaveSettings();

        /// <inheritdoc />
        public void SetPluginDllLocation(string dllLocation)
        {
            this.DllDirectory = dllLocation;
            this.pluginName = Path.GetFileName(dllLocation.TrimEnd('\\', '/'));
        }

        /// <summary>
        ///     Starts a coroutine owned by this plugin; the host cancels it when the plugin is disabled,
        ///     reloaded or unloaded. Call it on the render thread (OnEnable, DrawUI, another coroutine);
        ///     any other thread gets an <see cref="InvalidOperationException" />.
        ///     While the plugin is not enabled it returns an already-cancelled coroutine.
        ///     The coroutine is named "&lt;PluginName&gt;: &lt;name ?? "coroutine"&gt;".
        ///     An exception thrown by the routine's first step propagates to the caller.
        /// </summary>
        /// <param name="routine">The coroutine body.</param>
        /// <param name="name">Optional name shown after the plugin name.</param>
        /// <param name="priority">Coroutine priority (higher runs earlier).</param>
        /// <returns>The running (or already cancelled) coroutine.</returns>
        protected ActiveCoroutine StartCoroutine(IEnumerator<Wait> routine, string? name = null, int priority = 0)
        {
            if (!PManager.IsRenderThread)
            {
                throw new InvalidOperationException("StartCoroutine must be called on the render thread");
            }

            var fullName = $"{this.pluginName}: {name ?? "coroutine"}";
            bool enabled;
            lock (this.enabledWorkGate)
            {
                enabled = this.enabledWorkActive && !this.disableToken.IsCancellationRequested;
            }

            if (!enabled)
            {
                var dummy = CoroutineHandler.Start(CancelledPlaceholder(), fullName, priority);
                dummy.Cancel();
                return dummy;
            }

            var started = CoroutineHandler.Start(routine, fullName, priority);
            if (started.IsFinished)
            {
                return started;
            }

            lock (this.enabledWorkGate)
            {
                this.ownedCoroutines.Add(started);
            }

            started.OnFinished += this.OnOwnedCoroutineFinished;
            if (started.IsFinished)
            {
                this.OnOwnedCoroutineFinished(started);
            }

            return started;
        }

        /// <inheritdoc />
        void IPCore.BeginEnabledWork()
        {
            CancellationTokenSource? previous;
            lock (this.enabledWorkGate)
            {
                previous = this.disableSource;
                this.disableSource = new CancellationTokenSource();
                this.disableToken = this.disableSource.Token;
                this.enabledWorkActive = true;
            }

            this.CancelSource(previous);
        }

        /// <inheritdoc />
        void IPCore.CancelDisableToken()
        {
            CancellationTokenSource? source;
            lock (this.enabledWorkGate)
            {
                source = this.disableSource;
            }

            this.CancelSource(source);
        }

        /// <inheritdoc />
        void IPCore.EndEnabledWork()
        {
            CancellationTokenSource? source;
            ActiveCoroutine[] snapshot;
            lock (this.enabledWorkGate)
            {
                this.enabledWorkActive = false;
                source = this.disableSource;
                snapshot = this.ownedCoroutines.ToArray();
                this.ownedCoroutines.Clear();
            }

            this.CancelSource(source);
            foreach (var coroutine in snapshot)
            {
                try
                {
                    if (!coroutine.IsFinished)
                    {
                        coroutine.Cancel();
                    }
                }
                catch (Exception ex)
                {
                    GameHelper.Utils.Log.Error("Cancelling a plugin coroutine threw.", ex, this.pluginName);
                }
            }
        }

        // Cancel runs plugin callbacks, which may throw. The source is never disposed, so readers on other
        // threads cannot hit ObjectDisposedException.
        private void CancelSource(CancellationTokenSource? source)
        {
            if (source == null)
            {
                return;
            }

            try
            {
                source.Cancel();
            }
            catch (Exception ex)
            {
                GameHelper.Utils.Log.Error("A DisableToken callback threw.", ex, this.pluginName);
            }
        }

        private void OnOwnedCoroutineFinished(ActiveCoroutine coroutine)
        {
            lock (this.enabledWorkGate)
            {
                this.ownedCoroutines.Remove(coroutine);
            }
        }

        private static IEnumerator<Wait> CancelledPlaceholder()
        {
            yield return new Wait(GameHelperEvents.OnRender);
        }
    }
}
