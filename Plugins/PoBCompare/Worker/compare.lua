-- <copyright file="compare.lua" company="None">
-- Copyright (c) None. All rights reserved.
-- </copyright>

-- This Lua state belongs to the worker. Keep the desktop application's settings
-- and autosaves separate and reserve stdout and stdin for the host's protocol.
local open = io.open
function io.open(path, mode)
    if path:lower():match("settings%.xml$") or path:lower():match("first%.run$") then
        return nil, "No such file or directory"
    end
    if mode and mode:find("[wa+]") then
        return nil, "PoBCompare is read-only"
    end
    return open(path, mode)
end
local function readOnly()
    error("PoBCompare is read-only")
end
os.remove, os.rename, io.output = readOnly, readOnly, readOnly
function print(...)
    for i = 1, select("#", ...) do
        io.stderr:write(i == 1 and "" or "\t", tostring(select(i, ...)))
    end
    io.stderr:write("\n")
end
function io.read()
    -- HeadlessWrapper waits for a key when startup fails.
    error(launch.promptMsg or "PoB initialization failed")
end

if pobWrapper then
    local original = dofile
    function dofile(path)
        if path == "_SimpleGraphic.def.lua" then
            return assert(loadstring(pobDefinitions, "@" .. path))()
        end
        return original(path)
    end
    -- loadstring does not skip the leading # line like Lua's file loader.
    assert(loadstring(pobWrapper:gsub("^#[^\n]*", ""), "@HeadlessWrapper.lua"))()
    dofile = original
    pobWrapper, pobDefinitions = nil, nil
else
    dofile("HeadlessWrapper.lua")
end
local json = require("dkjson")
local loaded = false
local function request(fn, input)
    local ok, result = pcall(fn, input)
    if not ok then
        return json.encode({ error = tostring(result) })
    end
    return json.encode(result)
end

local powerJob, timelessJob
local liveItems = {}
local syncedGear = {}
local jewelErrors = {}
local removedGroups, preferredMain, latestSkills
local validationKeys = {
    "Life", "Mana", "Spirit", "SpiritUnreserved", "Str", "Dex", "Int",
    "Armour", "Evasion", "EnergyShield",
    "FireResistTotal", "ColdResistTotal", "LightningResistTotal", "ChaosResistTotal",
}
local function validationStats()
    -- Read only the current player baseline, never a hover calculation.
    local output = build.calcsTab.mainOutput or {}
    local env = build.calcsTab.mainEnv or {}
    local stats = {
        WeaponSet = tonumber(env.weaponSet),
        -- Same default as PoB's CalcSetup when no penalty is selected.
        ResistancePenalty = tonumber((env.configInput or build.configTab.input).resistancePenalty) or -60,
    }
    for _, key in ipairs(validationKeys) do
        local value = output[key]
        if type(value) == "number" and value > -math.huge and value < math.huge then
            stats[key] = value
        end
    end
    return stats
end

local function description()
    local skill = build.skillsTab.socketGroupList[build.mainSocketGroup]
    local label = skill and skill.displayLabel
    return {
        build = "Level " .. build.characterLevel .. (label and " - " .. label or ""),
        characterHash = build.importTab.lastCharacterHash,
        stats = validationStats(),
    }
end

