local core, optional = assert(arg[1]), assert(arg[3])
local function module(root, name)
    local env = setmetatable({}, {__index = _G})
    local chunk = assert(loadfile(root .. "/" .. name .. ".script"))
    setfenv(chunk, env)
    chunk()
    return env
end

local saved, frame, current_level, events, action = {}, 0, "l01_escape", {}
local objects, spawned, releases, next_id = {}, {}, {}, 100
local paused = false
USE_MARSHAL = true
anomaly_donation_bridge_common = module(core, "anomaly_donation_bridge_common")
anomaly_donation_bridge_props = module(core, "anomaly_donation_bridge_props")
local props = anomaly_donation_bridge_props
alife_storage_manager = {get_state = function() return saved end}
function RegisterScriptCallback(name, callback) events[name] = callback end
function device() return {frame = frame, f_time_delta = .016, is_paused = function() return paused end} end
function vector() return {set = function(_, x, y, z) return {x = x, y = y, z = z} end} end
function getFS() return {exist = function(_, alias, path) return alias == "$game_meshes$" and not path:find("missing") end} end
db = {actor = {
    alive = function() return true end, is_talking = function() return false end,
    get_current_holder = function() return nil end,
    position = function() return vector():set(10, 4, 15) end,
    level_vertex_id = function() return 70 end, game_vertex_id = function() return 8 end
}}

local definitions = {
    crate = {class = "P_DSTRBL", visual = "dynamics\\box\\box_wood_01.ogf", ["$spawn"] = "dynamic_objects\\box\\crate"},
    chair = {class = "O_PHYSIC", visual = "dynamics\\chair.ogf", ["$spawn"] = "dynamic_objects\\chair"},
    barrel = {class = "S_EXPLO", visual = "dynamics\\barrel.ogf",
        ["$spawn"] = "weapons\\explosive\\barrel", can_take = false, blast = "5"},
    scripted = {class = "O_PHYS_S", visual = "dynamics\\doll.ogf",
        ["$spawn"] = "dynamic_objects\\doll", script_binding = "mod_behavior.init"},
    trapped_prop = {class = "P_DSTRBL", visual = "dynamics\\prop.ogf", ["$spawn"] = "dynamic_objects\\prop", blast_r = "3"},
    anchored = {class = "O_DSTR_S", visual = "dynamics\\chair.ogf", ["$spawn"] = "dynamic_objects\\chair", fixed_bones = "link"},
    missing = {class = "O_PHYSIC", visual = "dynamics\\missing.ogf", ["$spawn"] = "dynamic_objects\\missing"}
}
local ini = {
    section_exist = function(_, id) return definitions[id] ~= nil end,
    line_exist = function(_, id, key) return definitions[id] and definitions[id][key] ~= nil end,
    r_string = function(_, id, key) return definitions[id][key] end,
    r_bool = function(_, id, key) return definitions[id][key] end
}
function system_ini() return ini end
anomaly_donation_bridge_catalog = {
    snapshot = function() return {revision = "fixture-live"} end,
    validate_section = function(selection, key, kind)
        if selection.catalog_revision ~= "fixture-live" then return nil, "catalog_revision_mismatch" end
        local entry = props.classify(ini, selection[key])
        if not entry or not entry.available or entry.kind ~= kind then return nil, "invalid_fixture_prop" end
        return entry
    end
}
anomaly_donation_bridge_registry = module(core, "anomaly_donation_bridge_registry")
local action_id = "hardcoon.adb.object_rain"

