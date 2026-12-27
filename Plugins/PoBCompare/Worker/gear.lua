-- <copyright file="gear.lua" company="None">
-- Copyright (c) None. All rights reserved.
-- </copyright>

-- PoB's Exclusive templates only include the first conqueror / ring variant.
-- Use the selectors from advanced_mod_stat_descriptions instead of silently
-- giving every seed to Vorana or Amanamu.
local historic = {
    UniqueJewelAlternateTreeInRadiusKalguur = { version = 6, "Vorana", "Medved", "Olroth" },
    UniqueJewelAlternateTreeInRadiusAbyssal = { version = 7, "Amanamu", "Kulemak", "Kurgal", "Tecrod", "Ulaman" },
}
local rings = { "Very Small", "Small", "Medium-Small", "Medium", "Medium-Large", "Large", "Very Large", "Massive" }

-- Resolve internal game mod ids against the same PoB data as the calculator.
-- Reject an entire slot if any roll cannot be mapped, keeping its last good item.
local function renderMod(mod, implicit)
    local db = build.data.itemMods
    local entry = db.Item[mod.id] or db.Exclusive[mod.id] or db.Corruption[mod.id]
        or db.Desecrated[mod.id] or db.Bloodmarked[mod.id] or db.Flask[mod.id] or db.Charm[mod.id]
        or db["Prospero's Coin"][mod.id] or db.Jewel[mod.id]
    if not entry and implicit and mod.id == "DaggerImplicitGrantsOffHandParry1" then
        return { "Grants Skill: Parry" }
    end
    if not entry and implicit and mod.id == "TrapImplicitDisplayShrapnelTrap1" then
        return { "Grants Skill: Shrapnel Trap" }
    end
    assert(entry and entry[1], "Unknown modifier " .. mod.id)
    if mod.id:match("^JewelRingRadiusValuesUnique__%d+$") then
        local ring = assert(rings[mod.values[1]], "Unknown jewel ring size")
        return { "Only affects Passives in " .. ring .. " Ring" }
    end
    local family = historic[mod.id]
    if family then
        local version, seed, keystone = unpack(mod.values)
        local low, high = entry[1]:match("%((%d+)%-(%d+)%)")
        assert(version == family.version and seed and low and seed >= tonumber(low) and seed <= tonumber(high)
            and family[keystone] and entry[1]:find(family[1], 1, true), "Unknown timeless jewel seed or conqueror")
        local lines = { unpack(entry) }
        lines[1] = lines[1]:gsub("%(%d+%-%d+%)", tostring(seed)):gsub(family[1], family[keystone])
        return lines
    end
    local values = {}
    for i, value in ipairs(mod.values) do
        if mod.id:match("^LifeRegeneration%d+$") or mod.id:match("^NearbyAlliesLifeRegeneration%d+$")
            or mod.id:match("^UniqueLifeRegeneration%d+$") then
            -- Game stores life per minute, displayed to tenths per second.
            value = math.floor(value / 6) / 10
        elseif mod.id:match("FlaskChargeGeneration%d+$") or mod.id == "BeltImplicitFlaskPassiveChargeGain1" then
            -- Charges are stored per minute, displayed to hundredths per second.
            value = math.floor(value * 100 / 60) / 100
        end
        values[i] = value
    end

    local lines = {}
    for _, template in ipairs(entry) do
        -- Some hybrid affixes list their fixed component before the rolled one in memory.
        local line = template:gsub("%((%-?%d+%.?%d*)%-(%-?%d+%.?%d*)%)", function(a, b)
            local low, high = math.min(tonumber(a), tonumber(b)), math.max(tonumber(a), tonumber(b))
            for _, scale in ipairs({1, 100, 10, 1000}) do
                for i, raw in ipairs(values) do
                    local value = raw / scale
                    if value < 0 and low >= 0 and template:find(" reduced ", 1, true) then
                        value = -value
                    end
                    if value >= low and value <= high then
                        table.remove(values, i)
                        return tostring(value)
                    end
                end
            end
            error("Unresolved roll " .. mod.id, 0)
        end)
        table.insert(lines, line)
    end
    return lines
