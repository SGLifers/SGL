"""Locator metadata checks only. No process memory or live game is accessed."""
import unittest
from pathlib import Path
from lupa import LuaRuntime, LuaError

SOURCE = Path(__file__).resolve().parents[1] / 'mods/SGLStatsPoC/Scripts/counters.lua'


class CounterLocatorTests(unittest.TestCase):
    def setUp(self):
        self.lua = LuaRuntime(unpack_returned_tuples=True)
        self.lua.execute('''
          EFindName={FNAME_Find=0};writes=0
          function FName(name,find)
            assert(find==EFindName.FNAME_Find,'Attempted to add a name')
            if type(name)=='number' then return {ToString=function()return 'FixturePlayer' end} end
            return {ToString=function()return name end,GetComparisonIndex=function()return #name+100 end}
          end
          function prop(name,kind,offset,address)
            return {GetFName=function()return {ToString=function()return name end} end,
              GetClass=function()return {GetFName=function()return {ToString=function()return kind end}end}end,
              GetOffset_Internal=function()return offset end,GetAddress=function()return address end}
          end
          function object(fields)
            fields.IsValid=function()return true end
            return setmetatable({}, {__index=fields,__newindex=function()writes=writes+1;error('Object write')end})
          end
          contextOffset=8
          function StaticFindObject(path)
            if path:find('GF1047GameStatsKey',1,true) then
              return object({ForEachProperty=function(self,fn)fn(prop('Context','MapProperty',contextOffset,100000))end})
            end
            return object({GetAddress=function()return 200000 end})
          end
          world=object({GetAddress=function()return 10 end})
          local base=object({GetFullName=function()return 'Class /Script/GameFramework1047.GF1047PlayerState' end,
            GetSuperStruct=function()return nil end,GetAddress=function()return 500000 end,
            ForEachProperty=function(self,fn)fn(prop('PlayerTags','StructProperty',1464,0));fn(prop('ReplicatedStatsContainer','StructProperty',1968,0))end})
          player=object({GetWorld=function()return world end,GetClass=function()return base end,GetAddress=function()return 300000 end,
            GetFName=function()return {GetComparisonIndex=function()return 123 end,ToString=function()return 'FixturePlayer_2' end}end,
            GetOuter=function()return object({GetAddress=function()return 600000 end})end})
        ''')
        self.module = self.lua.execute(SOURCE.read_text(encoding='utf8'))

    def test_resolves_only_existing_counter_names_and_does_not_modify_objects(self):
        schema = self.module.schema()
        self.assertEqual(len(schema.tags), 7)
        self.assertEqual(schema.profile, 'p2p-native-counters-v1')
        locator = self.module.locator(self.lua.globals().player, self.lua.globals().world)
        self.assertEqual(locator.playerTagsOffset, 1464)
        self.assertEqual(locator.replicatedStatsOffset, 1968)
        self.assertEqual(locator.nameNumber, 3)
        self.assertEqual(self.lua.globals().writes, 0)

    def test_different_world_or_context_layout_is_rejected(self):
        other = self.lua.eval('object({GetAddress=function()return 11 end})')
        with self.assertRaises(LuaError):
            self.module.locator(self.lua.globals().player, other)
        self.lua.globals().contextOffset = 16
        with self.assertRaises(LuaError):
            self.module.schema()


if __name__ == '__main__':
    unittest.main()
