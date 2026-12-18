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
          categoryVisible=false;selectorVisible=false
          local categoryEntry=object('Category /Fixture.CustomModes',{CategoryDisplayName='Custom Modes',CategoryStruct={customModes=true}})
          categoryTile=object('CategoryTile /Fixture.Instance.CustomTile',{GetDataContext=function()return categoryEntry end})
          category=object('WBP_S_CustomLobbySetupGamemodeCategorySelection_C /Fixture.Instance.Categories',{
            IsA=function(self,path)return path:find('GamemodeCategorySelectionWidget',1,true)~=nil end,
            GetOuter=function()return instance end,IsVisible=function()return categoryVisible end,
            CategoryTileView=object('Tile /Fixture.Tile',{GetListItems=function()return {categoryEntry}end,GetDisplayedEntryWidgets=function()return {categoryTile}end}),
            OnCategorySelected=function(self,struct,widget)assert(struct.customModes and widget==categoryTile);categoryVisible=false;selectorVisible=true;record('savedCategory')end})
          selector=object('WBP_S_CustomLobbySetupGamemodeSelection_C /Fixture.Instance.ModeSelector',{
            IsA=function(self,path)return path:find('GamemodeSelectionScene',1,true)~=nil end,
            GetOuter=function()return instance end,IsVisible=function()return selectorVisible end,
            SelectGamemode=function(self,vm)gameConfig.GameModeInfo=vm;selectorVisible=false;record('selectSavedMode')end})
          selector.GamemodeList=object('List /Fixture.Modes',{GetListItems=function()return {modeVM}end})
          modeVM.GetClass=function()return object('Class /Script/PortalWarsUI.PortalWarsUIGameModeInfoViewModel')end
          modeVM.GetOuter=function()return category end
          local oldEach=ForEachUObject;function ForEachUObject(fn)oldEach(fn);fn(category);fn(selector);fn(modeVM)end
          setup.InitGameModeSelection=function()categoryVisible=true;record('openModes')end
          mapBrowserVisible=false;mapProviderReady=false
          local mapModel=object('MapModel /Fixture.Instance.BrowserModel',{
            UGCMyMapsProvider=object('Provider /Fixture.Instance.MyMaps'),
            SwitchToProviderAndUpdate=function(self,provider)mapProviderReady=true;record('switchLocalMaps')end,
            SetFilterString=function(self,value)record('filterMap')end})
          mapBrowser=object('WBP_S_MapBrowser_C /Fixture.Instance.MapBrowser',{
            IsA=function()return false end,GetOuter=function()return instance end,
            IsVisible=function()return mapBrowserVisible end,CloseScene=function()mapBrowserVisible=false end,
            GetDataContext=function()return mapModel end,
            MapEntries=object('MapList /Fixture.Instance.Maps',{GetListItems=function()return mapProviderReady and {mapVM}or {}end})})
          local mapEach=ForEachUObject;function ForEachUObject(fn)mapEach(fn);fn(mapBrowser)end
          setup.InitGameMapSelection=function()mapBrowserVisible=true;record('openMaps')end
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
            for _=1,30 do
              if SGLHostSelection and SGLHostSelection.status=='pending'then
                SGLHostSelection.due=-1
                selection.tick()
              elseif #delayed>0 then local fn=table.remove(delayed,1);fn()
              else return end
            end
            error('Delayed job did not terminate')
          end
        ''')
        self.lua.globals().selection=self.module('host_selection.lua')
    def test_rotation_closes_picker_before_applying_lobby_configuration(self):
        self.lua.execute('''
          mapVM.UgcId='abc'
          setup.IsVisible=function()return setupVisible and not selectorVisible end
          setup.ApplyLobbyConfig=function()
            assert(not mapBrowserVisible and setupVisible)
            record('applySelection')
          end
        ''')
        self.run_action('select','Team Deathmatch (1 Round)','Abyss','abc')
        self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'verified')
        self.assertEqual(self.lua.globals().calls.applySelection,1)

    def test_changed_map_during_browser_close_is_not_applied(self):
        self.lua.execute('''
          mapVM.UgcId='abc'
          mapBrowser.CloseScene=function()mapVM.UgcId='def';mapBrowserVisible=false end
        ''')
        self.run_action('select','Team Deathmatch (1 Round)','Abyss','abc')
        self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.applySelection)

    def test_custom_map_found_only_in_community_after_me_is_empty(self):
        self.lua.execute("""
          local model=mapBrowser:GetDataContext()
          model.UGCCommunityProvider=object('Provider /Fixture.Instance.Community')
          model.SwitchToProviderAndUpdate=function()mapProviderReady=false;record('switchLocalMaps')end
          model.SwitchToUGCCommunityProvider=function()mapProviderReady=true;record('switchCommunity')end
          mapVM.UgcId='12345678-1234-1234-1234-123456789abc'
          mapVM.bCanBeSelectedByPlayer=false
        """)
        self.run_action('select','Team Deathmatch (1 Round)','Abyss','12345678-1234-1234-1234-123456789abc')
        self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'verified')
        self.assertEqual(self.lua.globals().calls.switchCommunity,1)
        self.assertEqual(self.lua.globals().calls.selectSavedMode,1)

    def test_saved_mode_list_is_not_reopened_after_map_browser_replaces_it(self):
        self.lua.execute("""
          local open=setup.InitGameMapSelection
          setup.InitGameMapSelection=function()selector.GamemodeList.GetListItems=function()error('Old selector list')end;open()end
          mapVM.UgcId='12345678-1234-1234-1234-123456789abc'
        """)
        self.run_action('select','Team Deathmatch (1 Round)','Abyss','12345678-1234-1234-1234-123456789abc')
        self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'verified')

    def test_selection_commits_both_targets_then_verifies_without_starting(self):
        self.lua.execute("ExecuteWithDelay=function()error('Selection must use the existing poll loop')end")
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
        self.lua.execute("modeVM.GameVariantAssetId={PrimaryAssetName='GV_Deathmatch_Team_1round_Default'}")
        for code in ["global.GameModeViewModels=array({})", "global.GameModeViewModels=array({modeVM,object('OtherMode /Fixture.Other',{GameVariantAssetId={PrimaryAssetName='GV_Deathmatch_Team_1round_Default'}})})"]:
            self.lua.execute(code+';writes=0')
            result=self.run_action('select','PortalWarsGameVariant:GV_Deathmatch_Team_1round_Default','Abyss',nonce=('b'if 'OtherMode'in code else'c')*32)
            self.assertEqual(result['status'],'rejected')
            self.assertEqual(self.lua.globals().writes,0)
    def test_saved_mode_resolves_exact_native_composite_name(self):
        self.lua.execute("modeVM.ExtendedModeName='Team Deathmatch (Sticky Fists TDM)'")
        r=self.run_action('select','Sticky Fists TDM','Abyss');self.lua.globals().flush()
        self.assertEqual(r['status'],'requested')
        self.assertEqual(self.snapshot()['selection']['status'],'verified')
        self.assertTrue(self.lua.eval('gameConfig.GameModeInfo==modeVM'))
        self.assertEqual(self.lua.globals().calls.selectSavedMode,1)
    def test_virtualized_saved_category_scrolls_before_native_selection(self):
        self.lua.execute("""
          local list=category.CategoryTileView;local shown=false
          list.GetDisplayedEntryWidgets=function()return shown and {categoryTile}or {}end
          list.BP_ScrollItemIntoView=function()shown=true;record('scrollCategory')end
        """)
        self.run_action('select','Team Deathmatch (1 Round)','Abyss');self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'verified')
        self.assertEqual(self.lua.globals().calls.scrollCategory,1)
        self.assertEqual(self.lua.globals().calls.savedCategory,1)
    def test_unavailable_saved_category_tile_never_mutates_lobby(self):
        self.lua.execute("category.CategoryTileView.GetDisplayedEntryWidgets=function()return {}end;category.CategoryTileView.BP_ScrollItemIntoView=function()end")
        self.run_action('select','Team Deathmatch (1 Round)','Abyss');self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.savedCategory)
        self.assertIsNone(self.lua.globals().calls.applySelection)
    def test_committed_model_may_be_a_native_clone_with_same_identities(self):
        self.lua.execute("""
          modeVM.GameVariantAssetId={PrimaryAssetName='GV_Deathmatch_Team_1round_Default'}
          setup.ApplyLobbyConfig=function()
            config.GameConfig=object('ClonedGame /Fixture.Clone',{
              GameModeInfo=object('ClonedMode /Fixture.CloneMode',{GameVariantAssetId=modeVM.GameVariantAssetId,ExtendedModeName=modeVM.ExtendedModeName}),
              GameMapInfo=object('ClonedMap /Fixture.CloneMap',{MapAssetId=mapVM.MapAssetId,UgcId=''})})
          end
        """)
        self.run_action('select','PortalWarsGameVariant:GV_Deathmatch_Team_1round_Default','Abyss');self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'verified')
        self.assertIsNone(self.lua.globals().SGLHostSelection.modeVM)
        self.assertIsNone(self.lua.globals().SGLHostSelection.setup)
    def test_saved_mode_catalog_is_opened_before_missing_mode_rejects(self):
        self.lua.execute("global.GameModeViewModels=array({});setup.InitGameModeSelection=function()record('openModes')end")
        self.run_action('select','Missing custom mode','Abyss');self.lua.globals().flush()
        self.assertEqual(self.lua.globals().calls.openModes,1)
        self.assertEqual(self.snapshot()['selection']['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.applySelection)
    def test_official_catalog_ignores_other_lobby_mode_clones(self):
        self.lua.execute("""
          modeVM.GameVariantAssetId={PrimaryAssetName='GV_Deathmatch_Team_1round_Default'}
          local cloned=object('Mode /Fixture.Instance.OtherLobby.Mode',{GameVariantAssetId={PrimaryAssetName='GV_Deathmatch_Team_1round_Default'},IsA=function()return true end,GetOuter=function()return instance end})
          local oldEach=ForEachUObject;function ForEachUObject(fn)oldEach(fn);fn(cloned)end
        """)
        self.run_action('select','PortalWarsGameVariant:GV_Deathmatch_Team_1round_Default','Abyss');self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'verified')
    def test_custom_map_uses_ugc_file_identity_and_rejects_display_name_substitution(self):
        fid='01234567-89ab-cdef-0123-456789abcdef'
        self.lua.execute("mapVM.UgcId='"+fid+"';mapVM.MapAssetId={PrimaryAssetName='MapData_WetOcean'}")
        result=self.run_action('select','Team Deathmatch (1 Round)','My custom map',fid)
        self.assertEqual(result['status'],'requested');self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'verified')
    def test_installed_download_suffix_is_preserved(self):
        fid='ra2-8aj-gdi_floiselava_simulation-deathtrap(1)'
        self.lua.execute("mapVM.GetMapAsOnlineGameContent=function()return {FileId='"+fid+"'}end")
        self.assertEqual(self.run_action('select','Team Deathmatch (1 Round)','Simulation Deathtrap',fid)['status'],'requested')
        self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'verified')
        self.assertEqual(self.lua.globals().SGLHostSelection.file,fid)
    def test_unexpected_map_suffix_rejected(self):
        self.assertEqual(self.run_action('select','Team Deathmatch (1 Round)','Abyss','map(1)/bad')['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.openSetup)
    def test_custom_map_accepts_installed_catalog_slug_identity(self):
        fid='ncs-2tg-334_cxgplays_portaltown-rainfall'
        self.lua.execute("mapVM.UgcId='';mapVM.bCanBeSelectedByPlayer=false;mapVM.GetMapAsOnlineGameContent=function()return {FileId='"+fid+"',SaveId='custom-map'}end;mapVM.MapAssetId={PrimaryAssetName='MapData_WetOcean'}")
        self.assertEqual(self.run_action('select','Team Deathmatch (1 Round)','Portaltown',fid)['status'],'requested')
        self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'verified')
        self.assertEqual(self.lua.globals().calls.switchLocalMaps,1)
    def test_custom_map_comes_from_current_browser_when_absent_from_builtin_catalog(self):
        fid='ncs-2tg-334_cxgplays_portaltown-rainfall'
        self.lua.execute("global.GameMapViewModels=array({});mapVM.UgcId='';mapVM.GetMapAsOnlineGameContent=function()return {FileId='"+fid+"'}end")
        self.run_action('select','Team Deathmatch (1 Round)','Portaltown',fid);self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'verified')
    def test_custom_map_ignores_retained_clones_outside_current_browser(self):
        fid='ncs-2tg-334_cxgplays_portaltown-rainfall'
        self.lua.execute("mapVM.GetMapAsOnlineGameContent=function()return {FileId='"+fid+"'}end;global.GameMapViewModels=array({object('OldMap /Fixture.Previous',{UgcId='"+fid+"'})})")
        self.run_action('select','Team Deathmatch (1 Round)','Portaltown',fid);self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'verified')
        self.assertTrue(self.lua.eval('gameConfig.GameMapInfo==mapVM'))
    def test_saved_mode_reuses_native_entries_owned_by_an_older_category(self):
        self.lua.execute("modeVM.GetOuter=function()return object('WBP_S_CustomLobbySetupGamemodeCategorySelection_C /Fixture.Instance.OlderCategory')end")
        self.run_action('select','Team Deathmatch (1 Round)','Abyss');self.lua.globals().flush()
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
