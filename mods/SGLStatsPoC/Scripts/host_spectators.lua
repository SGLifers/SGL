-- Explicit spectator transitions. No hooks, input, name matching or automatic retries.
local path=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\');local dir=assert(path:match('^(.*\\)'))
local S=dofile(dir..'host_state.lua');local M={}
local function need(ok,message)if not ok then error(message,0)end end
local function same(a,b)return S.live(a)and S.live(b)and a:GetAddress()==b:GetAddress()end
local function accepted(o,method,...)local ok,value=S.call(o,method,...);return ok and value~=false end
local function boolean(o,key)local v=S.get(o,key);if type(v)=='boolean'then return v elseif v==0 or v==1 then return v==1 end end
local function flag(o,key,value)local old=S.get(o,key);need(boolean(o,key)~=nil,'Native spectator flag is unavailable: '..key);o[key]=type(old)=='number'and(value and 1 or 0)or value end
local flags={'bAutoRespawn','bAutoRespawnBots','bInjunctionsBlockRespawn','bInjunctionsHideRespawnInformation'}
local function key(c,p,row)return S.full(c.state)..'|'..c.state:GetAddress()..'|'..S.full(c.instance)..'|'..row.id..'|'..(row.connectionId or '')end
local function savedFlags(c)
 local context=S.full(c.state)..'|'..c.state:GetAddress()..'|'..(S.valid(c.world)and c.world:GetAddress()or '')
 local cache=rawget(_G,'SGLHostSpectatorFlags')
 if not cache or cache.context~=context then cache={context=context,rows={}};rawset(_G,'SGLHostSpectatorFlags',cache)end
 return cache.rows
end
local function component(p)
 for _,path in ipairs({'/Script/GameFramework1047.GF1047RespawnComponent','/Script/GameFramework1047.GF1047TimedRespawnComponent'})do
  local class=StaticFindObject(path)
  if S.valid(class)then local ok,value=S.call(p.state,'GetComponentByClass',class)
   local owned,owner=S.call(value,'GetOwner')
   if ok and S.live(value)and owned and same(owner,p.state)then return value end
  end
 end
end
function M.teamId(c)
 local vm=S.config(c);local spec=S.get(vm,'Spectators');local id=S.team(spec)
 local ffa=S.get(vm,'FFATeam')
 if id and (not S.live(ffa)or S.team(ffa)~=id)then return id end
 local lib=StaticFindObject('/Script/GameFramework1047.Default__GF1047TeamIdFunctionLibrary')
 local ok,value=S.call(lib,'GetSpectatorTeamId')
 if ok then local v=type(value)=='number'and value or S.get(value,'TeamID');if type(v)=='number'and v%1==0 and v>=0 and v<=255 then return v end end
end
function M.available(c,p,row)
 local phase=S.phase(c):lower()
 if row.isBot or S.kind(c)~='match'or phase:find('postgame',1,true)or phase:find('postmatch',1,true)then return false,false end
 if not S.live(p.state)or not S.live(p.controller)or not S.has(p.controller,'ClientGotoState')or not S.has(c.mode,'RestartPlayer')then return false,false end
 if boolean(p.state,'bIsSpectator')==nil or boolean(p.state,'bOnlySpectator')==nil then return false,false end
 local rc=component(p);if not rc then return false,false end
 for _,field in ipairs(flags)do if boolean(rc,field)==nil then return false,false end end
 for _,method in ipairs({'SetComponentTickEnabled','Deactivate','Activate','IsActive','IsComponentTickEnabled'})do if not S.has(rc,method)then return false,false end end
 local _,active=S.call(rc,'IsActive');local _,tick=S.call(rc,'IsComponentTickEnabled')
 if type(active)~='boolean'or type(tick)~='boolean'then return false,false end
 local pawn=S.get(p.state,'PawnPrivate')
 if S.live(pawn)and (not S.has(p.controller,'UnPossess')or not S.has(pawn,'K2_DestroyActor')or not same(S.get(pawn,'Controller'),p.controller))then return false,false end
 local saved=savedFlags(c)[key(c,p,row)];local pd=S.get(p.state,'CurrentPawnData');if not S.live(pd)then pd=S.get(p.state,'NextPawnData')end
 return not row.isSpectator and M.teamId(c)~=nil,row.isSpectator and saved~=nil and saved.component==S.full(rc)..'|'..rc:GetAddress()and S.live(pd)
