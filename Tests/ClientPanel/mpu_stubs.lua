-- Stubs for the Firefall client API, enough to drive MPU.lua outside the game.
-- The point is to reproduce one behaviour exactly: RowScroller:Reset() gives our row
-- widgets back WITHOUT destroying them (it only unfosters them into a hidden group).
-- Anything that creates a fresh widget per row per render therefore leaks, and this
-- harness is what proves the panel does not.

local S = {}
S.live = 0
S.created = 0
S.removed = 0
S.subscriptions = {}
S.posts = {}

local function newWidget(blueprint)
    local w
    w = {
        __widget = true,
        __blueprint = blueprint,
        __children = {},
        __text = "",
        __params = {},
        SetDims = function() end,
        GetDims = function() return { bottom = { offset = 0 } } end,
        MoveTo = function() end,
        GetBounds = function() return { width = 100, height = 16 } end,
        SetClipChildren = function() end,
        Show = function() end,
        IsVisible = function() return true end,
        SetText = function(self, t) self.__text = t end,
        GetText = function(self) return self.__text end,
        SetTextColor = function() end,
        SetFont = function() end,
        SetParam = function(self, k, v) self.__params[k] = v end,
        ParamTo = function(self, k, v) self.__params[k] = v end,
        GetParam = function(self, k) return self.__params[k] end,
        BindEvent = function() end,
        GetParent = function() return nil end,
    }
    -- Generic handler storage, same as the RowScroller's own ROW objects below: enough for
    -- MPU.lua's plain `widget:AddHandler("OnMouseDown", fn)` calls (e.g. the manufacturing
    -- queue rows) to not blow up outside the RowScroller machinery.
    w.handlers = {}
    w.AddHandler = function(self, name, fn) self.handlers[name] = fn end
    w.GetChild = function(self, name)
        if not self.__children[name] then
            self.__children[name] = newWidget(blueprint .. "/" .. name)
        end
        return self.__children[name]
    end
    S.live = S.live + 1
    S.created = S.created + 1
    return w
end

S.Component = {
    CreateWidget = function(blueprint) return newWidget(tostring(blueprint)) end,
    -- Destroying a widget in the client destroys its subtree with it, so the harness has
    -- to do the same or every GetChild() it lazily created would look like a leak.
    RemoveWidget = function(w)
        if not (w and w.__widget and not w.__dead) then return end
        w.__dead = true
        S.live = S.live - 1
        S.removed = S.removed + 1
        for _, child in pairs(w.__children) do
            S.Component.RemoveWidget(child)
        end
    end,
    IsWidget = function(w) return type(w) == "table" and w.__widget == true and not w.__dead end,
    GetWidget = function(name) return newWidget("widget:" .. tostring(name)) end,
    GetFrame = function() return newWidget("frame") end,
    FosterWidget = function() end,
    PostMessage = function() end,
    CreateSceneObject = function() return {} end,
    RemoveSceneObject = function() end,
}

-- A RowScroller that behaves like the real one where it matters.
S.RowScroller = {
    SLIDER_DEFAULT = "default",
    Create = function()
        local SCROLLER = { rows = {}, container = newWidget("scroller") }
        S.scroller = SCROLLER
        function SCROLLER:GetContainer() return self.container end
        function SCROLLER:SetSlider() end
        function SCROLLER:ShowSlider() end
        function SCROLLER:SetSpacing() end
        function SCROLLER:SetScrollStep() end
        function SCROLLER:LockUpdates() end
        function SCROLLER:UnlockUpdates() end
        function SCROLLER:UpdateSize() end
        function SCROLLER:Reset()
            -- Exactly like the real library: the rows go, the widgets stay alive.
            self.rows = {}
        end
        function SCROLLER:AddRow(WIDGET)
            local ROW = { WIDGET = WIDGET, handlers = {} }
            function ROW:AddHandler(name, fn) self.handlers[name] = fn end
            table.insert(self.rows, ROW)
            return ROW
        end
        return SCROLLER
    end,
}

S.Callback2 = {
    Create = function() return { Bind = function() end, Release = function() end } end,
    CreateCycle = function() return { Run = function() end, Release = function() end } end,
    FireAndForget = function(fn, arg) fn(arg) end,
}

S.WebCache = {
    Subscribe = function(url, callback)
        table.insert(S.subscriptions, { url = url, callback = callback })
    end,
    Request = function() end,
    Post = function(url, body)
        table.insert(S.posts, { url = url, body = body })
    end,
}

S.LIB_SLASH = { BindCallback = function() end }
local g_ClockTicks = 0
S.System = {
    GetOperatorSetting = function() return "http://127.0.0.1:4403" end,
    -- Monotonic stand-in for the real client clock: MPU.lua only ever diffs two readings of
    -- this (see lf.TickQueue), so a counter that advances every call is enough.
    GetClientTime = function() g_ClockTicks = g_ClockTicks + 1; return g_ClockTicks end,
    GetElapsedTime = function(since) return g_ClockTicks - (since or 0) end,
}
S.Game = { GetItemInfoByType = function() return nil end }
S.Sinvironment = { IsActive = function() return false end }
S.SinvironmentModel = { Create = function() error("no scene in the harness") end }
S.Player = {
    IsReady = function() return true end,
    GetCharacterId = function() return "1234567890123456" end,
}

return S