-- PoB cannot read "Skills that have consumed a Frenzy Charge Gain X% of Damage as Extra ..."
-- and values those notables at nothing. Count the damage for skills that consume charges.
-- This assumes that the skill had a Frenzy Charge to consume.
local function teachPassives()
    local changed
    for id, node in pairs(build.spec.tree.nodes) do
        for _, line in ipairs(not node.taughtByWorker and node.modList and node.sd or {}) do
            local gain = line:match("^Skills that have consumed a Frenzy Charge (Gain %d+%% of Damage as Extra %a+ Damage)$")
            -- A PoB version that understands the line needs no help.
            local known, rest = modLib.parseMod(line)
            local mods, unknown = gain and modLib.parseMod(gain)
            if mods and not unknown and (not known or rest) then
                for _, source in ipairs(mods) do
                    local mod = copyTable(source)
                    mod.source = "Tree:" .. id
                    mod[#mod + 1] = { type = "SkillType", skillType = SkillType.ConsumesCharges }
                    node.modList:AddMod(mod)
                end
                if not node.modKey or node.modKey == "" then node.modKey = "consumedFrenzy" .. id end
                node.taughtByWorker, changed = true, true
            end
        end
    end
    if changed then
        wipeGlobalCache()
        build.buildFlag = true
        runCallback("OnFrame")
    end
end

local function loadXml(xml)
    loaded = false
    powerJob, timelessJob = nil, nil
    launch.promptMsg = nil
    main.disableDevAutoSave = true
    if not xml:find("<PathOfBuilding2[%s>]") or not xml:find("<Build[%s>]") then
        error("Expected a Path of Building 2 XML build.", 0)
    end
    if GlobalCache and GlobalCache.cachedData then
        wipeGlobalCache()
    end
    loadBuildFromXML(xml, "PoBCompare")
    runCallback("OnFrame")
    if launch.promptMsg then
        error(launch.promptMsg, 0)
    end
    if main.mode ~= "BUILD" or not build.targetVersion or not build.calcsTab:GetMiscCalculator() then
        error("Please open and save this build in the selected PoB version.", 0)
    end
    teachPassives()
    build.itemsTab.showStatDifferences = true
    liveItems = {}
    syncedGear = {}
    jewelErrors = {}
    removedGroups = {}
    latestSkills = nil
    preferredMain = build.skillsTab.socketGroupList[build.mainSocketGroup]
    loaded = true
    return description()
end

local function statCollector()
    local stats = { lines = {}, AddSeparator = function() end }
    function stats:AddLine(size, text)
        for line in text:gmatch("[^\r\n]+") do
            self.lines[#self.lines + 1] = line
        end
    end
    return stats
end

-- Use the same overrides as PassiveTreeView. Never allocate or refund a real
-- node in the worker's spec, even temporarily.
local function comparePassive(id)
    local node = assert(build.spec.nodes[id], "Unknown PoB passive " .. id)
    if node.type == "ClassStart" or node.isAscendancyStart then return {} end
    local stats = statCollector()
    local calculate, baseline = build.calcsTab:GetMiscCalculator(build)
    local granted = build.calcsTab.mainEnv.grantedPassives[id]
    local removing = node.alloc or granted
    local action = removing and "removeNodes" or "addNodes"
    local key = granted and not node.alloc and id or node
    local output = calculate({ [action] = { [key] = true } })
    local header = node.alloc and "^7Unallocating this node" or granted and "^7Removing this item-granted node" or "^7Allocating this node"
    build:AddStatComparesToTooltip(stats, baseline, output, header)

    local path = node.alloc and node.depends or node.path
    if not granted and path and #path > 1 and (node.alloc or #node.intuitiveLeapLikesAffecting == 0) then
        local nodes = {}
        for _, step in ipairs(path) do nodes[step] = true end
        local total = calculate({ [action] = nodes })
        local label = node.alloc and "^7Removing this node and dependent nodes" or "^7Allocating this node and its path"
        build:AddStatComparesToTooltip(stats, baseline, total, label .. " (" .. #path .. " points)", #path)
    end
    return { lines = stats.lines, compared = true }
end

-- PoB's PowerBuilder relies on GetTime, which is a stub in headless mode, and
-- values each node alone. Rank whole paths instead, since those cost the points.
local powerStats = {
    FullDPS = true, CombinedDPS = true, TotalEHP = true, Life = true, EnergyShield = true,
    Armour = true, Evasion = true, Mana = true, Spirit = true, EffectiveMovementSpeedMod = true,
}

local function powerPath(node)
    if node.path and node.path[1] and #node.intuitiveLeapLikesAffecting == 0 then return node.path end
    return { node }
end

-- Shared by the passive ranking and the Timeless Jewel search.
local function powerMeasure(stat)
    if not powerStats[stat] then error("Unknown power stat " .. stat, 0) end
    local selection
    for _, entry in ipairs(data.powerStatList) do
        if entry.stat == stat then selection = entry end
    end
    if not selection then error("This PoB version has no power stat " .. stat, 0) end
    local calculate, baseline = build.calcsTab:GetMiscCalculator()
    -- Without a skill marked Include in Full DPS the roll-up is zero for every node.
    if stat == "FullDPS" and (baseline.FullDPS or 0) == 0 then
        for _, entry in ipairs(data.powerStatList) do
            if entry.stat == "CombinedDPS" then selection = entry end
        end
    end
    local full = selection.stat == "FullDPS"
    local options = full and { fullDPSOnly = true } or nil
    local base = data.powerStatList.GetFromOutput(baseline, selection)
    return selection.stat, base, function(override)
        return calculate(override, full, options, not selection.requiresEHP)
    end, function(output)
        return data.powerStatList.GetFromOutput(output, selection) - base
    end
end

local function startPower(key, wanted, depth, small)
    local stat, base, calculate, score = powerMeasure(wanted)
    local job = { key = key, stat = stat, base = base, nodes = {}, found = {}, index = 0, score = score }
    function job.calculate(nodes)
        return calculate({ addNodes = nodes })
    end
    local granted = build.calcsTab.mainEnv.grantedPassives
    for id, node in pairs(build.spec.nodes) do
        local wanted = node.type == "Notable" or node.type == "Keystone"
            or small and node.type == "Normal" and not node.isAttribute
        local reachable = node.path and node.path[1] or #node.intuitiveLeapLikesAffecting > 0
        if wanted and reachable and not node.alloc and not node.ascendancyName and not granted[id]
            and node.modKey ~= "" and not node.unlockConstraint and id < 65536 then
            if #powerPath(node) <= depth then job.nodes[#job.nodes + 1] = node end
        end
    end
    -- Near nodes first, so an interrupted run has covered the cheapest options.
    table.sort(job.nodes, function(a, b)
        local x, y = #powerPath(a), #powerPath(b)
        if x ~= y then return x < y end
        return a.id < b.id
    end)
    return job
end

-- Work in short slices so a hover or live update never waits for the full scan.
local function powerSlice(key, stat, depth, small)
    if not powerJob or powerJob.key ~= key then
        powerJob = startPower(key, stat, depth, small)
    end
    local job = powerJob
    local stop = os.clock() + 0.1
    while not job.result and job.index < #job.nodes do
        job.index = job.index + 1
        local node = job.nodes[job.index]
        local path = powerPath(node)
        local nodes, ids = {}, {}
        for _, step in ipairs(path) do
            nodes[step] = true
            -- The game uses 16-bit graph ids. PoB can add generated nodes above that.
            if step.id < 65536 then ids[#ids + 1] = step.id end
        end
        local gain = job.score(job.calculate(nodes))
        if gain > 0 and gain < math.huge then
            job.found[#job.found + 1] = {
                id = node.id, name = node.dn, kind = node.type, points = #path, gain = gain, path = ids,
            }
        end
        if os.clock() >= stop then break end
    end
    if not job.result and job.index >= #job.nodes then
        table.sort(job.found, function(a, b)
            local x, y = a.gain / a.points, b.gain / b.points
            if x ~= y then return x > y end
            return a.id < b.id
        end)
        job.result = {}
        for i = 1, math.min(25, #job.found) do job.result[i] = job.found[i] end
    end
    return { power = {
        key = key, stat = job.stat, base = job.base, checked = job.index, total = #job.nodes,
        nodes = job.result and setmetatable(job.result, { __jsontype = "array" }) or nil,
    } }
end

-- The game identifies the actual equipped entity. Only reuse PoB's selected
-- object if the worker has successfully applied that exact snapshot to the slot.
local function equippedItem(slots, source)
    local tab = build.itemsTab
    local weaponSet = build.calcsTab.mainEnv.weaponSet or tab.activeItemSet.weaponSet
    for name in slots:gmatch("[^|]+") do
        local slot = tab.slots[name]
        if slot and syncedGear[name] == source and (not slot.weaponSet or slot.weaponSet == weaponSet) then
            return tab.items[slot.selItemId], slot
        end
    end
end

local function compareItem(text)
    if not loaded then
        error("No PoB build loaded.", 0)
    end
    local passive = text:match("^passive:(%d+)$")
    if passive then return comparePassive(tonumber(passive)) end
    local stat, depth, small = text:match("^power:(%a+):(%d+):([01])$")
    if stat then return powerSlice(text, stat, tonumber(depth), small == "1") end
    local id, number, key = text:match("^seeded:(%d+):(%d+):(.+)$")
    if id then
        local job = timelessJob and timelessJob.key == key and timelessJob
        return timelessTooltip(job, tonumber(id), tonumber(number), statCollector())
    end
    local measure, kind, seed, budget, view = text:match("^timeless:(%a+):([67]):(%d+):(%d+):([01])$")
    if measure then
        if not timelessJob or timelessJob.key ~= text then
            timelessJob = nil
            local name, base, calculate, score = powerMeasure(measure)
            timelessJob = startTimeless(text, name, base, tonumber(kind), tonumber(seed), tonumber(budget), view == "1",
                { calculate = calculate, score = score })
        end
        return timelessSlice(timelessJob)
    end
    local item, slot
    local slots, source = text:match("^equipped:([^\n]+)\n(.*)$")
    if slots then
        item, slot = equippedItem(slots, source)
        text = source
    end
    if ("\n" .. text .. "\n"):find("\nUnidentified\r?\n") then
        error("Unidentified item.", 0)
    end
    -- Hover snapshots arrive as a JSON string, separate from sync commands.
    local defences
    if not item and text:sub(1, 1) == "{" then
        local ok, raw, row = pcall(gearText, text)
        if not ok then return { needsTooltip = true, error = tostring(raw) } end
        text, defences = raw, row
    end
    item = item or liveItem(text, defences)
    if not item.base or not item.baseName then
        error("PoB could not recognize this item base.", 0)
    end

    -- For flasks and charms PoB normally previews activation, not an empty slot.
    if slot and (item.base.flask or item.base.charm) then
        local calculate, baseline = build.calcsTab:GetMiscCalculator()
        local stats = statCollector()
        build:AddStatComparesToTooltip(stats, baseline, calculate({ repSlotName = slot.slotName }),
            "^7Removing this item from " .. (slot.label or slot.slotName) .. " will give you:")
        return { lines = stats.lines, compared = true }
    end

    -- PoB previews removal for the selected item by object identity and
    -- still evaluates the usual replacements in every other eligible slot.
    -- Only collect the native stat comparison section of the tooltip.
    local tooltip = { AddSeparator = function() end, AddLine = function() end }
    local stats = statCollector()
    local compared = false
    local addStats = build.AddStatComparesToTooltip
    function build:AddStatComparesToTooltip(target, ...)
        if target == tooltip then compared = true end
        return addStats(self, target == tooltip and stats or target, ...)
    end
    local ok, err = pcall(build.itemsTab.AddItemTooltip, build.itemsTab, tooltip, item)
    build.AddStatComparesToTooltip = addStats
    if not ok then
        error(err, 0)
    end
    return { lines = stats.lines, compared = compared }
end

function loadBuild(xml)
    return request(loadXml, xml)
end

function compare(itemText)
    return request(compareItem, itemText)
end

-- Only replace worker-owned item IDs. Imported items may also be used by other
-- loadouts, and replacing them in place would change those sets on export.
local function equip(slotName, raw)
    local tab = build.itemsTab
    local slot = assert(tab.slots[slotName], "Unknown slot")
    if raw == json.null then
        slot:SetSelItemId(0)
        return
    end
    local defences
    if raw:sub(1, 1) == "{" then
        raw, defences = gearText(raw, slotName)
    end
    local equipped = tab.items[slot.selItemId]
    if equipped and equipped.raw == raw and type(defences) ~= "table" then return end
    local item = liveItem(raw, defences)
    assert(item.base and item.baseName and tab:IsItemValidForSlot(item, slotName), "Incompatible item")
    item.id = liveItems[slotName]
    tab:AddItem(item, true)
    liveItems[slotName] = item.id
    slot:SetSelItemId(item.id)
end

-- Game metadata paths are not always PoB's internal variant keys.
local function gemData(record)
    local data = build.data
    local id = record.gemId
    if type(id) == "string" then
        local variants = data.gemsByGameId[id] or data.gemsByGameId[(id:gsub("/Gems/", "/Gem/"))]
            or data.gemsByGameId[(id:gsub("/Gem/", "/Gems/"))]
        if variants then
            local key, gem = next(variants)
            if not next(variants, key) then return gem end
        elseif data.gems[id] then
            return data.gems[id]
        end
    end
    if type(record.name) == "string" then
        local name = record.name:lower()
        local key = data.gemForBaseName[name] or data.gemForBaseName[name .. " support"]
        return data.gems[key]
    end
end

local function instance(data, record, old)
    local gem = old or { gemId = data.id, enabled = true, count = 1 }
    gem.level = tonumber(record.level) or gem.level or 1
    gem.quality = tonumber(record.quality) or gem.quality or 0
    return gem
end

-- PoB gives each socket group a single count. Select the live weapon set's
-- requested number, not the current number of surviving minions.
local function summonSettings(group, data, record, set, summons)
    if data.gemType ~= "Minion" or not data.tags or not data.tags.persistent or type(record.reservations) ~= "table"
        or type(set) ~= "number" or not record.reservations[set] then return end
    local mask = 0
    for i, count in ipairs(record.reservations) do
        if count > 0 then mask = mask + 2 ^ (i - 1) end
    end
    if type(record.setMask) == "number" then mask = bit.band(mask, record.setMask) end
    group.enabled = mask ~= 0
    summons[group] = record.reservations
    return mask
end

local function findGroup(groups, matched, record, data)
    local best, score, tied
    for _, candidate in ipairs(groups) do
        local active = candidate.gemList[1]
        local slot = candidate.slot and build.itemsTab.slots[candidate.slot]
        local sourceSet = slot and slot.weaponSet
        local tree = candidate.sourceNode or (candidate.source and candidate.source:match("^Tree:"))
        -- Generated groups may carry only a skillId. Never steal the normal
        -- socket group of a gem with the same effect as a granted skill.
        if not matched[candidate] and active and (active.gemData == data
                or record.granted and active.skillId and active.skillId == data.grantedEffectId)
            and (not record.slot or candidate.slot == record.slot)
            and (record.granted and candidate.source or not record.granted and not candidate.source)
            and (record.grantSource ~= "tree" or tree)
            and (record.grantSource ~= "weapon" or not tree)
            and (not sourceSet or type(record.setMask) ~= "number"
                or bit.band(record.setMask, 2 ^ (sourceSet - 1)) ~= 0) then
            if not record.granted then return candidate end
            local rank = (active.gemData == data and 2 or 0) + (active.level == record.level and 1 or 0)
            if not score or rank > score then
                best, score, tied = candidate, rank, false
            elseif rank == score then
                tied = true
            end
        end
    end
    if not tied then return best end
end

local function updateSkills(skills, warnings)
    local tab = build.skillsTab
    local set = skills.weaponSet
    if type(set) == "number" and set >= 1 and set <= build.itemsTab:GetWeaponSetCount() then
        build.itemsTab.activeItemSet.weaponSet = set
    end
    local groups = tab.socketGroupList
    local mainGroup = groups[build.mainSocketGroup]
    local complete = skills.complete and skills.groups and #skills.groups > 0
    local matched, summons = {}, {}
    for _, record in ipairs(skills.groups or skills) do
        local data = gemData(record)
        local group = data and findGroup(groups, matched, record, data)
        if record.granted and not group then
            table.insert(warnings, "Skipped granted skill: " .. tostring(record.name or record.gemId))
        elseif not data or data.grantedEffect.support or (not group and not tonumber(record.level)) then
            complete = false
            table.insert(warnings, "Skipped skill: " .. tostring(record.name or record.gemId or "?"))
        else
            if not group then
                group = removedGroups[data.id] or { label = "", enabled = true, gemList = {} }
                removedGroups[data.id] = nil
                table.insert(groups, group)
            end
            matched[group] = true
            local gems = group.gemList
            -- PoB derives the granted skill level from the weapon or passive.
            if not group.source then gems[1] = instance(data, record, gems[1]) end
            if record.supports and record.supports ~= json.null then
                -- Resolve every support before dropping any previously known links.
                local resolved, old = {}, {}
                for i = 2, #gems do
                    if gems[i].gemId then old[gems[i].gemId] = gems[i] end
                end
                for _, support in ipairs(record.supports) do
                    local linked = gemData(support)
                    if not linked then
                        table.insert(warnings, "Unknown support on " .. data.name)
                        break
                    end
                    table.insert(resolved, linked)
                end
                if #resolved == #record.supports then
                    group.gemList = { gems[1] }
                    for i, linked in ipairs(resolved) do
                        table.insert(group.gemList, instance(linked, record.supports[i], old[linked.id]))
                    end
                end
            end
            -- The game stores one bit per weapon set. PoB still checks weapon
            -- compatibility, e.g. a dagger skill cannot be used with a trap.
            local mask = summonSettings(group, data, record, set, summons) or record.setMask
            -- Persistent buffs store separate activation flags per set.
            if data.tags and data.tags.persistent and data.tags.buff and data.gemType ~= "Minion"
                and type(record.activeMask) == "number" then
                mask = record.activeMask
                group.enabled = bit.band(mask, 2 ^ build.itemsTab:GetWeaponSetCount() - 1) ~= 0
            end
            if type(mask) == "number" then
                for index = 1, 3 do
                    group["set" .. index] = bit.band(mask, 2 ^ (index - 1)) ~= 0
                end
            end
            tab:ProcessSocketGroup(group)
        end
    end
    if complete then
        for i = #groups, 1, -1 do
            local group = groups[i]
            if not matched[group] and not group.source and group.gemList[1] then
                if group == tab.displayGroup then tab:SetDisplayGroup(nil) end
                local id = group.gemList[1].gemId
                if id then removedGroups[id] = group end
                table.remove(groups, i)
            end
        end
        build.mainSocketGroup = isValueInArray(groups, preferredMain) or isValueInArray(groups, mainGroup)
            or build.importTab:GuessMainSocketGroup()
    end
    -- The selected main skill can force PoB to calculate the other set.
    local calculatedSet = tab:GetSocketGroupWeaponSet(groups[build.mainSocketGroup])
    for group, counts in pairs(summons) do
        group.groupCount = counts[calculatedSet] or counts[set]
    end
end

-- Validate the complete snapshot before ImportFromNodeList resets the tree.
-- JSON object keys are strings, but PoB indexes every override by numeric ID.
local function preparePassives(snapshot)
    local spec = build.spec
    local hashes = snapshot.hashes
    assert(snapshot.complete == true and type(hashes) == "table" and #hashes > 0,
        "Incomplete passive tree")
    local seen, sets, attributes, overrides, masteries = {}, {}, {}, {}, {}
    local ascendancy
    for _, id in ipairs(hashes) do
        local node = spec.nodes[id]
        assert(node and not seen[id], "Unknown or duplicate passive " .. tostring(id))
        seen[id] = true
        -- Infer the class from allocated nodes. Switchable nodes can represent
        -- multiple ascendancies and their current display depends on the save.
        local original = spec.tree.nodes[id] or node
        local name = original.ascendancyName
        if name and not original.isSwitchable and name ~= spec.curSecondaryAscendClassName then
            local entry = spec.tree.ascendNameMap[name]
            assert(entry and entry.classId == spec.curClassId, "Ascendancy outside saved class: " .. name)
            assert(not ascendancy or ascendancy == entry.ascendClassId, "Conflicting ascendancy nodes")
            ascendancy = entry.ascendClassId
        end
        if node.isAttribute then
            local index = spec:GetAttributeIndexForNodeId(id, snapshot.attributes[tostring(id)])
            assert(index > 0, "Missing or invalid attribute on " .. id)
            attributes[id] = index
        elseif node.isMultipleChoiceVariant then
            local effect = snapshot.variants[tostring(id)]
            for _, option in ipairs(spec.tree.nodes[id].options) do
                if effect and option.effectId == effect then
                    overrides[id] = { variantEffectId = effect }
                    break
                end
            end
            assert(overrides[id], "Missing or invalid variant on " .. id)
        elseif node.type == "Mastery" then
            masteries[id] = assert(spec.masterySelections[id], "Missing mastery on " .. id)
        end
    end
    for key, set in pairs(snapshot.specialisations) do
        local id = tonumber(key)
        assert(seen[id] and (set == 1 or set == 2 or set == 3), "Invalid weapon set on " .. key)
        sets[id] = set
    end
    -- Match PoB's character import order. Some attribute options are unlocked
    -- by other allocations, so they can only be selected after the import.
    return function()
        -- PoB prunes a passive that is only reachable through a passive it unlocks itself,
        -- e.g. Viridi's Will through Aspect of the Sisters. The game accepted that route, so
        -- lift the constraint while the passive is allocated. nil restores the tree's value.
        for _, node in pairs(spec.nodes) do node.unlockConstraint = nil end
        for id in pairs(seen) do
            if spec.nodes[id].unlockConstraint then spec.nodes[id].unlockConstraint = false end
        end
        spec:ImportFromNodeList(nil, spec.curClassId, ascendancy or spec.curAscendClassId,
            spec.curSecondaryAscendClassId or 0, hashes, sets, overrides, masteries)
        for id, index in pairs(attributes) do
            spec:SwitchAttributeNode(id, index)
            spec:ReplaceNode(spec.nodes[id], assert(spec.hashOverrides[id], "Locked attribute on " .. id))
        end
        for _, id in ipairs(hashes) do
            assert(spec.allocNodes[id], "PoB rejected passive " .. id)
            assert((spec.nodes[id].allocMode or 0) == (sets[id] or 0), "PoB changed weapon set on " .. id)
        end
        return #hashes
    end
end

-- Match ImportTab's PassiveJewels inventory mapping. Empty cells beyond the
-- tree's socket list are normal. Omitted cells mean the last read was uncertain.
local function updateJewels(changes)
    for key, raw in pairs(changes) do
        jewelErrors[key] = nil
        local x = tonumber(key)
        local node = x and build.latestTree.jewelSlots[x + 1]
        local slot = node and build.itemsTab.sockets[node]
        if not slot then
            if raw ~= json.null then jewelErrors[key] = "Unknown jewel cell " .. key end
        elseif raw ~= json.null or (slot.selItemId or 0) > 0 then
            -- SetSelItemId also updates the active spec and its jewel graphs.
            local ok, err = pcall(equip, slot.slotName, raw)
            if not ok then
                jewelErrors[key] = slot.slotName .. ": " .. tostring(err):gsub("^.-%]:%d+: ", "")
            end
        end
    end
    local warnings = {}
    for _, message in pairs(jewelErrors) do table.insert(warnings, message) end
    if #warnings > 0 then return table.concat(warnings, "; ") end
end

local function updateCampaign(progress)
    if not progress or progress == json.null then return end
    local config = build.configTab
    local penalty, faces = progress.resistancePenalty, progress.brokenFaces
    if type(penalty) == "number" and penalty >= -60 and penalty <= 0 and penalty % 10 == 0 then
        config.input.resistancePenalty = penalty
    end
    if type(faces) == "number" and faces >= 0 and faces % 1 == 0 then
        -- PoB imports this counter as a placeholder. Clear any manual override
        -- only in the worker's active configuration so the live value wins.
        config.input.configBossFaceBroken = nil
        config.placeholder.configBossFaceBroken = faces
    end
    config:BuildModList()
    config:UpdateControls()
    config.modFlag = true
end

local function applySync(payload)
    powerJob, timelessJob = nil, nil
    local warnings = {}
    local jewelWarning
    if payload.jewels and payload.jewels ~= json.null then
        jewelWarning = updateJewels(payload.jewels)
    end
    local passiveCount
    if payload.passives and payload.passives ~= json.null then
        local ok, value = pcall(preparePassives, payload.passives)
        if ok then
            -- PoB can prune disconnected nodes during import. Restore just this
            -- spec so the same update can still apply gear, skills and level.
            local previous = build.spec:CreateUndoState()
            ok, value = pcall(value)
            if not ok then build.spec:RestoreUndoState(previous) end
        end
        if ok then
            passiveCount = value
        else
            local reason = tostring(value):gsub("^.-%]:%d+: ", "")
            table.insert(warnings, "Skipped passive tree: " .. reason)
        end
    end
    local slots = {}
    for slot in pairs(payload.gear or {}) do table.insert(slots, slot) end
    table.sort(slots) -- Validate offhands against the new main hand.
    for _, slot in ipairs(slots) do
        local ok, err = pcall(equip, slot, payload.gear[slot])
        syncedGear[slot] = ok and payload.gear[slot] ~= json.null and payload.gear[slot] or nil
        if not ok then table.insert(warnings, slot .. ": " .. tostring(err)) end
    end
    if payload.skills and payload.skills ~= json.null then latestSkills = payload.skills end
    local grantsChanged = #slots > 0 or passiveCount ~= nil
    if latestSkills and (grantsChanged or payload.skills and payload.skills ~= json.null) then
        -- PoB generates grants during calculation. Reapply the supports even
        -- when the gear/tree snapshot stabilized later than the skill snapshot.
        if grantsChanged then
            build.buildFlag = true
            runCallback("OnFrame")
            if launch.promptMsg then error(launch.promptMsg, 0) end
        end
        updateSkills(latestSkills, warnings)
    end
    if type(payload.level) == "number" and payload.level >= 1 and payload.level <= 100 then
        build.characterLevel = payload.level
        build.characterLevelAutoMode = false
        build.configTab:UpdateLevel()
        build.controls.characterLevel:SetText(payload.level)
    end
    updateCampaign(payload.campaign)
    build.buildFlag = true
    runCallback("OnFrame")
    if launch.promptMsg then error(launch.promptMsg, 0) end
    local result = description()
    result.weaponSet = build.itemsTab.activeItemSet.weaponSet
    result.skillSet = build.skillsTab:GetSocketGroupWeaponSet(build.skillsTab.socketGroupList[build.mainSocketGroup])
    result.resistancePenalty = build.configTab.input.resistancePenalty
    result.brokenFaces = build.configTab.placeholder.configBossFaceBroken
    result.passiveCount = passiveCount
    result.jewelWarning = jewelWarning
    result.jewelCount = 0
    for _, node in ipairs(build.latestTree.jewelSlots) do
        if (build.spec.jewels[node] or 0) > 0 then result.jewelCount = result.jewelCount + 1 end
    end
    if #warnings > 0 then result.warning = table.concat(warnings, "; ") end
    if payload.export then result.xml = assert(build:SaveDB("PoBCompare")) end
    return result
end

local function syncJson(text)
    assert(loaded, "No PoB build loaded")
    local payload = assert(json.decode(text, 1, json.null))
    -- Recover from calculation failures without leaving a half-applied build.
    local previous = assert(build:SaveDB("PoBCompare"))
    local ok, result = pcall(applySync, payload)
    if not ok then
        loadXml(previous)
        error(result, 0)
    end
    return result
end

function sync(text)
    return request(syncJson, text)
end
