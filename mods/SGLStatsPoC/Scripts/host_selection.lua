-- Fixed native lobby selection. No console travel, arbitrary paths or SGA imports.
local source=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\')
local dir=assert(source:match('^(.*\\)'));local S=dofile(dir..'host_state.lua');local M={}
local function trace(job,message)if job.creating then print('[SGL Create] '..message..'\n')end end
local function need(ok,message)if not ok then error(message,0)end end
local function same(a,b)return S.valid(a)and S.valid(b)and a:GetAddress()==b:GetAddress()end
local function key(v)return S.text(v,480):lower():gsub('[%s_%-]','')end
local function identity(s)
 s=s:lower();local guid=s:gsub('[{}%-]','');if #guid==32 and guid:match('^%x+$')then return guid end;return s
end
local function mapFile(vm)
 local ok,content=S.call(vm,'GetMapAsOnlineGameContent')
 local file=ok and S.text(S.get(content,'FileId'),180)or ''
 local value=#file>0 and file or S.text(S.get(vm,'UgcId'),180)
 if identity(value)==string.rep('0',32)then return ''end;return value
end
local function asset(vm,field)return S.text(S.get(S.get(vm,field),'PrimaryAssetName'),160)end
local function matchesMap(actual,expected,file)
 if same(actual,expected)then return true end
 local expectedFile=#file>0 and file or mapFile(expected)
 if #expectedFile>0 then return identity(mapFile(actual))==identity(expectedFile)end
 return #asset(expected,'MapAssetId')>0 and asset(actual,'MapAssetId')==asset(expected,'MapAssetId')and #S.text(S.get(actual,'UgcId'),180)==0
