-- Local scoreboard reads and explicit host actions. Requests trigger work.
local path = debug.getinfo(1, 'S').source:gsub('^@', ''):gsub('/', '\\')
local scripts = assert(path:match('^(.*\\)'))
local config = dofile(scripts .. 'config.lua')
local json = dofile(scripts .. 'json_encode.lua')
local sequence, last_request, last_hosting, last_control, busy = 0, '', '', '', false
local runtime = os.date('!%Y%m%dT%H%M%S') .. '-' .. math.floor(os.clock()*1000000) .. '-' .. math.random(1,2147483647)
do
    local f=io.open(config.output .. '\\request.txt','rb')
    if f then last_request=f:read(160) or ''; f:close() end
end
local function write(name, value)
    local body = json.encode(value)
    assert(#body <= 8 * 1024 * 1024, 'Diagnostic output exceeds 8 MB')
    local target = config.output .. '\\' .. name
    local f = assert(io.open(target .. '.tmp', 'wb')); f:write(body); f:close()
    os.remove(target)
    assert(os.rename(target .. '.tmp', target))
end
local function run(command, request_id)
    if busy then return end
    busy = true
    ExecuteInGameThread(function()
        if command == 'selection' then
            local ok,err=pcall(function()dofile(scripts .. 'host_selection.lua').tick()end)
            if not ok then
                local job=rawget(_G,'SGLHostSelection')
                if job then job.status='rejected';job.message=tostring(err):sub(1,256);job.continue=nil end
            end
            busy=false;return
        end
        sequence = sequence + 1
        local ok, result = pcall(function()
            local worker = dofile(scripts .. 'worker.lua')
            return worker(command, config, request_id)
        end)
        local report = {schemaVersion=1, protocolVersion=2, modVersion='1.9.8-lobby-confirmation', hostingProtocol=1, hostingReadProtocol=2, membershipProtocol=1, hostingRosterProtocol=1, hostingKillsProtocol=1, hostControlProtocol=1, counterNamesProtocol='native-context-names-v1', runtimeSession=runtime, requestId=request_id, command=command, sequence=sequence,
            capturedAt=os.date('!%Y-%m-%dT%H:%M:%SZ'), success=ok}
        if ok then report.data=result else report.error=tostring(result) end
        local filename = command .. '-' .. (request_id or (os.date('!%Y%m%d-%H%M%S') .. '-' .. sequence)) .. '.json'
        local saved, err = pcall(write, filename, report)
        pcall(write, 'status.json', {ready=true, protocolVersion=2, modVersion='1.9.8-lobby-confirmation', hostingProtocol=1, hostingReadProtocol=2, membershipProtocol=1, hostingRosterProtocol=1, hostingKillsProtocol=1, hostControlProtocol=1, runtimeSession=runtime, lastCommand=command, success=ok, saved=saved, error=not saved and tostring(err) or nil})
        print('[SGLStatsPoC] ' .. command .. ': ' .. tostring(ok) .. '\n')
        busy = false
    end)
end
write('status.json', {ready=true, protocolVersion=2, runtimeSession=runtime, modVersion='1.9.8-lobby-confirmation', hostingProtocol=1, hostingReadProtocol=2, membershipProtocol=1, hostingRosterProtocol=1, hostingKillsProtocol=1, hostControlProtocol=1, counterNamesProtocol='native-context-names-v1', localOnly=true})
-- Checking a tiny command file does not read player/scoreboard objects.
LoopAsync(500, function()
    local f = io.open(config.output .. '\\request.txt', 'rb')
    if f then
        local request = f:read(160); f:close()
        if request ~= last_request and not busy then
            last_request = request
            local command,id,session = request:match('^(%a+) ([a-f0-9]+) ([%w_-]+)$')
            if (command == 'discover' or command == 'capture' or command == 'names') and #id==32 and session==runtime then run(command,id) end
        end
    end
    -- Explicit host actions have their own bounded nonce/runtime channel.
    if not busy then
        local c=io.open(config.output .. '\\control-request.txt','rb')
        if c then
            local request=c:read(160);c:close()
            if request~=last_control then
                last_control=request
                local id,session=request:match('^hostcontrol ([a-f0-9]+) ([%w_-]+)$')
                if id and #id==32 and session==runtime then run('hostcontrol',id) end
            end
        end
    end
    -- Scoreboard/name requests above take priority. Hosting has a separate
    -- channel, so its polling never takes the scoreboard transport lock.
    if not busy then
        local h=io.open(config.output .. '\\hosting-request.txt','rb')
        if h then
            local request=h:read(160);h:close()
            if request~=last_hosting then
                last_hosting=request
                local command,id,session=request:match('^(%a+) ([a-f0-9]+) ([%w_-]+)$')
                if (command=='hosting'or command=='activity'or command=='hostxp'or command=='hostingxp'or command=='membership'or command=='roster'or command=='hostkills'or command=='hostingkills')and id and #id==32 and session==runtime then run(command,id) end
            end
        end
    end
    local selection=rawget(_G,'SGLHostSelection')
    if not busy and selection and selection.status=='pending'and selection.continue and os.time()>=(selection.due or 0)then run('selection')end
    return false
end)
RegisterKeyBind(Key.F6, function() run('discover') end)
RegisterKeyBind(Key.F8, function() run('capture') end)
