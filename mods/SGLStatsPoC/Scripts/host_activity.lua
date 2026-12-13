-- Passive, bounded activity observations. No hooks, writes or input injection.
local path=debug.getinfo(1,'S').source:gsub('^@',''):gsub('/','\\');local dir=assert(path:match('^(.*\\)'))
local S=dofile(dir..'host_state.lua');local M={}
local function number(v)return type(v)=='number'and v==v and math.abs(v)<1e12 end
function M.read(c,p,row)
 local cache=rawget(_G,'SGLHostActivity')or {rows={},serial=0};rawset(_G,'SGLHostActivity',cache)
 local key=S.full(c.state)..'|'..(S.valid(c.world)and tostring(c.world:GetAddress())or '');local id=row.id..'|'..(row.connectionId or '')
 if cache.match~=key then cache.rows={};cache.match=key end
 local function unknown()cache.rows[id]=nil;return nil end
 if S.kind(c)~='match'or S.phase(c)~='Experience.Name.Primary'or row.isHost or row.isBot or row.isSpectator then return unknown()end
 local got,pawn=S.call(p.state,'GetPawn');if not got or not S.live(pawn)then return unknown()end
 local alive,yes=S.call(pawn,'IsAlive');if not alive or yes~=true then return unknown()end
 local loc,pos=S.call(pawn,'K2_GetActorLocation');local aim,rot=S.call(pawn,'GetBaseAimRotation')
 local info=S.get(S.get(pawn,'BPC_Firing'),'FiringInfo');local fire=S.get(info,'FireCounter');local firing=S.get(info,'bIsFiring')
 local x,y,z=S.get(pos,'X'),S.get(pos,'Y'),S.get(pos,'Z');local pitch,yaw=S.get(rot,'Pitch'),S.get(rot,'Yaw')
 if not loc or not aim or not(number(x)and number(y)and number(z)and number(pitch)and number(yaw)and number(fire))or type(firing)~='boolean'then return unknown()end
 local now=os.time();local old=cache.rows[id];local name=S.full(pawn)
 local changed=not old or old.pawn~=name or now-old.seen>10 or now<old.seen
 if old and not changed then
  changed=(x-old.x)^2+(y-old.y)^2+(z-old.z)^2>=1 or math.abs(pitch-old.pitch)>=0.1 or math.abs(yaw-old.yaw)>=0.1 or fire~=old.fire or firing
 end
 if changed then cache.serial=cache.serial+1 end
 local sample={pawn=name,x=x,y=y,z=z,pitch=pitch,yaw=yaw,fire=fire,seen=now,
  active=changed and now or old.active,token=changed and cache.serial or old.token}
 cache.rows[id]=sample
 -- Bound retained departed-player observations without storing native wrappers.
 local count=0;for k,v in pairs(cache.rows)do count=count+1;if now-v.seen>10 then cache.rows[k]=nil end end
 if count>128 then cache.rows={};return nil end
 return {idleSeconds=now-sample.active,token=sample.token}
end
return M
