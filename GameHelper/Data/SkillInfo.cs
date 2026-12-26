// <copyright file="SkillInfo.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Newtonsoft.Json;

    /// <summary>ActiveSkills metadata indexed by game row. Persist the ID across patches.</summary>
    public sealed record SkillInfo(string Id, string Name, int Slot)
    {
        public static IReadOnlyList<SkillInfo> Rows { get; } = Load();

        private static IReadOnlyList<SkillInfo> Load()
        {
            using var stream = typeof(SkillInfo).Assembly.GetManifestResourceStream("GameHelper.Data.SkillIcons.json");
            if (stream == null) return Array.Empty<SkillInfo>();
            using var reader = new StreamReader(stream);
            return Array.AsReadOnly(JsonConvert.DeserializeObject<SkillInfo[]>(reader.ReadToEnd()) ?? []);
        }
    }
}
