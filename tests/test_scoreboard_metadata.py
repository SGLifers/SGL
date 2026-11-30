"""Postgame labels must come from the selected, loaded game content."""
import json
from pathlib import Path
import unittest
from lupa import LuaRuntime

ROOT = Path(__file__).resolve().parents[1] / 'mods/SGLStatsPoC/Scripts'


class MetadataTests(unittest.TestCase):
    def setUp(self):
        self.lua = LuaRuntime(unpack_returned_tuples=True)
        self.reader = self.lua.execute((ROOT/'metadata.lua').read_text(encoding='utf8'))
        self.json = self.lua.execute((ROOT/'json_encode.lua').read_text(encoding='utf8'))
        self.fixture = self.lua.eval(r'''function(settings)
          local function obj(fields,id)
            fields.IsValid=function() return true end
            fields.GetAddress=function() return id end
            return setmetatable({}, {__index=fields,__newindex=function() error('Game write') end})
          end
          local file='eeabb1c1-7bbc-4c1d-aad3-03bbbe10030f'
          local save='06ddbb6c-95e3-4541-80c4-ae059e31641c'
          local state=obj({GetFullName=function()return 'state' end,GameVariant=obj({VariantName=settings.mode or 'King of the Hill'},2),
            MapContentDefinition={ContentType=2,FileId=file,SaveId=settings.loadedSave or save}},1)
          local world=obj({GameState=state,GetFullName=function()return 'world' end},0)
          local entries={}
          local function asset(id)
            local map,lobby,authored
            local config=obj({GameMapInfo=nil},id+3)
            lobby=obj({GetAddress=function()return id+2 end,GameConfig=config},id+2)
            map=obj({GetOuter=function()return lobby end,GetMapAsOnlineGameContent=function()
              return {ContentType=3,FileId=settings.selectedFile or file,SaveId=settings.selectedSave or save} end},id+1)
            authored=obj({GetOuter=function()return map end,GetFullName=function()return 'VM PortalWarsUICustomGameLobbyConfigViewModel.asset'..id end,
              GetClass=function()return obj({GetFullName=function()return 'Class /Script/PortalWarsUI.PortalWarsUIAuthoredAssetInfoViewModel' end},99)end,
              AssetName=settings.title or 'PORTALTOWN',AuthorName='CXG PLAYS'},id)
            -- Build read-only references after allocating the cycle.
            getmetatable(config).__index.GameMapInfo=settings.stale and obj({},999) or map
            getmetatable(map).__index.AuthoredAssetInfo=authored
            return authored
          end
          entries={asset(10)}
          if settings.duplicate then entries[2]=asset(20) end
          if settings.noAssets then entries={} end
          ForEachUObject=function(fn)for _,o in ipairs(entries)do fn(o)end end
          return world
        end''')

    def read(self, **settings):
        return json.loads(self.json.encode(self.reader(self.fixture(self.lua.table_from(settings)))))

    def test_current_title_and_author_bind_to_both_file_ids_despite_wrapper_enum_difference(self):
        result = self.read()
        self.assertEqual(result['modeInfo']['name'], 'King of the Hill')
        custom = result['customMap']
        self.assertEqual((custom['name'], custom['author']), ('PORTALTOWN', 'CXG PLAYS'))
        self.assertEqual(custom['loadedFileId'], custom['selectedFileId'])
        self.assertEqual(custom['loadedSaveId'], custom['selectedSaveId'])
        self.assertEqual((custom['world'], custom['gameState']), ('world', 'state'))

    def test_changed_map_selection_stale_lobby_and_ambiguous_titles_are_unavailable(self):
        for settings in [dict(selectedFile='12345678-1234-1234-1234-123456789abc'),
                         dict(selectedSave='12345678-1234-1234-1234-123456789abc'),
                         dict(stale=True), dict(duplicate=True), dict(noAssets=True)]:
            with self.subTest(settings=settings):
                self.assertEqual(self.read(**settings)['customMap']['status'], 'unavailable')

    def test_invalid_loaded_ids_and_empty_or_control_titles_never_resolve(self):
        for value in ['', 'bad', '00000000-0000-0000-0000-000000000000']:
            self.assertNotIn('customMap', self.read(loadedSave=value))
        for value in ['', 'bad\nmap', 'x'*129]:
            self.assertEqual(self.read(title=value)['customMap']['status'], 'unavailable')

    def test_base_mode_name_is_independent_of_custom_map_availability(self):
        result = self.read(mode='Multi-Team Big Head Snipers', noAssets=True)
        self.assertEqual(result['modeInfo']['name'], 'Multi-Team Big Head Snipers')
        self.assertEqual(result['customMap']['status'], 'unavailable')