-- Match the stock packet fields and write order. An optional local reference
-- file lets this same fixture exercise the game's actual codec functions.
function net_packet()
    local packet = {data = {}, cursor = 1}
    function packet:w_begin() self.data = {} end
    function packet:r_seek(offset) assert(offset == 2); self.cursor = 1 end
    function packet:r_elapsed() return #self.data - self.cursor + 1 end
    function packet:w_tell() return #self.data + 2 end
    for _, wire in ipairs({"u16", "u8", "s32", "float", "stringZ"}) do
        packet["w_" .. wire] = function(self, value)
            assert(value ~= nil)
            self.data[#self.data + 1] = {wire, value}
        end
        packet["r_" .. wire] = function(self)
            local field = assert(self.data[self.cursor])
            assert(field[1] == wire)
            self.cursor = self.cursor + 1
            return field[2]
        end
    end
    return packet
end
local fields = {
    {"cse_alife_object", {"game_vertex_id", "u16", 8}, {"distance", "float", 1}, {"direct_control", "s32", 1},
        {"level_vertex_id", "s32", 70}, {"object_flags", "s32", 9}, {"custom_data", "stringZ", ""},
        {"story_id", "s32", -1}, {"spawn_story_id", "s32", -1}},
    {"cse_visual", {"visual_name", "stringZ", "dynamics\\chair.ogf"}, {"visual_flags", "u8", 0}},
    {"cse_ph_skeleton", {"skeleton_name", "stringZ", ""}, {"skeleton_flags", "u8", 0}, {"source_id", "u16", 65535}},
    {"cse_alife_object_physic", {"physic_type", "s32", 3}, {"mass", "float", 10}, {"fixed_bones", "stringZ", ""}}
}
utils_stpk = {}
for _, group in ipairs(fields) do
    utils_stpk["parse_" .. group[1] .. "_properties_packet"] = function(data, packet)
        for i = 2, #group do
            local field = group[i]
            data[field[1]] = packet["r_" .. field[2]](packet)
        end
    end
    utils_stpk["fill_" .. group[1] .. "_properties_packet"] = function(data, packet)
        for i = 2, #group do
            local field = group[i]
            packet["w_" .. field[2]](packet, data[field[1]])
        end
    end
end
if arg[4] then
    local stock = setmetatable({}, {__index = _G})
    local chunk = assert(loadfile(arg[4]))
    setfenv(chunk, stock)
    chunk()
    utils_stpk = stock
end

local function make_object(id, section, position)
    local record = {id = id, parent_id = 65535, pos = position, born = frame, map = current_level, native = {}}
    for _, group in ipairs(fields) do
        for index = 2, #group do
            local field = group[index]
            record.native[field[1]] = field[3]
        end
    end
    function record:name() return section .. id end
    function record:section_name() return section end
    function record:STATE_Write(packet)
        for _, group in ipairs(fields) do utils_stpk["fill_" .. group[1] .. "_properties_packet"](self.native, packet) end
    end
    function record:STATE_Read(packet, size)
        assert(size == packet:w_tell())
        local previous = self.native
        for _, group in ipairs(fields) do utils_stpk["parse_" .. group[1] .. "_properties_packet"](self.native, packet) end
        assert(packet:r_elapsed() == 0 and previous == self.native and self.native.mass == 10)
    end
    function record:spawn_ini()
        local value = self.native.custom_data:match("^%[adb_object_rain%]\ntoken = ([%w.:%-]+)\n$")
        return {
            section_exist = function(_, key) return key == "adb_object_rain" and value ~= nil end,
            line_exist = function(_, _, key) return key == "token" and value ~= nil end,
            r_string = function() return value end
        }
    end
    record.client = {
        name = function() return record:name() end, section = function() return section end,
        parent = function() return nil end, position = function() return record.pos end,
        force_set_position = function(_, target)
            assert(frame >= record.born + 2, "Position set before the shell was ready")
            record.pos, record.drop_y = target, target.y
        end,
        get_physics_shell = function()
            if frame < record.born + 2 then return nil end
            return {get_elements_number = function() return 1 end,
                apply_force = function(_, x, y, z) assert(x == 0 and y < 0 and z == 0); record.falling = true end}
        end,
        explode = function() error("Ordinary props must never detonate") end
    }
    objects[id] = record
    return record
end
level = {present = function() return true end, name = function() return current_level end,
    object_by_id = function(id)
        local entry = objects[id]
        if entry and entry.map == current_level then return entry.client end
    end}
local sim = {
    object = function(_, id) return objects[id] end,
    create = function(_, section, position, lvid, gvid)
        assert(section ~= "barrel" and lvid == 70 and gvid == 8 and position.y <= 10)
        next_id = next_id + 1
        local record = make_object(next_id, section, position)
        spawned[#spawned + 1] = record
        return record
    end,
    release = function(_, server)
        assert(objects[server.id] == server and server.native.custom_data ~= "")
        releases[#releases + 1] = server
        server.destroy_frame = frame + (server.map == current_level and 2 or 0)
    end
}
function alife() return sim end
local function tick()
    frame = frame + 1
    for id, record in pairs(objects) do
        if record.destroy_frame and frame >= record.destroy_frame then objects[id] = nil
        elseif record.falling then record.pos.y = record.pos.y - 1 end
    end
    action.update()
end
local function run_until_done()
    for _ = 1, 850 do
        if not saved.adb_object_rain_v1 or not saved.adb_object_rain_v1.pending and not saved.adb_object_rain_v1.clearing then return end
        tick()
    end
    error("Rain did not finish")
end

module(optional, "anomaly_donation_bridge_effect_hardcoon_adb_object_rain").on_game_start()
action = assert(anomaly_donation_bridge_registry.get(action_id))
assert(action.is_supported())
assert(props.classify(ini, "chair").category == "non_explosive_props")
assert(props.classify(ini, "barrel").category == "explosive_props")
for _, section in ipairs({"barrel", "scripted", "trapped_prop", "anchored", "missing"}) do
    local accepted, status = action.can_execute({command = {command_id = "reject"}},
        {prop_sections = section, catalog_revision = "fixture-live"})
    assert(not accepted and status == "rejected")
end
local function start(id, single_type, count)
    local context = {command = {command_id = id}}
    assert(action.can_execute(context, {prop_sections = "crate,chair", catalog_revision = "fixture-live",
        random_object = single_type, count = count}))
    assert(action.execute(context) == "executed")
end
local function clear()
    local manual = {command = {donation_id = "manual:object-rain-cleanup:" .. string.rep("a", 32)}}
    assert(action.is_object_rain_cleanup(manual, {cleanup_created_objects = "true"}))
    manual.command.safe_zone_required = true
    return anomaly_donation_bridge_registry.dispatch(action_id, manual, {cleanup_created_objects = "true"},
        function() error("Cleanup must bypass the donation batch") end)
end
assert(not action.is_object_rain_cleanup({command = {donation_id = "pay:fixture"}}, {cleanup_created_objects = "true"}))
local real_random = math.random
local calls = 0
math.random = function(limit) assert(limit == 2); calls = calls + 1; return calls % 3 == 1 and 1 or 2 end
start("rain1", "false")
math.random = real_random
assert(calls == 9, "Unchecked object rain must pick a type once per object")
for _ = 1, 16 do tick() end
assert(#spawned > 0 and #spawned < 9)
events.save_state(saved)
action.on_game_load()
run_until_done()
assert(#spawned == 9, "Saved progress spawned duplicate objects")
for index, server in ipairs(spawned) do
    assert(server.drop_y == 54 and server.pos.y < server.drop_y and server.native.custom_data:find("rain1%-" .. index))
    assert(server:section_name() == (index % 3 == 1 and "crate" or "chair"))
end

local reused = make_object(spawned[1].id, "crate", vector():set(0, 4, 0))
local map_prop = make_object(80, "chair", vector():set(0, 4, 0))
current_level = "l02_garbage"
assert(clear() == "executed")
tick()
-- Reload partway through the cleanup and include objects on the other map.
action.on_game_load()
run_until_done()
assert(#releases == 8 and objects[reused.id] == reused and objects[80] == map_prop)
local status, reason = clear()
assert(status == "executed" and reason == "object_rain_cleanup_empty")

calls = 0
math.random = function(limit) assert(limit == 2); calls = calls + 1; return 2 end
start("rain2", nil, "4")
math.random = real_random
assert(calls == 1, "The checked mode must draw exactly one type")
for _, slot in ipairs(saved.adb_object_rain_v1.pending.slots) do assert(slot.section == "chair") end
for _ = 1, 15 do tick() end
local count_before = #spawned
assert(count_before == 11)
assert(clear() == "executed")
run_until_done()
assert(#spawned == count_before and #releases == 10)

local valid, status = action.can_execute({command = {command_id = "limit"}}, {
    prop_sections = "crate,chair", count = "1000", catalog_revision = "fixture-live"})
assert(not valid and status == "rejected", "Count above 999 was accepted")
start("rain3", "true", "999")
for _ = 1, 100 do tick() end
assert(#spawned - count_before > 100 and #spawned - count_before < 999)
events.save_state(saved)
action.on_game_load()
run_until_done()
assert(#spawned - count_before == 999, "The maximum-size rain did not survive loading")
assert(clear() == "executed")
run_until_done()
assert(#releases == 1009 and objects[reused.id] == reused and objects[80] == map_prop)
start("rain4", "true", "3")
action.on_level_changing()
current_level = "l03_agroprom"
db.actor.position = function() return vector():set(44, 2, 24) end
action.on_game_load()
local previous = #spawned
run_until_done()
assert(#spawned == previous + 3 and spawned[#spawned].drop_y == 52, "Unstarted object rain lost on travel")
print("Object rain smoke passed: both random modes, 999 objects, save resume, cross-level cleanup, and reused IDs.")
