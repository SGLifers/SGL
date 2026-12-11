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
    local world,instance,sub,player
    local players={}
    pcall(function()
        instance=FindFirstOf('PortalWarsGameInstance')
        if valid(instance) then world=instance:GetWorld() end
    end)
    pcall(function()
        if not valid(instance) then return end
        local members=instance.LocalPlayers
        local count=members:GetArrayNum()
        if type(count)~='number' or count<1 or count>4 then return end
        local found={}
        members:ForEach(function(_,element)
            assert(#found<4,'Too many local players')
            local ok,p=pcall(function()return element:get()end)
            found[#found+1]=ok and p or element
        end)
        if #found~=count or members:GetArrayNum()~=count then return end
        players=found
        if #players==1 and valid(players[1]) then player=players[1] end
        sub=FindFirstOf('PortalWarsUIPlayerDataSubsystem')
        if valid(sub) then
            local owner=sub:GetOuter()
            local belongs=false
            for _,p in ipairs(players) do if valid(p) and valid(owner) and p:GetAddress()==owner:GetAddress() then belongs=true;player=p end end
            if not belongs then sub=nil end
        end
    end)
    local worldSource='game_instance_world'
    -- SGA resolves GameState through the current local player/controller using
    -- GameplayStatics. Native GetWorld() may be unavailable to Lua even while
    -- the engine can resolve the same UObject as a world-context parameter.
    pcall(function()
        if not valid(instance) then return end
        local context=player
        if valid(player) and valid(player.PlayerController) then context=player.PlayerController end
        if not valid(context) then context=instance end
        local api=StaticFindObject('/Script/Engine.Default__GameplayStatics')
        if not valid(api) then return end
        local state=api:GetGameState(context)
        if not valid(state) then return end
        local candidate
        pcall(function()candidate=state:GetWorld()end)
        if not valid(candidate) then
            local level=state:GetOuter()
            if valid(level) then candidate=level:GetOuter() end
        end
        if valid(candidate) and (full(candidate) or ''):match('^World ')
            and valid(candidate.GameState) and candidate.GameState:GetAddress()==state:GetAddress() then
            world=candidate;worldSource='local_player_game_state'
        end
    end)
    if not valid(world) then
        local ok,candidate=pcall(function()return require('UEHelpers').GetWorld()end)
        world=ok and candidate or nil;worldSource='ue_helpers'
    end
    local lobby
    -- Read the native fields used by SGA's lobby code display, without loading
    -- or depending on its mod. Never reuse a cached lobby from another player
    -- or instance, and never advertise a client connected to someone else's game.
    pcall(function()
        if not valid(instance) or (valid(world) and valid(world.GameState) and not authoritative(world)) then return end
        if not valid(sub) then return end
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
        return {status='unavailable',reason='No current authoritative game world',worldSource=worldSource}
    end
    local source=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\')
    local dir=assert(source:match('^(.*\\)'))
    local result={status='resolved',world=world:GetFullName(),source='current_game_world',lobby=lobby,worldSource=worldSource}
    if valid(instance) then result.gameInstance=full(instance) end
    local info=dofile(dir..'metadata.lua')(world)
    result.modeInfo=info.modeInfo
    result.customMap=info.customMap
    if result.world:find('Hangman',1,true) then pcall(function()result.arena=dofile(dir..'arena.lua')(world)end) end
    return result
end
