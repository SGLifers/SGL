-- Resolves existing runtime names only. No object scans, hooks or name creation.
return function(request_id,config)
 assert(type(request_id)=='string' and #request_id==32 and request_id:match('^[a-f0-9]+$'),'Invalid name request')
 local file=assert(io.open(config.output..'\\names-'..request_id..'.txt','rb'))
 local body=file:read(32769);file:close()
 assert(body and #body<=32768,'Name request exceeds its bound')
 local names,seen={},{}
 for line in body:gmatch('[^\r\n]+') do
  local a,b=line:match('^(%d+) (%d+)$')
  local index,number=tonumber(a),tonumber(b)
  assert(index and number and index>=0 and index<=4294967295 and number>=0 and number<=4294967295,'Invalid name identifier')
  local key=a..':'..b
  assert(not seen[key] and #names<1024,'Duplicate or excessive names');seen[key]=true
  local text=FName(index,EFindName.FNAME_Find):ToString()
  if number>0 then text=text..'_'..tostring(number-1)end
  assert(type(text)=='string' and #text>0 and #text<=256 and not text:find('[%c]'),'Invalid resolved name')
  names[#names+1]={index=index,number=number,text=text}
 end
 assert(#names>0,'Empty name request')
 return {status='resolved',profile='native-context-names-v1',names=names,localOnly=true}
end
