-- Fixed native lobby selection. No console travel, arbitrary paths or SGA imports.
local source=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\')
local dir=assert(source:match('^(.*\\)'));local S=dofile(dir..'host_state.lua');local M={}
local function need(ok,message)if not ok then error(message,0)end end
local function same(a,b)return S.valid(a)and S.valid(b)and a:GetAddress()==b:GetAddress()end
local function key(v)return S.text(v,480):lower():gsub('[%s_%-]','')end
local function owned(o,c)
 for _=1,12 do if same(o,c.instance)then return true end;local ok,parent=S.call(o,'GetOuter');if not ok or not S.valid(parent)then return false end;o=parent end
 return false
end
local function subsystem(c)
 local lib=StaticFindObject('/Script/Engine.Default__SubsystemBlueprintLibrary')
 local cls=StaticFindObject('/Script/PortalWarsUI.PortalWarsUIGlobalDataSubsystem')
 if not S.valid(lib)or not S.valid(cls)then return nil end
 local ok,value=S.call(lib,'GetGameInstanceSubsystem',c.player,cls)
 if ok and S.live(value)then return value end
 ok,value=S.call(lib,'GetEngineSubsystem',cls)
 if ok and S.live(value)then return value end
end
local function candidates(c,kind)
 local found,seen={},{}
 local function add(o)
  if S.live(o)and not seen[S.full(o)]then need(#found<2048,'The native selection catalog exceeds its bounds.');seen[S.full(o)]=true;found[#found+1]=o end
 end
 local g=subsystem(c)
 for _,o in ipairs(S.array(S.get(g,kind=='mode'and 'GameModeViewModels'or 'GameMapViewModels'),2048))do add(o)end
 local cls='/Script/PortalWarsUI.PortalWarsUI'..(kind=='mode'and 'GameModeInfoViewModel'or 'GameMapInfoViewModel')
 ForEachUObject(function(o)
  if not S.live(o)then return end
  local ok,is=S.call(o,'IsA',cls)
  if ok and is and owned(o,c)then add(o)end
 end)
 return found
end
local function pick(c,kind,name,file)
 local matches={};local wanted=key(name);local variant=kind=='mode'and name:match('^PortalWarsGameVariant:(GV_[%w_]+)$')
 for _,vm in ipairs(candidates(c,kind))do
  local selectable=S.get(vm,'bCanBeSelectedByPlayer')~=false and S.get(vm,'bSelectionLocked')~=true
  local hit=false
  if kind=='mode'then
   -- Prefer exact extended names; never take a prefix/substring match.
   if variant then hit=S.text(S.get(S.get(vm,'GameVariantAssetId'),'PrimaryAssetName'),160)==variant
   else hit=key(S.get(vm,'ExtendedModeName'))==wanted end
  elseif #file>0 then hit=S.text(S.get(vm,'UgcId'),128):lower()==file:lower()
  else
   local ugc=S.text(S.get(vm,'UgcId'),128)
   local asset=S.get(vm,'MapAssetId');local native=S.text(S.get(asset,'PrimaryAssetName'),160):gsub('^MapData_',''):gsub('^MultiTeam_','')
   hit=#ugc==0 and (key(native)==wanted or key(S.get(vm,'MapName'))==wanted or key(S.get(vm,'DisplayName'))==wanted)
  end
  if hit and selectable then matches[#matches+1]=vm end
 end
 if kind=='mode'and not variant and #matches==0 then
  for _,vm in ipairs(candidates(c,kind))do
   if key(S.get(vm,'ModeName'))==wanted and S.get(vm,'bCanBeSelectedByPlayer')~=false and S.get(vm,'bSelectionLocked')~=true then matches[#matches+1]=vm end
  end
 end
 need(#matches<=1,'More than one native '..kind..' matches this name. Use its exact in-game name.')
 return matches[1]
end
local function context(job)
 local _,c=dofile(dir..'hosting.lua')(true)
 need(c and S.kind(c)=='lobby'and S.full(c.instance)==job.instance and c.lobby.code==job.code,'The hosting lobby changed. Selection stopped.')
 return c
end
local function visible(c,cls)
 local hit
 ForEachUObject(function(o)
  if not S.live(o)or not owned(o,c)then return end
  local ok,is=S.call(o,'IsA',cls);local shown,yes=S.call(o,'IsVisible')
  if ok and is and shown and yes then need(not hit,'More than one selection scene is open.');hit=o end
 end)
 return hit
end
function M.available(c)
 if S.kind(c)~='lobby'then return false end
 local widgets=S.widgets(c)
 return S.live(widgets.play)and S.has(widgets.play,'OpenLobbySetupScene')and S.has(widgets.play,'RequestStartGame')
end
function M.begin(c,id,mode,map,file)
 need(M.available(c),'Open your custom lobby before selecting the next match.')
 need(#mode>0 and #mode<=480 and #map>0 and #map<=480,'Invalid rotation selection.')
 need(#file==0 or file:match('^%x%x%x%x%x%x%x%x%-%x%x%x%x%-%x%x%x%x%-%x%x%x%x%-%x%x%x%x%x%x%x%x%x%x%x%x$'),'Invalid map identity.')
 local previous=rawget(_G,'SGLHostSelection')
 if previous and previous.status=='pending'and (previous.instance~=S.full(c.instance)or previous.code~=c.lobby.code or os.time()>previous.expires)then
  previous.status='rejected';previous.message='The previous selection expired or its lobby changed.'
 end
 need(not previous or previous.status~='pending','A lobby selection is already pending.')
 local widgets=S.widgets(c,true);need(not S.live(widgets.setup),'Close the in-game lobby settings before rotating in SGL.')
 local job={id=id,status='pending',message='Selecting next match…',instance=S.full(c.instance),code=c.lobby.code,mode=mode,map=map,file=file,expires=os.time()+12}
 -- Reject a missing/ambiguous mode before opening or mutating the setup scene.
 need(pick(c,'mode',mode,''),'The selected gamemode is not available. Use its exact in-game name.')
 rawset(_G,'SGLHostSelection',job)
 local function finish(ok,message)
  job.status=ok and 'verified'or 'rejected';job.message=message
 end
 local function later(ms,fn)
  ExecuteWithDelay(ms,function()ExecuteInGameThread(function()
   if rawget(_G,'SGLHostSelection')~=job or job.status~='pending'then return end
   local ok,err=pcall(function()need(os.time()<=job.expires,'Lobby selection timed out.');fn(context(job))end)
   if not ok then finish(false,tostring(err):sub(1,256))end
  end)end)
 end
 local function apply(fresh,attempt)
  local setup=S.widgets(fresh,true).setup;need(S.live(setup),'The lobby settings did not open.')
  local modeVM=pick(fresh,'mode',mode,'');need(modeVM,'The selected mode is no longer available.')
  local mapVM=pick(fresh,'map',map,file)
  if not mapVM then
   need(attempt<7,'The selected map is not available. Install it and use its exact in-game name.')
   if attempt==0 then need(S.call(setup,'InitGameMapSelection'),'The map browser could not open.')end
   local browser=visible(fresh,'/Script/PortalWarsUI.PortalWarsUIMapBrowserScene')
   if browser then
    local ok,vm=S.call(browser,'GetDataContext')
    if ok and S.live(vm)then
     if #file>0 then
      -- Native UGC provider is required for P2P map-file streaming.
      local provider=S.get(vm,'UGCCommunityProvider');need(S.live(provider),'The installed-map provider is unavailable.')
      vm.SelectedProviderType=3;vm.SelectedProvider=provider
      S.call(vm,'K2_BroadcastFieldValueChanged',FName('SelectedProviderType',EFindName.FNAME_Find))
      S.call(vm,'K2_BroadcastFieldValueChanged',FName('SelectedProvider',EFindName.FNAME_Find))
     else S.call(vm,'SwitchToBuiltinProvider')end
     S.call(vm,'SetFilterString',map)
    end
   end
   later(400,function(nextContext)apply(nextContext,attempt+1)end);return
  end
  local got,model=S.call(setup,'GetDataContext');local cfg=S.get(model,'GameLobbyConfig');local game=S.get(cfg,'GameConfig')
  need(got and S.live(game)and S.has(setup,'ApplyLobbyConfig'),'The native lobby game configuration is unavailable.')
  local beforeMap,beforeMode=S.get(game,'GameMapInfo'),S.get(game,'GameModeInfo')
  need(S.valid(beforeMap)and S.valid(beforeMode),'The existing lobby selection is unavailable.')
  -- Both targets resolved before either field changes. Restore the draft on failure.
  local applied,err=pcall(function()
   game.GameMapInfo=mapVM;game.GameModeInfo=modeVM
   need(same(S.get(game,'GameMapInfo'),mapVM)and same(S.get(game,'GameModeInfo'),modeVM),'The native selection was not accepted.')
   S.call(game,'K2_BroadcastFieldValueChanged',FName('GameMapInfo',EFindName.FNAME_Find))
   S.call(game,'K2_BroadcastFieldValueChanged',FName('GameModeInfo',EFindName.FNAME_Find))
   local ok,accepted=S.call(setup,'ApplyLobbyConfig');need(ok and accepted~=false,'The game did not accept this lobby configuration.')
  end)
  if not applied then pcall(function()game.GameMapInfo=beforeMap;game.GameModeInfo=beforeMode end);error(err,0)end
  job.setup=setup;job.mapVM=mapVM;job.modeVM=modeVM
  later(600,function(verified)
   local _,cfgNow=S.config(verified);local gameNow=S.get(cfgNow,'GameConfig')
   need(same(S.get(gameNow,'GameMapInfo'),job.mapVM)and same(S.get(gameNow,'GameModeInfo'),job.modeVM),'The committed lobby selection was not confirmed. No start request was sent.')
   local browser=visible(verified,'/Script/PortalWarsUI.PortalWarsUIMapBrowserScene');if browser then S.call(browser,'CloseScene')end
   S.call(setup,'CloseScene');finish(true,'Map and gamemode applied.')
  end)
 end
 local opened,accepted=S.call(widgets.play,'OpenLobbySetupScene')
 if not opened or accepted==false then finish(false,'The lobby settings could not open.');return {profile=S.profile,status='rejected',message=job.message}end
 later(350,function(fresh)apply(fresh,0)end)
 return {profile=S.profile,status='requested',message=job.message}
end
return M
