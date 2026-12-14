-- Read exactly one current-world final scoreboard kills. Never infer kills from Score.
local path=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\');local dir=assert(path:match('^(.*\\)'))
local S=dofile(dir..'host_state.lua');local M={}
function M.read(c)
 if S.kind(c)~='match'or S.phase(c)~='Experience.Name.PostGame'then return nil end
 -- Gun Game may reset its last UI board to zero. Its separate counter repair
 -- is not a verified zero-kill source for moderation.
 local variant=S.text(S.get(S.get(c.state,'GameVariant'),'VariantName'),160):lower():gsub('[%s_%-]','')
 if variant:find('gungame',1,true)then return nil end
 local candidates={};local overflow=false
 ForEachUObject(function(o)
  local name=S.full(o)
  if not name:match('^PortalWarsUIMatchStatusViewModel ')or not name:find('.BPC_GS_VMC_PostGame_C_',1,true)or not S.live(o)then return end
  local ok,world=S.call(o,'GetWorld')
  if ok and S.valid(world)and S.valid(c.world)and world:GetAddress()==c.world:GetAddress()then if #candidates>=64 then overflow=true else candidates[#candidates+1]=o end end
 end)
 if overflow or #candidates~=1 then return nil end
 local board=candidates[1];local labels=S.array(S.get(board,'ScoreboardStatNames'),32);local index
 for i,label in ipairs(labels)do if S.text(label,120):upper()=='KILLS'then if index then return nil end;index=i end end
 if not index then return nil end
 local rows,seen={},{}
 for _,team in ipairs(S.array(S.get(board,'TeamVMs'),32))do
  for _,player in ipairs(S.array(S.get(team,'TeamPlayerVMs'),64))do
   if #rows>=64 then return nil end
   local ps=S.get(player,'InternalPlayerState');local id=S.full(ps)
   if not S.live(ps)or seen[id]then return nil end;seen[id]=true
   local stats=S.array(S.get(S.get(player,'InGameStatsVM'),'ScoreboardStats'),32)
   local text=S.text(stats[index],48);if not text:match('^%d[%d,]*$')then return nil end
   local xp=tonumber((text:gsub(',','')));if not xp or xp<0 or xp>1e9 or xp%1~=0 then return nil end
   rows[#rows+1]={id=id,kills=xp}
  end
 end
 return #rows>0 and rows or nil
end
return M
