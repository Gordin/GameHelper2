-- <copyright file="timeless.lua" company="None">
-- Copyright (c) None. All rights reserved.
-- </copyright>

-- Timeless Jewel calculations by FrZRyZe (https://github.com/FrZRyZe/poe2-timeless-jewels).
-- Ported from calculator.mjs and tinymt.mjs. The license is in timeless-LICENSE.txt.
local bxor, band, lshift, rshift, tobit = bit.bxor, bit.band, bit.lshift, bit.rshift, bit.tobit
local MAT1, MAT2, TMAT, RANGE = tobit(0x8f7011ee), tobit(0xfc78ff1f), tobit(0x3793fdff), 2 ^ 32

-- The low 32 bits of a product. A double cannot hold the full 64-bit result.
local function imul(a, b)
    a, b = a % RANGE, b % RANGE
    return tobit(((a % 65536) * b + (math.floor(a / 65536) * b % 65536) * 65536) % RANGE)
end

local state = {}
local function advance()
    local s0, s1, s2, y = state[0], state[1], state[2], state[3]
    local x = bxor(band(s0, 0x7fffffff), s1, s2)
    y = bxor(y, lshift(y, 1))
    x = bxor(x, rshift(x, 1), y)
    local odd = band(x, 1) == 1
    state[0] = s1
    state[1] = odd and bxor(s2, MAT1) or s2
    state[2] = bxor(y, lshift(x, 10), odd and MAT2 or 0)
    state[3] = x
end

local function seedGenerator(...)
    local keys, count = { ... }, select("#", ...)
    state[0], state[1], state[2], state[3] = 0, MAT1, MAT2, TMAT
    for j = 0, 11 do
        local i, near, far, last = j % 4, (j + 1) % 4, (j + 2) % 4, (j + 3) % 4
        if j < 8 then
            local t = bxor(state[i], state[near], state[last])
            local v = imul(bxor(t, rshift(t, 27)), 1664525)
            state[near] = tobit(state[near] + v)
            state[i] = tobit(v + i + (j == 0 and count or keys[j] or 0))
            state[far] = tobit(state[far] + state[i])
        else
            local t = tobit(state[i] + state[near] + state[last])
            local v = imul(bxor(t, rshift(t, 27)), 1566083941)
            state[near] = bxor(state[near], v)
            state[i] = tobit(v - i)
            state[far] = bxor(state[far], state[i])
        end
    end
    for _ = 1, 8 do advance() end
end

local function word()
    advance()
    local t = tobit(state[0] + rshift(state[2], 8))
    return bxor(state[3], t, band(t, 1) == 1 and TMAT or 0) % RANGE
end

local function below(limit)
    local stop = RANGE - RANGE % limit
    local value
    repeat value = word() until value < stop
    return value % limit
end

-- Weights in AlternatePassiveSkills order. PoB knows the stats but not the weights.
local timelessJewels = {
    [6] = {
        name = "Heroic Tragedy", min = 100, max = 8000, id = "kalguur_notable",
        line = "Remembrancing 100 songworthy deeds by the line of Vorana\nPassives in radius are Conquered by the Kalguur",
        weights = { 1000, 1000, 250, 1000, 500, 500, 500, 500, 500, 500, 500, 500, 250, 1000, 1000, 500, 500, 500, 500, 500, 500, 500, 500, 500, 500, 500, 1000, 500, 500, 500, 500, 500, 250, 500, 1000, 500, 500 },
    },
    [7] = {
        name = "Undying Hate", min = 79, max = 30977, id = "abyss_notable_", tribute = true,
        line = "Glorifying the defilement of 79 souls in tribute to Amanamu\nPassives in radius are Conquered by the Abyssals",
        weights = { 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 0, 100, 100, 100, 100, 100, 100, 100, 100 },
    },
}

local function timelessHidden(seed, kind, socketIndex)
    seedGenerator(seed, kind, 1, socketIndex, 0)
    return bxor(band(word(), 0xffff), 0x8000)
end

-- Returns the row of the replacement. The last row that passes its roll wins.
local function timelessChoose(nodeId, hidden, weights)
    seedGenerator(nodeId, hidden, 12345)
    below(101)
    local total, chosen = 0, nil
    for row, weight in ipairs(weights) do
        if weight > 0 then
            total = total + weight
            if below(total) < weight then chosen = row end
        end
    end
    return chosen
end

local timelessAttributes = { Strength = true, Dexterity = true, Intelligence = true, Attribute = true }

-- A copy with other stats. Real nodes in the worker's spec are never changed.
local function timelessCopy(node, from, extra)
    -- PoB's spec nodes inherit id and type from the tree through their metatable.
    local copy = setmetatable({}, getmetatable(node))
    for key, value in pairs(node) do copy[key] = value end
    copy.dn, copy.sd, copy.mods, copy.modKey = from.dn, from.sd, from.mods, from.modKey
    copy.keystoneMod = from.keystoneMod
    copy.modList = new("ModList"):ModList()
    -- PoB writes the weapon set into the mods, so nodes must not share them.
    for _, mod in ipairs(from.modList) do copy.modList:AddMod(copyTable(mod)) end
    if extra then copy.modList:AddMod(extra) end
    copy.conqueredBy, copy.finalModList = nil, nil
    return copy
end

local function timelessReachable(node)
    for _, id in ipairs(node.unlockConstraint and node.unlockConstraint.nodes or {}) do
        if not build.spec.nodes[id].alloc then return false end
    end
    return not node.variantRequirement or node.variantRequirement.effectId and build.spec:IsNodeVariantVisible(node)
end

-- Cheapest paths from the global tree and an optional new branch. PoB's own paths
-- ignore the branch to a socket that is not allocated yet. The rules match
-- PassiveSpec:GetAllocationPath without a weapon set.
local function timelessPaths(branch, depth)
    local distance, previous, queue = {}, {}, {}
    for _, node in pairs(build.spec.allocNodes) do
        if (node.allocMode or 0) == 0 then distance[node], queue[#queue + 1] = 0, node end
    end
    for _, node in ipairs(branch) do
        if not distance[node] then distance[node], queue[#queue + 1] = 0, node end
    end
    local head = 1
    while queue[head] do
        local node = queue[head]
        head = head + 1
        if distance[node] < depth and node.type ~= "Mastery" and timelessReachable(node) then
            for _, other in ipairs(node.linked) do
                if not distance[other] and not other.alloc and not other.ascendancyName and not node.ascendancyName
                    and other.type ~= "ClassStart" and other.type ~= "AscendClassStart" and timelessReachable(other) then
                    distance[other], previous[other] = distance[node] + 1, node
                    queue[#queue + 1] = other
                end
            end
        end
    end
    return distance, function(target)
        local path, node = {}, target
        while node and distance[node] > 0 do
            path[#path + 1] = node
            node = previous[node]
        end
        return path
    end
end

-- The jewel that is in the socket now. The number is missing for jewels without one.
local function timelessSocketed(id)
    local item = build.itemsTab.items[build.itemsTab.sockets[id].selItemId or 0]
    if not item then return nil end
    for _, jewel in pairs(timelessJewels) do
        local pattern = jewel.line:match("^%a+") .. "%D*(%d+)"
        for line in (item.raw or ""):gmatch("[^\r\n]+") do
            local seed = line:match(pattern)
            if seed then return { name = jewel.name, seed = tonumber(seed) } end
        end
    end
    return { name = item.title or item.name or "", seed = 0 }
end

-- One socket with its jewel, or the current tree when there is no socket.
local function timelessPlace(socket, branch, kind, budget, tools)
    local jewel, spec, legion = timelessJewels[kind], build.spec, {}
    for _, node in ipairs(spec.tree.legion.nodes) do legion[node.id] = node end
    local small = legion.abyss_small_tribute
    assert(small, "PoB has no tribute passive")
    local place = { branch = branch, budget = budget - #branch, notables = {}, keystones = 0, rows = {}, candidates = {} }
    local removed, fixed, radius, item, slotName = {}, {}, {}, nil, nil

    local function convert(node)
        if not jewel.tribute or node.type ~= "Normal" then return node end
        if node.isAttribute or timelessAttributes[node.dn] then
            return timelessCopy(node, node, modLib.createMod("Tribute", "BASE", 3, "Timeless Jewel"))
        end
        return timelessCopy(node, small)
    end

    if socket then
        place.id, place.current = socket.id, timelessSocketed(socket.id)
        slotName = build.itemsTab.sockets[socket.id].slotName
        item = new("Item"):Item("Rarity: UNIQUE\n" .. jewel.name .. "\nTimeless Jewel\nRadius: Very Large\n" .. jewel.line .. "\nHistoric")
        item:BuildModList()
        radius = socket.nodesInRadius and socket.nodesInRadius[item.jewelRadiusIndex] or {}
        for id in pairs(radius) do
            local node = spec.allocNodes[id]
            if node and not node.ascendancyName and node.type ~= "Socket" and node.type ~= "ClassStart" then
                if node.type == "Notable" then
                    place.notables[#place.notables + 1] = node
                    removed[node] = true
                elseif node.type == "Keystone" then
                    -- The replacement depends on the leader, which the seed does not tell.
                    place.keystones = place.keystones + 1
                    removed[node] = true
                elseif jewel.tribute and node.type == "Normal" then
                    removed[node] = true
                    fixed[convert(node)] = true
                elseif node.conqueredBy then
                    -- Another Timeless Jewel is socketed here and would be replaced.
                    removed[node] = true
                    fixed[timelessCopy(node, spec.tree.nodes[id])] = true
                end
            end
        end
        table.sort(place.notables, function(a, b) return a.id < b.id end)
        for row, weight in ipairs(jewel.weights) do
            if weight > 0 then
                place.rows[row] = legion[jewel.id .. row]
                assert(place.rows[row], "PoB has no passive " .. jewel.id .. row)
            end
        end
    end

    -- rows maps notables in range to a replacement, or false to keep their own stats.
    -- Without an entry they count as empty.
    function place.override(rows, nodes)
        local added = {}
        for node in pairs(fixed) do added[node] = true end
        for node, row in pairs(rows) do added[row and timelessCopy(node, place.rows[row]) or node] = true end
        for _, list in ipairs({ branch, nodes }) do
            for _, node in ipairs(list) do
                if not radius[node.id] then added[node] = true
                elseif node.type == "Normal" then added[convert(node)] = true
                elseif node.type == "Socket" then added[node] = true end
            end
        end
        return { repSlotName = slotName, repItem = item, removeNodes = removed, addNodes = added }
    end
    function place.gain(rows, nodes) return tools.score(tools.calculate(place.override(rows, nodes))) end

    -- Targets worth points. A path can cross other notables in range, which change as well.
    local distance, pathTo = timelessPaths(branch, place.budget)
    local granted = build.calcsTab.mainEnv.grantedPassives
    local onBranch = {}
    for _, node in ipairs(branch) do
        onBranch[node] = true
        if radius[node.id] and node.type == "Notable" then place.notables[#place.notables + 1] = node end
    end
    for node, cost in pairs(distance) do
        if cost > 0 and (node.type == "Notable" or node.type == "Keystone" and not radius[node.id])
            and not granted[node.id] and node.modKey ~= "" and node.id < 65536 and not node.unlockConstraint then
            local candidate = { node = node, path = pathTo(node), notes = {}, usable = true }
            for _, step in ipairs(candidate.path) do
                if radius[step.id] and step.type == "Notable" then candidate.notes[#candidate.notes + 1] = step end
                if radius[step.id] and step.type == "Keystone" then candidate.usable = false end
                if radius[step.id] then candidate.touched = true end
            end
            if candidate.usable then place.candidates[#place.candidates + 1] = candidate end
        end
    end
    table.sort(place.candidates, function(a, b) return a.node.id < b.node.id end)
    return place
end

local function timelessBetter(a, b)
    if a.rate ~= b.rate then return a.rate > b.rate end
    return a.node.id < b.node.id
end

-- Spends the budget on the best value per point. Shared steps are paid only once.
local function timelessSpend(limit, always, changing)
    local picks, taken, used, sum = {}, {}, 0, 0
    local i, j = 1, 1
    while used < limit and (always[i] or changing[j]) do
        local candidate
        if not changing[j] or always[i] and timelessBetter(always[i], changing[j]) then
            candidate, i = always[i], i + 1
        else
            candidate, j = changing[j], j + 1
        end
        if not taken[candidate.node] then
            local cost = 0
            for _, step in ipairs(candidate.path) do if not taken[step] then cost = cost + 1 end end
            if used + cost <= limit then
                for _, step in ipairs(candidate.path) do taken[step] = true end
                used, sum = used + cost, sum + candidate.worth
                picks[#picks + 1] = candidate
            end
        end
    end
    return picks, sum, used
end

local function timelessNodes(picks)
    local nodes, seen = {}, {}
    for _, candidate in ipairs(picks) do
        for _, step in ipairs(candidate.path) do
            if not seen[step] then
                seen[step] = true
                nodes[#nodes + 1] = step
            end
        end
    end
    return nodes
end

local function timelessArray(list) return setmetatable(list, { __jsontype = "array" }) end

-- The order in which a row is built up: jewel, passives you have, then each new passive
-- from the tree outwards. Every step gets its own change and all steps add up to the row.
local function timelessSteps(place, combo)
    local steps, seen = { { id = place.id, kind = "socket" } }, {}
    for _, node in ipairs(place.notables) do
        steps[#steps + 1] = { id = node.id, node = node, kind = "owned", name = node.dn, row = combo.rows[node] }
        seen[node] = true
    end
    for _, node in ipairs(place.branch) do
        if seen[node] then
            for _, step in ipairs(steps) do if step.node == node then step.kind = "new" end end
        elseif node.id ~= place.id then
            -- Paid together with the socket, so it has no value of its own.
            steps[1].path = steps[1].path or {}
            table.insert(steps[1].path, node)
        end
        seen[node] = true
    end
    local targets = {}
    for _, candidate in ipairs(combo.picks) do targets[candidate.node] = true end
    for _, candidate in ipairs(combo.picks) do
        for i = #candidate.path, 1, -1 do
            local node = candidate.path[i]
            if not seen[node] then
                seen[node] = true
                local row = combo.rows[node]
                steps[#steps + 1] = {
                    id = node.id, node = node, name = node.dn, row = row, added = true,
                    kind = (row or targets[node]) and "new" or "path",
                }
            end
        end
    end
    return steps
end

-- The build after the first count steps.
local function timelessState(place, steps, count)
    local rows, nodes = {}, {}
    for i = 2, #steps do
        local step = steps[i]
        if not step.added then rows[step.node] = i <= count and step.row or false
        elseif i <= count then
            nodes[#nodes + 1] = step.node
            if step.row then rows[step.node] = step.row end
        end
    end
    return place.override(rows, nodes)
end

local function timelessRow(place, combo)
    local nodes = timelessNodes(combo.picks)
    return {
        socket = place.id, count = combo.count, gain = place.gain(combo.rows, nodes), keystones = place.keystones,
        points = #place.branch + #nodes, newSocket = #place.branch > 0, seeds = timelessArray(combo.seeds),
        same = combo.same or combo.count, current = place.current,
    }
end

-- Every jewel socket within the budget that has a notable in range.
local function timelessPlaces(kind, budget, tools)
    local places, index = {}, {}
    for position, id in ipairs(build.latestTree.jewelSlots) do index[id] = position - 1 end
    local distance, pathTo = timelessPaths({}, budget)
    for id, slot in pairs(build.itemsTab.sockets) do
        local node = build.spec.nodes[id]
        if node and index[id] and slot.slotName and node.type == "Socket" and not node.ascendancyName and distance[node] then
            local place = timelessPlace(node, pathTo(node), kind, budget, tools)
            local useful = #place.notables > 0
            for _, candidate in ipairs(place.candidates) do useful = useful or #candidate.notes > 0 end
            if useful then places[#places + 1] = place end
        end
    end
    table.sort(places, function(a, b) return a.id < b.id end)
    return places, index
end

-- Adds the change of every single step to a row.
local function timelessExplain(row, detail, tools)
    detail.steps = timelessSteps(detail.place, detail.combo)
    local before, list = 0, {}
    for count, item in ipairs(detail.steps) do
        local after = tools.score(tools.calculate(timelessState(detail.place, detail.steps, count)))
        list[count] = {
            id = item.id, kind = item.kind, name = item.name or "", gain = after - before,
            to = item.row and detail.place.rows[item.row].dn or nil,
        }
        before = after
    end
    for _, node in ipairs(detail.steps[1].path or {}) do
        list[#list + 1] = { id = node.id, kind = "path", name = node.dn, gain = 0 }
    end
    row.steps = timelessArray(list)
end

-- One line per notable: what it gives now, what the best number makes of it and what it costs.
local function timelessNotables(job, kind, seed, budget, tools)
    local jewel = timelessJewels[kind]
    local first, last = seed > 0 and seed or jewel.min, seed > 0 and seed or jewel.max
    local places, index = timelessPlaces(kind, budget, tools)
    local function step()
        job.index = job.index + 1
        coroutine.yield()
    end
    local possible, known, order = 0, {}, {}
    for _ in pairs(places[1] and places[1].rows or {}) do possible = possible + 1 end
    for _, place in ipairs(places) do
        place.entries = {}
        for _, node in ipairs(place.notables) do
            place.entries[#place.entries + 1] = { node = node, points = #place.branch }
        end
        for _, candidate in ipairs(place.candidates) do
            if candidate.notes[1] == candidate.node then
                place.entries[#place.entries + 1] = { node = candidate.node, points = #place.branch + #candidate.path, pick = candidate }
            end
        end
        job.total = job.total + #place.entries * 2 + possible + math.ceil((last - first + 1) / 250)
    end

    for _, place in ipairs(places) do
        local owned = {}
        for _, node in ipairs(place.notables) do owned[node] = false end
        -- The gain with one notable empty, with its own stats or replaced. Everything else stays.
        local function gain(entry, row)
            local rows, nodes = {}, {}
            for node in pairs(owned) do rows[node] = false end
            if entry.pick then
                for i = #entry.pick.path, 1, -1 do
                    nodes[#nodes + 1] = entry.pick.path[i]
                    if entry.pick.path[i] ~= entry.node then
                        for _, note in ipairs(entry.pick.notes) do
                            if note == entry.pick.path[i] then rows[note] = false end
                        end
                    end
                end
            end
            rows[entry.node] = row
            return place.gain(rows, nodes)
        end

        -- Rank the replacements once per socket, then calculate the leaders for each notable.
        local ranking, value, sample = {}, {}, place.entries[1]
        for row in pairs(place.rows) do
            value[row] = gain(sample, row)
            ranking[#ranking + 1] = row
            step()
        end
        table.sort(ranking, function(a, b)
            if value[a] ~= value[b] then return value[a] > value[b] end
            return a < b
        end)
        for _, entry in ipairs(place.entries) do
            entry.empty = gain(entry, nil)
            entry.before = gain(entry, false) - entry.empty
            step()
            if seed > 0 then
                entry.row = timelessChoose(entry.node.id, timelessHidden(seed, kind, index[place.id]), jewel.weights)
                entry.after = gain(entry, entry.row) - entry.empty
            else
                for i = 1, math.min(4, #ranking) do
                    local after = gain(entry, ranking[i]) - entry.empty
                    if not entry.after or after > entry.after then entry.row, entry.after = ranking[i], after end
                end
            end
            entry.seeds, entry.count = {}, 0
            step()
        end

        -- Of all numbers with that replacement, prefer those that treat your other passives well.
        for from = first, last, 250 do
            for number = from, math.min(from + 249, last) do
                local hidden, result, sum = timelessHidden(number, kind, index[place.id]), {}, 0
                for _, node in ipairs(place.notables) do
                    result[node] = timelessChoose(node.id, hidden, jewel.weights)
                    sum = sum + value[result[node]]
                end
                for _, entry in ipairs(place.entries) do
                    if (result[entry.node] or timelessChoose(entry.node.id, hidden, jewel.weights)) == entry.row then
                        entry.count = entry.count + 1
                        entry.seeds[#entry.seeds + 1] = { number = number, sum = sum }
                    end
                end
            end
            step()
        end
        for _, entry in ipairs(place.entries) do
            entry.place = place
            local other = known[entry.node]
            if #entry.seeds > 0 and (not other or entry.after - entry.before > other.after - other.before + 1e-6
                or math.abs(entry.after - entry.before - other.after + other.before) <= 1e-6 and entry.points < other.points) then
                known[entry.node] = entry
            end
        end
    end

    for _, entry in pairs(known) do order[#order + 1] = entry end
    local unit = math.max(job.base / 1000, 1e-6)
    table.sort(order, function(a, b)
        -- Changes that look the same in the list are ordered by their cost.
        local x, y = math.floor((a.after - a.before) / unit + 0.5), math.floor((b.after - b.before) / unit + 0.5)
        if x ~= y then return x > y end
        if a.points ~= b.points then return a.points < b.points end
        return a.node.id < b.node.id
    end)
    for i = #order, 81, -1 do order[i] = nil end
    job.total = job.index + #order
    job.shown, job.notables = {}, {}
    for i, entry in ipairs(order) do
        table.sort(entry.seeds, function(a, b)
            if a.sum ~= b.sum then return a.sum > b.sum end
            return a.number < b.number
        end)
        local place, seeds, rows, same = entry.place, {}, {}, 0
        -- These numbers agree on one passive only. Find those that agree with the best
        -- number on every passive of this line and list them first.
        local function outcome(number)
            local hidden, key = timelessHidden(number, kind, index[place.id]), {}
            for _, list in ipairs({ place.notables, entry.pick and entry.pick.notes or {} }) do
                for _, node in ipairs(list) do key[#key + 1] = timelessChoose(node.id, hidden, jewel.weights) end
            end
            return table.concat(key, ",")
        end
        local wanted, top = outcome(entry.seeds[1].number), entry.seeds[1].sum
        for _, number in ipairs(entry.seeds) do
            number.same = number.sum == top and outcome(number.number) == wanted
            if number.same then same = same + 1 end
        end
        table.sort(entry.seeds, function(a, b)
            if a.same ~= b.same then return a.same end
            if a.sum ~= b.sum then return a.sum > b.sum end
            return a.number < b.number
        end)
        for n = 1, math.min(40, #entry.seeds) do seeds[n] = entry.seeds[n].number end
        local hidden = timelessHidden(seeds[1], kind, index[place.id])
        for _, node in ipairs(place.notables) do rows[node] = timelessChoose(node.id, hidden, jewel.weights) end
        for _, node in ipairs(entry.pick and entry.pick.notes or {}) do
            rows[node] = timelessChoose(node.id, hidden, jewel.weights)
        end
        -- The whole tree with this one number, for the click on the line.
        local combo = { picks = { entry.pick }, rows = rows, seeds = seeds, count = entry.count, same = same }
        local row = timelessRow(place, combo)
        row.id = i
        job.shown[i] = row
        job.details[row] = { place = place, combo = combo }
        timelessExplain(row, job.details[row], tools)
        job.notables[i] = {
            id = entry.node.id, name = entry.node.dn, to = place.rows[entry.row].dn, before = entry.before,
            after = entry.after, points = entry.points, taken = entry.node.alloc and true or false, row = row,
        }
        step()
    end
end

-- Keeps the best combinations while all numbers pass by.
local function timelessBoard(limit, size)
    local board = { limit = limit, size = size, order = {}, floor = -math.huge }
    local combos = {}
    function board.add(place, rolling, result, picks, sum, number)
        local rows, key = {}, {}
        for _, node in ipairs(place.notables) do rows[node] = result[node] end
        for _, candidate in ipairs(picks) do
            key[#key + 1] = candidate.node.id
            for _, node in ipairs(candidate.notes) do rows[node] = result[node] end
        end
        for _, node in ipairs(rolling) do key[#key + 1] = rows[node] or "-" end
        key = table.concat(key, ",")
        local combo = combos[key]
        if not combo then
            combo = { key = key, picks = picks, rows = rows, sum = sum, seeds = {}, count = 0 }
            combos[key] = combo
            board.order[#board.order + 1] = combo
        end
        combo.count = combo.count + 1
        if #combo.seeds < 40 then combo.seeds[#combo.seeds + 1] = number end
    end
    function board.prune()
        local order = board.order
        table.sort(order, function(a, b)
            if a.sum ~= b.sum then return a.sum > b.sum end
            return a.seeds[1] < b.seeds[1]
        end)
        for i = #order, size + 1, -1 do
            combos[order[i].key] = nil
            order[i] = nil
        end
        if #order == size then board.floor = order[size].sum end
    end
    return board
end

-- Yields after each unit of work. The caller decides how long one slice may take.
local function timelessWork(job, kind, seed, budget, tools)
    local jewel = timelessJewels[kind]
    local first, last = seed > 0 and seed or jewel.min, seed > 0 and seed or jewel.max
    local chunks, best = math.ceil((last - first + 1) / 250), seed > 0 and 1 or 30
    local few = math.min(best, 3)
    local function step()
        job.index = job.index + 1
        coroutine.yield()
    end

    local places, index = timelessPlaces(kind, budget, tools)
    local plain = timelessPlace(nil, {}, kind, budget, tools)
    local possible = 0
    for _, weight in ipairs(jewel.weights) do if weight > 0 then possible = possible + 1 end end
    job.total = #plain.candidates
    for _, place in ipairs(places) do
        place.samples = {}
        for _, node in ipairs(place.notables) do
            place.samples[node.allocMode or 0] = place.samples[node.allocMode or 0] or node
        end
        for _, candidate in ipairs(place.candidates) do
            if not place.samples[0] then place.samples[0] = candidate.notes[1] end
        end
        for _ in pairs(place.samples) do job.total = job.total + possible end
        job.total = job.total + #place.candidates + chunks + best + (budget - #place.branch) * few
    end

    -- What the same points give without the jewel. Otherwise a row looks better than it is.
    local shared = {}
    local function measure(place, empty)
        local always = {}
        for _, candidate in ipairs(place.candidates) do
            -- A new socket replaces nothing, so paths outside its range keep the value
            -- they have in the current tree. Allocated sockets lose a jewel and differ.
            local known = #place.branch > 0 and not candidate.touched and shared[candidate.node]
            if known and known.length == #candidate.path then
                candidate.value = known.value
            else
                candidate.value = place.gain({}, candidate.path) - empty
                if place == plain then shared[candidate.node] = { length = #candidate.path, value = candidate.value } end
            end
            if #candidate.notes == 0 and candidate.value > 0 then
                candidate.worth, candidate.rate = candidate.value, candidate.value / #candidate.path
                always[#always + 1] = candidate
            end
            step()
        end
        table.sort(always, timelessBetter)
        return always
    end
    local always, reference = measure(plain, 0), { gain = 0, points = 0, names = {}, steps = {} }
    for points = 0, budget do
        local picks, _, used = timelessSpend(points, always, {})
        local gain = #picks > 0 and plain.gain({}, timelessNodes(picks)) or 0
        if gain > reference.gain then
            reference.gain, reference.points, reference.names = gain, used, {}
            for i, candidate in ipairs(picks) do reference.names[i] = candidate.node.dn end
        end
        reference.steps[points + 1] = reference.gain
    end
    timelessArray(reference.names)
    timelessArray(reference.steps)
    job.reference = reference

    for _, place in ipairs(places) do
        -- Value each path and each replacement alone to find the promising numbers.
        local empty = place.gain({}, {})
        local always, value = measure(place, empty), {}
        for mode, node in pairs(place.samples) do
            value[mode] = {}
            for row in pairs(place.rows) do
                value[mode][row] = place.gain({ [node] = row }, {}) - empty
                step()
            end
        end
        local rolling, known = {}, {}
        local function roll(node)
            if not known[node] then
                known[node] = true
                rolling[#rolling + 1] = node
            end
        end
        for _, node in ipairs(place.notables) do roll(node) end
        for _, candidate in ipairs(place.candidates) do
            for _, node in ipairs(candidate.notes) do roll(node) end
        end

        -- One board for the whole budget and a small one for each smaller number of points.
        local boards = {}
        for points = #place.branch, budget do
            boards[#boards + 1] = timelessBoard(points - #place.branch, points == budget and best or few)
            local _, plainSum = timelessSpend(points - #place.branch, always, {})
            boards[#boards].plain = plainSum
        end
        for from = first, last, 250 do
            for number = from, math.min(from + 249, last) do
                local hidden, result = timelessHidden(number, kind, index[place.id]), {}
                for _, node in ipairs(rolling) do result[node] = timelessChoose(node.id, hidden, jewel.weights) end
                local changing, sum = {}, 0
                for _, node in ipairs(place.notables) do sum = sum + value[node.allocMode or 0][result[node]] end
                for _, candidate in ipairs(place.candidates) do
                    if #candidate.notes > 0 then
                        local worth = candidate.value
                        for _, node in ipairs(candidate.notes) do worth = worth + value[0][result[node]] end
                        candidate.worth, candidate.rate = worth, worth / #candidate.path
                        if worth > 0 then changing[#changing + 1] = candidate end
                    end
                end
                table.sort(changing, timelessBetter)
                local extra = 0
                for _, candidate in ipairs(changing) do extra = extra + candidate.worth end
                local rate = math.max(always[1] and always[1].rate or 0, changing[1] and changing[1].rate or 0)
                for _, board in ipairs(boards) do
                    -- Most numbers cannot reach the board even if every point gave the best rate
                    -- or every changed passive came for free. Skip those early.
                    local reach = math.min(rate * board.limit, board.plain + extra)
                    local picks, more
                    if sum + reach >= board.floor then picks, more = timelessSpend(board.limit, always, changing) end
                    if picks and sum + more >= board.floor then board.add(place, rolling, result, picks, sum + more, number) end
                end
            end
            for _, board in ipairs(boards) do board.prune() end
            step()
        end
        -- Passives influence each other, so the leaders are calculated together.
        local seen = {}
        for _, board in ipairs(boards) do
            for i = 1, board.size do
                local combo = board.order[i]
                if combo and not seen[combo.key] then
                    seen[combo.key] = true
                    local row = timelessRow(place, combo)
                    job.found[#job.found + 1] = row
                    job.details[row] = { place = place, combo = combo }
                end
                step()
            end
        end
    end
    table.sort(job.found, function(a, b)
        if a.gain ~= b.gain then return a.gain > b.gain end
        if a.socket ~= b.socket then return a.socket < b.socket end
        return a.seeds[1] < b.seeds[1]
    end)
    -- The best row for each number of points, as long as more points still help.
    local cheap, shown = {}, {}
    for _, row in ipairs(job.found) do
        if not cheap[row.points] then cheap[row.points] = row end
    end
    job.steps = {}
    local top = -math.huge
    for points = 0, budget do
        local row = cheap[points]
        if row and row.gain > top then
            top = row.gain
            job.steps[#job.steps + 1] = row
            shown[#shown + 1] = row
        end
    end
    for i = #job.found, 26, -1 do job.found[i] = nil end
    for _, row in ipairs(job.found) do if not isValueInArray(shown, row) then shown[#shown + 1] = row end end
    job.shown = shown
    job.total = job.index + #shown
    for id, row in ipairs(shown) do
        row.id = id
        local detail = job.details[row]
        timelessExplain(row, detail, tools)
        step()
    end
end

local function startTimeless(key, stat, base, kind, seed, budget, single, tools)
    local jewel = timelessJewels[kind]
    if seed ~= 0 and (seed < jewel.min or seed > jewel.max) then
        error(jewel.name .. " uses numbers from " .. jewel.min .. " to " .. jewel.max .. ".", 0)
    end
    local job = { key = key, jewel = jewel.name, stat = stat, base = base, index = 0, total = 0, found = {}, details = {} }
    job.thread = coroutine.create(function() (single and timelessNotables or timelessWork)(job, kind, seed, math.min(budget, 20), tools) end)
    return job
end

local function timelessSlice(job)
    local stop = os.clock() + 0.1
    while coroutine.status(job.thread) ~= "dead" do
        local ok, message = coroutine.resume(job.thread)
        if not ok then error(message, 0) end
        if os.clock() >= stop then break end
    end
    if not job.result and coroutine.status(job.thread) == "dead" then
        job.result = job.found
    end
    return { power = {
        key = job.key, stat = job.stat, base = job.base, checked = job.index, total = job.total,
        reference = job.result and job.reference or nil,
        steps = job.result and job.steps and timelessArray(job.steps) or nil,
        notables = job.result and job.notables and timelessArray(job.notables) or nil,
        seeds = job.result and setmetatable(job.result, { __jsontype = "array" }) or nil,
    } }
end

-- Tooltip for a passive or socket of a finished row: its own change, then the whole row.
local function timelessTooltip(job, id, number, stats)
    for _, row in ipairs(job and job.result and job.shown or {}) do
        if row.id == number then
            local detail = job.details[row]
            local calculate, baseline = build.calcsTab:GetMiscCalculator(build)
            for count, item in ipairs(detail.steps) do
                if item.id == id then
                    local before = count > 1 and calculate(timelessState(detail.place, detail.steps, count - 1)) or baseline
                    local header = "^7This passive changes:"
                    if count == 1 then header = "^7Swapping the jewel changes:"
                    elseif item.row then
                        local passive = detail.place.rows[item.row]
                        stats:AddLine(16, "^7" .. item.name .. " becomes " .. passive.dn .. " (" .. job.jewel .. " " .. row.seeds[1] .. ")")
                        for _, line in ipairs(passive.sd) do stats:AddLine(16, "^x8888FF" .. line) end
                    end
                    build:AddStatComparesToTooltip(stats, before, calculate(timelessState(detail.place, detail.steps, count)), header)
                end
            end
            build:AddStatComparesToTooltip(stats, baseline, calculate(timelessState(detail.place, detail.steps, #detail.steps)),
                "^7Everything in this row together (" .. row.points .. " points):")
            return { lines = stats.lines, compared = true }
        end
    end
    return { lines = timelessArray({}), compared = false }
end
