-- Runs in fuscript, the script runner that comes with DaVinci Resolve. InkPad fills in ASK and prints nothing else to it.
-- Every answer is one line starting with "INK|". It only ever adds: a bin, a track if needed, and its own clip.

local function say(...) print("INK|" .. table.concat({ ... }, "|")) end
local function fail(code, text) say("error", code, (tostring(text or ""):gsub("[\r\n|]", " "))) end

local ok, resolve = pcall(function() return Resolve() end)
if not ok or not resolve then ok, resolve = pcall(function() return bmd.scriptapp("Resolve") end) end
if not ok or not resolve then return fail("closed") end

local project = resolve:GetProjectManager():GetCurrentProject()
if not project then return fail("project") end
local timeline = project:GetCurrentTimeline()
if not timeline then return fail("timeline") end

local rate = tonumber(timeline:GetSetting("timelineFrameRate")) or 0
if ASK.what == "look" then
    return say("timeline", timeline:GetSetting("timelineResolutionWidth"), timeline:GetSetting("timelineResolutionHeight"), rate)
end

-- "01:00:05:12" to a frame number, the way Resolve counts them. A semicolon means drop-frame.
local function frameAt(code)
    local h, m, s, mark, f = code:match("^(%d+):(%d+):(%d+)([:;])(%d+)$")
    if not h then return nil end
    local whole = math.floor(rate + 0.5); local minutes = h * 60 + m
    local n = (minutes * 60 + s) * whole + f
    if mark == ";" then n = n - math.floor(whole / 15 + 0.5) * (minutes - math.floor(minutes / 10)) end
    return n
end

local page = resolve:GetCurrentPage()
if page ~= "edit" then resolve:OpenPage("edit"); bmd.wait(1.5) end
local start = frameAt(timeline:GetCurrentTimecode() or "")
if not start then return fail("playhead", timeline:GetCurrentTimecode()) end

-- The first track above every clip that would be underneath. Existing clips are never moved or cut.
local finish = start + ASK.frames
local count = timeline:GetTrackCount("video"); local track = 1
for t = 1, count do
    for _, clip in ipairs(timeline:GetItemListInTrack("video", t) or {}) do
        if clip:GetStart() < finish and clip:GetEnd() > start then track = t + 1; break end
    end
end
while track <= count and timeline:GetIsTrackLocked("video", track) do track = track + 1 end
if track > count and not timeline:AddTrack("video") then return fail("track") end

-- The clip that carries the composition is blank, and reused between pages. It lives in its own bin.
local pool = project:GetMediaPool(); local was = pool:GetCurrentFolder(); local root = pool:GetRootFolder(); local bin
for _, f in ipairs(root:GetSubFolderList() or {}) do if f:GetName() == "InkPad" then bin = f end end
bin = bin or pool:AddSubFolder(root, "InkPad")
local blank
for _, c in ipairs(bin:GetClipList() or {}) do if c:GetClipProperty("File Path") == ASK.blank then blank = c end end
if not blank then
    pool:SetCurrentFolder(bin)
    blank = (pool:ImportMedia({ ASK.blank }) or {})[1]
end
if was then pool:SetCurrentFolder(was) end
if not blank then return fail("blank") end

-- The end frame isn't included.
local clip = (pool:AppendToTimeline({ { mediaPoolItem = blank, startFrame = 0, endFrame = ASK.frames, mediaType = 1, trackIndex = track, recordFrame = start } }) or {})[1]
if not clip then return fail("place") end

local function undo(code, text)
    pcall(function() timeline:DeleteClips({ clip }) end)
    if page ~= resolve:GetCurrentPage() then resolve:OpenPage(page) end
    fail(code, text)
end
if clip:GetStart() ~= start then return undo("moved", clip:GetStart() .. " instead of " .. start) end

local own = clip:AddFusionComp()
if not own then return undo("comp") end
own:SetData("InkPad", ASK.id)

-- Nodes can only be pasted into the composition that's open on the Fusion page. Resolve needs a moment to switch.
bmd.wait(1.5); resolve:OpenPage("fusion")
local comp
for _ = 1, 24 do
    bmd.wait(0.5); local c = resolve:Fusion():GetCurrentComp()
    if c and c:GetData("InkPad") == ASK.id then comp = c; break end
end
if not comp then return undo("open") end

-- The lock keeps Fusion from asking where the picture is.
comp:SetData("InkPadPaste", "")
comp:Execute([==[
local nodes = bmd.readfile([[]==] .. ASK.nodes .. [==[]])
if type(nodes) ~= "table" then comp:SetData("InkPadPaste", "the nodes couldn't be read") return end
comp:SetActiveTool(nil); comp:Lock()
local fine, why = pcall(function() return comp:Paste(nodes) end)
comp:Unlock(); comp:SetData("InkPadPaste", fine and "done" or tostring(why))
]==])
local last
for _ = 1, 40 do
    bmd.wait(0.25); last = comp:FindTool(ASK.last)
    if last and comp:GetData("InkPadPaste") == "done" then break end
end
if not last then return undo("paste", comp:GetData("InkPadPaste")) end
for _, name in ipairs(ASK.colors) do if not comp:FindTool(name) then return undo("paste", name .. " is missing") end end

for _, w in ipairs(ASK.wires) do
    local to, from = comp:FindTool(w[1]), comp:FindTool(w[3])
    if not to or not from or not to:ConnectInput(w[2], from) then return undo("wire", w[1] .. "." .. w[2]) end
end

local map = comp:FindTool("InkMap"); local file = map and map:GetInput("Clip", 0)
if map and (file == nil or file == "") then comp:Lock(); map:SetInput("Clip", ASK.map); comp:Unlock() end
local out = comp:FindTool("MediaOut1")
if not out or not out:ConnectInput("Input", last) then return undo("wire") end
local spare = comp:FindTool("MediaIn1"); if spare then pcall(function() spare:Delete() end) end

pcall(function() clip:SetName(ASK.name) end)
resolve:OpenPage(page == "fusion" and "fusion" or page or "edit")
say("done", track)