end
local function matchesMode(actual,expected)
 return same(actual,expected)or (#asset(expected,'GameVariantAssetId')>0 and asset(actual,'GameVariantAssetId')==asset(expected,'GameVariantAssetId')and S.text(S.get(actual,'ExtendedModeName'))==S.text(S.get(expected,'ExtendedModeName')))
end
local function owned(o,c)
 for _=1,24 do if same(o,c.instance)or same(o,c.player)then return true end;local ok,parent=S.call(o,'GetOuter');if not ok or not S.valid(parent)then return false end;o=parent end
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
local function creationFrontend(c,setup)
 local lib=StaticFindObject('/Script/Engine.Default__SubsystemBlueprintLibrary')
 local cls=StaticFindObject('/Script/PortalWarsUI.PortalWarsUIFrontEndDataSubsystem')
 local ok,front=S.call(lib,'GetWorldSubsystem',c.world,cls)
 local got,current=S.call(front,'GetCustomGameLobbySetupScene')
 need(ok and S.live(front)and got and same(current,setup),'The native creation controller is unavailable.')
 return front
end
local function candidates(c,kind,canonicalOnly)
 local found,seen={},{}
 local function add(o)
  if S.live(o)and not seen[S.full(o)]then need(#found<2048,'The native selection catalog exceeds its bounds.');seen[S.full(o)]=true;found[#found+1]=o end
 end
 if kind=='mode'and not canonicalOnly then
  -- Reopened categories reuse saved view models whose Outer can be an older
  -- scene. The current selector's actual items are the authoritative catalog.
  for _,o in ipairs(c.selectionModes or {})do add(o)end
  return found
 end
 if kind=='map'and c.selectionMaps then
  for _,o in ipairs(c.selectionMaps)do add(o)end
  return found
 end
 local g=subsystem(c)
 for _,o in ipairs(S.array(S.get(g,kind=='mode'and 'GameModeViewModels'or 'GameMapViewModels'),2048))do add(o)end
 return found
end
local function pick(c,kind,name,file)
 local matches={};local wanted=key(name);local variant=kind=='mode'and name:match('^PortalWarsGameVariant:(GV_[%w_]+)$')or nil
 local pool=candidates(c,kind,variant~=nil or (kind=='map'and #file==0))
 for _,vm in ipairs(pool)do
  -- Local UGC entries leave the built-in selectability flag false even when
  -- the native map tile accepts them. Require their exact file identity and
  -- unlocked state; ApplyLobbyConfig still validates the actual selection.
  local selectable=S.get(vm,'bSelectionLocked')~=true and (kind=='map'and (#file>0 or c.selectionMaps~=nil)or S.get(vm,'bCanBeSelectedByPlayer')~=false)
  local hit=false
  if kind=='mode'then
   -- Prefer exact extended names; never take a prefix/substring match.
   if variant then hit=S.text(S.get(S.get(vm,'GameVariantAssetId'),'PrimaryAssetName'),160)==variant
   else
    local extended=key(S.get(vm,'ExtendedModeName'))
    hit=extended==wanted or extended==key(S.text(S.get(vm,'ModeName'))..' ('..name..')')
   end
  elseif #file>0 then hit=identity(mapFile(vm))==identity(file)
  else
   local ugc=S.text(S.get(vm,'UgcId'),128)
   local asset=S.get(vm,'MapAssetId');local native=S.text(S.get(asset,'PrimaryAssetName'),160):gsub('^MapData_',''):gsub('^MultiTeam_','')
   hit=(#ugc==0 or c.selectionMaps~=nil)and (key(native)==wanted or key(S.get(vm,'MapName'))==wanted or key(S.get(vm,'DisplayName'))==wanted or key(S.get(S.get(vm,'AuthoredAssetInfo'),'AssetName'))==wanted)
  end
  if hit and selectable then matches[#matches+1]=vm end
 end
 if kind=='mode'and not variant and #matches==0 then
  for _,vm in ipairs(pool)do
   if key(S.get(vm,'ModeName'))==wanted and S.get(vm,'bCanBeSelectedByPlayer')~=false and S.get(vm,'bSelectionLocked')~=true then matches[#matches+1]=vm end
  end
 end
 need(#matches<=1,'More than one native '..kind..' matches this name. Use its exact in-game name.')
 return matches[1]
end
local function context(job)
 trace(job,'Reading current menu context')
 local _,c=dofile(dir..'hosting.lua')(true)
 trace(job,'Current menu context read')
 if job.creationSubmitted and (not c or not S.live(c.instance))then return nil end
 need(c and S.full(c.instance)==job.instance,'The game instance changed. Selection stopped.')
 if job.creating then
  local lobby=dofile(dir..'host_lobby.lua')
  -- The menu can disappear between submission and the first authoritative
  -- lobby read. After submission only the read-only verifier may run.
  if not job.creationSubmitted then need(lobby.menu(c),'Another lobby became active. Creation stopped.')end
 else need(S.kind(c)=='lobby'and c.lobby.code==job.code,'The hosting lobby changed. Selection stopped.')end
 return c
end
local function visible(c,cls)
 local hit
 ForEachUObject(function(o)
  if not S.live(o)then return end
  local n=S.full(o);local kind=cls:find('MapBrowser',1,true)and 'MapBrowser'or cls:find('CategorySelection',1,true)and 'GamemodeCategorySelection'or 'GamemodeSelection'
  if not n:match('^([^ ]+) '):find(kind,1,true)or not owned(o,c)then return end
  local ok,is
  if kind=='MapBrowser'then ok=true;is=n:match('^WBP_S_MapBrowser_C ')~=nil
  else ok,is=S.call(o,'IsA',cls)end
  local shown,yes=S.call(o,'IsVisible')
  if ok and is and shown and yes then need(not hit,'More than one selection scene is open.');hit=o end
 end)
 return hit
end
function M.available(c)
 if S.kind(c)~='lobby'then return false end
 local widgets=S.widgets(c)
 return S.live(widgets.play)and S.has(widgets.play,'OpenLobbySetupScene')and S.has(widgets.play,'RequestStartGame')
end
local function finish(job,ok,message)
 job.status=ok and 'verified'or 'rejected';job.message=message
 trace(job,'Result: '..job.status..' ('..(job.confirmStage or 'setup')..')')
 -- Only close scenes opened by this job. Never close a new browser the host
 -- opened after the selection, or submit another close during an outro.
 for _,widget in pairs({job.modeSelector,not job.mapClosing and job.mapScene or nil,job.customCategory,job.setup})do
  if S.live(widget)then local shown,yes=S.call(widget,'IsVisible');if shown and yes then S.call(widget,'CloseScene',true)end end
 end
 job.setup=nil;job.mapVM=nil;job.modeVM=nil;job.modeSelector=nil;job.customCategory=nil;job.continue=nil;job.mapScene=nil;job.resolvedMode=nil
end
-- Advance from the bridge's existing game-thread request loop. Nested
-- ExecuteWithDelay/ExecuteInGameThread callbacks can invalidate UE4SS Lua
-- registry references across repeated native scene transitions.
function M.tick()
 local job=rawget(_G,'SGLHostSelection')
 if not job or job.status~='pending'then return end
 if os.time()>job.expires then finish(job,false,'Lobby selection timed out. No start request was sent.');return end
 if not job.continue or os.time()<(job.due or 0)then return end
 trace(job,'Advancing creation step')
 local nextStep=job.continue;job.continue=nil
 local ok,err=pcall(function()nextStep(context(job))end)
 if not ok then finish(job,false,tostring(err):sub(1,256))end
end
function M.begin(c,id,mode,map,file,creating)
 local browser=creating and dofile(dir..'host_lobby.lua').browser(c)or nil
 need(creating and S.live(browser)or not creating and M.available(c),'Open your custom lobby before selecting the next match.')
 need(#mode>0 and #mode<=480 and #map>0 and #map<=480,'Invalid rotation selection.')
 -- Compare the complete file ID, including imported download suffixes like (1).
 local base=file:gsub('%(%d+%)$','')
 need(#file==0 or (#file<=180 and base:match('^[%w][%w_.%-]*$')and base:sub(-1)~='.'),'Invalid map identity.')
 local previous=rawget(_G,'SGLHostSelection')
 if previous and previous.status=='pending'and (previous.instance~=S.full(c.instance)or previous.code~=(c.lobby and c.lobby.code or '') or os.time()>previous.expires)then
  previous.status='rejected';previous.message='The previous selection expired or its lobby changed.'
 end
 need(not previous or previous.status~='pending','A lobby selection is already pending.')
 local widgets=S.widgets(c,true);need(not S.live(widgets.setup),'Close the in-game lobby settings before rotating in SGL.')
 local job={id=id,status='pending',message='Selecting next match…',instance=S.full(c.instance),code=c.lobby and c.lobby.code or '',creating=creating==true,mode=mode,map=map,file=file,expires=os.time()+60}
 -- Reject a missing/ambiguous mode before opening or mutating the setup scene.
 local initialMode=mode:match('^PortalWarsGameVariant:')and pick(c,'mode',mode,'')
 if mode:match('^PortalWarsGameVariant:')then need(initialMode,'The selected gamemode is not available. Use its exact in-game name.')end
 rawset(_G,'SGLHostSelection',job)
 local function complete(ok,message)finish(job,ok,message)end
 local function later(ms,fn)
  job.due=os.time()+math.max(1,math.ceil(ms/1000));job.continue=fn
 end
 local function apply(fresh,attempt)
  trace(job,'Resolving native setup')
  local setup=job.setup
  if not S.live(setup)then setup=S.widgets(fresh,true).setup end
  need(S.live(setup),'The lobby settings did not open.');job.setup=setup
  if not mode:match('^PortalWarsGameVariant:')and not job.modeCatalog then
   job.message='Loading saved modes…'
   need(S.call(setup,'InitGameModeSelection'),'The saved-mode catalog could not open.');job.modeCatalog=true
   later(400,function(nextContext)apply(nextContext,1)end);return
  end
  if not mode:match('^PortalWarsGameVariant:')and not job.customCategory then
   need(attempt<7,'The saved-mode category did not open.')
    local category=visible(fresh,'/Script/PortalWarsUI.PortalWarsUICustomGameLobbyGamemodeCategorySelectionWidget')
    if category then
     local ok,items=S.call(S.get(category,'CategoryTileView'),'GetListItems')
     need(ok and type(items)=='table'and #items<=32,'The saved-mode categories are unavailable.')
     local entry
     for _,item in ipairs(items)do
      local unwrapped,value=pcall(function()return item:get()end);item=unwrapped and value or item
      if S.text(S.get(item,'CategoryDisplayName'),120)=='Custom Modes'then need(not entry,'Duplicate saved-mode categories.');entry=item end
     end
     need(entry,'The saved-mode category is unavailable.')
     local list=S.get(category,'CategoryTileView');local widget
     local displayed,tiles=S.call(list,'GetDisplayedEntryWidgets')
     if displayed and type(tiles)=='table'then
      need(#tiles<=64,'The saved-mode category tiles exceed their bounds.')
      for _,tile in ipairs(tiles)do
       local unwrapped,value=pcall(function()return tile:get()end);tile=unwrapped and value or tile
       local got,item=S.call(tile,'GetDataContext')
       if got and same(item,entry)then need(not widget,'Duplicate saved-mode category tiles.');widget=tile end
      end
     end
     if not S.live(widget)then
      need(attempt<6,'The saved-mode category tile is not ready.')
      need(S.call(list,'BP_ScrollItemIntoView',entry),'The saved-mode category tile is unavailable.')
      later(400,function(nextContext)apply(nextContext,attempt+1)end);return
     end
     local selected,err=S.call(category,'OnCategorySelected',S.get(entry,'CategoryStruct'),widget)
     need(selected,'The saved-mode category could not open: '..tostring(err):sub(1,180))
     job.customCategory=category
    end
   later(400,function(nextContext)apply(nextContext,attempt+1)end);return
  end
  if not job.resolvedMode and job.customCategory and not S.live(job.modeSelector)then
   job.modeSelector=visible(fresh,'/Script/PortalWarsUI.PortalWarsUICustomGameLobbyGamemodeSelectionScene')
  end
  if not job.resolvedMode and job.customCategory then
   local got,entries=S.call(S.get(job.modeSelector,'GamemodeList'),'GetListItems')
   need(got and type(entries)=='table'and #entries<=2048,'The saved-mode list is unavailable.')
   fresh.selectionModes={}
   for _,entry in ipairs(entries)do
    local ok,value=pcall(function()return entry:get()end);fresh.selectionModes[#fresh.selectionModes+1]=ok and value or entry
   end
  end
  trace(job,'Resolving requested gamemode')
  local modeVM=job.resolvedMode
  if not S.live(modeVM)then modeVM=pick(fresh,'mode',mode,'')end
  job.resolvedMode=modeVM
  need(modeVM,'The selected gamemode is not available. Use its exact saved name.')
  if not job.mapClosing and (#file>0 or job.mapBrowser)then
   fresh.selectionMaps={}
   if not job.mapBrowser then
    need(S.call(setup,'InitGameMapSelection'),'The map browser could not open.');job.mapBrowser=true
    later(650,function(nextContext)apply(nextContext,attempt+1)end);return
   end
   if job.mapProviderSet then
    local browser=visible(fresh,'/Script/PortalWarsUI.PortalWarsUIMapBrowserScene')
    job.mapScene=browser
    local got,items=S.call(S.get(browser,'MapEntries'),'GetListItems')
    if got and type(items)=='table'then
     need(#items<=2048,'The map list exceeds its bounds.')
     for _,entry in ipairs(items)do local ok,value=pcall(function()return entry:get()end);fresh.selectionMaps[#fresh.selectionMaps+1]=ok and value or entry end
    end
   end
  end
  trace(job,'Resolving requested map')
  local mapVM
  if job.mapClosing then
   -- Returning to setup is asynchronous. Recheck the same scene, not a new
   -- global search, and never dispatch a second close or roll another map.
   if S.live(job.mapScene)then
    local shown,visibleNow=S.call(job.mapScene,'IsVisible')
    local known,open=S.call(job.mapScene,'IsOpenOrOpening')
    if not shown or visibleNow or known and open then
     job.mapCloseWait=job.mapCloseWait+1
     need(job.mapCloseWait<6,'Select Map is still open. Press Back in Splitgate and try again.')
     later(400,function(nextContext)apply(nextContext,attempt+1)end);return
    end
   end
   job.mapScene=nil
   -- A saved mode's selector can be the scene immediately below the picker.
   local shown,yes=S.call(setup,'IsVisible')
   if not(shown and yes)and S.live(job.modeSelector)then shown,yes=S.call(job.modeSelector,'IsVisible')end
   if not(shown and yes)then
    job.mapCloseWait=job.mapCloseWait+1
    need(job.mapCloseWait<6,'The lobby setup did not return after map selection.')
    later(400,function(nextContext)apply(nextContext,attempt+1)end);return
   end
   fresh.selectionMaps={job.mapVM}
   mapVM=pick(fresh,'map',map,file)
   need(mapVM,'The selected map changed while returning to setup. No lobby changes submitted.')
  else mapVM=pick(fresh,'map',map,file)end
  if not mapVM then
   job.mapWait=(job.mapWait or 0)+1
   need(job.mapWait<13,'The selected map was not found in Me or Community. Install it and use its exact in-game name.')
   if not job.mapBrowser then
    need(S.call(setup,'InitGameMapSelection'),'The map browser could not open.');job.mapBrowser=true
    -- Its intro initializes the default provider. Let that finish before
    -- switching; changing the model in the opening frame is overwritten.
    later(650,function(nextContext)apply(nextContext,attempt+1)end);return
   end
   local browser=visible(fresh,'/Script/PortalWarsUI.PortalWarsUIMapBrowserScene');job.mapScene=browser
   job.message=browser and 'Loading installed maps…'or 'Waiting for the map browser…'
   if browser then
    local ok,vm=S.call(browser,'GetDataContext')
    if ok and S.live(vm)and (not job.mapProviderSet or job.mapWait>=5 and job.mapProvider==0 or job.mapWait>=9 and job.mapProvider==1)then
     if #file>0 or job.mapProviderSet then
      job.mapProvider=job.mapProvider==1 and 2 or 1
      local provider=S.get(vm,job.mapProvider==1 and 'UGCMyMapsProvider'or 'UGCCommunityProvider')
      need(S.live(provider),'The native map provider is unavailable.')
      if job.mapProvider==1 then
       vm.SelectedProviderType=4
       need(S.call(vm,'SwitchToProviderAndUpdate',provider),'The Me map provider is unavailable.')
      else need(S.call(vm,'SwitchToUGCCommunityProvider'),'The Community map provider is unavailable.')end
     else need(S.call(vm,'SwitchToBuiltinProvider'),'The built-in map provider is unavailable.');job.mapProvider=0 end
     need(S.call(vm,'SetFilterString',map),'The map search is unavailable.');job.mapProviderSet=true
    end
   end
   later(400,function(nextContext)apply(nextContext,attempt+1)end);return
  end
  if job.mapBrowser and not job.mapClosing then
   -- Submitting the form underneath Select Map can strand the browser on
   -- top of a successfully created lobby. CloseScene takes bSkipOutro.
   need(S.live(job.mapScene),'The map browser changed before selection.')
   job.mapVM=mapVM;job.mapClosing=true;job.mapCloseWait=0
   job.message='Returning to lobby setup…'
   trace(job,'Closing the map browser before applying the selection')
   local ok,accepted=S.call(job.mapScene,'CloseScene',true)
   need(ok and accepted~=false,'Could not close Select Map. Press Back in Splitgate and try again.')
   later(400,function(nextContext)apply(nextContext,attempt+1)end);return
  end
  trace(job,'Reading setup configuration')
  local got,model=S.call(setup,'GetDataContext');local cfg=S.get(model,'GameLobbyConfig');local game=S.get(cfg,'GameConfig')
  need(got and S.live(game)and S.has(setup,'ApplyLobbyConfig'),'The native lobby game configuration is unavailable.')
  local beforeMap,beforeMode=S.get(game,'GameMapInfo'),S.get(game,'GameModeInfo')
  need(creating or S.valid(beforeMap)and S.valid(beforeMode),'The existing lobby selection is unavailable.')
  -- Both targets resolved before either field changes. Restore the draft on failure.
  trace(job,'Applying verified draft')
  local applied,err=pcall(function()
   if not mode:match('^PortalWarsGameVariant:')then
    local selector=job.modeSelector
    need(selector and S.call(selector,'SelectGamemode',modeVM),'The saved-mode selection was not accepted.')
   elseif creating then
    need(S.call(creationFrontend(fresh,setup),'SetCustomGameLobbyGameMode',modeVM),'The native gamemode initialization failed.')
   else game.GameModeInfo=modeVM end
   if creating then need(S.call(creationFrontend(fresh,setup),'SetCustomGameLobbyGameMap',mapVM),'The native map initialization failed.')else game.GameMapInfo=mapVM end
   need(same(S.get(game,'GameMapInfo'),mapVM),'The native selection was not accepted.')
   S.call(game,'K2_BroadcastFieldValueChanged',FName('GameMapInfo',EFindName.FNAME_Find))
   S.call(game,'K2_BroadcastFieldValueChanged',FName('GameModeInfo',EFindName.FNAME_Find))
   if creating then
    -- Use the same native EditableText and bound creation event as the form.
    local form=S.get(setup,'CustomLobbySetup');local input=S.get(form,'LobbyName')
    local defaultName=dofile(dir..'host_lobby.lua').defaultName
    need(S.live(form)and S.live(input),'The native lobby-name field is unavailable.')
    trace(job,'Setting default lobby name')
    local set,nameSet=S.call(input,'SetText',FText(defaultName));need(set and nameSet~=false,'The lobby name could not be set.')
    local got,name=S.call(input,'GetText');need(got and S.text(name,80)==defaultName,'The native lobby name was not confirmed.')
    cfg.LobbyName=defaultName
    need(matchesMode(S.get(game,'GameModeInfo'),modeVM),'The selected gamemode draft was not accepted.')
   else
    local ok,accepted=S.call(setup,'ApplyLobbyConfig');need(ok and accepted~=false,'The game did not accept this lobby configuration.')
   end
  end)
  if not applied then pcall(function()game.GameMapInfo=beforeMap;game.GameModeInfo=beforeMode end);error(err,0)end
  job.setup=setup;job.mapVM=mapVM;job.modeVM=modeVM
  -- Setup view models can be destroyed or replaced during native creation.
  -- Hold primitive identities from the selected draft across the transition.
  local selectedAsset=asset(mapVM,'MapAssetId')
  local selectedVariant=asset(modeVM,'GameVariantAssetId')
  local selectedName=S.text(S.get(modeVM,'ExtendedModeName'))
  local function verify(verified,tries)
   local function waitFor(stage,message)
    if stage~=job.confirmStage then trace(job,'Waiting for '..stage)end
    job.confirmStage=stage;job.message='Confirming '..stage..'…'
    need(tries<15,message)
    later(600,function(nextContext)verify(nextContext,tries+1)end)
   end
   if creating then
    if not verified then return waitFor('game instance','The game instance did not return after submission.')end
    need(S.kind(verified)~='match','A match is already in progress. No start request was sent.')
    if S.kind(verified)~='lobby'or not verified.lobby then
     return waitFor('hosted lobby','Lobby creation was not confirmed. Check the game before trying again.')
    end
    need(job.code==''or job.code==verified.lobby.code,'The lobby changed during creation. No start request was sent.')
    job.code=verified.lobby.code
   end
   local _,cfgNow=S.config(verified);local gameNow=S.get(cfgNow,'GameConfig')
   local committedMap,committedMode=S.get(gameNow,'GameMapInfo'),S.get(gameNow,'GameModeInfo')
   if creating then
    local name=S.text(S.get(cfgNow,'LobbyName'),80):match('^%s*(.-)%s*$')
    if name~=dofile(dir..'host_lobby.lua').defaultName then
     return waitFor('lobby name','The created lobby name did not match the request.')
    end
   end
   local mapOk
   if #file>0 then mapOk=identity(mapFile(committedMap))==identity(file)
   elseif #selectedAsset>0 then mapOk=asset(committedMap,'MapAssetId')==selectedAsset and #mapFile(committedMap)==0
   else mapOk=same(committedMap,job.mapVM)end
   local modeOk
   if #selectedVariant>0 then
    modeOk=asset(committedMode,'GameVariantAssetId')==selectedVariant and
     (mode:match('^PortalWarsGameVariant:')~=nil or S.text(S.get(committedMode,'ExtendedModeName'))==selectedName)
   else modeOk=same(committedMode,job.modeVM)end
   if not mapOk or not modeOk then
    local field=not mapOk and 'map'or 'gamemode'
    return waitFor(field,'The committed '..field..' was not confirmed. No start request was sent.')
   end
   job.confirmStage='confirmed'
   complete(true,creating and 'SplitgateLifers lobby created with the rotation matchup.'or 'Map and gamemode applied.')
  end
  if creating then
   later(600,function(fresh)
    local form=S.get(setup,'CustomLobbySetup');local input=S.get(form,'LobbyName')
    local got,model=S.call(setup,'GetDataContext');local currentConfig=S.get(model,'GameLobbyConfig');local currentGame=S.get(currentConfig,'GameConfig')
    local nameOk,name=S.call(input,'GetText')
    need(got and nameOk and S.text(name,80)==dofile(dir..'host_lobby.lua').defaultName,'The lobby name changed before creation.')
    need(matchesMap(S.get(currentGame,'GameMapInfo'),job.mapVM,file)and matchesMode(S.get(currentGame,'GameModeInfo'),job.modeVM),'The rotation matchup changed before creation.')
    trace(job,'Submitting native lobby creation')
    job.creationSubmitted=true;job.message='Confirming the new lobby…';job.confirmStage='submission'
    local submitted,accepted=S.call(form,'BndEvt__WBP_CustomLobbySetup_WBP_Button_CreateLobby_K2Node_ComponentBoundEvent_8_OnButtonClicked__DelegateSignature')
    need(submitted and accepted~=false,'The game did not accept creating this lobby.')
    later(600,function(verified)verify(verified,0)end)
   end)
  else later(600,function(verified)verify(verified,0)end)end
 end
 local opened,accepted
 if creating then opened,accepted=S.call(browser,'OpenCreateLobbyScene')else opened,accepted=S.call(widgets.play,'OpenLobbySetupScene')end
 if not opened or accepted==false then complete(false,'The lobby settings could not open.');return {profile=S.profile,status='rejected',message=job.message}end
 later(350,function(fresh)apply(fresh,0)end)
 return {profile=S.profile,status='requested',message=job.message}
end
return M
