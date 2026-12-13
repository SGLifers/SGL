import unittest
import test_host_controls as fixtures

ROOT=fixtures.ROOT

class ModerationNativeTests(unittest.TestCase):
    def snapshot(self):
        import json
        return json.loads(self.encoder.encode(self.state.read(self.lua.globals().ctx,self.lua.table_from({'activity':True,'xp':True}))))
    body=fixtures.HostControlTests.body
    run_action=fixtures.HostControlTests.run_action
    def module(self,path):
        if path.endswith('host_activity.lua'):return self.activity
        if path.endswith('host_xp.lua'):return self.xp
        return fixtures.HostControlTests.module(self,path)
    def setUp(self):
        self.activity=None;self.xp=None
        fixtures.HostControlTests.setUp(self)
        self.lua.execute('''
          now=100;os.time=function()return now end
          alive=true;x=0;yaw=0;fire=0;firing=false
          pawn=object('BP_Character /Fixture.Match.Pawn',{
            IsAlive=function()return alive end,
            K2_GetActorLocation=function()return {X=x,Y=0,Z=0}end,
            GetBaseAimRotation=function()return {Pitch=0,Yaw=yaw}end})
          firingInfo={FireCounter=0,bIsFiring=false}
          pawn.BPC_Firing={FiringInfo=firingInfo}
          remotePS.GetPawn=function()return pawn end
          world=object('World /Fixture.World');ctx.world=world
          remotePC.ServerKickForInactivity=function()record('rpcKick')end
          remotePC.PlayerState=remotePS
          connection=object('IpConnection /Fixture.IpConnection_123',{PlayerController=remotePC})
          remotePC.NetConnection=connection;remotePC.Player=connection
          labels=array({'XP','Kills'});cells=array({'1,234','1'})
          finalBoard=object('PortalWarsUIMatchStatusViewModel /Fixture.BPC_GS_VMC_PostGame_C_1.Board',{
            GetWorld=function()return world end,ScoreboardStatNames=labels,
            TeamVMs=array({{TeamPlayerVMs=array({{InternalPlayerState=remotePS,InGameStatsVM={ScoreboardStats=cells}}})}})})
          local oldEach=ForEachUObject;function ForEachUObject(fn)oldEach(fn);fn(finalBoard)end
        ''')
        self.activity=self.lua.execute((ROOT/'host_activity.lua').read_text(),name='@C:\\fixture\\Scripts\\host_activity.lua')
        self.xp=self.lua.execute((ROOT/'host_xp.lua').read_text(),name='@C:\\fixture\\Scripts\\host_xp.lua')
    def test_idle_clock_resets_for_motion_aim_firing_and_unknown_samples(self):
        self.assertEqual(next(p for p in self.snapshot()['players']if p['name']=='Alice')['activity']['idleSeconds'],0)
        for t in range(103,134,3):
            self.lua.globals().now=t;self.snapshot()
        self.assertEqual(next(p for p in self.snapshot()['players']if p['name']=='Alice')['activity']['idleSeconds'],33)
        for code in ['x=2','yaw=1','firingInfo.FireCounter=1','firingInfo.bIsFiring=true']:
            self.lua.execute('now=now+3;'+code)
            self.assertEqual(next(p for p in self.snapshot()['players']if p['name']=='Alice')['activity']['idleSeconds'],0)
        self.lua.execute('firingInfo.bIsFiring=false;now=now+20')
        self.assertEqual(next(p for p in self.snapshot()['players']if p['name']=='Alice')['activity']['idleSeconds'],0)
        self.lua.execute('alive=false')
        self.assertNotIn('activity',next(p for p in self.snapshot()['players']if p['name']=='Alice'))
        self.lua.execute('alive=true;now=now+3')
        self.assertEqual(next(p for p in self.snapshot()['players']if p['name']=='Alice')['activity']['idleSeconds'],0)
    def test_normal_hosting_snapshots_do_not_sample_disabled_activity_or_xp(self):
        self.lua.execute("state.CurrentExperienceBlock={TagName='Experience.Name.PostGame'}")
        reads=[]
        def refuse(path):
            if path.endswith(('host_activity.lua','host_xp.lua')):
                reads.append(path)
                raise AssertionError('Disabled optional reader was invoked')
            return self.module(path)
        self.lua.globals().dofile=refuse
        data=fixtures.HostControlTests.snapshot(self)
        self.assertNotIn('finalXp',data)
        self.assertTrue(all('activity' not in p for p in data['players']))
        self.assertEqual(reads,[])
    def test_auto_afk_rechecks_activity_immediately_before_kick(self):
        for t in range(100,134,3):self.lua.globals().now=t;self.snapshot()
        p=next(p for p in self.snapshot()['players']if p['name']=='Alice')
        body=self.body('kick',p['id'],'IpConnection_123',f"SGL-AUTO-AFK:30:{p['activity']['token']}")
        self.lua.execute('x=50')
        self.assertEqual(self.run_action('kick',body=body)['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.rpcKick)
    def test_final_xp_uses_labeled_column_and_exact_current_world(self):
        self.lua.execute("state.CurrentExperienceBlock={TagName='Experience.Name.PostGame'}")
        self.assertEqual(self.snapshot()['finalXp'][0]['xp'],1234)
        self.lua.execute("finalBoard.ScoreboardStatNames=array({'Score','Kills'})")
        self.assertNotIn('finalXp',self.snapshot())
        self.lua.execute("finalBoard.ScoreboardStatNames=labels;finalBoard.GetWorld=function()return object('OtherWorld /Fixture.Other')end")
        self.assertNotIn('finalXp',self.snapshot())
    def test_auto_xp_rechecks_value_and_phase_before_kick(self):
        self.lua.execute("state.CurrentExperienceBlock={TagName='Experience.Name.PostGame'}")
        p=next(p for p in self.snapshot()['players']if p['name']=='Alice')
        self.assertEqual(self.run_action('kick',p['id'],'IpConnection_123','SGL-AUTO-XP:1233')['status'],'rejected')
        self.assertEqual(self.run_action('kick',p['id'],'IpConnection_123','SGL-AUTO-XP:1234',nonce='b'*32)['status'],'requested')
        self.assertEqual(self.lua.globals().calls.rpcKick,1)

if __name__=='__main__':unittest.main()
