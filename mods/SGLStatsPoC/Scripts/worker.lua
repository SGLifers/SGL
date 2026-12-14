local function valid(o) local ok,v=pcall(function() return o and o:IsValid() end); return ok and v end
local function name(o) local ok,v=pcall(function() return o:GetFullName() end); return ok and v or '<unavailable>' end
local function schema(cls)
    local result, seen = {}, {}
    while valid(cls) and not seen[name(cls)] and #result < 512 do
        seen[name(cls)] = true
        cls:ForEachProperty(function(p)
            local item = {name=p:GetFName():ToString(), type=p:GetClass():GetFName():ToString()}
            if p:IsA(PropertyTypes.StructProperty) then pcall(function() item.struct=name(p:GetStruct()) end) end
            if p:IsA(PropertyTypes.ArrayProperty) then
                pcall(function()
                    local inner=p:GetInner(); item.innerType=inner:GetClass():GetFName():ToString()
                    if inner:IsA(PropertyTypes.StructProperty) then item.struct=name(inner:GetStruct()) end
                end)
            end
            result[#result+1]=item
        end)
        cls=cls:GetSuperStruct()
    end
    return result
end
return function(command, config, request_id)
    if command == 'hostcontrol' then
        local source=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/', '\\')
        local dir=assert(source:match('^(.*\\)'))
        return dofile(dir..'host_controls.lua').run(request_id,config)
    end
    if command == 'hosting' or command == 'activity' or command == 'hostxp' or command == 'hostingxp' or command == 'membership' or command == 'roster' or command == 'hostkills' or command == 'hostingkills' then
        local source=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/', '\\')
        local dir=assert(source:match('^(.*\\)'))
        return dofile(dir..'hosting.lua')(false,command)
    end
    if command == 'names' then
        local source=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/', '\\')
        local dir=assert(source:match('^(.*\\)'))
        return dofile(dir..'counter_names.lua')(request_id,config)
    end
    if command == 'capture' then
        local source=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/', '\\')
        local dir=assert(source:match('^(.*\\)'))
        local json=dofile(dir..'json_encode.lua')
        local capture=dofile(dir..'scoreboard.lua')
        local helpers=require('UEHelpers')
        -- FindAllOf can miss live instances retained only through controller
        -- references in this runtime. Enumerate the exact reflected class once
        -- per request rather than polling it during play.
        local boards={}
        ForEachUObject(function(o)
            if valid(o) and name(o:GetClass())=='Class /Script/PortalWarsUI.PortalWarsUIMatchStatusViewModel'
                and not name(o):find('Default__',1,true) then
                assert(#boards<64,'Too many scoreboard objects')
                boards[#boards+1]=o
            end
        end)
        local world=helpers.GetWorld()
        if not valid(world) then
            local instance=FindFirstOf('PortalWarsGameInstance')
            if valid(instance) then world=instance:GetWorld() end
        end
        if not valid(world) then
            local worlds={}
            for _,board in ipairs(boards) do
                local candidate=board:GetWorld()
                if valid(candidate) then worlds[candidate:GetAddress()]=candidate end
            end
            local count=0
            for _,candidate in pairs(worlds) do count=count+1; world=candidate end
            if count>1 then return {status='not_ready', reason='Multiple scoreboard worlds are still alive', localOnly=true, boards=json.array()} end
        end
        local result=capture(boards, world, json)
        pcall(function() result.build=dofile(dir..'installed-build.lua') end)
        return result
    end
    local classes, instances, catalog = {}, {}, {}
    ForEachUObject(function(o)
        if not valid(o) then return end
        local n=name(o); local lower=n:lower()
        local is_class=o:IsAnyClass()
        local is_struct=n:match('^ScriptStruct ') ~= nil
        if (is_class or is_struct) and n:find('/Script/',1,true) then catalog[#catalog+1]=n end
        if not (lower:find('score',1,true) or lower:find('matchresult',1,true) or lower:find('playerstat',1,true) or lower:find('statistic',1,true) or lower:find('tabmenu',1,true) or lower:find('matchsummary',1,true) or lower:find('gamemodeinfo',1,true) or lower:find('gamestats',1,true) or lower:find('statsleaderboard',1,true)) then return end
        if is_class or is_struct then
            if #classes < 256 then classes[#classes+1]={name=n, properties=schema(o)} end
        elseif #instances < 512 and not n:find('Default__',1,true) and not n:match('^Function ') and not n:match('^DelegateFunction ') and not n:match('^Enum ') then instances[#instances+1]={name=n, class=name(o:GetClass())} end
    end)
    table.sort(classes,function(a,b)return a.name<b.name end)
    table.sort(instances,function(a,b)return a.name<b.name end)
    table.sort(catalog)
    for _,path in ipairs({
        '/Script/PortalWarsUI.PortalWarsUIPlayerInGameStatsViewModel',
        '/Script/PortalWarsUI.PortalWarsUIMatchStatusViewModel',
        '/Script/PortalWarsUI.PortalWarsUIMatchStatusPlayerViewModel',
        '/Script/PortalWarsUI.PortalWarsUIMatchStatusTeamViewModel',
        '/Script/PortalWarsUI.PortalWarsUIBasePlayerViewModel',
        '/Script/PortalWarsUI.PortalWarsUIScoreboardInputComponent',
        '/Script/PortalWarsUI.PortalWarsUIInGameStatsViewModelController',
        '/Script/PortalWarsUI.PortalWarsUIPlayerStatsConfigRow',
        '/Script/GameFramework1047.GF1047ReplicatedMinimalGameStatsContainer',
        '/Script/GameFramework1047.GF1047GameStatsKey',
        '/Script/PortalWarsUI.PortalWarsUIGameOptions_InGameStats'
    }) do
        local o=StaticFindObject(path)
        if valid(o) then
            local methods={}
            pcall(function() o:ForEachFunction(function(f) methods[#methods+1]={name=name(f), parameters=schema(f)} end) end)
            classes[#classes+1]={name=name(o), properties=schema(o), methods=methods, targeted=true}
        end
    end
    return {classes=classes, instances=instances, catalog=catalog, status='discovery_only'}
end
