// <copyright file="Monolith.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.RemoteObjects.Components
{
    using System;
    using System.Collections.Generic;
    using GameOffsets.Objects.Components;

    /// <summary>Localized rewards of one Essence crystal, including their tiers.</summary>
    public sealed class Monolith : ComponentBase
    {
        public Monolith(IntPtr address) : base(address) { }

        public string? Rewards { get; private set; }

        protected override void UpdateData(bool hasAddressChanged)
        {
            var reader = Core.Process.Handle;
            var data = reader.ReadMemory<MonolithOffsets>(this.Address);
            this.OwnerEntityAddress = data.Header.EntityPtr;
            this.Rewards = null;
            if (data.Essences.Last > data.Essences.End || data.Essences.TotalElements(16) is <= 0 or > 32)
            {
                return;
            }

            var names = new List<string>();
            foreach (var reference in reader.ReadStdVector<EssenceReference>(data.Essences))
            {
                if (reference.Row == IntPtr.Zero)
                {
                    continue;
                }

                var item = reader.ReadMemory<IntPtr>(reference.Row);
                if (item == IntPtr.Zero)
                {
                    continue;
                }

                var name = reader.ReadMemory<IntPtr>(item + EssenceReference.BaseItemNameOffset);
                if (name != IntPtr.Zero && reader.ReadUnicodeString(name) is { Length: > 0 } displayName)
                {
                    names.Add(displayName);
                }
            }

            if (names.Count > 0)
            {
                this.Rewards = string.Join("\n", names);
            }
        }
    }
}
