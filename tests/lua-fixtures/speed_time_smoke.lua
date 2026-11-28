local core, optional = assert(arg[1]), assert(arg[3])
local function module(root, name)
    local env = setmetatable({}, {__index = _G})
    local chunk = assert(loadfile(root .. "/" .. name .. ".script"))
    setfenv(chunk, env)
    chunk()
    return env
end

local pid, session, saved, events, actions
local now, scale, frame, paused, fail_write
local hud
USE_MARSHAL = true
db = {actor = {alive = function() return true end}}
level = {present = function() return true end}
alife_storage_manager = {get_state = function() return saved end}
function device()
    return {time_global = function() return now end, is_paused = function() return paused end, frame = frame}
end
function RegisterScriptCallback(name, callback)
    events[name] = events[name] or {}
    table.insert(events[name], callback)
end
local function fire(name, ...)
    for _, callback in ipairs(events[name] or {}) do callback(...) end
end
function get_console()
    return {
        get_string = function(_, name) assert(name == "time_factor"); return tostring(scale) end,
        execute = function(_, command)
            local value = assert(command:match("^time_factor (%d+%.%d+)$"))
            if not fail_write then scale = tonumber(value) end
        end
    }
end

local real_require = require
function require(name)
    if name ~= "ffi" then return real_require(name) end
    return {
        cdef = function() end,
        load = function() return {
            GetCurrentProcessId = function() return pid end,
            GetEnvironmentVariableA = function(key, buffer)
                buffer.value = session[key]
                return buffer.value and #buffer.value or 0
            end,
            SetEnvironmentVariableA = function(key, value) session[key] = value; return 1 end
        } end,
        new = function() return {} end,
        string = function(buffer) return buffer.value end
    }
end

local root = {DetachChild = function(_, window) assert(window == hud); hud = nil end}
function get_hud() return {GetWindow = function() return root end} end
function vector2() return {set = function(_, x, y) return {x, y} end} end
function CScriptXmlInit()
    return {
        ParseFile = function(_, file) assert(file == "ui_custom_msgs.xml") end,
        NodeExist = function(_, node) return node == "gameplay_notification" end,
        InitStatic = function(_, node, parent)
            assert(node == "gameplay_notification" and parent == root and not hud)
            hud = {
                GetWidth = function() return 400 end, GetHeight = function() return 20 end,
                SetWndPos = function(_, point) assert(point[1] == 312 and point[2] == 704) end,
                Enable = function(_, value) assert(not value) end,
                Show = function(_, visible) hud.visible = visible end,
                TextControl = function() return {SetText = function(_, text)
                    hud.text = anomaly_donation_bridge_common.game_text_utf8(text)
                end} end
            }
            return hud
        end
    }
end

local function reload()
    events, actions = {}, {}
    anomaly_donation_bridge_common = module(core, "anomaly_donation_bridge_common")
    anomaly_donation_bridge_registry = {
        get = function(id) return actions[id] end,
        register = function(id, descriptor) actions[id] = descriptor end
    }
    module(optional, "anomaly_donation_bridge_effect_hardcoon_adb_speed_time").on_game_start()
    module(optional, "anomaly_donation_bridge_effect_hardcoon_adb_slow_time").on_game_start()
end
local function fresh()
    pid, session, saved = 101, {}, {}
    now, scale, frame, paused, fail_write, hud = 0, 1, 1, false, false, nil
    reload()
end
local function speed() return actions["hardcoon.adb.speed_time"] end
local function slow() return actions["hardcoon.adb.slow_time"] end
local function near(a, b) assert(math.abs(a - b) < .00001, tostring(a) .. " != " .. tostring(b)) end
local function advance(ms)
    if not paused then now = now + scale * ms end
    frame = frame + 1
    fire("actor_on_update")
end
local function start(action, parameters)
    local context = {}
    assert(action.can_execute(context, parameters or {}))
    assert(action.execute(context) == "executed")
end

fresh()
start(speed())
assert(scale == 3 and hud.visible and hud.text == "Ускорение времени: 30 сек.")
advance(2000)
assert(hud.text == "Ускорение времени: 28 сек.")
fire("save_state", saved)
assert(next(saved) == nil, "Process-only acceleration was written into the save")
paused = true
fire("main_menu_on_init")
assert(scale == 1 and not hud)
advance(30000)
paused = false
advance(0)
assert(scale == 3 and hud.text == "Ускорение времени: 28 сек.")
advance(5000)
fire("on_before_load_input")
assert(scale == 1 and not hud)

-- F9 loads a save made earlier, with no acceleration data, into a fresh VM.
-- The process carries the current 23 seconds, not the 28 at the save point.
saved = {}
reload()
speed().on_game_load()
for _ = 1, 8 do advance(0) end
assert(scale == 3 and hud.text == "Ускорение времени: 23 сек.")
advance(23000)
assert(scale == 1 and not hud and not speed().time_scale_active())

fresh()
scale = 1.25
start(speed(), {multiplier = "1.5", duration_seconds = "3"})
local allowed, status = slow().can_execute({}, {})
assert(not allowed and status == "deferred")
advance(1000)
speed().on_level_changing()
assert(scale == 1.25)
speed().on_game_load()
for _ = 1, 8 do advance(0) end
assert(scale == 1.5 and hud.text == "Ускорение времени: 2 сек.")
advance(2000)
assert(scale == 1.25)

fresh()
start(slow(), {duration_seconds = "2", slowdown_percent = "50"})
allowed, status = speed().can_execute({}, {})
assert(not allowed and status == "deferred")
advance(2000)
start(speed(), {duration_seconds = "2"})
-- A loaded slowdown waits until the live acceleration releases the factor.
saved.adb_slow_time_v1 = {version = 1, remaining_ms = 1000, previous = 1, applied = .5, slowdown_percent = 50}
slow().on_game_load()
advance(1000)
assert(scale == 3)
advance(1000)
near(scale, .5)
advance(1000)
assert(scale == 1)

fresh()
start(speed())
scale = 2
advance(1)
assert(scale == 2 and not speed().time_scale_active() and not hud, "External factor was overwritten")
start(speed())
pid, scale, now, frame, hud = 102, 1, 0, 1, nil
reload()
advance(1)
assert(scale == 1 and not hud and not speed().time_scale_active())
fail_write = true
local rejected = {}
assert(speed().can_execute(rejected, {}))
assert(speed().execute(rejected) == "rejected" and scale == 1 and not speed().time_scale_active())
for _, params in ipairs({{duration_seconds = "0"}, {duration_seconds = "3601"}, {multiplier = "1.01"}, {multiplier = "1000"}}) do
    allowed, status = speed().can_execute({}, params)
    assert(not allowed and status == "rejected")
end
print("Speed time smoke passed: native scale, HUD lane, real-time countdown, F9/VM reload, pause, transitions, exclusive slowdown and external ownership.")
