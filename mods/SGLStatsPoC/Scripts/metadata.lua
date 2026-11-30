-- Read-only postgame labels. A cached lobby title must match both loaded file IDs.
return function(world)
    local function valid(o) local ok,v=pcall(function() return o and o:IsValid() end); return ok and v end
    local function full(o) local ok,v=pcall(function() return o:GetFullName() end); return ok and v or nil end
    local function text(v)
        local ok,s=pcall(function() return type(v)=='string' and v or v:ToString() end)
        if not ok then return nil end
        if type(s)=='string' and #s>0 and #s<=128 and not s:find('[%c]') then return s end
    end
    local function guid(v)
        local s=type(v)=='string' and v or v:ToString()
        if type(s)=='string' and s:match('^%x%x%x%x%x%x%x%x%-%x%x%x%x%-%x%x%x%x%-%x%x%x%x%-%x%x%x%x%x%x%x%x%x%x%x%x$')
            and s~='00000000-0000-0000-0000-000000000000' then return s:lower() end
    end
    local result={}
    if not valid(world) or not valid(world.GameState) then return result end
    local state=world.GameState
    local world_name,state_name=full(world),full(state)
    pcall(function()
        if valid(state.GameVariant) then
            local name=text(state.GameVariant.VariantName)
            if name then result.modeInfo={name=name,source='game_state_variant',world=world_name,gameState=state_name} end
        end
    end)
    local file,save
    pcall(function() file=guid(state.MapContentDefinition.FileId);save=guid(state.MapContentDefinition.SaveId) end)
    if not file or not save then return result end
    local candidates,overflow={},false
    ForEachUObject(function(o)
        if not valid(o) or full(o:GetClass())~='Class /Script/PortalWarsUI.PortalWarsUIAuthoredAssetInfoViewModel'
            or not (full(o) or ''):find('PortalWarsUICustomGameLobbyConfigViewModel',1,true) then return end
        pcall(function()
            local map=o:GetOuter()
            local lobby=map:GetOuter()
            local config=lobby.GameConfig
            if not valid(config) or config.GameMapInfo:GetAddress()~=map:GetAddress()
                or map.AuthoredAssetInfo:GetAddress()~=o:GetAddress() then return end
            local content=map:GetMapAsOnlineGameContent()
            local selected_file,selected_save=guid(content.FileId),guid(content.SaveId)
            if selected_file~=file or selected_save~=save then return end
            local name=text(o.AssetName)
            if not name then return end
            if #candidates>=8 then overflow=true;return end
            candidates[#candidates+1]={status='resolved',name=name,author=text(o.AuthorName),fileId=file,saveId=save,
                selectedFileId=selected_file,selectedSaveId=selected_save,loadedFileId=file,loadedSaveId=save,
                source='host_lobby_map_file_ids',world=world_name,gameState=state_name}
        end)
    end)
    if #candidates==1 and not overflow then result.customMap=candidates[1]
    else result.customMap={status='unavailable',reason='No unique lobby title matches the loaded map file and save IDs'} end
    return result
end
