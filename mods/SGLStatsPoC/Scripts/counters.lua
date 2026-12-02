-- Native-counter pilot locators only. No hooks, custom properties or writes.
local M={}
local tags={'GameStats.Player.Assists','GameStats.Player.ShotsFired','GameStats.Player.Hits',
 'GameStats.Player.PrecisionHits','GameStats.Player.Reloads','GameStats.Player.PortalsFired','GameStats.Player.PortalsPlaced'}
local function valid(o)local ok,v=pcall(function()return o and o:IsValid()end);return ok and v end
local function full(o)return o:GetFullName()end
function M.schema()
 local key=StaticFindObject('/Script/GameFramework1047.GF1047GameStatsKey')
 local tag=StaticFindObject('/Script/GameplayTags.GameplayTag')
 assert(valid(key) and valid(tag),'Native counter types unavailable')
 local context
 key:ForEachProperty(function(p)
  if p:GetFName():ToString()=='Context' and p:GetClass():GetFName():ToString()=='MapProperty' then
   assert(p:GetOffset_Internal()==8,'Unexpected counter context layout');context=p:GetAddress()
  end
 end)
 assert(context,'Native counter context metadata unavailable')
 local names={}
 for _,name in ipairs(tags) do
  local value=FName(name,EFindName.FNAME_Find)
  assert(value:ToString()==name,'Native counter tag unavailable')
  names[#names+1]={name=name,index=value:GetComparisonIndex()}
 end
 local function type_index(name)
  local value=FName(name,EFindName.FNAME_Find);assert(value:ToString()==name,'Native field type unavailable')
  return value:GetComparisonIndex()
 end
 return {profile='p2p-native-counters-v1',contextPropertyAddress=context,gameplayTagStructAddress=tag:GetAddress(),
  structPropertyTypeIndex=type_index('StructProperty'),namePropertyTypeIndex=type_index('NameProperty'),tags=names}
end
function M.locator(ps,world)
 assert(valid(ps) and valid(ps:GetWorld()) and ps:GetWorld():GetAddress()==world:GetAddress(),'Counter player belongs to another world')
 local cls=ps:GetClass();local native=false;local anchors={}
 for level=1,8 do
  if not valid(cls) then break end
  if full(cls)=='Class /Script/GameFramework1047.GF1047PlayerState' then native=true end
  cls:ForEachProperty(function(p)
   local name=p:GetFName():ToString()
   if name=='PlayerTags' or name=='ReplicatedStatsContainer' then anchors[name]=p:GetOffset_Internal() end
  end)
  cls=cls:GetSuperStruct()
 end
 assert(native and anchors.PlayerTags==1464 and anchors.ReplicatedStatsContainer==1968,'Unverified player-stat layout')
 local name=ps:GetFName();local index=name:GetComparisonIndex()
 local base=FName(index,EFindName.FNAME_Find):ToString();local rendered=name:ToString();local number=0
 if rendered~=base then
  assert(rendered:sub(1,#base+1)==base..'_','Unverified player name encoding')
  local suffix=rendered:sub(#base+2);assert(suffix:match('^%d+$'),'Unverified player name number')
  number=assert(tonumber(suffix))+1;assert(number<=4294967295,'Invalid player name number')
 end
 return {address=ps:GetAddress(),classAddress=ps:GetClass():GetAddress(),nameIndex=index,nameNumber=number,
  outerAddress=ps:GetOuter():GetAddress(),playerTagsOffset=anchors.PlayerTags,replicatedStatsOffset=anchors.ReplicatedStatsContainer}
end
return M
