-- Read current-world labels on request. No scoreboard, gameplay hooks, or writes.
return function()
    local function valid(o) local ok,v=pcall(function()return o and o:IsValid()end);return ok and v end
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
    local world
    pcall(function()
        local instance=FindFirstOf('PortalWarsGameInstance')
        if valid(instance) then world=instance:GetWorld() end
    end)
    if not authoritative(world) then
        local ok,candidate=pcall(function()return require('UEHelpers').GetWorld()end)
        world=ok and candidate or nil
    end
    if not authoritative(world) then
        return {status='unavailable',reason='No current authoritative game world'}
    end
    local source=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\')
    local dir=assert(source:match('^(.*\\)'))
    local result={status='resolved',world=world:GetFullName(),source='current_game_world'}
    local info=dofile(dir..'metadata.lua')(world)
    result.modeInfo=info.modeInfo
    result.customMap=info.customMap
    if result.world:find('Hangman',1,true) then pcall(function()result.arena=dofile(dir..'arena.lua')(world)end) end
    return result
end
