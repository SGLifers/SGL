-- Open the native creation form, without leaving an existing game lobby.
local path=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\');local dir=assert(path:match('^(.*\\)'))
local S=dofile(dir..'host_state.lua');local M={}
function M.browser(c)
 if c.lobby and c.lobby.code then return nil end
 if not S.live(c.instance)or not S.live(c.player)or not S.full(c.world):find('/MainMenu',1,true)then return nil end
 local vm=S.get(c.subsystem,'GameLobbyVM')
 if S.live(vm)and S.get(vm,'GameLobbyType')==1 then return nil end
 if S.live(S.widgets(c).setup)then return nil end
 local found,duplicate=nil,false
 ForEachUObject(function(o)
  local name=S.full(o)
  if not(name:match('^WBP_')or name:match('^SBP_')or name:match('^PortalWarsUI'))or not S.live(o)then return end
  local ok,is=S.call(o,'IsA','/Script/PortalWarsUI.PortalWarsUICustomLobbyBrowserScene')
  local shown,visible=S.call(o,'IsVisible');if not ok or not is or not shown or not visible then return end
  local parent=o;local owned=false
  for _=1,24 do
   if S.valid(parent)and(parent:GetAddress()==c.instance:GetAddress()or parent:GetAddress()==c.player:GetAddress())then owned=true;break end
   local got,nextParent=S.call(parent,'GetOuter');if not got or not S.valid(nextParent)then break end;parent=nextParent
  end
  if owned and S.has(o,'OpenCreateLobbyScene')then if found then duplicate=true else found=o end end
 end)
 return not duplicate and found or nil
end
function M.read(c)
 if not M.browser(c)then return nil end
 local json=dofile(dir..'json_encode.lua')
 return {profile=S.profile,host=true,phase='menu',instance=S.full(c.instance),state='',code='',players=json.array(),teams=json.array(),actions=json.array({'create'}),
  message='Create a lobby using the native setup form, or bring your own existing lobby.'}
end
function M.open(c)
 local browser=M.browser(c);assert(browser,'Open Play > Custom Games in Splitgate before creating a lobby.')
 local ok,accepted=S.call(browser,'OpenCreateLobbyScene');assert(ok and accepted~=false,'The native lobby setup did not open.')
 return {profile=S.profile,status='requested',message='Choose map, mode, name and privacy in the game, then Create Lobby. SGL detects the resulting lobby automatically.'}
end
return M
