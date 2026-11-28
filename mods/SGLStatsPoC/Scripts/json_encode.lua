-- Small JSON encoder for local diagnostic output. No decoder or network access.
local M = {}
M.null = setmetatable({}, {__json_null=true})
function M.array(value) return setmetatable(value or {}, {__json_array=true}) end
local function quote(s)
    return '"' .. s:gsub('[%z\1-\31\\"]', function(c)
        local escapes = {['"']='\\"', ['\\']='\\\\', ['\n']='\\n', ['\r']='\\r', ['\t']='\\t'}
        return escapes[c] or string.format('\\u%04x', c:byte())
    end) .. '"'
end
local function encode(v, seen)
    if v == M.null or v == nil or (type(v)=='table' and getmetatable(v) and getmetatable(v).__json_null) then return 'null' end
    local kind = type(v)
    if kind == 'string' then return quote(v) end
    if kind == 'boolean' then return tostring(v) end
    if kind == 'number' then
        if v ~= v or v == math.huge or v == -math.huge then return 'null' end
        return tostring(v)
    end
    assert(kind == 'table', 'Unsupported JSON value: ' .. kind)
    assert(not seen[v], 'Cyclic JSON value')
    seen[v] = true
    local parts, count, array = {}, 0, true
    for k in pairs(v) do count = count + 1; if type(k) ~= 'number' or k < 1 or k % 1 ~= 0 then array = false end end
    if count == 0 then array = getmetatable(v) and getmetatable(v).__json_array == true end
    if count ~= #v then array = false end
    if array then
        for i = 1, #v do parts[#parts+1] = encode(v[i], seen) end
    else
        local keys = {}; for k in pairs(v) do assert(type(k) == 'string', 'JSON object key must be text'); keys[#keys+1] = k end
        table.sort(keys)
        for _, k in ipairs(keys) do parts[#parts+1] = quote(k) .. ':' .. encode(v[k], seen) end
    end
    seen[v] = nil
    return (array and '[' or '{') .. table.concat(parts, ',') .. (array and ']' or '}')
end
function M.encode(v) return encode(v, {}) end
return M
