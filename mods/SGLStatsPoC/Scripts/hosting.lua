-- Read current-world labels on request. No scoreboard, gameplay hooks, or writes.
return function()
    local function valid(o) local ok,v=pcall(function()return o and o:IsValid()end);return ok and v end
    local world=require('UEHelpers').GetWorld()
    if not valid(world) or not valid(world.GameState) or not valid(world.AuthorityGameMode) then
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