end

-- PoB's Export/Scripts/bases.lua folds hidden conversion and flat damage
-- stats into weapon Min/Max fields. Never render those again as added damage.
local function includedInWeaponBase(weapon, mod)
    if not weapon or not mod.hiddenStats or #mod.hiddenStats == 0 or #mod.hiddenStats ~= #mod.values then
        return false
    end
    for i, stat in ipairs(mod.hiddenStats) do
        local conversion = stat:match("^local_weapon_implicit_hidden_%%_base_damage_is_(%a+)$")
        local bound, added = stat:match("^local_weapon_implicit_hidden_added_(%a+)_(%a+)_damage$")
        local kind = conversion or added
        if kind ~= "cold" and kind ~= "fire" and kind ~= "lightning" and kind ~= "chaos" then return false end
        local damage = kind:gsub("^%l", string.upper)
        local low, high = weapon[damage .. "Min"], weapon[damage .. "Max"]
        if conversion then
            if mod.values[i] <= 0 or not low or not high or high <= 0 then return false end
        elseif bound == "minimum" then
            if low ~= mod.values[i] then return false end
        elseif bound == "maximum" then
            if high ~= mod.values[i] then return false end
        else
            return false
        end
    end
    return true
end

local function sameLines(existing, actual)
    if #existing ~= #actual then return false end
    local expected = {}
    for i, mod in ipairs(existing) do
        expected[i] = mod.range and itemLib.applyRange(mod.line, mod.range) or mod.line
    end
    table.sort(expected)
    table.sort(actual)
    return table.concat(expected, "\n"):lower() == table.concat(actual, "\n"):lower()
end

