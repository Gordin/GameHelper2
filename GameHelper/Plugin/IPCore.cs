// <copyright file="IPCore.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Plugin
{
    using System.Collections.Generic;

    /// <summary>
    ///     Interface for creating plugins.
    /// </summary>
    internal interface IPCore
    {
        /// <summary>
        ///     Called at the init of the plugin to set
        ///     it's directory information.
        /// </summary>
        /// <param name="dllLocation">plugin dll directory.</param>
        public void SetPluginDllLocation(string dllLocation);

        /// <summary>
        ///     Gets the localized one-line plugin description shown in plugin management.
        /// </summary>
        public string GetDescription();

        /// <summary>
        ///     Gets assembly names of plugins that cannot be active at the same time as this plugin.
        /// </summary>
        public IReadOnlyCollection<string> ConflictsWith { get; }

        /// <summary>
        ///     Gets startup precedence when multiple conflicting plugins are persisted as enabled.
        ///     Higher values win; equal values are resolved by assembly name.
        /// </summary>
        public int ConflictPriority { get; }

        /// <summary>
        ///     Called when the plugin is enabled by the user or when GameOverlay
        ///     starts and plugin is already enabled.
        /// </summary>
        /// <param name="isGameOpened">value indicating whether game is open or not.</param>
        public void OnEnable(bool isGameOpened);

        /// <summary>
        ///     Called when the plugin is disabled by the user.
        /// </summary>
        public void OnDisable();

        /// <summary>
        ///     Called to draw the plugin settings on the GameHelper Settings window.
        ///     Should use ImGui objects to draw the settings.
        /// </summary>
        public void DrawSettings();

        /// <summary>
        ///     Draws the plugin UI. This function isn't called when the plugin is disabled.
        ///     HUD primitives should use ImGui.GetBackgroundDrawList so GameHelper management
        ///     windows remain visible above plugin overlays.
        /// </summary>
        public void DrawUI();

        /// <summary>
        ///     Called when it's time to save all the settings
        ///     related to the plugin on the file.
        ///     NOTE: Load settings function isn't provided as
        ///     it's expected the plugin will load the settings
        ///     in OnEnable function.
        /// </summary>
        public void SaveSettings();

        /// <summary>
        ///     Host hook, called right before <see cref="OnEnable" />: starts a new enabled-work scope.
        /// </summary>
        void BeginEnabledWork();

        /// <summary>
        ///     Host hook, called when the plugin is being disabled, before <see cref="OnDisable" />:
        ///     cancels the disable token.
        /// </summary>
        void CancelDisableToken();

        /// <summary>
        ///     Host hook, called after <see cref="OnDisable" /> (or when <see cref="OnEnable" /> threw):
        ///     cancels the token and every coroutine the plugin started.
        /// </summary>
        void EndEnabledWork();
    }
}
