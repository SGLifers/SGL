import unittest
import test_host_selection as selection_fixtures
ROOT=selection_fixtures.ROOT

class HostCreationTests(unittest.TestCase):
    snapshot=selection_fixtures.HostSelectionTests.snapshot
    body=selection_fixtures.HostSelectionTests.body
    run_action=selection_fixtures.HostSelectionTests.run_action
    def module(self,path):
        if path.endswith('host_lobby.lua'):
            return self.lua.execute((ROOT/'host_lobby.lua').read_text(),name='@C:\\fixture\\Scripts\\host_lobby.lua')
        return selection_fixtures.HostSelectionTests.module(self,path)
    def setUp(self):
        selection_fixtures.HostSelectionTests.setUp(self)
        self.lua.execute("""
          ctx.lobby=nil;ctx.state=nil;ctx.mode=nil
          ctx.world=object('World /Game/Maps/MainMenu/MainMenu.MainMenu')
          browser=object('SBP_CustomLobbyBrowser_V2_C /Fixture.Instance.Browser',{
            IsA=function(self,path)return path=='/Script/PortalWarsUI.PortalWarsUICustomLobbyBrowserScene'end,
            GetOuter=function()return instance end,IsVisible=function()return not setupVisible end,
            OpenCreateLobbyScene=function()setupVisible=true;record('openCreation')end})
          local oldEach=ForEachUObject;ForEachUObject=function(fn)oldEach(fn);fn(browser)end
          frontend=object('Frontend /Fixture.Instance.Frontend',{
            GetCustomGameLobbySetupScene=function()return setup end,
            SetCustomGameLobbyGameMode=function(self,vm)record('initializeMode');gameConfig.GameModeInfo=vm end,
            SetCustomGameLobbyGameMap=function(self,vm)record('initializeMap');gameConfig.GameMapInfo=vm end})
          local baseStatic=StaticFindObject
          StaticFindObject=function(path)
            if path=='/Script/PortalWarsUI.PortalWarsUIFrontEndDataSubsystem'then return object('Class /Fixture.Frontend')end
            if path=='/Script/Engine.Default__SubsystemBlueprintLibrary'then
              local lib=baseStatic(path);lib.GetWorldSubsystem=function()return frontend end;return lib
            end
            return baseStatic(path)
          end
          local name='Original name'
          local input=object('EditableText /Fixture.Instance.Name',{
            SetText=function(self,value)name=value end,GetText=function()return name end})
          form=object('WBP_CustomLobbySetup_C /Fixture.Instance.Form',{LobbyName=input})
          setup.CustomLobbySetup=form
          form.BndEvt__WBP_CustomLobbySetup_WBP_Button_CreateLobby_K2Node_ComponentBoundEvent_8_OnButtonClicked__DelegateSignature=function()
            record('createLobby');config.LobbyName=name
            ctx.lobby={code='NEW123',host=true,source='local_player_lobby_config'}
          end
        """)
    def test_creation_uses_rotation_choice_and_default_name_without_starting(self):
        reply=self.run_action('create','Team Deathmatch (1 Round)','Abyss')
        self.assertEqual(reply['status'],'requested');self.lua.globals().flush()
        job=self.lua.globals().SGLHostSelection
        self.assertEqual(job.status,'verified')
        self.assertEqual(self.lua.globals().config.LobbyName,'SplitgateLifers')
        self.assertTrue(self.lua.eval('gameConfig.GameMapInfo==mapVM and gameConfig.GameModeInfo==modeVM'))
        self.assertEqual(self.lua.globals().calls.createLobby,1)
        self.assertIsNone(self.lua.globals().calls.start)
        self.assertIsNone(self.lua.globals().calls.applySelection)
        self.assertEqual(job.code,'NEW123')
    def advance_to_submission(self):
        self.lua.execute("""
          for i=1,15 do
            SGLHostSelection.due=-1;selection.tick()
            if SGLHostSelection.creationSubmitted then return end
          end
          error('Creation did not reach submission')
        """)

    def test_creation_survives_menu_teardown_and_delayed_custom_map_confirmation(self):
        self.lua.execute("""
          mapVM.UgcId='pqi-3z8-30p_john_simulation-delta'
          modeVM.GameVariantAssetId={PrimaryAssetName='GV_Deathmatch_Team_1round_CarbinePistol_Competitive'}
        """)
        self.run_action('create','PortalWarsGameVariant:GV_Deathmatch_Team_1round_CarbinePistol_Competitive',
                        '[P] Simulation Delta','pqi-3z8-30p_john_simulation-delta')
        self.advance_to_submission()
        self.lua.execute("""
          ctx.world=nil;config.LobbyName='';ctx.instance=nil
          SGLHostSelection.due=-1;selection.tick()
          ctx.instance=instance;SGLHostSelection.due=-1;selection.tick()
        """)
        job=self.lua.globals().SGLHostSelection
        self.assertEqual(job.status,'pending')
        self.assertEqual(job.code,'NEW123')
        self.lua.execute("""
          config.LobbyName='SplitgateLifers';ctx.world=object('World /Game/Maps/MainMenu/MainMenu.MainMenu')
          mapVM.IsValid=function()return false end;modeVM.IsValid=mapVM.IsValid
          gameConfig.GameMapInfo=nil;gameConfig.GameModeInfo=nil
          SGLHostSelection.due=-1;selection.tick()
          gameConfig.GameMapInfo=object('Map /New',{UgcId='pqi-3z8-30p_john_simulation-delta'})
          SGLHostSelection.due=-1;selection.tick()
          gameConfig.GameModeInfo=object('Mode /New',{GameVariantAssetId={PrimaryAssetName='GV_Deathmatch_Team_1round_CarbinePistol_Competitive'},ExtendedModeName='Team Deathmatch (1 Round)'})
          flush()
        """)
        self.assertEqual(self.snapshot()['selection']['status'],'verified')
        self.assertEqual(self.lua.globals().calls.createLobby,1)
        self.assertIsNone(self.lua.globals().calls.start)

    def test_creation_never_confirms_a_replacement_lobby(self):
        self.run_action('create','Team Deathmatch (1 Round)','Abyss')
        self.advance_to_submission()
        self.lua.execute("""
          config.LobbyName='';SGLHostSelection.due=-1;selection.tick()
          ctx.lobby.code='OTH123';config.LobbyName='SplitgateLifers';flush()
        """)
        self.assertEqual(self.lua.globals().SGLHostSelection.status,'rejected')
        self.assertNotIn('selection',self.snapshot())
        self.assertIsNone(self.lua.globals().calls.start)

    def test_unbound_failure_is_reported_when_lobby_appears(self):
        self.lua.execute("""
          form.BndEvt__WBP_CustomLobbySetup_WBP_Button_CreateLobby_K2Node_ComponentBoundEvent_8_OnButtonClicked__DelegateSignature=function()
            record('createLobby');ctx.lobby={code='NEW123',host=true};error('Uncertain submission')
          end
        """)
        self.run_action('create','Team Deathmatch (1 Round)','Abyss');self.lua.globals().flush()
        self.assertEqual(self.snapshot()['selection']['status'],'rejected')
        self.assertEqual(self.lua.globals().calls.createLobby,1)
        self.assertIsNone(self.lua.globals().calls.start)

    def test_builtin_creation_initializes_through_native_frontend(self):
        self.lua.execute("modeVM.GameVariantAssetId={PrimaryAssetName='GV_Deathmatch_Team_1round_Default'}")
        self.run_action('create','PortalWarsGameVariant:GV_Deathmatch_Team_1round_Default','Abyss')
        self.lua.globals().flush()
        self.assertEqual(self.lua.globals().SGLHostSelection.status,'verified')
        self.assertEqual(self.lua.globals().calls.initializeMode,1)
        self.assertEqual(self.lua.globals().calls.initializeMap,1)
        self.assertIsNone(self.lua.globals().calls.selectSavedMode)

    def test_missing_creation_controller_never_submits_partial_configuration(self):
        self.lua.execute("modeVM.GameVariantAssetId={PrimaryAssetName='GV_Deathmatch_Team_1round_Default'};frontend.GetCustomGameLobbySetupScene=function()return nil end")
        self.run_action('create','PortalWarsGameVariant:GV_Deathmatch_Team_1round_Default','Abyss')
        self.lua.globals().flush()
        self.assertEqual(self.lua.globals().SGLHostSelection.status,'rejected')
        self.assertIsNone(self.lua.globals().calls.createLobby)

    def test_missing_map_does_not_create_default_or_previous_matchup(self):
        self.lua.execute('global.GameMapViewModels=array({});setup.InitGameMapSelection=function()record("openMaps")end')
        self.run_action('create','Team Deathmatch (1 Round)','Missing');self.lua.globals().flush()
        self.assertEqual(self.lua.globals().SGLHostSelection.status,'rejected')
        self.assertIsNone(self.lua.globals().calls.createLobby)
    def test_creation_rejects_existing_custom_lobby(self):
        self.lua.execute("ctx.lobby={code='ABC123',host=true}")
        self.assertEqual(self.run_action('create','Team Deathmatch (1 Round)','Abyss')['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.openCreation)
    def test_creation_does_not_retry_after_ambiguous_native_submission(self):
        self.lua.execute("form.BndEvt__WBP_CustomLobbySetup_WBP_Button_CreateLobby_K2Node_ComponentBoundEvent_8_OnButtonClicked__DelegateSignature=function()record('createLobby');error('Uncertain submission')end")
        self.run_action('create','Team Deathmatch (1 Round)','Abyss');self.lua.globals().flush();self.lua.globals().flush()
        self.assertEqual(self.lua.globals().SGLHostSelection.status,'rejected')
        self.assertEqual(self.lua.globals().calls.createLobby,1)

    def test_native_name_field_must_accept_the_default_before_submission(self):
        self.lua.execute('form.LobbyName.SetText=function()end')
        self.run_action('create','Team Deathmatch (1 Round)','Abyss');self.lua.globals().flush()
        self.assertEqual(self.lua.globals().SGLHostSelection.status,'rejected')
        self.assertIsNone(self.lua.globals().calls.createLobby)

    def test_pending_creation_does_not_offer_a_second_create_action(self):
        self.run_action('create','Team Deathmatch (1 Round)','Abyss')
        state=self.module('host_lobby.lua').read(self.lua.globals().ctx)
        self.assertEqual(state['selection']['status'],'pending')
        self.assertEqual(len(state['actions']),0)

    def test_wrong_native_result_is_not_reported_as_success_or_retried(self):
        self.lua.execute("""
          form.BndEvt__WBP_CustomLobbySetup_WBP_Button_CreateLobby_K2Node_ComponentBoundEvent_8_OnButtonClicked__DelegateSignature=function()
            record('createLobby');ctx.lobby={code='NEW123',host=true};config.LobbyName='SplitgateLifers'
            gameConfig.GameMapInfo=object('Map /Other',{MapAssetId={PrimaryAssetName='MapData_Core'},UgcId=''})
          end
        """)
        self.run_action('create','Team Deathmatch (1 Round)','Abyss');self.lua.globals().flush()
        self.assertEqual(self.lua.globals().SGLHostSelection.status,'rejected')
        self.assertEqual(self.lua.globals().calls.createLobby,1)

    def test_context_change_before_submission_does_not_create(self):
        self.run_action('create','Team Deathmatch (1 Round)','Abyss')
        self.lua.execute("ctx.instance=object('PortalWarsGameInstance /Different.Instance')")
        self.lua.globals().flush()
        self.assertEqual(self.lua.globals().SGLHostSelection.status,'rejected')
        self.assertIsNone(self.lua.globals().calls.createLobby)

    def test_simulation_bravo_picker_closes_before_creating_lobby(self):
        self.lua.execute('''
          modeVM.GameVariantAssetId={PrimaryAssetName='GV_DOM_Team_1round_CarbinePistol_Competitive'}
          mapVM.UgcId='eq2-577-0y1_john_simulation-bravo'
          mapVM.bCanBeSelectedByPlayer=false
          local remaining=2
          mapBrowser.CloseScene=function(self,skip)
            assert(skip==true);record('closePicker')
          end
          mapBrowser.IsOpenOrOpening=function()
            if calls.closePicker then
              remaining=remaining-1
              if remaining==0 then mapBrowserVisible=false end
            end
            return mapBrowserVisible
          end
          local submit=form.BndEvt__WBP_CustomLobbySetup_WBP_Button_CreateLobby_K2Node_ComponentBoundEvent_8_OnButtonClicked__DelegateSignature
          form.BndEvt__WBP_CustomLobbySetup_WBP_Button_CreateLobby_K2Node_ComponentBoundEvent_8_OnButtonClicked__DelegateSignature=function()
            assert(not mapBrowserVisible and setupVisible)
            submit()
          end
        ''')
        self.run_action('create','PortalWarsGameVariant:GV_DOM_Team_1round_CarbinePistol_Competitive',
                        '[P] Simulation Bravo','eq2-577-0y1_john_simulation-bravo')
        self.lua.globals().flush()
        self.assertEqual(self.lua.globals().SGLHostSelection.status,'verified')
        self.assertEqual(self.lua.globals().calls.closePicker,1)
        self.assertEqual(self.lua.globals().calls.createLobby,1)
        self.assertEqual(self.lua.globals().calls.closeSetup,1)

    def test_stuck_picker_does_not_create_lobby_behind_it(self):
        self.lua.execute("mapVM.UgcId='abc';mapBrowser.CloseScene=function()record('closePicker')end")
        self.run_action('create','Team Deathmatch (1 Round)','Abyss','abc')
        self.lua.globals().flush()
        job=self.lua.globals().SGLHostSelection
        self.assertEqual(job.status,'rejected')
        self.assertIn('Press Back',job.message)
        self.assertEqual(self.lua.globals().calls.closePicker,1)
        self.assertIsNone(self.lua.globals().calls.createLobby)

    def test_exact_custom_map_file_is_carried_into_creation(self):
        self.lua.execute("mapVM.UgcId='12345678-1234-1234-1234-123456789abc';mapVM.bCanBeSelectedByPlayer=false")
        self.run_action('create','Team Deathmatch (1 Round)','Abyss','12345678-1234-1234-1234-123456789abc')
        self.lua.globals().flush()
        self.assertEqual(self.lua.globals().SGLHostSelection.status,'verified')
        self.assertEqual(self.lua.globals().calls.createLobby,1)
