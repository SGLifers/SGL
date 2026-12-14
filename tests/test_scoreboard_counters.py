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
        self.assertEqual(len(schema.tags), 15)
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

    def test_optional_kill_tag_does_not_disable_older_counters(self):
        self.lua.execute('''local existing=FName
          function FName(name,find)
            if name=='GameStats.Player.Kills' then return {ToString=function()return 'None' end} end
            return existing(name,find)
          end''')
        self.assertEqual(len(self.module.schema().tags),14)

    def test_missing_getworld_uses_exact_native_world_in_outer_chain(self):
        self.lua.execute('''
          nativeWorld=object({GetAddress=function()return 10 end,
            GetClass=function()return object({GetFullName=function()return 'Class /Script/Engine.World' end})end})
          nativeLevel=object({GetAddress=function()return 600000 end,GetOuter=function()return nativeWorld end})
          local original=player
          player=object({GetWorld=function()return nil end,GetClass=function()return original:GetClass()end,
            GetAddress=function()return original:GetAddress()end,GetFName=function()return original:GetFName()end,
            GetOuter=function()return nativeLevel end})
        ''')
        locator=self.module.locator(self.lua.globals().player,self.lua.globals().nativeWorld)
        self.assertEqual(locator.outerAddress,600000)
        self.assertEqual(self.lua.globals().writes,0)
        stale=self.lua.eval('object({GetAddress=function()return 11 end})')
        with self.assertRaises(LuaError):
            self.module.locator(self.lua.globals().player,stale)
        self.lua.globals().mismatched=stale
        self.lua.execute('''
          local original=player
          player=object({GetWorld=function()return mismatched end,GetClass=function()return original:GetClass()end,
            GetAddress=function()return original:GetAddress()end,GetFName=function()return original:GetFName()end,
            GetOuter=function()return nativeLevel end})
        ''')
        with self.assertRaises(LuaError):
            self.module.locator(self.lua.globals().player,self.lua.globals().nativeWorld)

    def test_outer_fallback_rejects_nonworld_and_cycles(self):
        self.lua.execute('''
          wrong=object({GetAddress=function()return 10 end,
            GetClass=function()return object({GetFullName=function()return 'Class /Script/Engine.Actor' end})end})
          local original=player
          player=object({GetWorld=function()return nil end,GetClass=function()return original:GetClass()end,
            GetAddress=function()return original:GetAddress()end,GetFName=function()return original:GetFName()end,
            GetOuter=function()return wrong end})
        ''')
        with self.assertRaises(LuaError):
            self.module.locator(self.lua.globals().player,self.lua.globals().wrong)
        self.lua.execute('cycle=object({GetAddress=function()return 600000 end,GetOuter=function()return cycle end}); wrong=cycle')
        with self.assertRaises(LuaError):
            self.module.locator(self.lua.globals().player,self.lua.globals().world)


    def test_optional_match_statistics_do_not_disable_original_seven(self):
        self.lua.execute("""
          local old=FName
          FName=function(name,kind)
            if name=='GameStats.Player.QuickSwapKills'or name=='GameStats.Medal.PortalSuicideKill'or name=='GameStats.Player.Kills'or name=='GameStats.Medal.PrecisionKill'or name=='GameStats.Player.Teabags'or name=='GameStats.Player.MVP.Match'or name=='GameStats.Player.MVP.Team'or name=='GameStats.Player.BestOnTeam'then return {ToString=function()return 'None'end}end
            return old(name,kind)
          end
        """)
        self.assertEqual(len(self.module.schema().tags),7)

if __name__ == '__main__':
    unittest.main()
