import json
import unittest
import test_host_controls as fixtures

ROOT=fixtures.ROOT

class HostRosterNativeTests(unittest.TestCase):
    snapshot=fixtures.HostControlTests.snapshot
    body=fixtures.HostControlTests.body
    run_action=fixtures.HostControlTests.run_action
    def module(self,path):
        if path.endswith('host_layout.lua'):return self.layout
        if path.endswith('host_spectators.lua'):return self.spectators
        return fixtures.HostControlTests.module(self,path)
    def setUp(self):
        self.layout=None;self.spectators=None
        fixtures.HostControlTests.setUp(self)
        self.layout=self.lua.execute((ROOT/'host_layout.lua').read_text(),name='@C:\\fixture\\Scripts\\host_layout.lua')
        self.spectators=self.lua.execute((ROOT/'host_spectators.lua').read_text(),name='@C:\\fixture\\Scripts\\host_spectators.lua')
        self.lua.execute('''
          world=object('World /Fixture.World');ctx.world=world
          remotePS.bOnlySpectator=false
          remotePC.PlayerState=remotePS
          connection=object('IpConnection /Fixture.IpConnection_123',{PlayerController=remotePC})
          remotePC.NetConnection=connection;remotePC.Player=connection
          remotePC.ClientGotoState=function(self,value)lastState=value;record('clientState')end
          remotePC.ChangeState=function()record('serverState')end
          remotePC.ForceNetUpdate=function()end
          pawn=object('Pawn /Fixture.PlayerPawn',{Controller=remotePC,K2_DestroyActor=function()destroyed=true;record('destroyPawn')end})
          pawn.IsValid=function()return not destroyed end;remotePS.PawnPrivate=pawn
          remotePS.CurrentPawnData=object('PawnData /Fixture.PawnData')
          respawn=object('Respawn /Fixture.Respawn',{bAutoRespawn=true,bAutoRespawnBots=false,bInjunctionsBlockRespawn=false,bInjunctionsHideRespawnInformation=false,
            bReadyToRespawn=true,bIsForceRespawning=false,GetOwner=function()return remotePS end,
            IsActive=function()return true end,IsComponentTickEnabled=function()return true end,
            SetComponentTickEnabled=function(self,v)lastTick=v;record('tick')end,Deactivate=function()record('deactivate')end,Activate=function()record('activate')end})
          remotePS.GetComponentByClass=function()return respawn end
          local oldStatic=StaticFindObject
          function StaticFindObject(path)
            if path:find('RespawnComponent',1,true)then return object('Class '..path)end
            if path:find('TeamIdFunctionLibrary',1,true)then return object('Library /Fixture.TeamIds',{GetSpectatorTeamId=function()return {TeamID=254}end})end
            return oldStatic(path)
          end
          board=object('PortalWarsUIMatchStatusViewModel /Fixture.BPC_GS_VMC_Common_C_1.Board',{GetWorld=function()return world end,
            bIsFreeForAll=false,TeamVMs=array({{TeamID={TeamID=0},TeamData={Name='Red'}},{TeamID={TeamID=1},TeamData={Name='Blue'}},{TeamID={TeamID=2},TeamData={Name='Green'}}})})
          local oldFind=StaticFindObject;function StaticFindObject(path)if path=='/Fixture.BPC_GS_VMC_Common_C_1.Board'then return board end;return oldFind(path)end
          local oldEach=ForEachUObject;function ForEachUObject(fn)oldEach(fn);fn(board)end
        ''')
    def refresh(self):
        self.state.layout(self.lua.globals().ctx,True)
        return self.snapshot()
    def test_three_teams_are_not_inferred_as_ffa_and_names_come_from_native_headers(self):
        data=self.refresh()
        self.assertFalse(data['isFreeForAll'])
        self.assertEqual({t['id']:t['name']for t in data['teams']if not t['isSpectator']},{0:'Red',1:'Blue',2:'Green'})
        self.assertEqual(self.lua.globals().calls.clientState,None)
    def test_ffa_flag_joins_all_active_players_without_calling_them_spectators(self):
        self.lua.execute("board.bIsFreeForAll=true;remotePS.TeamID={TeamID=255}")
        data=self.refresh();self.assertTrue(data['isFreeForAll'])
        self.assertFalse(next(p for p in data['players']if p['name']=='Alice')['isSpectator'])
        self.lua.execute('remotePS.bOnlySpectator=true')
        self.assertTrue(next(p for p in self.snapshot()['players']if p['name']=='Alice')['isSpectator'])
    def test_exact_spectator_transition_blocks_respawn_and_can_restore_original_flags(self):
        self.refresh()
        p=next(p for p in self.snapshot()['players']if p['name']=='Alice')
        self.assertTrue(p['canSpectate']);self.assertIn('spectate',self.snapshot()['actions'])
        body=self.body('spectate',p['id'],'IpConnection_123')
        self.assertEqual(self.run_action('spectate',body=body)['status'],'requested')
        self.assertTrue(self.lua.globals().remotePS.bIsSpectator)
        self.assertFalse(self.lua.globals().respawn.bAutoRespawn)
        self.assertTrue(self.lua.globals().respawn.bInjunctionsBlockRespawn)
        self.assertEqual(self.lua.globals().lastState,'Spectating')
        self.assertEqual(self.lua.globals().calls.destroyPawn,1)
        self.run_action('spectate',body=body)
        self.assertEqual(self.lua.globals().calls.destroyPawn,1)
        self.assertTrue(next(p for p in self.snapshot()['players']if p['name']=='Alice')['canPlay'])
        self.assertEqual(self.run_action('team',p['id'],'1',nonce='b'*32)['status'],'requested')
        self.assertFalse(self.lua.globals().remotePS.bIsSpectator)
        self.assertTrue(self.lua.globals().respawn.bAutoRespawn)
        self.assertFalse(self.lua.globals().respawn.bAutoRespawnBots)
        self.assertFalse(self.lua.globals().respawn.bInjunctionsBlockRespawn)
        self.assertEqual(self.lua.globals().lastState,'Playing')
        self.assertEqual(self.lua.globals().calls.respawn,1)
    def test_rejects_stale_connections_missing_dependencies_bots_and_postgame(self):
        self.refresh();self.lua.execute('writes=0')
        self.assertEqual(self.run_action('spectate','PlayerState /Fixture.Remote','IpConnection_999')['status'],'rejected')
        self.assertEqual(self.lua.globals().writes,0)
        self.assertEqual(self.run_action('spectate','PlayerState /Fixture.Bot',nonce='b'*32)['status'],'rejected')
        self.lua.execute('remotePC.ClientGotoState=nil;writes=0')
        self.assertNotIn('spectate',self.snapshot()['actions'])
        self.assertEqual(self.run_action('spectate','PlayerState /Fixture.Remote','IpConnection_123',nonce='c'*32)['status'],'rejected')
        self.assertEqual(self.lua.globals().writes,0)
    def test_lobby_spectators_uses_the_native_team_id_struct(self):
        self.lua.execute('lobbyContext()')
        self.assertEqual(self.run_action('spectate','LobbyPlayer /Fixture.Remote')['status'],'requested')
        self.assertTrue(self.lua.eval('lastMove==remoteLP and lastTeam.TeamID==spectator.TeamID.TeamID and lastTeam.GetAddress==nil'))
    def test_postgame_and_unowned_pawns_refuse_spectator_mutation(self):
        self.refresh();self.lua.execute("state.CurrentExperienceBlock={TagName='Experience.Name.PostGame'};writes=0")
        self.assertNotIn('spectate',self.snapshot()['actions'])
        self.assertEqual(self.run_action('spectate','PlayerState /Fixture.Remote','IpConnection_123')['status'],'rejected')
        self.assertEqual(self.lua.globals().writes,0)
        self.lua.execute("state.CurrentExperienceBlock={TagName='Experience.Name.Primary'};pawn.Controller=hostPC;writes=0")
        self.assertNotIn('spectate',self.snapshot()['actions'])
        self.assertEqual(self.lua.globals().writes,0)
    def test_explicit_native_rejection_is_not_reported_as_success_or_retried(self):
        self.refresh();self.lua.execute('remotePC.ClientGotoState=function()record("rejectState");return false end')
        body=self.body('spectate','PlayerState /Fixture.Remote','IpConnection_123')
        self.assertEqual(self.run_action('spectate',body=body)['status'],'rejected')
        self.assertEqual(self.run_action('spectate',body=body)['status'],'rejected')
        self.assertEqual(self.lua.globals().calls.rejectState,1)
    def test_unrelated_world_cannot_supply_layout_and_supplemental_reads_reuse_only_plain_metadata(self):
        self.refresh();self.lua.execute("board.GetWorld=function()return object('World /Fixture.OldWorld')end")
        data=self.refresh();self.assertNotIn('isFreeForAll',data)
    def test_layout_is_not_enumerated_again_by_activity_or_command_snapshots(self):
        self.lua.execute('scans=0;local oldEach=ForEachUObject;function ForEachUObject(fn)scans=scans+1;oldEach(fn)end')
        self.refresh();before=self.lua.globals().scans
        for _ in range(3):self.refresh();self.snapshot()
        self.assertEqual(self.lua.globals().scans,before)
    def test_ffa_lobby_keeps_spectators_separate_when_container_ids_overlap(self):
        self.lua.execute('''
          lobbyContext();lobbyVM.Teams=array({})
          config.GameConfig=object('GameConfig /Fixture.Config',{GameModeInfo={GameOptions={bIsFreeForAll=true}}})
          lobbyVM.FFATeam=object('Team /Fixture.FFA',{TeamID={TeamID=255},Players=array({hostLP})})
          spectator.Players=array({remoteLP})
        ''')
        data=self.snapshot();self.assertTrue(data['isFreeForAll'])
        self.assertFalse(next(p for p in data['players']if p['name']=='Host')['isSpectator'])
        self.assertTrue(next(p for p in data['players']if p['name']=='Alice')['isSpectator'])
        self.assertEqual(self.run_action('team','LobbyPlayer /Fixture.Remote','255')['status'],'requested')
        self.assertTrue(self.lua.eval('lastMove==remoteLP and lastTeam.TeamID==lobbyVM.FFATeam.TeamID.TeamID and lastTeam.GetAddress==nil'))

if __name__=='__main__':unittest.main()