end
function M.move(c,p,row,toSpec,teamId)
 local canSpec,canPlay=M.available(c,p,row)
 need(toSpec and canSpec or not toSpec and canPlay,'Native spectator transition is unavailable for this player. Use the custom lobby.')
 local rc=component(p);local ps,pc=p.state,p.controller
 local cache=savedFlags(c)
 local id=key(c,p,row);local old=S.team(ps);local target=toSpec and M.teamId(c)or teamId
 need(old~=nil and target~=nil,'Native team identity is unavailable.')
 local saved=cache[id]
 if toSpec then
  local n=0;for _ in pairs(cache)do n=n+1 end;need(n<128,'Too many retained spectator transitions. Restart the game before retrying.')
  saved={component=S.full(rc)..'|'..rc:GetAddress()};for _,field in ipairs(flags)do saved[field]=boolean(rc,field)end
  local _,active=S.call(rc,'IsActive');local _,tick=S.call(rc,'IsComponentTickEnabled');saved.active=active;saved.tick=tick;cache[id]=saved
  flag(rc,'bAutoRespawn',false);flag(rc,'bAutoRespawnBots',false);flag(rc,'bInjunctionsBlockRespawn',true);flag(rc,'bInjunctionsHideRespawnInformation',true)
  if boolean(rc,'bReadyToRespawn')~=nil then flag(rc,'bReadyToRespawn',false)end
  if boolean(rc,'bIsForceRespawning')~=nil then flag(rc,'bIsForceRespawning',false)end
  need(accepted(rc,'SetComponentTickEnabled',false)and accepted(rc,'Deactivate'),'The game rejected blocking respawn. No retry was sent.')
 else
  for _,field in ipairs(flags)do flag(rc,field,saved[field])end
  need(accepted(rc,'SetComponentTickEnabled',saved.tick),'The game rejected restoring respawn.')
  if saved.active then need(accepted(rc,'Activate',true),'The game rejected restoring respawn activity.')end
 end
 flag(ps,'bIsSpectator',toSpec);flag(ps,'bOnlySpectator',toSpec)
 S.call(ps,'SetTeam',{TeamID=target})
 if S.team(ps)~=target then local value=S.get(ps,'TeamID');need(value~=nil,'Native team identity is unavailable.');value.TeamID=target;ps.TeamID=value end
 need(S.team(ps)==target,'The game did not change the spectator team.')
 S.call(ps,'OnRep_TeamID',{TeamID=old})
 local pawn=S.get(ps,'PawnPrivate')
 if S.live(pawn)then need(accepted(pc,'UnPossess'),'The game rejected releasing the pawn.');need(accepted(pawn,'K2_DestroyActor'),'The game rejected removing the old pawn.')end
 -- StartSpectatingOnly and death/damage paths are deliberately avoided.
 S.call(pc,'ChangeState',FName(toSpec and 'Spectating'or 'Playing'))
 need(accepted(pc,'ClientGotoState',FName(toSpec and 'Spectating'or 'Playing')),'The game rejected the spectator state update.')
 S.call(ps,'ForceNetUpdate');S.call(pc,'ForceNetUpdate')
 if not toSpec then
  need(accepted(c.mode,'RestartPlayer',pc),'Spectator flags changed, but respawn was not accepted. No retry was sent.')
  cache[id]=nil
 end
 return {profile=S.profile,status='requested',message='Move requested: '..row.name..(toSpec and ' to Spectators.'or ' back to play.')..' Checking the roster.'}
end
return M
