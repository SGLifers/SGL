-- Balance only controllers owned by the current native bot spawner.
local path=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\');local dir=assert(path:match('^(.*\\)'))
local S=dofile(dir..'host_state.lua');local M={}
local function same(a,b)return S.live(a)and S.live(b)and a:GetAddress()==b:GetAddress()end
function M.run(c,spawner,move)
 local layout=S.layout(c,false)
 if layout.isFreeForAll==true then return true,'FFA has no team balancing.'end
 if layout.isFreeForAll~=false then return false,'Team layout is not verified; bot team balancing was skipped.'end
 local teams,players,teamObjects,objects=S.roster(c);local groups={};local order={}
 for _,team in ipairs(teams)do if not team.isSpectator then groups[team.id]={id=team.id,count=0,bots={}};order[#order+1]=team.id end end
 table.sort(order);if #order<2 then return true,'No opposing teams to balance.'end
 local managed=S.array(S.get(spawner,'SpawnedBotList'),64)
 local botCount=0
 for _,row in ipairs(players)do if not row.isSpectator and groups[row.teamId]then
  local group=groups[row.teamId];group.count=group.count+1
  if row.isBot and not row.isHost then
   botCount=botCount+1;local p=objects[row.id];local owned=false
   for _,item in ipairs(managed)do if same(item,p.controller)or same(item,p.state)then owned=true;break end end
   if owned and same(S.get(p.controller,'PlayerState'),p.state)then group.bots[#group.bots+1]=row end
  end
 end end
 if botCount~=#managed then return false,'Waiting for the spawned bot roster to settle.'end
 local plan={}
 for _,id in ipairs(order)do table.sort(groups[id].bots,function(a,b)return a.id>b.id end)end
 for _=1,64 do
  local target=groups[order[1]]
  for _,id in ipairs(order)do if groups[id].count<target.count then target=groups[id]end end
  local source
  for _,id in ipairs(order)do local g=groups[id];if #g.bots>0 and g.count>target.count+1 and(not source or g.count>source.count)then source=g end end
  if not source then break end
  local row=table.remove(source.bots);plan[#plan+1]={row=row,to=target.id}
  source.count=source.count-1;target.count=target.count+1
 end
 -- Validate every selected bot's exact controller and pawn ownership before
 -- the first move. Human and spectator rows never enter this plan.
 for _,entry in ipairs(plan)do
  local p=objects[entry.row.id];local pawn=S.get(p.state,'PawnPrivate')
  if not S.live(p.controller)or not same(S.get(p.controller,'PlayerState'),p.state)
   or(S.live(pawn)and(not same(S.get(pawn,'Controller'),p.controller)or not S.has(p.controller,'UnPossess')or not S.has(pawn,'K2_DestroyActor')))
   or not S.has(c.mode,'RestartPlayer')then return false,'A managed bot cannot safely change team. No bot moves were sent.'end
 end
 for _,entry in ipairs(plan)do move(c,objects[entry.row.id],entry.row,entry.to,teamObjects[entry.to],{id=entry.to,isSpectator=false,name='Team '..entry.to},true)end
 local _,after=S.roster(c);local counts={};local movable={}
 for _,id in ipairs(order)do counts[id]=0 end
 for _,row in ipairs(after)do if not row.isSpectator and counts[row.teamId]~=nil then counts[row.teamId]=counts[row.teamId]+1;if row.isBot then movable[row.teamId]=true end end end
 local low,high=math.huge,0
 for _,id in ipairs(order)do low=math.min(low,counts[id]);high=math.max(high,counts[id])end
 if high-low<=1 then return true,'Team sizes balanced using bots.'end
 for _,id in ipairs(order)do if movable[id]and counts[id]>low+1 then return false,'Bot team balance is not yet confirmed.'end end
 return true,'Bots balanced as far as possible without moving humans or exceeding the total player target.'
end
return M