function gearText(raw, slotName)
    local gear = assert(require("dkjson").decode(raw))
    local tab = build.itemsTab
    local old = slotName and tab.items[tab.slots[slotName].selItemId]
    local exactBase = build.data.itemBases[gear.metadata]
    local base = assert(exactBase or build.data.getItemBase(gear.baseName), "Unknown base " .. gear.baseName)
    gear.baseName = base.name
    local unique = gear.rarity == "Unique"
    if unique then
        assert(gear.name and gear.name ~= "" and #gear.explicitMods > 0, "Hover unique to read missing name or rolls")
    end
    assert(gear.runes and gear.quality and gear.enchantMods, "Incomplete item")
    local implicit, explicit, enchants = {}, {}, {}
    for _, mod in ipairs(gear.enchantMods) do
        for _, line in ipairs(renderMod(mod)) do table.insert(enchants, line) end
    end
    local corrupted = false
    for _, mod in ipairs(gear.explicitMods) do
        if build.data.itemMods.Corruption[mod.id] then corrupted = true end
        local mark = build.data.itemMods.Desecrated[mod.id] and "{desecrated}" or ""
        for _, line in ipairs(renderMod(mod)) do table.insert(explicit, mark .. line) end
    end
    -- A trap's granted skill level isn't in its display-only implicit. Reuse an
    -- exact equipped match on hover, otherwise ask for the visible grant text.
    if not slotName and base.type == "Trap" and gear.rarity == "Rare" then
        for _, slot in pairs(tab.slots) do
            local candidate = tab.items[slot.selItemId]
            if candidate and candidate.title == gear.name and candidate.baseName == base.name then
                old = candidate
                break
            end
        end
    end
    local same = old and old.baseName == gear.baseName and old.rarity == gear.rarity:upper()
        and (not unique and gear.rarity ~= "Rare" or old.title == gear.name)
        and (old.quality or 0) == gear.quality and sameLines(old.explicitModLines, explicit)
        and sameLines(old.enchantModLines or {}, enchants)
    if not same and gear.quality > 0 and (base.type == "Ring" or base.type == "Amulet" or base.type == "Belt") then
        error("Hover jewellery to identify the catalyst", 0)
    end
    local radius
    for _, mod in ipairs(gear.implicitMods) do
        if build.data.itemMods.Corruption[mod.id] then corrupted = true end
        if mod.id == "JewelRadiusImplicit" and base.subType == "Radius" then
            -- Time-Lost jewels store their base radius as a distance. PoB
            -- expects a property and handles radius upgrades separately.
            for _, tier in ipairs(build.data.jewelRadius) do
                if tier.inner == 0 and not tier.increased and tier.outer == mod.values[1] then
                    radius = tier.label
                    break
                end
            end
            assert(radius, "Unknown jewel radius")
        elseif not includedInWeaponBase(exactBase and exactBase.weapon, mod) then
            for _, line in ipairs(renderMod(mod, true)) do table.insert(implicit, line) end
        end
    end
    -- Display-only grants can have no roll at all. Never let PoB choose a default level.
    for grant in (base.implicit or ""):gmatch("Grants Skill: Level %([%d%-]+%) ([^\n]+)") do
        local found = false
        for _, line in ipairs(implicit) do
            if line:match("^Grants Skill: Level %d+ (.+)$") == grant then found = true end
        end
        if not found and same then
            for _, mod in ipairs(old.implicitModLines) do
                if mod.line:match("^Grants Skill: Level %d+ (.+)$") == grant then
                    table.insert(implicit, mod.line)
                    found = true
                    break
                end
            end
        end
        assert(found, "Hover item to read the granted skill level for " .. grant)
    end
    local result = { "Rarity: " .. gear.rarity }
    if gear.rarity == "Rare" or unique then table.insert(result, gear.name or "Live Item") end
    table.insert(result, gear.baseName)
    if base.subType == "Timeless" then
        local found = false
        for _, mod in ipairs(gear.explicitMods) do
            if historic[mod.id] then found = true end
        end
        assert(found, "Missing timeless jewel seed")
        table.insert(result, "Radius: Very Large")
    elseif base.type == "Jewel" and gear.name == "Controlled Metamorphosis" then
        assert(table.concat(explicit, "\n"):find("Only affects Passives in ", 1, true), "Missing jewel ring size")
        table.insert(result, "Radius: Variable")
    elseif base.type == "Jewel" and base.subType == "Radius" then
        table.insert(result, "Radius: " .. (radius or "Small"))
    end
    table.insert(result, "Quality: " .. gear.quality)
    local sockets = gear.socketCount or #gear.runes
    if sockets > 0 then
        table.insert(result, "Sockets:" .. (" S"):rep(sockets))
        for i = 1, sockets do
            local rune = gear.runes[i] or "None"
            assert(rune == "None" or build.data.itemMods.Runes[rune], "Unknown augment " .. rune)
            table.insert(result, "Rune: " .. rune)
            if same and (old.runes[i] or "None") ~= rune then same = false end
        end
    end
    -- Keep imported catalyst, defence rolls and crafting metadata on unchanged items.
    if same and (not radius or old.jewelRadiusLabel == radius)
        and (old.itemSocketCount or 0) == sockets and sameLines(old.implicitModLines, implicit) then
        return old.raw, gear.defences
    end
    table.insert(result, "Implicits: " .. (#implicit + #enchants))
    for _, line in ipairs(enchants) do table.insert(result, "{enchant}" .. line) end
    for _, line in ipairs(implicit) do table.insert(result, line) end
    for _, line in ipairs(explicit) do table.insert(result, line) end
    if corrupted then table.insert(result, "Corrupted") end
    return table.concat(result, "\n"), gear.defences
end

-- A PoB base is shared across all instances. Isolate a differing game row
-- before rebuilding the item's local modifiers, including socketed runes.
local function liveItem(raw, defences)
    local item = new("Item"):Item(raw)
    if type(defences) == "table" and item.base and item.base.armour then
        for key, value in pairs(defences) do
            if value ~= (item.base.armour[key] or 0) then
                local base, armour = {}, {}
                for k, v in pairs(item.base) do base[k] = v end
                for k, v in pairs(base.armour) do armour[k] = v end
                for k, v in pairs(defences) do armour[k] = v end
                base.armour, item.base = armour, base
                item:BuildModList()
                item.raw = item:BuildRaw()
                break
            end
        end
    end
    return item
end
