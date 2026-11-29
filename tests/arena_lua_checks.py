"""Exercise the shipped Lua resolver against synthetic world/view-model objects."""
from pathlib import Path
from lupa import LuaRuntime

root = Path(__file__).resolve().parents[1]
lua = LuaRuntime(unpack_returned_tuples=True)
lua.globals().resolve_arena = lua.execute((root/'mods/SGLStatsPoC/Scripts/arena.lua').read_text())
for path in (root/'mods/SGLStatsPoC/Scripts').glob('*.lua'):
    lua.execute('assert(load(...))', path.read_text())
lua.execute(r'''
local objects={}
function ForEachUObject(fn) for _,o in ipairs(objects) do fn(o) end end
local function world(address) return {GetAddress=function()return address end,GetFullName=function()return 'World same-name.same-name' end,GameState={GetFullName=function()return 'current-state' end}} end
local live,stale=world(1),world(2)
local function zone(name,owner,votes)
 return {IsValid=function()return true end,GetWorld=function()return owner end,GetFullName=function()return 'ZoneVM '..name end,
  GetClass=function()return {GetFullName=function()return 'Class /Script/PortalWarsHangman.PortalWarsHangmanZoneViewModel' end} end,
  HangmanZoneName={ToString=function()return name end},bIsMostVoted=votes~=nil,PreGameVotes=votes or 0}
end
local function hud(zone)
 return {IsValid=function()return true end,GetWorld=function()return live end,GetFullName=function()return 'Current HUD' end,
  GetClass=function()return {GetFullName=function()return 'BlueprintGeneratedClass WBP_HUD_CurrentHangmanZone_C' end} end,
  DataContext={CurrentHangmanZone=zone}}
end
local outskirts=zone('OUTSKIRTS',live,5)
local glacier=zone('Glacier',live)
objects={outskirts,glacier,hud(outskirts)}
assert(resolve_arena(live).name=='OUTSKIRTS' and resolve_arena(live).source=='voted_zone')
objects={outskirts,glacier,hud(glacier)}
assert(resolve_arena(live).name=='OUTSKIRTS','Player travel must not replace the selected voting arena')
objects={glacier,hud(glacier)}
assert(resolve_arena(live).name=='Glacier' and resolve_arena(live).source=='current_zone')
objects={outskirts,zone('Sanctum',live,5),hud(outskirts)}
assert(resolve_arena(live).status=='unavailable','Tied selections must not be guessed')
objects={zone('Stale',stale,50),glacier,hud(glacier)}
assert(resolve_arena(live).name=='Glacier','An old world with the same name must be excluded')
objects={outskirts,glacier}
assert(resolve_arena(live).name=='OUTSKIRTS','Postgame may remove the local HUD')
objects={glacier}
assert(resolve_arena(live).status=='unavailable','A resident map name is not proof of selection')
objects={glacier,hud(glacier),hud(zone('Different',live))}
assert(resolve_arena(live).status=='unavailable','Multiple player contexts must not be guessed')
''')
print('Passed Arena Lua resolver checks and all collector Lua syntax checks.')
