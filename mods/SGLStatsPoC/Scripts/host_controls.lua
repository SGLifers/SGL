-- Fixed native host operations. No console commands, evaluation or SGA imports.
local source=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\')
local dir=assert(source:match('^(.*\\)'))
local S=dofile(dir..'host_state.lua')
local M={}
local function need(ok,message)if not ok then error(message,0)end end
local function result(status,message)return {profile=S.profile,status=status,message=message}end
local function context()
 local data,c=dofile(dir..'hosting.lua')(true)
 need(c,'Game controls are unavailable.')
 if S.kind(c)=='unavailable'then local menu=dofile(dir..'host_lobby.lua').read(c);need(menu,'Open Play > Custom Games in Splitgate.');return c,menu end
 return c,S.read(c)
end
local function same(a,b)return S.valid(a)and S.valid(b)and a:GetAddress()==b:GetAddress()end
local function requested(message)return result('requested',message)end
local function accepted(o,method,...)local ok,value=S.call(o,method,...);return ok and value~=false end
local function set(o,key,value)
 need(S.live(o),'Native object is no longer available.')
 o[key]=value
end
local function kick(c,p,row,reason,expectedConnection)
 need(not row.isHost and not row.isBot,'The local host and bots cannot be kicked with this action.')
 if reason=='SGL-AUTO-ZERO'then
  need(not row.isSpectator and S.phase(c)=='Experience.Name.PostGame','Zero-kill removal requires a completed match.')
  local kills
  for _,entry in ipairs(dofile(dir..'host_kills.lua').read(c)or {})do if entry.id==row.id then kills=entry.kills end end
  need(kills==0,'Final kills changed or are unavailable. Automatic kick cancelled.')
 elseif reason:sub(1,13)=='SGL-AUTO-AFK:'then
  need(not row.isSpectator,'Spectators are excluded from automatic kicks.')
  local seconds,token=reason:match('^SGL%-AUTO%-AFK:(%d+):(%d+)$')
  seconds=tonumber(seconds);token=tonumber(token)
  need(seconds and seconds>=30 and seconds<=3600 and token,'Invalid inactivity rule.')
  local activity=dofile(dir..'host_activity.lua').read(c,p,row)
  need(activity and activity.token==token and activity.idleSeconds>=seconds,'Player activity changed. Automatic kick cancelled.')
 elseif reason:sub(1,12)=='SGL-AUTO-XP:'then
  need(not row.isSpectator,'Spectators are excluded from automatic kicks.')
  local expected=tonumber(reason:match('^SGL%-AUTO%-XP:(%d+)$'));local value
  for _,entry in ipairs(dofile(dir..'host_xp.lua').read(c)or {})do if entry.id==row.id then value=entry.xp end end
  need(expected and value==expected and S.phase(c)=='Experience.Name.PostGame','The completed XP result changed. Automatic kick cancelled.')
 end
 if S.kind(c)=='lobby'then
  need(expectedConnection=='','Unexpected lobby connection identity.')
  local vm=S.config(c)
  need(not same(p.lobbyPlayer,S.get(vm,'LocalLobbyPlayer')),'Refusing to kick the local host.')
  local ok,accepted=S.call(vm,'KickPlayer',p.lobbyPlayer)
  need(ok and accepted~=false,'The game rejected the lobby kick.')
 else
  local pc=p.controller
  need(S.live(pc),'The player controller is no longer available.')
  local ok,localController=S.call(pc,'IsLocalPlayerController')
  need(ok and localController==false and not same(pc,S.get(c.player,'PlayerController')),'Refusing to kick an unverified or local controller.')
  need((S.connection(p.state,pc)or '')==expectedConnection,'The player connection changed. Refresh before trying again.')
  -- This native controller RPC closes the remote connection on the server.
  -- Only use GameSession when the RPC is absent; an uncertain RPC outcome
  -- must not trigger a second action or destroy the controller/player state.
  local called,accepted
  if S.has(pc,'ServerKickForInactivity')then
   called,accepted=S.call(pc,'ServerKickForInactivity')
  else
   local session=S.get(c.mode,'GameSession')
   need(S.has(session,'KickPlayer'),'This player has no supported native kick method.')
   called,accepted=S.call(session,'KickPlayer',pc,FText(#reason>0 and reason or 'Removed by lobby host.'))
  end
  need(called and accepted~=false,'The game did not accept the kick call. Refresh the roster before trying again.')
 end
 return requested('Removal requested for '..row.name..'. Checking the roster…')
end
local team
local function bots(c,count,balance,fill)
 need(count and count%1==0 and count>=0 and count<=64,'Choose between 0 and 64 bots.')
 local target=count;local humans=0
 if fill then
  local phase=S.phase(c):lower()
  need(S.kind(c)=='match'and not phase:find('postgame',1,true)and not phase:find('postmatch',1,true),'Bot filling is unavailable after a match ends.')
  -- Read the authoritative roster at dispatch time, not a possibly stale UI
  -- count. Spectators and existing bots never consume active human slots.
  local _,players=S.roster(c);local host=false
  for _,p in ipairs(players)do
   if p.isHost then host=true end
   if not p.isBot and not p.isSpectator then humans=humans+1 end
  end
  need(host,'The active human roster is unavailable.')
  count=math.max(0,target-humans)
 end
 local component=S.bot(c);local factory,template,transform
 if not component then
  factory,template=S.botFactory(c)
  need(factory and template,'This mode has no supported bot controller.')
  if count==0 and balance==nil then return result('verified','Bots are already disabled. No component was created.')end
  if count>0 then
   local got,value=S.call(c.state,'GetTransform')
   need(got and (type(value)=='userdata'or type(value)=='table'),'The native component transform is unavailable.')
   transform=value
  end
 end
 local methods=component or template
 local before=component and #S.array(S.get(component,'SpawnedBotList'),64)or 0
 if count==0 and before>0 then need(S.has(methods,'RemoveAllBots'),'This mode cannot remove its bots.')
 elseif count>before then need(S.has(methods,'SpawnOneBot'),'This mode cannot add bots.')
 elseif count<before then need(S.has(methods,'RemoveOneBot'),'This mode cannot remove individual bots.')end
 local options=S.botOptions(c)
 if balance~=nil then
  need(#options>0,'Native bot settings are unavailable.')
  for _,option in ipairs(options)do
   local old=S.get(option,'bAutoRebalance');need(type(old)=='boolean'or old==0 or old==1,'Native bot auto-balance is unavailable.')
  end
  if balance and count>0 then need(S.has(methods,'RebalanceBots'),'This mode cannot rebalance bots.')end
 end
 for _,option in ipairs(options)do
   local enabled=S.get(option,'bEnabled');set(option,'bEnabled',type(enabled)=='number'and(count>0 and 1 or 0)or count>0)
   local custom=S.get(option,'bSpawnCustomAmountOfBots');set(option,'bSpawnCustomAmountOfBots',type(custom)=='number'and 1 or true)
   set(option,'MaxBots',count)
   if balance~=nil then local old=S.get(option,'bAutoRebalance');set(option,'bAutoRebalance',type(old)=='number'and(balance and 1 or 0)or balance)end
 end
 if not component and count==0 then return result('verified',target>0 and 'Lobby full. No bots needed.'or 'Bots disabled.')end
 if not component then
  -- Called only by a validated bot action. Reuse the typed
  -- native transform; do not fabricate structs or retry uncertain creation.
  local created,value=S.call(c.state,'AddComponentByClass',factory,true,transform,false)
  need(created and S.ownedBot(c,value),'The game did not confirm creating its bot controller. No retry was sent.')
  component=value;S.rememberBot(c,component)
  before=#S.array(S.get(component,'SpawnedBotList'),64)
 end
 local enabled=S.get(component,'bEnableAI');set(component,'bEnableAI',type(enabled)=='number'and(count>0 and 1 or 0)or count>0)
 local active,isActive=S.call(component,'IsActive')
 if count>0 and active and isActive==false then
  need(accepted(component,'Activate',true),'The owned bot controller could not be activated.')
  before=#S.array(S.get(component,'SpawnedBotList'),64)
 end
 if count==0 and before>0 then need(S.call(component,'RemoveAllBots',true),'The game rejected removing bots.')
 elseif count>before then for _=1,count-before do need(S.call(component,'SpawnOneBot'),'The game could not add the requested bots.')end
 elseif count<before then for _=1,before-count do need(S.call(component,'RemoveOneBot'),'The game could not remove the requested bots.')end end
 if balance and count>0 then
  local ok,accepted=S.call(component,'RebalanceBots');need(ok and accepted~=false,'Bot settings changed, but the game did not confirm rebalancing. No retry was sent.')
 end
 local balanced,balanceMessage=true,''
 if balance and count>0 then balanced,balanceMessage=dofile(dir..'host_bot_balance.lua').run(c,component,team)end
 S.call(c.state,'ForceNetUpdate')
 local after=#S.array(S.get(component,'SpawnedBotList'),64)
 local message=fill and('Players: '..humans..' humans + '..after..' bots.')or('Bot target: '..count..'. Current count: '..after..'.')
 if #balanceMessage>0 then message=message..' '..balanceMessage end
 return result(after==count and balanced and 'verified'or 'requested',message)
end
team=function(c,p,row,teamId,teamObject,teamRow,preserveLife)
 need(teamRow,'The selected team is no longer available.')
 local vm=S.config(c)
 if S.kind(c)=='lobby'then
  need(teamObject,'The selected lobby team is no longer available.')
  need(S.live(p.lobbyPlayer),'The player has left the lobby.')
  need(accepted(vm,'AddOrMovePlayerToTeamAsync',p.lobbyPlayer,{TeamID=teamId}),'The game rejected this team move.')
 else
  if teamRow.isSpectator then return dofile(dir..'host_spectators.lua').move(c,p,row,true)end
  local ps=p.state;need(S.live(ps) and S.live(p.controller),'The player is no longer available.')
  if row.isSpectator then return dofile(dir..'host_spectators.lua').move(c,p,row,false,teamId)end
  local old=S.team(ps);need(old~=nil,'The current team is unknown.')
  if old==teamId then return result('verified',row.name..' is already on '..teamRow.name..'.')end
  -- Prefer the native setter; use the reflected team struct only when needed.
  S.call(ps,'SetTeam',{TeamID=teamId})
  if S.team(ps)~=teamId then
   local value=S.get(ps,'TeamID');need(value~=nil,'Native team identity is unavailable.')
   value.TeamID=teamId;ps.TeamID=value
  end
  need(S.team(ps)==teamId,'The game did not change the player team.')
  S.call(ps,'OnRep_TeamID',{TeamID=old});S.call(ps,'ForceNetUpdate')
  local pawn=S.get(ps,'PawnPrivate')
  if preserveLife then
   local alive,yes=S.call(pawn,'IsAlive')
   if not S.live(pawn)or not alive or yes~=true then return requested('Bot team changed; its current life was preserved.')end
  end
  if S.live(pawn)then
   need(accepted(p.controller,'UnPossess'),'The controller could not release its old pawn.')
   need(accepted(pawn,'K2_DestroyActor'),'The old team pawn could not be removed.')
  end
  need(accepted(c.mode,'RestartPlayer',p.controller),'Team changed, but the game did not accept the respawn request.')
 end
 return requested('Move requested: '..row.name..' to '..teamRow.name..'. Refresh the roster to confirm.')
end
local function visibility(c,policy,id)
 need(policy==1 or policy==2,'Choose Public or Private.')
 need(S.kind(c)=='lobby','Return to the custom lobby before changing visibility.')
 need(not rawget(_G,'SGLHostPrivacyPending'),'A visibility change is already pending.')
 local widgets=S.widgets(c,true)
 need(not S.live(widgets.setup),'Close the in-game lobby settings before changing visibility in SGL.')
 need(S.live(widgets.play),'Open the custom lobby screen first.')
 need(S.call(widgets.play,'OpenLobbySetupScene'),'The game could not open its lobby configuration.')
 rawset(_G,'SGLHostPrivacyPending',id)
 local instance,code=S.full(c.instance),c.lobby.code
 ExecuteWithDelay(320,function()ExecuteInGameThread(function()
  local opened
  local ok,err=pcall(function()
   local fresh=context();need(S.kind(fresh)=='lobby'and S.full(fresh.instance)==instance and fresh.lobby.code==code,'The hosting context changed.')
   opened=S.widgets(fresh,true).setup;need(S.live(opened),'The lobby settings did not open.')
   local got,vm=S.call(opened,'GetDataContext');need(got and S.live(vm),'The lobby settings model is unavailable.')
   local cfg=S.get(vm,'GameLobbyConfig');need(S.live(cfg),'The lobby configuration is unavailable.')
   set(cfg,'JoinPolicy',policy);S.call(cfg,'K2_BroadcastFieldValueChanged',FName('JoinPolicy',EFindName.FNAME_Find))
   need(S.call(opened,'ApplyLobbyConfig'),'The game rejected the visibility change.')
  end)
  if not ok then rawset(_G,'SGLHostLastControlError',tostring(err):sub(1,256))end
  if S.live(opened)then S.call(opened,'CloseScene')end
  if rawget(_G,'SGLHostPrivacyPending')==id then rawset(_G,'SGLHostPrivacyPending',nil)end
 end)end)
 return requested('Visibility change requested. The displayed policy updates after the game applies it.')
end
-- Recheck the live team counts and exact connection before a join correction.
-- A manual move or a second arrival may have fixed the imbalance in transit.
local function validateJoin(c,state,teams,rows,row,destination,reason)
 local from,connection,count=reason:match('^SGL%-JOIN:(%d+):([%w_]+):([HA])$')
 need(from and state.isFreeForAll==false and not row.isBot and not row.isHost and not row.isSpectator
  and row.teamId==tonumber(from),'Team placement changed. Automatic move cancelled.')
 if S.kind(c)=='match'then
  need(S.phase(c)=='Experience.Name.Primary'and row.connectionId and row.connectionId==connection,'The active match or connection changed.')
 else need(S.kind(c)=='lobby'and connection=='lobby','The lobby changed.')end
 local sizes={}
 for _,t in ipairs(teams)do if not t.isSpectator and t.id~=255 then sizes[t.id]=0 end end
 for _,p in ipairs(rows)do
  if not p.isSpectator and (not p.isBot or count=='A')then
   need(sizes[p.teamId]~=nil,'Waiting for team assignments.')
   sizes[p.teamId]=sizes[p.teamId]+1
  end
 end
 need(sizes[destination]and sizes[row.teamId]>=sizes[destination]+2,'The teams no longer need this move.')
 for _,n in pairs(sizes)do need(n>=sizes[destination],'The smallest team changed.')end
end
local function execute(c,state,action,target,value,reason,id)
 local allowed=false;for _,name in ipairs(state.actions)do if name==action then allowed=true end end
 need(allowed,'This action is not available in the current game phase.')
 if action=='create'then return dofile(dir..'host_selection.lua').begin(c,id,target,value,reason,true)
 elseif action=='start'then
  local play=S.widgets(c,true).play
  need(S.live(play)and S.get(play,'bIsLeader')==true,'The live host start control is unavailable.')
  need(S.call(play,'RequestStartGame'),'The game rejected starting the match.')
  return requested('Match start requested.')
 elseif action=='restart'then
  need(S.kind(c)=='match','A hosted match must be running.')
  need(S.call(c.mode,'RestartGame'),'The game rejected restarting this match.')
  return requested('Match restart requested.')
 elseif action=='end'then
  need(S.kind(c)=='match','A hosted match must be running.')
  local phase=S.phase(c);need(not phase:lower():find('postgame',1,true),'The match has already ended.')
  local esm,flow=S.get(c.mode,'ExperienceStateMachine'),S.get(c.mode,'GameFlowComponent')
  local useEsm=S.has(esm,'TransitionToNextExperience')
  need(useEsm or S.has(flow,'RunNextPhase'),'This mode has no supported match-ending transition.')
  local function patch(option)
   if S.live(option)then
    for _,key in ipairs({'bAllowTiebreaker','bAllowIntermission'})do
     local old=S.get(option,key);if old~=nil then set(option,key,type(old)=='number'and 0 or false)end
    end
   end
  end
  patch(S.get(c.mode,'BaseModeOptions'))
  for _,option in ipairs(S.array(S.get(S.get(c.state,'OptionContainer'),'Options'),256))do
   local ok,is=pcall(function()return option:IsA('/Script/GameFramework1047.GF1047GameOptions_GameMode')end)
   if ok and is then patch(option)end
  end
  local advanced
  if useEsm then S.call(esm,'BroadcastExperienceOutcome');advanced=S.call(esm,'TransitionToNextExperience')
  else advanced=S.call(flow,'RunNextPhase')end
  -- A failed/uncertain ESM call must not trigger a second transition path.
  need(advanced,'The game did not accept a match-ending transition.')
  return requested('Match end requested.')
 elseif action=='return'then
  local phase=S.phase(c):lower()
  need(S.kind(c)=='match'and (phase:find('postgame',1,true)or phase:find('postmatch',1,true)),'Return to lobby is available only after the match ends.')
  local ok,accepted=S.call(c.mode,'ReturnToMainMenuHost')
  need(ok and accepted~=false,'The game did not accept returning to the custom lobby.')
  return requested('Return to lobby requested.')
 elseif action=='select'then return dofile(dir..'host_selection.lua').begin(c,id,target,value,reason)
 elseif action=='shuffle'then
  need(S.kind(c)=='lobby'and S.layout(c).isFreeForAll==false,'Team shuffling requires a team-based custom lobby.')
  need(target==''and value==''and reason=='','Unexpected shuffle fields.')
  local vm=S.config(c)
  need(S.has(vm,'RandomizeTeamsAsync'),'Native team shuffling is unavailable.')
  need(accepted(vm,'RandomizeTeamsAsync'),'The game rejected shuffling teams.')
  return requested('Native team shuffle requested. Checking the roster.')
 elseif action=='bots'then
  if reason=='fill:lobby'then
   need(value=='0'or value=='1','Invalid bot switch.')
   if value=='0'then return bots(c,0,true,true)end
   -- The host may have resized the lobby since the last roster snapshot.
   local _,cfg=S.config(c);local limit=S.capacity(cfg)
   need(limit,'Waiting for the lobby size.')
   return bots(c,limit,true,true)
  end
  need(reason==''or reason=='balance:on'or reason=='balance:off'or reason=='fill:balance:on'or reason=='fill:balance:off','Invalid bot auto-balance setting.')
  local fill=reason:sub(1,5)=='fill:'
  local balance;if reason~=''then balance=reason=='balance:on'or reason=='fill:balance:on'end
  return bots(c,tonumber(value),balance,fill)
 elseif action=='visibility'then return visibility(c,tonumber(value),id)
 else
  local teams,rows,teamObjects,objects=S.roster(c);local row
  for _,p in ipairs(rows)do if p.id==target then row=p end end
  need(row and objects[target],'That player is no longer in this roster. Refresh before trying again.')
  if action=='kick'then return kick(c,objects[target],row,reason,value)end
  if action=='spectate'then
   need(not row.isBot and not row.isSpectator,'Choose a player who is currently playing.')
   if S.kind(c)=='lobby'then
    need(value=='','Unexpected lobby connection identity.')
    local vm=S.config(c);local spec=S.get(vm,'Spectators')
    need(S.live(spec)and S.has(vm,'AddOrMovePlayerToTeamAsync'),'The native Spectators group is unavailable.')
    local ok,accepted=S.call(vm,'AddOrMovePlayerToTeamAsync',objects[target].lobbyPlayer,{TeamID=S.team(spec)})
    need(ok and accepted~=false,'The game rejected moving the player to Spectators.')
    return requested('Move requested: '..row.name..' to Spectators. Checking the roster.')
   end
   need((S.connection(objects[target].state,objects[target].controller)or '')==value,'The player connection changed. Refresh before trying again.')
   return dofile(dir..'host_spectators.lua').move(c,objects[target],row,true)
  end
  if action=='team'then
   if reason:sub(1,9)=='SGL-JOIN:'then validateJoin(c,state,teams,rows,row,tonumber(value),reason)
   elseif reason=='SGL-SHUFFLE'then
    need(S.kind(c)=='lobby'and S.layout(c).isFreeForAll==false,'Team shuffling requires a team-based custom lobby.')
    need(not row.isSpectator and not row.isBot,'That player is no longer an active human. Team shuffle stopped.')
   end
   local number=tonumber(value);local group
   for _,t in ipairs(teams)do if t.id==number then group=t end end
   need(group and number%1==0,'The selected team is not available.')
   return team(c,objects[target],row,number,teamObjects[number],group)
  end
 end
 error('Unsupported host action.',0)
end
function M.run(id,config)
 local ok,reply=pcall(function()
  local build=dofile(dir..'installed-build.lua')
  need(type(build.gameExecutableSha256)=='string' and build.gameExecutableSha256:lower()=='619e4753e2f68c721764a19afe61b01daee723beaa946ef94ec6bb4e0c7c5747','Host actions require the verified game build.')
  need(type(id)=='string'and #id==32 and id:match('^[a-f0-9]+$'),'Invalid request identity.')
  local f=assert(io.open(config.output..'\\control-input-'..id..'.txt','rb'),'Host request input is unavailable.')
  local body=f:read(4097);f:close();need(#body<=4096 and not body:find('\r',1,true),'Host request exceeds its bounds.')
  local lines={};for line in body:gmatch('(.-)\n')do lines[#lines+1]=line end
  need(#lines==10 and body:sub(-1)=='\n'and lines[1]=='SGL-HOST-CONTROL-1'and lines[2]==id,'Invalid host request format.')
  for _,line in ipairs(lines)do need(not line:find('[%c]'),'Host request contains control characters.')end
  local expires=tonumber(lines[3]);need(expires and expires%1==0 and expires>=os.time()and expires<=os.time()+15,'This host request has expired.')
  local ledger=rawget(_G,'SGLHostActionLedger')or {};rawset(_G,'SGLHostActionLedger',ledger)
  local count=0;for key,entry in pairs(ledger)do if entry.expires<os.time()then ledger[key]=nil else count=count+1 end end
  if ledger[id]then need(ledger[id].body==body,'A request identity cannot be reused for another action.');return ledger[id].reply end
  need(count<128,'Too many pending host actions.')
  local c,state=context()
  local code=state.code~=''and state.code or '-';local current=state.state~=''and state.state or '-'
  need(lines[5]==state.instance and lines[6]==code and lines[7]==current,'The game/lobby changed. Refresh before trying again.')
  local action,target,value,reason=lines[4],lines[8],lines[9],lines[10]
  if target=='-'then target=''end;if value=='-'then value=''end;if reason=='-'then reason=''end
  need(#target<=512 and #value<=((action=='select'or action=='create')and 480 or (action=='kick'or action=='spectate')and 80 or 16)and #reason<=480,'Host action fields exceed their bounds.')
  local placeholder=result('rejected','This action was already attempted. Refresh status before trying again.')
  ledger[id]={body=body,expires=expires,reply=placeholder}
  rawset(_G,'SGLHostLastControlError',nil)
  local applied,valueOrError=pcall(execute,c,state,action,target,value,reason,id)
  local response=applied and valueOrError or result('rejected',tostring(valueOrError):sub(1,512))
  ledger[id].reply=response;return response
 end)
 return ok and reply or result('rejected',tostring(reply):sub(1,512))
end
return M
