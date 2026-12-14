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

    def test_activity_and_final_xp_reads_skip_global_label_discovery(self):
        original=self.module
        def modules(path):
            if path.endswith('host_state.lua'):
                return self.lua.eval('{read=function(c,options)return {activity=options.activity,xp=options.xp}end}')
            return original(path)
        self.lua.globals().dofile=modules
        for kind in ['activity','hostxp']:
            data=json.loads(self.encoder.encode(self.read(False,kind)))
            self.assertEqual(data['controls']['activity'],kind=='activity')
            self.assertEqual(data['controls']['xp'],kind=='hostxp')
        self.assertEqual(self.lua.globals().metadataReads,0)
        self.assertEqual(self.lua.globals().arenaReads,0)
        self.read(True)
        self.assertEqual(self.lua.globals().metadataReads,0)

    def test_roster_notifications_do_not_repeat_global_metadata_discovery(self):
        original=self.module
        def modules(path):
            if path.endswith('host_state.lua'):return self.lua.eval('{read=function(c,options)assert(options.layout==false);return {phase="match"}end}')
            return original(path)
        self.lua.globals().dofile=modules
        for _ in range(3):self.read(False,'roster')
        self.assertEqual(self.lua.globals().metadataReads,0)
        self.assertEqual(self.lua.globals().arenaReads,0)

    def test_native_creation_capability_survives_normal_hosting_transport(self):
        original=self.module
        def modules(path):
            if path.endswith('host_state.lua'):return self.lua.eval('{read=function()return {phase="unavailable"}end}')
            if path.endswith('host_lobby.lua'):return self.lua.eval('{read=function()return {phase="menu"}end}')
            return original(path)
        self.lua.globals().dofile=modules
        result=self.read(False,'hostingkills')
        self.assertEqual(result['source'],'current_game_instance')
        self.assertEqual(result['controls']['phase'],'menu')
        self.assertEqual(self.lua.globals().arenaReads,0)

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

    def hosted_lobby(self):
        self.lua.execute('''
          SGLHostingObjectCache=nil
          local member
          instance=object({GetWorld=function()return current end,GetAddress=function()return 100 end,
            GetFullName=function()return 'PortalWarsGameInstance current-instance' end,
            LocalPlayers={GetArrayNum=function()return 1 end,ForEach=function(self,fn)fn(0,{get=function()return member end})end}})
          localPlayer=object({GetAddress=function()return 300 end,GetOuter=function()return object({GetAddress=function()return 999 end})end})
          member=localPlayer
          leader=object({GetAddress=function()return 200 end,bIsLobbyLeader=true})
          config=object({LobbyCode='abc123',LobbyName='Friday games'})
          vm=object({GameLobbyType=1,PlayerCount=2,LocalLobbyPlayer=leader,LobbyLeader=leader,LobbyConfig=config})
          sub=object({GetOuter=function()return localPlayer end,GameLobbyVM=vm})
          function FindFirstOf(name)
            if name=='PortalWarsGameInstance' then return instance end
            if name=='PortalWarsUIPlayerDataSubsystem' then return sub end
            error('Unexpected object lookup')
          end
        ''')

    def test_reads_native_hosted_name_and_code_without_sga_dependency(self):
        self.hosted_lobby()
        result=json.loads(self.encoder.encode(self.read()))
        self.assertEqual(result['lobby']['code'],'ABC123')
        self.assertEqual(result['lobby']['name'],'Friday games')
        self.assertEqual(result['lobby']['gameInstance'],result['gameInstance'])
        self.assertTrue(result['lobby']['host'])
        self.lua.execute('current=object({})')
        result=json.loads(self.encoder.encode(self.read()))
        self.assertEqual(result['source'],'current_game_instance')
        self.assertNotIn('modeInfo',result)

    def membership_reader(self):
        self.lua.execute("originalObject=object;function object(fields)fields.GetFullName=fields.GetFullName or function()return 'Object fixture' end;return originalObject(fields)end")
        self.hosted_lobby()
        self.lua.globals().dofile=lambda path:self.lua.execute((ROOT/Path(path.replace('\\','/')).name).read_text(),name='@'+path)
        return self.lua.execute((ROOT/'host_membership.lua').read_text(),name='@C:\\fixture\\Scripts\\host_membership.lua')

    def test_membership_proves_owner_and_client_without_roster_reads(self):
        read=self.membership_reader()
        context=self.lua.eval('{instance=instance,subsystem=sub,player=localPlayer,world=current}')
        self.assertEqual(read(context)['state'],'host')
        self.lua.execute('''
          client=object({GetAddress=function()return 201 end,bIsLobbyLeader=false,bIsLocalPlayer=true})
          vm=object({GameLobbyType=1,PlayerCount=2,LocalLobbyPlayer=client,LobbyLeader=leader,LobbyConfig=config})
          sub=object({GetOuter=function()return localPlayer end,GameLobbyVM=vm})
        ''')
        context['subsystem']=self.lua.globals().sub
        self.assertEqual(read(context)['state'],'member')
        self.assertEqual(read(context)['code'],'ABC123')

    def test_missing_membership_during_travel_is_not_departure(self):
        read=self.membership_reader()
        for world in ['current','nil',"object({GetFullName=function()return 'World /Game/Maps/MainMenu.MainMenu' end})"]:
            # Absence alone is insufficient: the native getter must also succeed.
            self.lua.execute('sub=object({GetOuter=function()return localPlayer end})')
            context=self.lua.eval('{instance=instance,subsystem=sub,player=localPlayer,world='+world+'}')
            self.assertIsNone(read(context))
        self.lua.execute('sub=object({GetOuter=function()return localPlayer end,GetGameLobbyVM=function()return nil end})')
        context=self.lua.eval("{instance=instance,subsystem=sub,player=localPlayer,world=object({GetFullName=function()return 'World /Game/Maps/MainMenu.MainMenu' end})}")
        self.assertEqual(read(context)['state'],'none')

    def test_contradictory_or_empty_lobby_is_unknown(self):
        read=self.membership_reader()
        for definition in [
            'PlayerCount=0,LocalLobbyPlayer=leader,LobbyLeader=leader',
            'PlayerCount=2,LocalLobbyPlayer=leader,LobbyLeader=object({GetAddress=function()return 201 end})',
            'PlayerCount=2,LocalLobbyPlayer=leader,LobbyLeader=leader']:
            getter=',GetGameLobbyVM=function()return nil end' if definition.endswith('LobbyLeader=leader') else ''
            self.lua.execute('vm=object({GameLobbyType=1,LobbyConfig=config,'+definition+'});sub=object({GetOuter=function()return localPlayer end,GameLobbyVM=vm'+getter+'})')
            self.assertIsNone(read(self.lua.eval('{instance=instance,subsystem=sub,player=localPlayer,world=current}')))

    def test_membership_only_never_reads_controls_or_map_metadata(self):
        self.membership_reader()
        original=self.lua.globals().dofile
        def modules(path):
            if path.endswith('host_membership.lua'):return original(path)
            if path.endswith('host_state.lua'):return original(path)
            raise AssertionError('Unnecessary module read: '+path)
        self.lua.globals().dofile=modules
        # host_state.read is never called on this command.
        self.lua.globals().ForEachUObject=self.lua.eval("function()error('No roster enumeration')end")
        result=self.read(False,'membership')
        self.assertEqual(result['membership']['state'],'host')
        self.assertIsNone(result['controls'])
        self.assertIsNone(result['modeInfo'])

    def test_skips_default_objects_when_finding_live_instance_and_subsystem(self):
        self.hosted_lobby()
        self.lua.execute('''
          local actual=FindFirstOf
          function FindFirstOf(name)
            return object({GetFullName=function()return 'Default__'..name end})
          end
          function FindAllOf(name)return {FindFirstOf(name),actual(name)}end
        ''')
        result=json.loads(self.encoder.encode(self.read()))
        self.assertEqual(result['lobby']['code'],'ABC123')
        self.assertIn('Default__',result['diagnostics']['instanceFirst'])
        self.assertNotIn('Default__',result['diagnostics']['instance'])

    def test_live_object_scan_bootstraps_only_once_when_helpers_expose_only_defaults(self):
        self.hosted_lobby()
        self.lua.execute('''
          local gi,pds=instance,sub
          instance=object({GetWorld=function()return gi:GetWorld()end,GetFullName=function()return gi:GetFullName()end,
            GetAddress=function()return gi:GetAddress()end,LocalPlayers=gi.LocalPlayers,
            GetClass=function()return object({GetFullName=function()return 'Class /Script/PortalWars.PortalWarsGameInstance'end})end})
          sub=object({GetOuter=function()return pds:GetOuter()end,GameLobbyVM=pds.GameLobbyVM,
            GetFullName=function()return 'PortalWarsUIPlayerDataSubsystem live-subsystem'end,
            GetClass=function()return object({GetFullName=function()return 'Class /Script/PortalWarsUI.PortalWarsUIPlayerDataSubsystem'end})end})
          function FindFirstOf(name)return object({GetFullName=function()return 'Default__'..name end})end
          function FindAllOf(name)return {FindFirstOf(name)}end
          scans=0
          function ForEachUObject(fn)scans=scans+1;fn(instance);fn(sub)end
        ''')
        for _ in range(2):
            result=json.loads(self.encoder.encode(self.read()))
            self.assertEqual(result['lobby']['code'],'ABC123')
        self.assertEqual(self.lua.globals().scans,1)

    def test_local_player_game_state_resolves_world_when_lua_getworld_is_missing(self):
        self.hosted_lobby()
        self.lua.execute('''
          local state
          gameWorld=object({AuthorityGameMode=object({}),GetFullName=function()return 'World /MAP_Eden/Eden_Main.Eden_Main' end})
          state=object({GetAddress=function()return 500 end,GetOuter=function()return object({GetOuter=function()return gameWorld end})end})
          gameWorld=object({GameState=state,AuthorityGameMode=object({}),GetFullName=function()return 'World /MAP_Eden/Eden_Main.Eden_Main' end})
          local original=instance
          instance=object({GetAddress=function()return 100 end,GetFullName=function()return original:GetFullName()end,
            GetWorld=function()error('GetWorld not reflected')end,LocalPlayers=original.LocalPlayers})
          function StaticFindObject(path)
            assert(path=='/Script/Engine.Default__GameplayStatics')
            return object({GetGameState=function(self,context)assert(context==localPlayer);return state end})
          end
          current=nil
        ''')
        self.lua.globals().dofile=lambda path:self.lua.eval("function(world)assert(world==gameWorld);return {modeInfo={name='Gun Game'}} end")
        result=json.loads(self.encoder.encode(self.read()))
        self.assertEqual(result['worldSource'],'local_player_game_state')
        self.assertEqual(result['modeInfo']['name'],'Gun Game')
        self.assertEqual(result['world'],'World /MAP_Eden/Eden_Main.Eden_Main')
        self.assertEqual(result['lobby']['code'],'ABC123')

    def test_does_not_reuse_wrong_player_leader_or_foreign_match_lobby(self):
        for change in [
            'localPlayer=object({GetAddress=function()return 999 end})',
            'vm=object({GameLobbyType=1,PlayerCount=2,LocalLobbyPlayer=object({GetAddress=function()return 999 end}),LobbyLeader=leader,LobbyConfig=config})',
            'vm=object({GameLobbyType=2,PlayerCount=2,LocalLobbyPlayer=leader,LobbyLeader=leader,LobbyConfig=config})',
            'current=object({GameState=object({})})',
            "config=object({LobbyCode='invalid',LobbyName='Friday games'})",
        ]:
            self.hosted_lobby()
            self.lua.execute(change)
            # The model's current values are properties, not cached Lua copies.
            self.lua.execute('sub=object({GetOuter=function()return localPlayer end,GameLobbyVM=vm}); vm=object({GameLobbyType=vm.GameLobbyType,PlayerCount=vm.PlayerCount,LocalLobbyPlayer=vm.LocalLobbyPlayer,LobbyLeader=vm.LobbyLeader,LobbyConfig=config});sub=object({GetOuter=function()return localPlayer end,GameLobbyVM=vm})')
            result=json.loads(self.encoder.encode(self.read()))
            self.assertNotIn('lobby',result,change)


if __name__ == '__main__':
    unittest.main()
