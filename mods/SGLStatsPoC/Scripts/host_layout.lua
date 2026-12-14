-- Read scoreboard layout metadata only at full, event-triggered snapshots.
-- No scores, statistics or player-value columns are sampled here.
local path=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\');local dir=assert(path:match('^(.*\\)'))
local S=dofile(dir..'host_state.lua');local M={}
function M.key(c)
 return S.full(c.state)..'|'..(S.valid(c.state)and tostring(c.state:GetAddress())or '')..'|'..(S.valid(c.world)and tostring(c.world:GetAddress())or '')
end
function M.read(c,refresh)
 if S.kind(c)=='lobby'then
  local _,cfg=S.config(c)
  local value=S.get(S.get(S.get(S.get(cfg,'GameConfig'),'GameModeInfo'),'GameOptions'),'bIsFreeForAll')
  local result={names={}};if type(value)=='boolean'then result.isFreeForAll=value end;return result
 end
 local key=M.key(c);local saved=rawget(_G,'SGLHostLayout')
 if not refresh then return saved and saved.key==key and saved or {names={}}end
 local value,conflict,count=nil,false,0;local names,locators={},{}
 local function inspect(o)
  local name=S.full(o)
  if not name:match('^PortalWarsUIMatchStatusViewModel ')or not S.live(o)then return end
  local ok,world=S.call(o,'GetWorld')
  if not ok or not S.valid(world)or not S.valid(c.world)or world:GetAddress()~=c.world:GetAddress()then return end
  count=count+1;if count>64 then conflict=true;return end
  locators[#locators+1]={path=name:match('^[^ ]+ (.+)$'),address=o:GetAddress()}
  local free=S.get(o,'bIsFreeForAll');if type(free)~='boolean'then return end
  if value~=nil and value~=free then conflict=true end;value=free
  if not free then for _,team in ipairs(S.array(S.get(o,'TeamVMs'),32))do
   local id=S.team(team);local label=S.text(S.get(S.get(team,'TeamData'),'Name'),120)
   if id and #label>0 then if names[id]and names[id]~=label then conflict=true else names[id]=label end end
  end end
 end
 if saved and saved.key==key and #(saved.locators or {})>0 then
  -- Resolve exact object paths again; retain no UObject wrappers across travel.
  for _,locator in ipairs(saved.locators or {})do
   local ok,o=pcall(StaticFindObject,locator.path)
   if ok and S.live(o)and o:GetAddress()==locator.address then inspect(o)end
  end
 elseif not saved or saved.key~=key or saved.phase~=S.phase(c)then ForEachUObject(inspect)end
 local result={key=key,phase=S.phase(c),locators=locators,names=not conflict and names or {}}
 if not conflict then result.isFreeForAll=value end
 rawset(_G,'SGLHostLayout',result);return result
end
return M
