-- One bounded read of Arena Royale's zone view-models during postgame.
-- A resident zone name alone is not evidence that it was selected.
return function(world)
    local function valid(o) local ok,v=pcall(function() return o and o:IsValid() end); return ok and v end
    local function full(o) local ok,v=pcall(function() return o:GetFullName() end); return ok and v or nil end
    local function sameworld(o)
        local ok,v=pcall(function() return o:GetWorld():GetAddress()==world:GetAddress() end)
        return ok and v
    end
    local function zone_name(zone)
        if not valid(zone) or not sameworld(zone) then return nil end
        local ok,s=pcall(function() return zone.HangmanZoneName:ToString() end)
        if not ok or type(s)~='string' or #s<1 or #s>128 or s:find('[%c]') then return nil end
        return s
    end
    local votes,current={},{}
    local vote_count,current_count,seen=0,0,0
    ForEachUObject(function(o)
        if not valid(o) then return end
        local cls=full(o:GetClass()) or ''
        if cls~='Class /Script/PortalWarsHangman.PortalWarsHangmanZoneViewModel'
            and not cls:find('WBP_HUD_CurrentHangmanZone_C',1,true) then return end
        if (full(o) or ''):find('Default__',1,true) or not sameworld(o) then return end
        seen=seen+1; assert(seen<=64,'Arena zone model count exceeds its bound')
        if cls=='Class /Script/PortalWarsHangman.PortalWarsHangmanZoneViewModel' then
            local name=zone_name(o)
            if name and o.bIsMostVoted and o.PreGameVotes>0 then
                if not votes[name] then votes[name]=true;vote_count=vote_count+1 end
            end
        else
            pcall(function()
                local name=zone_name(o.DataContext.CurrentHangmanZone)
                if name and not current[name] then current[name]=true;current_count=current_count+1 end
            end)
        end
    end)
    local selected,source
    -- Voting identifies the selected starting arena even if the local player
    -- subsequently moved. Tied votes stay ambiguous rather than picking a name.
    if vote_count==1 then selected=next(votes);source='voted_zone'
    elseif vote_count==0 and current_count==1 then selected=next(current);source='current_zone' end
    if not selected then return {status='unavailable',reason='No unique selected/current arena'} end
    return {status='resolved',name=selected,source=source,world=full(world),gameState=full(world.GameState)}
end
