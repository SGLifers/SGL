-- Reads only the scoreboard's existing view-model references. No game writes.
return function(boards, world, json)
    local function valid(o) local ok,v=pcall(function() return o and o:IsValid() end); return ok and v end
    local function full(o) local ok,v=pcall(function() return o:GetFullName() end); return ok and v or nil end
    local function text(v) if type(v)=='string' then return v end; return v:ToString() end
    local function each(a, limit, fn)
        assert(a:GetArrayNum()<=limit, 'Scoreboard array exceeds its bound')
        a:ForEach(function(i,e) fn(e:get(),i) end)
    end
    local result={status='not_ready', source='scoreboard_view_model', boards=json.array(), localOnly=true}
    if not valid(world) then result.reason='No active world'; return result end
    result.world=full(world)
    local asset=(result.world or ''):match('^World (.*)%.')
    if asset then result.mapAsset=asset; result.map=asset:match('([^/]+)$'):gsub('_Main$',''):gsub('(%l)(%u)','%1 %2'):gsub('_',' ') end
    if not valid(world.AuthorityGameMode) then result.reason='Not a host world'; return result end
    result.hostAuthority=true
    local state=world.GameState
    result.gameState=full(state)
    local phase
    pcall(function() phase=text(state.CurrentExperienceBlock.TagName) end)
    result.phase=phase
    if not phase or not phase:lower():find('postgame',1,true) then
        result.reason='Waiting for the postgame experience'; return result
    end
    local candidates={}
    for _,board in ipairs(boards) do
        local same_world=false
        pcall(function() same_world=valid(board:GetWorld()) and board:GetWorld():GetAddress()==world:GetAddress() end)
        if valid(board) and same_world
            and (full(board) or ''):find('.BPC_GS_VMC_PostGame_C_',1,true) then candidates[#candidates+1]=board end
    end
    if #candidates~=1 then
        result.reason='Waiting for one unambiguous postgame scoreboard'
        result.availableBoardCount=#boards
        result.matchingBoardCount=#candidates
        result.boardCandidates=json.array()
        for _,board in ipairs(boards) do result.boardCandidates[#result.boardCandidates+1]={object=full(board),world=full(board:GetWorld())} end
        return result
    end
    local counters
    pcall(function()
        local path=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\')
        counters=dofile(assert(path:match('^(.*\\)'))..'counters.lua')
        result.nativeCounterSchema=counters.schema()
    end)
    local count=0
    for _,board in ipairs(candidates) do
        if valid(board) then
            local labels,teams=json.array(),json.array()
            each(board.ScoreboardStatNames,32,function(value) labels[#labels+1]=text(value) end)
            each(board.TeamVMs,32,function(team)
                local players=json.array()
                each(team.TeamPlayerVMs,64,function(player)
                    count=count+1; assert(count<=64, 'Scoreboard exceeds 64 player rows')
                    local ps,stats=player.InternalPlayerState,player.InGameStatsVM
                    assert(valid(ps) and valid(stats), 'Scoreboard player data is not ready')
                    local cells=json.array()
                    each(stats.ScoreboardStats,32,function(value)
                        local index=#cells+1
                        cells[index]={index=index, label=labels[index], unlabeled=labels[index]==nil, text=text(value)}
                    end)
                    assert(#cells>0, 'Scoreboard stat values are not ready')
                    players[#players+1]={rowId='team-'..(#teams+1)..'-row-'..(#players+1),
                        gameName=text(ps.PlayerNamePrivate), playerId=ps.PlayerId, isBot=ps.bIsABot,
                        isLocalPlayer=player.bIsLocalPlayer, cells=cells, sourceObject=full(stats),
                        rawCounters={GameScore=player.GameScore, RoundScore=player.RoundScore,
                            Score=stats.Score, KillPlusAssistCount=stats.KillPlusAssistCount}}
                    if counters and result.nativeCounterSchema then
                        local ok,locator=pcall(function()return counters.locator(ps,world)end)
                        if ok then players[#players].nativeCounterLocator=locator
                        else players[#players].nativeCounterLocatorError=tostring(locator)end
                    end
                end)
                local team_name
                pcall(function()
                    local value=text(team.TeamData.Name)
                    if #value>0 and #value<=128 and not value:find('[%c]') then team_name=value end
                end)
                local game_team_id
                if board.bIsFreeForAll==false then
                    pcall(function()
                        local value=team.TeamID.TeamID
                        if type(value)=='number' and value%1==0 and value>=0 and value<=31 then game_team_id=value end
                    end)
                end
                teams[#teams+1]={index=#teams+1, name=team_name, gameTeamId=game_team_id, players=players,
                    rawCounters={GameScore=team.GameScore, RoundScore=team.RoundScore}, sourceObject=full(team)}
            end)
            if #teams>0 then
                result.boards[#result.boards+1]={columns=labels, teams=teams,
                    currentRound=board.CurrentRoundNumber, isFreeForAll=board.bIsFreeForAll, sourceObject=full(board)}
            end
        end
    end
    result.playerCount=count
    if count>0 then
        result.status='captured'; result.interpretation='Raw displayed values; unlabeled cells omit label and set unlabeled=true.'
        local path=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\')
        local dir=path:match('^(.*\\)')
        local ok,metadata=pcall(function() return dofile(assert(dir)..'metadata.lua')(world) end)
        if ok then result.modeInfo=metadata.modeInfo;result.customMap=metadata.customMap end
        if asset and asset:find('/MAP_Hangman',1,true)==1 then
            local path=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\')
            local dir=assert(path:match('^(.*\\)'))
            local ok,arena=pcall(function() return dofile(dir..'arena.lua')(world) end)
            result.arena=ok and arena or {status='unavailable',reason='Arena metadata could not be read'}
        end
    end
    return result
end
