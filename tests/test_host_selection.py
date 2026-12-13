"""Native selection/return behavior against synthetic engine objects only."""
import json
import unittest
import test_host_controls as fixtures
ROOT=fixtures.ROOT


class HostSelectionTests(unittest.TestCase):
    snapshot=fixtures.HostControlTests.snapshot
    body=fixtures.HostControlTests.body
    run_action=fixtures.HostControlTests.run_action
    def module(self,path):
        if path.endswith('host_selection.lua'):
            return self.lua.execute((ROOT/'host_selection.lua').read_text(encoding='utf-8'),name='@C:\\fixture\\Scripts\\host_selection.lua')
        return fixtures.HostControlTests.module(self,path)
    def setUp(self):
        fixtures.HostControlTests.setUp(self)
        self.lua.execute('''
          lobbyContext()
          gameConfig=object('GameConfig /Fixture.Config.Game',{GameMapInfo=object('OldMap /Fixture.OldMap'),GameModeInfo=object('OldMode /Fixture.OldMode')})
          config.GameConfig=gameConfig
          modeVM=object('Mode /Fixture.Mode',{ModeName='Team Deathmatch',ExtendedModeName='Team Deathmatch (1 Round)'})
          mapVM=object('Map /Fixture.Map',{MapAssetId={PrimaryAssetName='MapData_Abyss'},UgcId=''})
          global=object('Global /Fixture.Instance.Global',{GameModeViewModels=array({modeVM}),GameMapViewModels=array({mapVM})})
          oldStatic=StaticFindObject
          function StaticFindObject(path)
            if path=='/Script/PortalWarsUI.PortalWarsUIGlobalDataSubsystem'then return object('Class /Fixture.GlobalClass')end
            if path=='/Script/Engine.Default__SubsystemBlueprintLibrary'then
              return object('Default__Lib',{GetGameInstanceSubsystem=function()return global end})
            end
            return oldStatic(path)
          end
          setup.ApplyLobbyConfig=function()record('applySelection');if rejectApply then return false end end
          function flush()
            for _=1,30 do if #delayed==0 then return end;local fn=table.remove(delayed,1);fn()end
            error('Delayed job did not terminate')
          end
        ''')
    def test_selection_commits_both_targets_then_verifies_without_starting(self):
        self.assertIn('select',self.snapshot()['actions'])
        result=self.run_action('select','Team Deathmatch (1 Round)','Abyss')
        self.assertEqual(result['status'],'requested')
        self.assertEqual(self.lua.globals().calls.openSetup,1)
        self.lua.globals().flush()
        state=self.snapshot()
        self.assertEqual(state['selection']['status'],'verified')
        self.assertTrue(self.lua.eval('gameConfig.GameMapInfo==mapVM and gameConfig.GameModeInfo==modeVM'))
        self.assertEqual(self.lua.globals().calls.applySelection,1)
        self.assertIsNone(self.lua.globals().calls.start)
        self.run_action('select','Team Deathmatch (1 Round)','Abyss')
        self.assertEqual(self.lua.globals().calls.applySelection,1)
    def test_builtin_modes_resolve_exact_variant_without_name_guessing(self):
        self.lua.execute("modeVM.GameVariantAssetId={PrimaryAssetName='GV_Deathmatch_Team_1round_Default'};modeVM.ExtendedModeName='Different translated title'")
        r=self.run_action('select','PortalWarsGameVariant:GV_Deathmatch_Team_1round_Default','Abyss')
        self.assertEqual(r['status'],'requested');self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'verified')
        self.assertIsNone(self.lua.globals().calls.start)
    def test_missing_map_never_applies_a_partial_mode_change(self):
        self.lua.execute('global.GameMapViewModels=array({});oldMode=gameConfig.GameModeInfo;setup.InitGameMapSelection=function()record("openMaps")end')
        self.run_action('select','Team Deathmatch (1 Round)','Missing map');self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.applySelection)
        self.assertTrue(self.lua.eval('gameConfig.GameModeInfo==oldMode'))
    def test_open_user_settings_are_not_overwritten(self):
        self.lua.execute('setupVisible=true')
        self.assertEqual(self.run_action('select','Team Deathmatch (1 Round)','Abyss')['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.openSetup)
    def test_missing_or_ambiguous_mode_rejects_before_any_ui_write(self):
        for code in ["global.GameModeViewModels=array({})", "global.GameModeViewModels=array({modeVM,object('OtherMode /Fixture.Other',{ModeName='Team Deathmatch',ExtendedModeName='Team Deathmatch (1 Round)'})})"]:
            self.lua.execute(code+';writes=0')
            result=self.run_action('select','Team Deathmatch (1 Round)','Abyss',nonce=('b'if 'OtherMode'in code else'c')*32)
            self.assertEqual(result['status'],'rejected')
            self.assertEqual(self.lua.globals().writes,0)
    def test_custom_map_uses_ugc_file_identity_and_rejects_display_name_substitution(self):
        fid='01234567-89ab-cdef-0123-456789abcdef'
        self.lua.execute("mapVM.UgcId='"+fid+"';mapVM.MapAssetId={PrimaryAssetName='MapData_WetOcean'}")
        result=self.run_action('select','Team Deathmatch (1 Round)','My custom map',fid)
        self.assertEqual(result['status'],'requested');self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'verified')
    def test_lobby_change_cancels_delayed_commit(self):
        self.run_action('select','Team Deathmatch (1 Round)','Abyss')
        self.lua.execute("ctx.lobby.code='XYZ123'");self.lua.globals().flush()
        self.assertIsNone(self.lua.globals().calls.applySelection)
        self.assertEqual(self.lua.globals().SGLHostSelection.status,'rejected')
    def test_failed_apply_restores_draft_and_never_starts(self):
        self.lua.execute('oldMap=gameConfig.GameMapInfo;oldMode=gameConfig.GameModeInfo;rejectApply=true')
        self.run_action('select','Team Deathmatch (1 Round)','Abyss');self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'rejected')
        self.assertTrue(self.lua.eval('gameConfig.GameMapInfo==oldMap and gameConfig.GameModeInfo==oldMode'))
        self.assertIsNone(self.lua.globals().calls.start)
    def test_committed_model_must_match_both_targets(self):
        self.lua.execute("config.GameConfig=object('OtherConfig /Fixture.OtherGame',{GameMapInfo=object('Map /Fixture.OtherMap'),GameModeInfo=modeVM})")
        # Setup uses a separate draft from the real lobby model.
        self.lua.execute("setup.GetDataContext=function()return object('SetupVM /Fixture.SetupVM',{GameLobbyConfig=object('Draft /Fixture.Draft',{GameConfig=gameConfig})})end")
        self.run_action('select','Team Deathmatch (1 Round)','Abyss');self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.start)
    def test_return_only_after_postgame_and_exactly_once(self):
        self.lua.execute("ctx.state=state;ctx.mode=mode;mode.ReturnToMainMenuHost=function()record('returnLobby')end")
        self.assertNotIn('return',self.snapshot()['actions'])
        self.assertEqual(self.run_action('return')['status'],'rejected')
        self.lua.execute("state.CurrentExperienceBlock={TagName='Experience.Name.PostGame'}")
        self.assertIn('return',self.snapshot()['actions'])
        self.assertEqual(self.run_action('return',nonce='b'*32)['status'],'requested')
        self.run_action('return',nonce='b'*32)
        self.assertEqual(self.lua.globals().calls.returnLobby,1)

if __name__=='__main__':unittest.main()
