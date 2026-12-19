// <copyright file="ChangemeCore.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace Changeme
{
    using System.IO;
    using System.Numerics;
    using System.Text.Json;
    using GameHelper.Plugin;
    using ImGuiNET;

    /// <summary>
    /// <see cref="ChangemeCore"/> plugin.
    /// </summary>
    public sealed class ChangemeCore : PCore<ChangemeSettings>
    {
        private string SettingsPath => Path.Join(this.DllDirectory, "config", "settings.json");

        /// <inheritdoc/>
        public override void DrawSettings()
        {
            var show = this.Settings.ShowGreeting;
            if (ImGui.Checkbox(this.PluginText.Label("example.show", "Show greeting", "ShowGreeting"), ref show))
            {
                this.Settings.ShowGreeting = show;
            }
        }

        /// <inheritdoc/>
        public override void DrawUI()
        {
            if (this.Settings.ShowGreeting)
            {
                ImGui.GetBackgroundDrawList().AddText(new Vector2(30, 60), 0xFFFFFFFF,
                    this.PluginText.F("example.greeting", "Hello from {0}!", this.PluginName));
            }
        }

        /// <inheritdoc/>
        public override void OnDisable()
        {
        }

        /// <inheritdoc/>
        public override void OnEnable(bool isGameOpened)
        {
            if (File.Exists(this.SettingsPath))
            {
                this.Settings = JsonSerializer.Deserialize<ChangemeSettings>(File.ReadAllText(this.SettingsPath))
                    ?? new ChangemeSettings();
            }
        }

        /// <inheritdoc/>
        public override void SaveSettings()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(this.SettingsPath)!);
            File.WriteAllText(this.SettingsPath + ".tmp", JsonSerializer.Serialize(this.Settings));
            File.Move(this.SettingsPath + ".tmp", this.SettingsPath, overwrite: true);
        }
    }
}
