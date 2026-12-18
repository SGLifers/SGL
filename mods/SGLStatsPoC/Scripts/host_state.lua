-- Native host snapshot helpers. No actions are performed by read().
local M={profile='sgl-host-controls-v1'}
function M.valid(o)local ok,v=pcall(function()return o and o:IsValid()end);return ok and v==true end
function M.get(o,key)local ok,v=pcall(function()return o[key]end);if ok then return v end end
function M.full(o)local ok,v=pcall(function()return o:GetFullName()end);return ok and type(v)=='string'and v or '' end
function M.live(o)local n=M.full(o);return M.valid(o) and #n>0 and not n:find('Default__',1,true)end
function M.call(o,method,...)
 if not M.valid(o) then return false end
 local args=table.pack(...);return pcall(function()return o[method](o,table.unpack(args,1,args.n))end)
end
function M.has(o,method)local ok,v=pcall(function()return o[method]end);return ok and v~=nil end
function M.text(v,limit)
 local ok,s=pcall(function()return type(v)=='string' and v or v:ToString()end)
 if ok and type(s)=='string' and #s>0 and #s<=(limit or 512) and not s:find('[%c]') then return s end
 return ''
end
function M.array(a,limit)
 if not a then return {} end
 local n=a:GetArrayNum();assert(type(n)=='number' and n>=0 and n<=(limit or 64),'Native host array exceeds bounds')
 local out={}
 a:ForEach(function(_,e)
  assert(#out<(limit or 64),'Native host array grew during read')
  local ok,v=pcall(function()return e:get()end);out[#out+1]=ok and v or e
 end)
 assert(#out==n and a:GetArrayNum()==n,'Native host array changed during read');return out
end
function M.team(o)
 local v=M.get(o,'TeamID');if type(v)~='number' then v=M.get(v,'TeamID')end
 if type(v)=='number' and v%1==0 and v>=0 and v<=255 then return v end
end
function M.kind(c)
 local state=M.full(c.state)
 if M.live(c.state) and M.live(c.mode) and not state:find('MainMenu',1,true) then return 'match' end
 if c.lobby and c.lobby.host==true then return 'lobby' end
 return 'unavailable'
end
function M.phase(c)return M.text(M.get(M.get(c.state,'CurrentExperienceBlock'),'TagName'),128)end
local function same(a,b)return M.valid(a) and M.valid(b) and a:GetAddress()==b:GetAddress()end
function M.connection(ps,pc)
 -- Resolve only the current remote controller's own native connection. Never
 -- dereference FUniqueNetIdRepl or infer account identity from a display name.
 local ok,isLocal=M.call(pc,'IsLocalPlayerController')
 if not ok or isLocal~=false or not same(M.get(pc,'PlayerState'),ps)then return nil end
 local connection=M.get(pc,'NetConnection')
 if not M.live(connection)or not same(M.get(connection,'PlayerController'),pc)or not same(M.get(pc,'Player'),connection)then return nil end
 local id=M.full(connection):match('%.(IpConnection_%d+)$')
 if id and #id<=80 then return id end
end
function M.config(c)
 local vm=M.get(c.subsystem,'GameLobbyVM')
 local cfg=M.get(vm,'LobbyConfig');if not M.valid(cfg) then cfg=M.get(c.subsystem,'GameLobbyConfigVM')end
 return vm,cfg
end
function M.capacity(cfg)
 local limit=M.get(cfg,'MaxPlayerCount')
 if type(limit)=='number'and limit%1==0 and limit>=1 and limit<=64 then return limit end
end
function M.ownedBot(c,component)
 if not M.live(component)then return false end
 local owned,owner=M.call(component,'GetOwner')
 local typed,is=M.call(component,'IsA','/Script/AIFramework1047.AIF1047BotSpawningComponent')
 return owned and same(owner,c.state)and typed and is==true
end
function M.rememberBot(c,component)
 assert(M.ownedBot(c,component),'The bot component is not owned by this game state.')
 rawset(_G,'SGLHostBotCache',{state=M.full(c.state),instance=M.full(c.instance),component=component})
end
function M.bot(c)
 if M.kind(c)~='match' then return nil end
 local api=StaticFindObject('/Script/AIFramework1047.Default__AIF1047BotSpawningComponent')
 local ok,component=M.call(api,'FindBotSpawningComponent',c.state,false)
 local function active(value)
  if not M.ownedBot(c,value)then return false end
  local read,enabled=M.call(value,'IsActive');return not read or enabled~=false
 end
 if ok and active(component)then return component end
 local fallback=ok and M.ownedBot(c,component)and component or nil
 -- Round modes can replace/deactivate their spawner while retaining the same
 -- GameState. Inspect only its own components, never the global UObject list.
 local classOk,cls=pcall(StaticFindObject,'/Script/AIFramework1047.AIF1047BotSpawningComponent')
 if classOk and M.valid(cls)then
  local got,components=M.call(c.state,'GetComponentsByClass',cls)
  if got then
   local entries=type(components)=='table'and not components.GetArrayNum and components or M.array(components,32)
   assert(#entries<=32,'Too many bot components')
   local selected,ambiguous=nil,false
   for _,value in ipairs(entries)do if active(value)then if selected then ambiguous=true else selected=value end end end
   if selected and not ambiguous then return selected end
  end
 end
 if fallback then return fallback end
 local cached=rawget(_G,'SGLHostBotCache')
 if cached and cached.state==M.full(c.state)and cached.instance==M.full(c.instance)and M.ownedBot(c,cached.component)then return cached.component end
end
function M.botOptions(c)
 local options={}
 for _,option in ipairs(M.array(M.get(M.get(c.state,'OptionContainer'),'Options'),256))do
  local ok,is=M.call(option,'IsA','/Script/AIFramework1047.AIF1047GameOptions_BotSpawning')
  if ok and is==true and M.live(option)then options[#options+1]=option end
 end
 return options
end
function M.botFactory(c,players)
 if M.kind(c)~='match'or M.phase(c):lower():find('postgame',1,true)then return nil end
 if not players then local _,rows=M.roster(c);players=rows end
 for _,player in ipairs(players)do if player.isBot then return nil end end
 if #M.botOptions(c)==0 then return nil end
 -- Only the game's loaded bot-spawner blueprint and reflected Actor APIs.
 -- Discovery never creates a component or loads assets.
 local cls=StaticFindObject('/Game/GameModes/Components/BP_BotSpawner.BP_BotSpawner_C')
 local template=StaticFindObject('/Game/GameModes/Components/BP_BotSpawner.Default__BP_BotSpawner_C')
 if not M.valid(cls)or not M.full(cls):match('^BlueprintGeneratedClass ')or not M.valid(template)then return nil end
 local typed,is=M.call(template,'IsA','/Script/AIFramework1047.AIF1047BotSpawningComponent')
 if not typed or is~=true then return nil end
 for _,name in ipairs({'AddComponentByClass','GetTransform'})do
  local fn=StaticFindObject('/Script/Engine.Actor:'..name)
  if not M.valid(fn)or not M.full(fn):match('^Function ')or not M.has(c.state,name)then return nil end
 end
 for _,name in ipairs({'SpawnOneBot','RemoveOneBot','RemoveAllBots'})do if not M.has(template,name)then return nil end end
 return cls,template
end
function M.widgets(c,force)
 -- UObject wrappers must not survive map travel. MainMenu can reuse the same
 -- object path on a later visit, so even a world-name keyed cache is unsafe.
 rawset(_G,'SGLHostWidgetCache',nil)
 local cache={}
 local instance=M.full(c.instance)
 local wanted={play='/Script/PortalWarsUI.PortalWarsUILobbyPlayButtonWidget',setup='/Script/PortalWarsUI.PortalWarsUICustomGameLobbySetupScene'}
 local found={play={},setup={}}
 local path=instance:match('^[^ ]+ (.+)$')
 if not path then return cache end
 ForEachUObject(function(o)
  if not M.valid(o) then return end
  local n=M.full(o)
  if n:find('Default__',1,true) or not n:find(path,1,true) then return end
  local typeName=n:match('^([^ ]+) ')
  if typeName~='WBP_LobbyPlayButton_C'and typeName~='WBP_CustomLobbyPlayButton_C'and typeName~='PortalWarsUILobbyPlayButtonWidget'
   and typeName~='WBP_S_CustomLobbySetup_C'and typeName~='PortalWarsUICustomGameLobbySetupScene'then return end
  for key,cls in pairs(wanted)do
   local ok,is=pcall(function()return o:IsA(cls)end)
   if ok and is then
    assert(#found[key]<16,'Too many live host widgets');found[key][#found[key]+1]=o
   end
  end
 end)
 for key,objects in pairs(found)do
  cache[key]=nil
  for _,o in ipairs(objects)do
   local ok,visible=M.call(o,'IsVisible')
   if ok and visible and (key~='play' or M.get(o,'bIsLeader')==true) then
    if cache[key]then cache[key]=nil;break end
    cache[key]=o
   end
  end
 end
 return cache
end
function M.layout(c,refresh)
 if M.kind(c)=='lobby'then
  local _,cfg=M.config(c);local value=M.get(M.get(M.get(M.get(cfg,'GameConfig'),'GameModeInfo'),'GameOptions'),'bIsFreeForAll')
  local result={names={}};if type(value)=='boolean'then result.isFreeForAll=value end;return result
 end
 local path=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\');local dir=assert(path:match('^(.*\\)'))
 local ok,value=pcall(function()return dofile(dir..'host_layout.lua').read(c,refresh)end)
 return ok and value or {names={}}
end
function M.roster(c)
 local vm=M.get(c.subsystem,'GameLobbyVM')
 local layout=M.layout(c,false);local freeForAll=layout.isFreeForAll
 local teams,teamObjects,players,objects={},{},{},{}
 local seen={}
 local function addTeam(t,spectator,fallback)
  if not M.live(t) then return end
  local id=M.team(t);if not id then return end
  assert(not seen[id],'Duplicate native team IDs');seen[id]=true
  local name=M.text(M.get(t,'TeamName'),120)
  if #name==0 then name=M.text(M.get(t,'DisplayName'),120)end
  if #name==0 then name=fallback or (spectator and 'Spectators' or ('Team '..tostring(id)))end
  if not spectator and layout.names[id]then name=layout.names[id]end
  teams[#teams+1]={id=id,name=name,isSpectator=spectator};teamObjects[id]=t
 end
 if freeForAll~=true then for _,t in ipairs(M.array(M.get(vm,'Teams'),24))do addTeam(t,false)end end
 local spec=M.get(vm,'Spectators')
 local ffa=M.get(vm,'FFATeam')
 -- Some lobby models use the same placeholder team ID for the Game and
 -- Spectators containers. Keep their player membership distinct by object.
 if freeForAll==true and M.live(ffa)and M.team(ffa)==M.team(spec)then addTeam(ffa,false,'Game')else addTeam(spec,true)end
 if freeForAll~=true then for id,name in pairs(layout.names)do if not seen[id]then seen[id]=true;teams[#teams+1]={id=id,name=name,isSpectator=false}end end end
 if M.live(ffa)and (freeForAll==true or M.kind(c)=='lobby'and freeForAll==nil)then local id=M.team(ffa);if id and not seen[id]then addTeam(ffa,false,'Game')end end
 if M.kind(c)=='lobby' then
  -- The lobby keeps both its team rows and an FFA mirror populated. Only the
  -- native selected mode's active view owns the displayed team assignment.
  local all={}
  for id,t in pairs(teamObjects)do
   if same(t,spec)or freeForAll==nil or (freeForAll==true and same(t,ffa))or (freeForAll==false and not same(t,ffa))then
    all[#all+1]={id=id,object=t}
   end
  end
  if M.live(ffa)then
   local id=M.team(ffa);local present=false
   for _,group in ipairs(all)do if same(group.object,ffa)then present=true end end
   if id and not present and freeForAll~=false then all[#all+1]={id=id,object=ffa}end
  end
  if M.live(spec)then
   local present=false;for _,group in ipairs(all)do if same(group.object,spec)then present=true end end
   if not present and M.team(spec)then all[#all+1]={id=M.team(spec),object=spec}end
  end
  for _,group in ipairs(all)do
   for _,p in ipairs(M.array(M.get(group.object,'Players'),64))do
    if M.live(p)then
     local id=M.full(p);assert(#id<=512 and not objects[id],'Duplicate native lobby players')
     local base=M.get(p,'PlayerVM');local name=M.text(M.get(base,'UserName'),160)
     if #name==0 then name=M.text(M.get(base,'PlatformUserName'),160)end
     if #name==0 then name=M.text(M.get(p,'DisplayName'),160)end
     if #name>0 then
      assert(#players<64,'Too many lobby players');objects[id]={lobbyPlayer=p}
      players[#players+1]={id=id,name=name,teamId=group.id,isBot=false,isHost=same(p,M.get(vm,'LocalLobbyPlayer')),isSpectator=same(group.object,spec)}
     end
    end
   end
  end
 else
  for _,ps in ipairs(M.array(M.get(c.state,'PlayerArray'),64))do
   if M.live(ps)then
    local id=M.full(ps);assert(#id<=512 and not objects[id],'Duplicate native match players')
    local ok,name=M.call(ps,'GetPlayerName');name=ok and M.text(name,160)or ''
    if #name==0 then name=M.text(M.get(ps,'PlayerNamePrivate'),160)end
    local team=M.team(ps)
    if #name>0 and team then
     local _,pc=M.call(ps,'GetOwner');local _,localHost=M.call(pc,'IsLocalPlayerController')
     local localPC=M.get(c.player,'PlayerController')
     localHost=localHost==true or same(pc,localPC) or same(ps,M.get(localPC,'PlayerState'))
     local bot=M.get(ps,'bIsABot');bot=bot==true or bot==1
     local spectator=M.get(ps,'bIsSpectator');local only=M.get(ps,'bOnlySpectator')
     spectator=spectator==true or spectator==1 or only==true or only==1
     if not seen[team]and not spectator then
      seen[team]=true;teams[#teams+1]={id=team,name=layout.names[team]or('Team '..team),isSpectator=false}
     end
     objects[id]={state=ps,controller=pc};players[#players+1]={id=id,name=name,teamId=team,isBot=bot,isHost=localHost==true,isSpectator=spectator,
      connectionId=not bot and not localHost and M.connection(ps,pc)or nil}
    end
   end
  end
 end
 return teams,players,teamObjects,objects
end
function M.read(c,options)
 options=options or {}
 local source=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\');local dir=assert(source:match('^(.*\\)'))
 local json=dofile(dir..'json_encode.lua')
 local kind=M.kind(c)
 local result={profile=M.profile,host=kind~='unavailable',phase=kind,instance=M.full(c.instance),state=kind=='match' and M.full(c.state)or '',
  code=c.lobby and c.lobby.code or '',actions=json.array(),players=json.array(),teams=json.array(),message=''}
 result.experience=kind=='match'and M.phase(c)or ''
 result.rotationProtocol=1
 result.joinBalanceProtocol=1
 local selection=rawget(_G,'SGLHostSelection')
 -- A failure before the new lobby code resolves must still reach the
 -- originating request. Never forward a successful result to a different lobby.
 local unbound=selection and selection.creating and selection.code=='' and selection.status~='verified'and os.time()<=selection.expires+15
 if selection and selection.instance==M.full(c.instance)and c.lobby and (selection.code==c.lobby.code or unbound)then
  if selection.status=='pending'and os.time()>selection.expires then selection.status='rejected';selection.message='Lobby selection timed out. No start request was sent.'end
  result.selection={id=selection.id,status=selection.status,message=selection.message}
 end
 local last=rawget(_G,'SGLHostLastControlError');if type(last)=='string'then result.message=last:sub(1,256)end
 if kind=='unavailable'then result.message='Host controls are available only in your own lobby.';return result end
 local layout=M.layout(c,options.layout);result.isFreeForAll=layout.isFreeForAll
 local teams,players,_,objects=M.roster(c);result.players=json.array(players);result.teams=json.array(teams)
 local specOk,spec=pcall(dofile,dir..'host_spectators.lua')
 for _,row in ipairs(players)do
  if kind=='lobby'then local lobbyVM=M.config(c);row.canSpectate=not row.isSpectator and M.live(M.get(lobbyVM,'Spectators'))and M.has(lobbyVM,'AddOrMovePlayerToTeamAsync');row.canPlay=M.has(lobbyVM,'AddOrMovePlayerToTeamAsync')
  elseif specOk then local ok,a,b=pcall(spec.available,c,objects[row.id],row);if ok then row.canSpectate=a;row.canPlay=b end end
 end
 result.moderationProtocol=1
 if options.activity then
  local activityOk,activity=pcall(dofile,dir..'host_activity.lua')
  if activityOk then
  for _,row in ipairs(players)do
   local ok,value=pcall(activity.read,c,objects[row.id],row)
   if ok then row.activity=value end
  end
  end
 end
 if options.kills and kind=='match'and M.phase(c)=='Experience.Name.PostGame'then
  local ok,kills=pcall(function()return dofile(dir..'host_kills.lua').read(c)end)
  if ok and kills then result.finalKills=json.array(kills)end
 end
 if options.xp and kind=='match'and M.phase(c)=='Experience.Name.PostGame'then
  local ok,xp=pcall(function()return dofile(dir..'host_xp.lua').read(c)end)
  if ok and xp then result.finalXp=json.array(xp)end
 end
 local vm,cfg=M.config(c);result.lobbyCapacity=M.capacity(cfg)
 local policy=M.get(cfg,'JoinPolicy');if type(policy)=='number'and policy>=1 and policy<=3 then result.visibility=policy end
 if kind=='lobby'then
  if type(layout.isFreeForAll)=='boolean'and M.has(vm,'RandomizeTeamsAsync')then result.teamShuffleProtocol=2;if layout.isFreeForAll==false then result.actions[#result.actions+1]='shuffle'end end
  local widgets=M.widgets(c)
  if M.live(widgets.play) and M.has(widgets.play,'RequestStartGame')then result.actions[#result.actions+1]='start' end
  if M.live(widgets.play) and M.has(widgets.play,'OpenLobbySetupScene')then result.actions[#result.actions+1]='visibility'end
  if M.live(widgets.play)and M.has(widgets.play,'OpenLobbySetupScene')and M.has(widgets.play,'RequestStartGame')then result.actions[#result.actions+1]='select'end
 else
  if M.has(c.mode,'RestartGame')then result.actions[#result.actions+1]='restart'end
  if M.has(M.get(c.mode,'ExperienceStateMachine'),'TransitionToNextExperience') or M.has(M.get(c.mode,'GameFlowComponent'),'RunNextPhase')then result.actions[#result.actions+1]='end'end
  local phase=M.phase(c):lower()
  if (phase:find('postgame',1,true)or phase:find('postmatch',1,true))and M.has(c.mode,'ReturnToMainMenuHost')then result.actions[#result.actions+1]='return'end
  local ok,spawner=pcall(M.bot,c)
  if ok and spawner then
   result.botCount=#M.array(M.get(spawner,'SpawnedBotList'),64)
   result.actions[#result.actions+1]='bots'
  else
   local available,factory=pcall(M.botFactory,c,players)
   if available and factory then result.botCount=0;result.botCanInitialize=true;result.actions[#result.actions+1]='bots'end
  end
  if result.botCount~=nil then
   local options=M.botOptions(c);local balance,known=nil,#options>0
   for _,option in ipairs(options)do
    local value=M.get(option,'bAutoRebalance')
    if type(value)=='number'and (value==0 or value==1)then value=value==1 end
    if type(value)~='boolean'or (balance~=nil and balance~=value)then known=false;break end
    balance=value
   end
   local methods=spawner
   if not methods then local _,template=M.botFactory(c,players);methods=template end
   if known and M.has(methods,'RebalanceBots')then result.botLobbyProtocol=1;result.botSettingsProtocol=1;result.botFillProtocol=1;result.botTeamBalanceProtocol=1;result.botAutoRebalance=balance end
  end
 end
 local canKick=kind=='lobby'and M.has(vm,'KickPlayer')or (kind=='match'and M.has(M.get(c.mode,'GameSession'),'KickPlayer'))
 if kind=='match'and not canKick then
  for _,p in ipairs(players)do
   if not p.isHost and not p.isBot and M.has(objects[p.id].controller,'ServerKickForInactivity')then canKick=true;break end
  end
 end
 if canKick then result.actions[#result.actions+1]='kick'end
 for _,row in ipairs(players)do if row.canSpectate then result.actions[#result.actions+1]='spectate';break end end
 if #teams>0 then result.actions[#result.actions+1]='team'end
 return result
end
return M
