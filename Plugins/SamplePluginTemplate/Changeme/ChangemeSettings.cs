// <copyright file="ChangemeSettings.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace Changeme
{
    using GameHelper.Plugin;

    /// <summary>
    /// <see cref="ChangemeCore"/> plugin settings class.
    /// </summary>
    public sealed class ChangemeSettings : IPSettings
    {
        public bool ShowGreeting { get; set; }
    }
}
