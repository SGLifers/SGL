-- Current native lobby membership only. No roster, scoreboard, map metadata,
-- gameplay hooks or writes. Null/contradictory reads remain unknown.
local path=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\');local dir=assert(path:match('^(.*\\)'))
local S=dofile(dir..'host_state.lua')
return function(c)
 if not S.live(c.instance)or not S.live(c.subsystem)or not S.live(c.player)then return nil end
 local ok,outer=S.call(c.subsystem,'GetOuter')
 if not ok or not S.live(outer)or outer:GetAddress()~=c.player:GetAddress()then return nil end
 local direct=S.get(c.subsystem,'GameLobbyVM')
 local got,current=S.call(c.subsystem,'GetGameLobbyVM')
 if got and S.live(current)~=S.live(direct)then return nil end
 if got and S.live(current)and S.live(direct)and current:GetAddress()~=direct:GetAddress()then return nil end
 local vm=got and current or direct
 local result={source='local_player_lobby_membership',gameInstance=S.full(c.instance),gameState=S.full(c.state),experience=S.phase(c)}
 if not S.live(vm)then
  -- A missing cached pointer alone is not evidence of leaving. Require the
  -- native getter to agree, a valid current frontend world, and no live VM.
  if got and not S.live(current)and not S.live(direct)and S.live(c.world)and S.full(c.world):find('/MainMenu',1,true)then result.state='none';return result end
  return nil
 end
 local count=S.get(vm,'PlayerCount');local kind=S.get(vm,'GameLobbyType')
 if type(count)~='number'or count<1 or count>64 or count%1~=0 or type(kind)~='number'then return nil end
 local localPlayer,leader=S.get(vm,'LocalLobbyPlayer'),S.get(vm,'LobbyLeader')
 if not S.live(localPlayer)or not S.live(leader)then return nil end
 local localFlag=S.get(localPlayer,'bIsLocalPlayer');if type(localFlag)=='boolean'and not localFlag then return nil end
 local isLeader=S.get(localPlayer,'bIsLobbyLeader')
 if type(isLeader)~='boolean'then return nil end
 local same=localPlayer:GetAddress()==leader:GetAddress()
 if same~=isLeader then return nil end
 if kind~=1 then result.state='other';return result end
 local cfg=S.get(vm,'LobbyConfig');if not S.live(cfg)then cfg=S.get(c.subsystem,'GameLobbyConfigVM')end
 local code=S.text(S.get(cfg,'LobbyCode'),16)
 if not code:match('^[A-Za-z0-9][A-Za-z0-9][A-Za-z0-9][A-Za-z0-9][A-Za-z0-9][A-Za-z0-9]$')then return nil end
 result.state=isLeader and 'host'or 'member';result.code=code:upper()
 return result
end
