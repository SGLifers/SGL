"""Current-world hosting reads must not sample scoreboards or write game objects."""
import json
from pathlib import Path
import unittest
from lupa import LuaRuntime

ROOT = Path(__file__).resolve().parents[1] / 'mods/SGLStatsPoC/Scripts'


class HostingReadTests(unittest.TestCase):
    def setUp(self):
        self.lua = LuaRuntime(unpack_returned_tuples=True)
        self.encoder = self.lua.execute((ROOT/'json_encode.lua').read_text())
        self.lua.execute('''
          metadataReads=0; arenaReads=0; instanceReads=0; helperReads=0
          function object(fields)
            fields.IsValid=function()return true end
            return setmetatable({}, {__index=fields,__newindex=function()error('Game write')end})
          end
          current=object({GameState=object({}),AuthorityGameMode=object({}),
            GetFullName=function()return 'World /Game/Maps/MAP_Abyss/Abyss_Main.Abyss_Main' end})
          function FindFirstOf(name)
            assert(name=='PortalWarsGameInstance')
            instanceReads=instanceReads+1
            return instance
          end
          require=function(name)
            assert(name=='UEHelpers')
            return {GetWorld=function()helperReads=helperReads+1;return current end}
          end
          ForEachUObject=function()error('Hosting reader must delegate bounded metadata reads, not scan scoreboards')end
        ''')
        self.lua.globals().dofile = self.module
        self.read = self.lua.execute((ROOT/'hosting.lua').read_text(), name='@C:\\fixture\\Scripts\\hosting.lua')

    def module(self, path):
        if path.endswith('metadata.lua'):
            return self.lua.eval("function(world) assert(world==current);metadataReads=metadataReads+1;return {modeInfo={name='King of the Hill'}} end")
        if path.endswith('arena.lua'):
            return self.lua.eval("function(world) assert(world==current);arenaReads=arenaReads+1;return {status='unavailable'} end")
        raise AssertionError(path)

    def test_reads_only_the_current_authoritative_world(self):
        result = json.loads(self.encoder.encode(self.read()))
        self.assertEqual(result['modeInfo']['name'], 'King of the Hill')
        self.assertEqual(result['source'], 'current_game_world')
        self.assertEqual(self.lua.globals().metadataReads, 1)
        self.assertEqual(self.lua.globals().arenaReads, 0)

    def test_client_menu_or_missing_world_does_not_read_metadata(self):
        for fixture in ('nil', 'object({GameState=object({})})', 'object({AuthorityGameMode=object({})})'):
            self.lua.globals().current = self.lua.eval(fixture)
            result = json.loads(self.encoder.encode(self.read()))
            self.assertEqual(result['status'], 'unavailable')
        self.assertEqual(self.lua.globals().metadataReads, 0)

    def test_exact_game_instance_resolves_world_when_helper_misses_it(self):
        self.lua.execute('''
          expected=current
          instance=object({GetWorld=function()return expected end})
          current=nil
        ''')
        self.lua.globals().dofile = lambda path: self.lua.eval(
            "function(world) assert(world==expected);metadataReads=metadataReads+1;return {modeInfo={name='King of the Hill'}} end")
        result = json.loads(self.encoder.encode(self.read()))
        self.assertEqual(result['status'], 'resolved')
        self.assertEqual(result['modeInfo']['name'], 'King of the Hill')
        self.assertEqual(self.lua.globals().instanceReads, 1)
        self.assertEqual(self.lua.globals().helperReads, 0)

    def test_game_instance_takes_priority_over_retained_controller_world(self):
        self.lua.execute('''
          expected=current
          instance=object({GetWorld=function()return expected end})
          current=object({GameState=object({}),AuthorityGameMode=object({})})
        ''')
        self.lua.globals().dofile = lambda path: self.lua.eval(
            "function(world) assert(world==expected);return {modeInfo={name='King of the Hill'}} end")
        result = json.loads(self.encoder.encode(self.read()))
        self.assertEqual(result['world'], 'World /Game/Maps/MAP_Abyss/Abyss_Main.Abyss_Main')
        self.assertEqual(self.lua.globals().helperReads, 0)

    def test_missing_or_throwing_instance_lookup_can_use_helper(self):
        for lookup in ("function()return nil end", "function()error('Lookup unavailable')end"):
            self.lua.globals().FindFirstOf = self.lua.eval(lookup)
            self.assertEqual(self.read()['status'], 'resolved')

    def test_client_world_from_instance_is_not_advertised(self):
        self.lua.execute('''
          instance=object({GetWorld=function()return object({GameState=object({})})end})
          current=nil
        ''')
        result = json.loads(self.encoder.encode(self.read()))
        self.assertEqual(result['status'], 'unavailable')
        self.assertEqual(self.lua.globals().metadataReads, 0)


if __name__ == '__main__':
    unittest.main()
