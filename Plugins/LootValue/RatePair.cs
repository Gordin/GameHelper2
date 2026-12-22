// <copyright file="RatePair.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace LootValue
{
    using System;
    using Newtonsoft.Json.Linq;

    /// <summary>
    /// Chaos values for one Divine Orb and one Exalted Orb in a price refresh.
    /// </summary>
    internal readonly record struct RatePair(double DivChaos, double ExChaos)
    {
        // poe.ninja reports units of each currency per one primary currency.
        // The primary itself (e.g. Divine in a league, Exalted in Standard) is implicit.
        public static RatePair? FromNinja(JToken? core)
        {
            if (core is not JObject || core["rates"] is not JObject rates) return null;
            var primary = core["primary"]?.ToString().ToLowerInvariant();
            if (primary is not ("divine" or "exalted" or "chaos")) return null;
            double Units(string id) => id == primary ? 1 :
                rates[id] is { Type: JTokenType.Float or JTokenType.Integer } value ? value.Value<double>() : 0;

            var chaos = Units("chaos");
            var divine = Units("divine");
            var exalted = Units("exalted");
            if (!Valid(chaos) || !Valid(divine) || !Valid(exalted)) return null;
            var divChaos = chaos / divine;
            var exChaos = chaos / exalted;
            return Valid(divChaos) && Valid(exChaos) ? new RatePair(divChaos, exChaos) : null;
        }

        public RatePair WithScoutPrices(JArray items)
        {
            var (divChaos, exChaos) = this;
            foreach (var item in items)
            {
                var price = item["CurrentPrice"]?.Value<double?>() ?? 0;
                if (!Valid(price)) continue;

                // Only base currencies set rates. Greater and Perfect orbs have their own IDs.
                var id = item["ApiId"]?.ToString();
                bool Matches(string apiId, string name) => string.IsNullOrEmpty(id)
                    ? string.Equals(item["Text"]?.ToString(), name, StringComparison.OrdinalIgnoreCase)
                    : id.Equals(apiId, StringComparison.OrdinalIgnoreCase);

                if (Matches("divine", "Divine Orb")) divChaos = price;
                if (Matches("exalted", "Exalted Orb")) exChaos = price;
            }

            return new RatePair(divChaos, exChaos);
        }

        // The feed rounds primaryValue. A stack of base orbs must retain its exact face value.
        public double ExchangePrice(string id, double value, string primary) => id switch
        {
            "divine" => DivChaos,
            "exalted" => ExChaos,
            "chaos" => 1,
            _ => ToChaos(value, primary)
        };

        public double ToChaos(double value, string primary)
        {
            var chaos = primary.ToLowerInvariant() switch
            {
                "divine" => value * DivChaos,
                "exalted" => value * ExChaos,
                "chaos" => value,
                _ => 0
            };
            return Valid(chaos) ? chaos : 0;
        }

        private static bool Valid(double value) => double.IsFinite(value) && value > 0;
    }
}
