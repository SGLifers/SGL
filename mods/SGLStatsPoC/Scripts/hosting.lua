-- Read current-world labels on request. No scoreboard, gameplay hooks, or writes.
return function()
    local function valid(o) local ok,v=pcall(function()return o and o:IsValid()end);return ok and v end
    local function full(o) local ok,v=pcall(function()return o:GetFullName()end);return ok and v or nil end
    local function authoritative(world)
        local ok,result=pcall(function()
            return valid(world) and valid(world.GameState) and valid(world.AuthorityGameMode)
        end)
        return ok and result
    end
    -- UEHelpers looks up base-class controllers/game instances. Those lookups
    -- can miss live derived objects in this runtime, just as they do for the
    -- scoreboard reader. Prefer the exact game instance's current world: it
    -- also avoids a still-valid controller retained from a previous world.
    local world,instance
    pcall(function()
        instance=FindFirstOf('PortalWarsGameInstance')
        if valid(instance) then world=instance:GetWorld() end
    end)
    if not valid(world) then
        local ok,candidate=pcall(function()return require('UEHelpers').GetWorld()end)
        world=ok and candidate or nil
    end
    local lobby
    -- Read the native fields used by SGA's lobby code display, without loading
    -- or depending on its mod. Never reuse a cached lobby from another player
    -- or instance, and never advertise a client connected to someone else's game.
    pcall(function()
        if not valid(instance) or (valid(world) and valid(world.GameState) and not authoritative(world)) then return end
        local sub=FindFirstOf('PortalWarsUIPlayerDataSubsystem')
        if not valid(sub) then return end
        local player=sub:GetOuter()
        if not valid(player) then return end
        -- ULocalPlayer can be owned by the engine rather than GameInstance.
        -- Prove membership in this instance's small native LocalPlayers array.
        local members=instance.LocalPlayers
        local count=members:GetArrayNum()
        if type(count)~='number' or count<1 or count>4 then return end
        local players={}
        members:ForEach(function(_,element)
            assert(#players<4,'Too many local players')
            local ok,p=pcall(function()return element:get()end)
            players[#players+1]=ok and p or element
        end)
        if #players~=count or members:GetArrayNum()~=count then return end
        local belongs=false
        for _,p in ipairs(players) do if valid(p) and p:GetAddress()==player:GetAddress() then belongs=true end end
        if not belongs then return end
        local vm=sub.GameLobbyVM
        if not valid(vm) or vm.GameLobbyType~=1 or type(vm.PlayerCount)~='number' or vm.PlayerCount<1 then return end
        local local_player,leader=vm.LocalLobbyPlayer,vm.LobbyLeader
        if not valid(local_player) or not valid(leader) or local_player:GetAddress()~=leader:GetAddress()
            or local_player.bIsLobbyLeader~=true then return end
        local cfg=vm.LobbyConfig
        if not valid(cfg) then cfg=sub.GameLobbyConfigVM end
        if not valid(cfg) then return end
        local function text(v)
            local s=type(v)=='string' and v or v:ToString()
            if type(s)=='string' and #s<=320 and not s:find('[%c]') then return s:match('^%s*(.-)%s*$') end
        end
        local code,name=text(cfg.LobbyCode),text(cfg.LobbyName)
        if not code or #code~=6 or not code:match('^[A-Za-z0-9]+$') or not name then return end
        lobby={code=code:upper(),name=name,source='local_player_lobby_config',host=true,gameInstance=instance:GetFullName()}
    end)
    if not authoritative(world) then
        if lobby then return {status='resolved',source='current_game_instance',gameInstance=instance:GetFullName(),lobby=lobby} end
        return {status='unavailable',reason='No current authoritative game world'}
    end
    local source=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\')
    local dir=assert(source:match('^(.*\\)'))
    local result={status='resolved',world=world:GetFullName(),source='current_game_world',lobby=lobby}
    if valid(instance) then result.gameInstance=full(instance) end
    local info=dofile(dir..'metadata.lua')(world)
    result.modeInfo=info.modeInfo
    result.customMap=info.customMap
    if result.world:find('Hangman',1,true) then pcall(function()result.arena=dofile(dir..'arena.lua')(world)end) end
    return result
end
