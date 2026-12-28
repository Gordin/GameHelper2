namespace HealthBars
{
    using System.Numerics;
    using GameHelper.Localization;
    using GameHelper.Utils;
    using ImGuiNET;
    using Newtonsoft.Json;

    /// <summary>
    ///     Saves config of each type of healthbar.
    /// </summary>
    public class Config
    {
        /// <summary>
        ///     Enables the healthbar
        /// </summary>
        public bool Enable;

        /// <summary>
        ///     Change texture if player can cull strike this healthbar.
        /// </summary>
        public bool ShowCullStrike;

        /// <summary>
        ///     Show the absolute Health + Es as text aboved the healthbar
        /// </summary>
        public bool ShowText;

        /// <summary>
        ///     Gets the color to apply on healthbar background.
        /// </summary>
        public Vector4 BackgroundColor;

        /// <summary>
        ///     Gets the color to apply on healthbar.
        /// </summary>
        public Vector4 HealthbarColor;

        /// <summary>
        ///     Gets the color to apply on ES bar.
        /// </summary>
        public Vector4 ESColor;

        /// <summary>
        ///     Gets the color of the next.
        /// </summary>
        public Vector4 TextColor;

        /// <summary>
        ///     Healthbar size multiplier
        /// </summary>
        public Vector2 Scale;

        /// <summary>
        ///     Healthbar position shift.
        /// </summary>
        public Vector2 Shift;

        /// <summary>
        ///     Gets the half of the scale value.
        /// </summary>
        public Vector2 HalfOfScale;

        /// <summary>
        ///     Total number of Graduations on this healthbar
        /// </summary>
        public int Graduations;

        /// <summary>
        ///     Stores the start location of any given Graduation.
        /// </summary>
        public float GraduationsLocationStart;

        /// <summary>
        ///     Stores the end location of any given Graduation.
        /// </summary>
        public Vector2 GraduationsLocationEnd;

        /// <summary>
        ///     Initializes a new instance of the <see cref="Config" /> class.
        /// </summary>
        /// <param name="healthbarcolor">color of the healthbar</param>
        /// <param name="graduations">number of graduations on the healthbar</param>
        /// <param name="showText">show the absolute Health + Es as text aboved the healthbar</param>
        /// <param name="sizeY">healthbar default size Y axis.</param>
        public Config(Vector4 healthbarcolor, int graduations, bool showText, float sizeY)
        {
            this.Enable = true;
            this.ShowCullStrike = true;
            this.ShowText = showText;
            this.BackgroundColor = new(Vector3.Zero, 1f);
            this.HealthbarColor = healthbarcolor;
            this.ESColor = new(0f, 1f, 1f, 1f);
            this.TextColor = new(0f, 1f, 1f, 1f);
            this.Scale = new(128f, sizeY);
            this.HalfOfScale = this.Scale / 2;
            this.Shift = new(0f, 11f);
            this.Graduations = graduations;
            this.GraduationsLocationStart = 0f;
            this.GraduationsLocationEnd = Vector2.Zero;
            this.UpdateGrauationsLocationData();
        }

        /// <summary>
        ///     Initializes a new instance of the <see cref="Config" /> class.
        /// </summary>
        /// <param name="healthbarcolor">color of the healthbar</param>
        /// <param name="sizeY">healthbar default size Y axis.</param>
        public Config(Vector4 healthbarcolor, float sizeY) :
            this(healthbarcolor, 0, false, sizeY) { }

        /// <summary>
        ///     Initializes a new instance of the <see cref="Config" /> class.
        /// </summary>
        /// <param name="healthbarcolor">color of the healthbar</param>
        /// <param name="graduations">number of graduations on the healthbar</param>
        public Config(Vector4 healthbarcolor, int graduations) :
            this(healthbarcolor, graduations, false, 8f) { }

        /// <summary>
        ///     Initializes a new instance of the <see cref="Config" /> class.
        /// </summary>
        /// <param name="healthbarcolor">color of the healthbar</param>
        public Config(Vector4 healthbarcolor) :
            this(healthbarcolor, 0) { }

        /// <summary>
        ///     Initializes a new instance of the <see cref="Config" /> class.
        /// </summary>
        [JsonConstructor]
        public Config() :
            this(Vector4.One) { }

        /// <summary>
        ///     Display the Config on imgui.
        /// </summary>
        public void Draw(PluginLocalization text, HealthBarsSettings? self = null)
        {
            ImGui.Text(text.T("config.manual_edit_note", "NOTE: For going above/below the limit, or for manual editing, press CTRL + Left Mouse Button click."));
            if (ImGui.BeginTable("config_table", 2))
            {
                ImGui.TableNextColumn();
                ImGui.Checkbox(text.Label("config.enable_healthbar", "Enable Healthbar", "HealthBarsConfigEnableHealthbar"), ref this.Enable);
                ImGui.TableNextColumn();
                ImGui.Checkbox(text.Label("config.visualize_culling_strike", "Visualize Culling Strike Range", "HealthBarsConfigVisualizeCull"), ref this.ShowCullStrike);
                ImGui.TableNextColumn();
                ImGui.Checkbox(text.Label("config.show_health_es_text", "Show health+ES (absolute) as text", "HealthBarsConfigShowText"), ref this.ShowText);
                ImGui.TableNextColumn();
                ImGui.ColorEdit4(text.Label("config.text_color", "Text Color", "HealthBarsConfigTextColor"), ref this.TextColor);
                ImGui.TableNextColumn();
                if (ImGuiHelper.Vector2SliderInt(text.Label("config.scale", "Scale (x, y)", "HealthBarsConfigScale"), ImGui.GetColumnWidth(), ref this.Scale, 160, 500, 16, 128, ImGuiSliderFlags.Logarithmic))
                {
                    this.UpdateGrauationsLocationData();
                }

                ImGuiHelper.ToolTip(text.T("config.scale.tooltip", "By default texture is of height 16, " +
                    "If increasing the Y axis ruins the texture, " +
                    "feel free to modify the texture height via your fav texture editor. " +
                    "This doesn't apply to x axis."));
                ImGui.TableNextColumn();
                if (self != null)
                {
                    ImGui.Checkbox(text.Label("settings.anchor_self_to_screen", "Position relative to screen center", "HealthBarsAnchorSelfToScreen"), ref self.AnchorSelfToScreen);
                }

                if (self?.AnchorSelfToScreen == true)
                {
                    ImGui.DragFloat2(text.Label("settings.screen_offset", "Center offset (X, Y)", "HealthBarsScreenOffset"), ref self.SelfScreenOffsetPercent, 0.1f, -50f, 50f, "%.1f%%");
                    ImGuiHelper.ToolTip(text.T("settings.screen_offset.tooltip", "Offset from center as a percentage of screen width (X) and height (Y). Positive X moves right and positive Y moves down."));
                }
                else
                {
                    ImGuiHelper.Vector2SliderInt(text.Label("config.shift", "Shift (x, y)", "HealthBarsConfigShift"), ImGui.GetColumnWidth(), ref this.Shift, -4000, 4000, -2500, 2500, ImGuiSliderFlags.Logarithmic);
                }
                ImGui.TableNextColumn();
                ImGui.ColorEdit4(text.Label("config.healthbar_color", "Healthbar", "HealthBarsConfigHealthbarColor"), ref this.HealthbarColor);
                ImGui.TableNextColumn();
                ImGui.ColorEdit4(text.Label("config.background_color", "Background", "HealthBarsConfigBackgroundColor"), ref this.BackgroundColor);
                ImGui.TableNextColumn();
                if (ImGui.DragInt(text.Label("config.gradation_marks", "Gradation Marks", "HealthBarsConfigGradationMarks"), ref this.Graduations, 0.05f, 0, 9))
                {
                    this.UpdateGrauationsLocationData();
                }

                ImGuiHelper.ToolTip(text.T("config.gradation_marks.tooltip", "Graduation thickness depends on Font size. Also, " +
                    "Gradation marks are expensive to draw, on non rare/unique monsters keep it to 0."));
                ImGui.TableNextColumn();
                ImGui.ColorEdit4(text.Label("config.es_bar_color", "ES Bar", "HealthBarsConfigEsBarColor"), ref this.ESColor);
                if (self != null)
                {
                    ImGui.TableNextColumn();
                    ImGui.Checkbox(text.Label("settings.show_mana_instead_of_es", "Show mana rather than ES on self player", "HealthBarsShowManaInsteadOfES"), ref self.ShowManaRatherThanESOnSelf);
                    ImGui.TableNextColumn();
                    ImGui.Checkbox(text.Label("settings.show_rage_darkness", "Show Rage and Darkness below my health bar", "HealthBarsShowRageDarkness"), ref self.ShowRageAndDarknessOnSelf);
                }

                ImGui.EndTable();
            }
        }

        private void UpdateGrauationsLocationData()
        {
            this.GraduationsLocationStart = this.Scale.X / (this.Graduations + 1);
            this.GraduationsLocationEnd = Vector2.UnitY * this.Scale.Y;
            this.HalfOfScale = this.Scale / 2;
        }
    }
}
