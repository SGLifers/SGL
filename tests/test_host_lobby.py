import unittest
import test_host_controls as fixtures
ROOT=fixtures.ROOT

class LobbyCreationTests(unittest.TestCase):
    module=fixtures.HostControlTests.module
    def setUp(self):
        fixtures.HostControlTests.setUp(self)
        self.lobby=self.lua.execute((ROOT/'host_lobby.lua').read_text(),name='@C:\\fixture\\Scripts\\host_lobby.lua')
        self.lua.execute("""
          ctx.lobby=nil;ctx.world=object('World /Game/Maps/MainMenu/MainMenu.MainMenu')
          browser=object('WBP_S_CustomLobbyBrowser_C /Fixture.Instance.Browser',{
            IsA=function(self,path)return path=='/Script/PortalWarsUI.PortalWarsUICustomLobbyBrowserScene'end,
            GetOuter=function()return instance end,IsVisible=function()return true end,
            OpenCreateLobbyScene=function()record('openCreation')end})
          local previous=ForEachUObject;ForEachUObject=function(fn)previous(fn);fn(browser)end
        """)
    def test_opens_only_owned_native_form_without_creating_or_leaving(self):
        self.assertEqual(self.lobby.read(self.lua.globals().ctx)['phase'],'menu')
        self.assertEqual(self.lobby.open(self.lua.globals().ctx)['status'],'requested')
        self.assertEqual(self.lua.globals().calls.openCreation,1)
        self.assertIsNone(self.lua.globals().calls.start)
    def test_existing_lobby_and_active_game_disable_creation(self):
        self.lua.execute("ctx.lobby={code='ABC123'}")
        self.assertIsNone(self.lobby.read(self.lua.globals().ctx))
        self.lua.execute("ctx.lobby=nil;ctx.world=object('World /Game/Maps/MAP_Abyss/Abyss_Main')")
        self.assertIsNone(self.lobby.read(self.lua.globals().ctx))
        self.assertIsNone(self.lua.globals().calls.openCreation)
    def test_foreign_browser_does_not_create_a_lobby(self):
        self.lua.execute("browser.GetOuter=function()return object('GameInstance /Other')end")
        self.assertIsNone(self.lobby.read(self.lua.globals().ctx))

    def test_empty_retained_custom_lobby_model_does_not_block_creation(self):
        self.lua.execute("ctx.subsystem.GameLobbyVM.GameLobbyType=1;ctx.subsystem.GameLobbyVM.PlayerCount=0")
        self.assertEqual(self.lobby.read(self.lua.globals().ctx)['phase'],'menu')
        self.lua.execute("ctx.subsystem.GameLobbyVM.PlayerCount=1")
        self.assertIsNone(self.lobby.read(self.lua.globals().ctx))
