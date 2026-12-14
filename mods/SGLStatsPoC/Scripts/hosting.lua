-- Read current-world labels on request. Supplemental activity/final-XP reads
-- are explicit; no gameplay hooks or writes are installed here.
return function(native_context,read_kind)
    local function valid(o) local ok,v=pcall(function()return o and o:IsValid()end);return ok and v end
    local function full(o) local ok,v=pcall(function()return o:GetFullName()end);return ok and v or nil end
    local diagnostics={}
    local cache=rawget(_G,'SGLHostingObjectCache') or {}
    rawset(_G,'SGLHostingObjectCache',cache)
    local paths={PortalWarsGameInstance='Class /Script/PortalWars.PortalWarsGameInstance',
        PortalWarsUIPlayerDataSubsystem='Class /Script/PortalWarsUI.PortalWarsUIPlayerDataSubsystem'}
    local function live(class,key)
        local saved=cache[class]
        if valid(saved) and not (full(saved) or ''):find('Default__',1,true) then
            diagnostics[key..'Cached']=true;return saved
        end
        local o=FindFirstOf(class)
        diagnostics[key..'First']=full(o)
        if valid(o) and not (full(o) or ''):find('Default__',1,true) then return o end
        -- SGA explicitly excludes CDOs/templates. IsValid alone accepts the
        -- default instance, whose world and local-player array are empty.
        local candidates=FindAllOf(class)
        if type(candidates)~='table' or #candidates>16 then candidates={} end
        local found
        for _,candidate in ipairs(candidates) do
            if valid(candidate) and not (full(candidate) or ''):find('Default__',1,true) then
                if found then return nil end
                found=candidate
            end
        end
        if found then return found end
        -- These helpers can expose only the CDO although live objects occur in
        -- GUObjectArray (also observed by the scoreboard reader). Bootstrap the
        -- two exact native classes once, then validate cached objects on reads.
        local collected={PortalWarsGameInstance={},PortalWarsUIPlayerDataSubsystem={}}
        ForEachUObject(function(candidate)
            if not valid(candidate) then return end
            local cls=full(candidate:GetClass())
            local target=cls==paths.PortalWarsGameInstance and 'PortalWarsGameInstance'
                or cls==paths.PortalWarsUIPlayerDataSubsystem and 'PortalWarsUIPlayerDataSubsystem' or nil
            if target and not (full(candidate) or ''):find('Default__',1,true) then
                assert(#collected[target]<16,'Too many native hosting objects')
                collected[target][#collected[target]+1]=candidate
            end
        end)
        diagnostics.objectScan=true
        for name,objects in pairs(collected) do if #objects==1 then cache[name]=objects[1] end end
        return cache[class]
    end
    local function authoritative(world)
        local ok,result=pcall(function()
            return valid(world) and valid(world.GameState) and valid(world.AuthorityGameMode)
        end)
        return ok and result
    end
    local world,instance,sub,player
    local players={}
    pcall(function()
        instance=live('PortalWarsGameInstance','instance')
        diagnostics.instance=full(instance)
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
        diagnostics.localPlayers=#players
        if #players==1 and valid(players[1]) then player=players[1] end
        sub=live('PortalWarsUIPlayerDataSubsystem','subsystem')
        diagnostics.subsystem=full(sub)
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
    local stateOk,stateError=pcall(function()
        if not valid(instance) then return end
        local context=player
        if valid(player) and valid(player.PlayerController) then context=player.PlayerController end
        if not valid(context) then context=instance end
        local api=StaticFindObject('/Script/Engine.Default__GameplayStatics')
        if not valid(api) then return end
        local state=api:GetGameState(context)
        diagnostics.gameState=full(state)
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
    if not stateOk then diagnostics.stateError=tostring(stateError):sub(1,512) end
    if not valid(world) then
        local ok,candidate=pcall(function()return require('UEHelpers').GetWorld()end)
        world=ok and candidate or nil;worldSource='ue_helpers'
    end
    local lobby
    -- Read the native fields used by SGA's lobby code display, without loading
    -- or depending on its mod. Never reuse a cached lobby from another player
    -- or instance, and never advertise a client connected to someone else's game.
    local lobbyOk,lobbyError=pcall(function()
        diagnostics.lobbyStage='local_player'
        if not valid(instance) or (valid(world) and valid(world.GameState) and not authoritative(world)) then return end
        if not valid(sub) then return end
        diagnostics.lobbyStage='lobby_model'
        local vm=sub.GameLobbyVM
        if not valid(vm) or vm.GameLobbyType~=1 or type(vm.PlayerCount)~='number' or vm.PlayerCount<1 then return end
        local local_player,leader=vm.LocalLobbyPlayer,vm.LobbyLeader
        diagnostics.lobbyStage='local_leader'
        if not valid(local_player) or not valid(leader) or local_player:GetAddress()~=leader:GetAddress()
            or local_player.bIsLobbyLeader~=true then return end
        local cfg=vm.LobbyConfig
        diagnostics.lobbyStage='lobby_config'
        if not valid(cfg) then cfg=sub.GameLobbyConfigVM end
        if not valid(cfg) then return end
        local function text(v)
            local s=type(v)=='string' and v or v:ToString()
            if type(s)=='string' and #s<=320 and not s:find('[%c]') then return s:match('^%s*(.-)%s*$') end
        end
        local code,name=text(cfg.LobbyCode),text(cfg.LobbyName)
        diagnostics.lobbyStage='identity_fields'
        if not code or #code~=6 or not code:match('^[A-Za-z0-9]+$') or not name then return end
        lobby={code=code:upper(),name=name,source='local_player_lobby_config',host=true,gameInstance=instance:GetFullName()}
        diagnostics.lobbyStage='resolved'
    end)
    if not lobbyOk then diagnostics.lobbyError=tostring(lobbyError):sub(1,512) end
    local function finish(data)
        local context={instance=instance,subsystem=sub,player=player,world=world,lobby=lobby}
        pcall(function()context.state=world.GameState;context.mode=world.AuthorityGameMode end)
        if valid(instance)then data.gameInstance=full(instance)end
        if native_context then return data,context end
        pcall(function()
            local source=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\');local dir=assert(source:match('^(.*\\)'))
            data.membership=dofile(dir..'host_membership.lua')(context)
        end)
        if read_kind=='membership'then data.status='resolved';data.source='current_game_instance';return data end
        local ok,controls=pcall(function()
            local source=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\')
            local dir=assert(source:match('^(.*\\)'))
            return dofile(dir..'host_state.lua').read(context,{layout=read_kind~='activity'and read_kind~='hostxp'and read_kind~='roster'and read_kind~='hostkills',activity=read_kind=='activity',xp=read_kind=='hostxp'or read_kind=='hostingxp',kills=read_kind=='hostkills'or read_kind=='hostingkills'})
        end)
        if ok and controls.phase=='unavailable'then
            local menuOk,menu=pcall(function()
                local source=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\');local directory=assert(source:match('^(.*\\)'))
                return dofile(directory..'host_lobby.lua').read(context)
            end)
            if menuOk and menu then controls=menu elseif not menuOk then diagnostics.creationError=tostring(menu):sub(1,256)end
        end
        if ok and controls.phase=='menu'then data.status='resolved';data.source='current_game_instance' end
        if ok then data.controls=controls else diagnostics.hostControlsError=tostring(controls):sub(1,512) end
        return data
    end
    if not authoritative(world) then
        if lobby then return finish({status='resolved',source='current_game_instance',gameInstance=instance:GetFullName(),lobby=lobby,diagnostics=diagnostics}) end
        return finish({status='unavailable',reason='No current authoritative game world',worldSource=worldSource,diagnostics=diagnostics})
    end
    local source=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\')
    local dir=assert(source:match('^(.*\\)'))
    local result={status='resolved',world=world:GetFullName(),source='current_game_world',lobby=lobby,worldSource=worldSource,diagnostics=diagnostics}
    if valid(instance) then result.gameInstance=full(instance) end
    -- Supplemental activity/XP reads and explicit controls need current native
    -- ownership, not global map/arena label discovery.
    if native_context or read_kind=='activity'or read_kind=='hostxp'or read_kind=='membership'or read_kind=='roster'or read_kind=='hostkills'then return finish(result)end
    local _,wa=pcall(function()return world:GetAddress()end);local _,sa=pcall(function()return world.GameState:GetAddress()end)
    local labelKey=result.world..'|'..tostring(wa)..'|'..tostring(sa)
    local saved=rawget(_G,'SGLHostingLabels')
    local info=saved and saved.key==labelKey and saved.info or nil
    if not info then info=dofile(dir..'metadata.lua')(world);if info.modeInfo then rawset(_G,'SGLHostingLabels',{key=labelKey,info=info})end end
    result.modeInfo=info.modeInfo
    result.customMap=info.customMap
    if result.world:find('Hangman',1,true)then
     local phase='';pcall(function()phase=world.GameState.CurrentExperienceBlock.TagName:ToString()end)
     local prior=rawget(_G,'SGLHostingArena')
     if phase=='Experience.Name.Primary'and prior and prior.key==labelKey then result.arena=prior.info
     else pcall(function()result.arena=dofile(dir..'arena.lua')(world)end)
      rawset(_G,'SGLHostingArena',phase=='Experience.Name.Primary'and result.arena and {key=labelKey,info=result.arena}or nil)
     end
    end
    return finish(result)
end
