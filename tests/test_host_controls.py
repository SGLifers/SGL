"""Synthetic native-action checks. No live process, game files or network access."""
import json
from pathlib import Path
import unittest
from lupa import LuaRuntime

ROOT=Path(__file__).resolve().parents[1]/'mods/SGLStatsPoC/Scripts'


class HostControlTests(unittest.TestCase):
    def setUp(self):
        self.lua=LuaRuntime(unpack_returned_tuples=True)
        self.lua.execute('''
          writes=0;calls={};delayed={};nextAddress=100;input='';badBuild=false
          function object(name,fields)
            fields=fields or {};nextAddress=nextAddress+1;local address=nextAddress
            fields.IsValid=function()return true end;fields.GetFullName=function()return name end;fields.GetAddress=function()return address end
            fields.GetClass=fields.GetClass or function()return {IsValid=function()return true end,GetFullName=function()return 'Class /Fixture.Mock'end}end
            return setmetatable({},{__index=fields,__newindex=function(_,k,v)writes=writes+1;fields[k]=v end})
          end
          function array(values)return {GetArrayNum=function()return #values end,ForEach=function(self,fn)for i,v in ipairs(values)do fn(i-1,{get=function()return v end})end end}end
          function record(name)calls[name]=(calls[name]or 0)+1 end
          function FText(s)return s end
          function FName(s)return s end;EFindName={FNAME_Find=0}
          function ExecuteWithDelay(ms,fn)delayed[#delayed+1]=fn end
          function ExecuteInGameThread(fn)fn()end
          io={open=function(path,mode)return {read=function(self,n)return input:sub(1,n)end,close=function()end}end}
          local cfg=object('Config /Fixture.Config',{JoinPolicy=1,LobbyCode='ABC123',LobbyName='Test lobby'})
          config=cfg
          alpha=object('Team /Fixture.Alpha',{TeamID={TeamID=0},TeamName='Alpha'})
          bravo=object('Team /Fixture.Bravo',{TeamID={TeamID=1},TeamName='Bravo'})
          spectator=object('Team /Fixture.Spec',{TeamID={TeamID=255},TeamName='Spectators',Players=array({})})
          remotePC=object('Controller /Fixture.Remote',{IsLocalPlayerController=function()return false end,UnPossess=function()record('unpossess')end})
          hostPC=object('Controller /Fixture.Host',{IsLocalPlayerController=function()return true end})
          remotePS=object('PlayerState /Fixture.Remote',{TeamID={TeamID=0},bIsABot=false,bIsSpectator=false,
            GetPlayerName=function()return 'Alice'end,GetOwner=function()return remotePC end,
            SetTeam=function(self,t)self.TeamID=t end,OnRep_TeamID=function()record('teamRep')end,ForceNetUpdate=function()end})
          hostPS=object('PlayerState /Fixture.Host',{TeamID={TeamID=1},bIsABot=false,bIsSpectator=false,
            GetPlayerName=function()return 'Host'end,GetOwner=function()return hostPC end})
          botPS=object('PlayerState /Fixture.Bot',{TeamID={TeamID=1},bIsABot=true,bIsSpectator=false,
            GetPlayerName=function()return 'Bot'end,GetOwner=function()return remotePC end})
          local remoteVM=object('PlayerVM /Fixture.Alice',{UserName='Alice'})
          remoteLP=object('LobbyPlayer /Fixture.Remote',{PlayerVM=remoteVM})
          hostLP=object('LobbyPlayer /Fixture.Host',{PlayerVM=object('PlayerVM /Fixture.Host',{UserName='Host'})})
          alpha.Players=array({remoteLP});bravo.Players=array({hostLP})
          lobbyVM=object('Lobby /Fixture.Lobby',{Teams=array({alpha,bravo}),Spectators=spectator,LocalLobbyPlayer=hostLP,LobbyLeader=hostLP,LobbyConfig=cfg,
            KickPlayer=function(self,p)lastKick=p;record('lobbyKick')end,
            RandomizeTeamsAsync=function(self,...)assert(select('#',...)==0,'Native shuffle takes no parameters');record('shuffle')end,
            AddOrMovePlayerToTeamAsync=function(self,p,t)assert(type(t)=='table'and type(t.TeamID)=='number'and t.GetAddress==nil,'Expected GF1047TeamId struct');lastMove=p;lastTeam=t;record('lobbyTeam')end})
          botList={object('Bot /Fixture.Bot1')}
          spawning=object('Spawner /Fixture.Spawner',{SpawnedBotList=array(botList),bEnableAI=true,
            IsA=function(self,path)return path=='/Script/AIFramework1047.AIF1047BotSpawningComponent'end,
            GetOwner=function()return ctx.state end,SpawnOneBot=function()botList[#botList+1]=object('Bot /Fixture.Bot'..(#botList+1));record('spawn')end,
            RebalanceBots=function()record('rebalance')end,
            RemoveOneBot=function()table.remove(botList);record('remove')end,RemoveAllBots=function()for i=#botList,1,-1 do table.remove(botList,i)end;record('clear')end})
          botOptions=object('Options /Fixture.Bots',{bEnabled=true,bAutoRebalance=true,bSpawnCustomAmountOfBots=false,MaxBots=1,IsA=function(self,path)return path:find('BotSpawning',1,true)~=nil end})
          modeOptions=object('Options /Fixture.Mode',{bAllowTiebreaker=true,bAllowIntermission=true,IsA=function(self,path)return path:find('GameOptions_GameMode',1,true)~=nil end})
          esm=object('StateMachine /Fixture.ESM',{BroadcastExperienceOutcome=function()record('outcome')end,TransitionToNextExperience=function()record('next');if failEsm then error('uncertain native transition')end end})
          flow=object('Flow /Fixture.Flow',{RunNextPhase=function()record('flow')end})
          mode=object('GameMode /Fixture.Mode',{RestartGame=function()record('restart')end,RestartPlayer=function()record('respawn')end,
            GameSession=object('Session /Fixture.Session',{KickPlayer=function(self,pc,reason)lastKick=pc;record('kick')end}),ExperienceStateMachine=esm,GameFlowComponent=flow,BaseModeOptions=modeOptions})
          state=object('GameState /Fixture.Match',{PlayerArray=array({remotePS,hostPS,botPS}),CurrentExperienceBlock={TagName='Experience.Name.Primary'},OptionContainer=object('Options /Fixture.Container',{Options=array({modeOptions,botOptions})})})
          state.GetTransform=function()return {nativeTransform=true}end
          state.AddComponentByClass=function(self,cls,manual,transform,deferred)
            assert(cls==botClass and manual==true and transform.nativeTransform and deferred==false)
            record('createBotController');if failCreate then error('uncertain creation')end
            botCreated=true;return spawning
          end
          botClass=object('BlueprintGeneratedClass /Game/GameModes/Components/BP_BotSpawner.BP_BotSpawner_C')
          botTemplate=object('BP_BotSpawner_C /Game/GameModes/Components/BP_BotSpawner.Default__BP_BotSpawner_C',{
            IsA=function(self,path)return path=='/Script/AIFramework1047.AIF1047BotSpawningComponent'end,
            SpawnOneBot=function()end,RemoveOneBot=function()end,RemoveAllBots=function()end,RebalanceBots=function()end})
          instance=object('PortalWarsGameInstance /Fixture.Instance')
          ctx={instance=instance,player=object('LocalPlayer /Fixture.Player',{PlayerController=hostPC}),subsystem=object('Subsystem /Fixture.Subsystem',{GameLobbyVM=lobbyVM}),state=state,mode=mode,lobby={host=true,code='ABC123',name='Test lobby'}}
          setupVisible=false
          setup=object('WBP_S_CustomLobbySetup_C /Fixture.Instance.Setup',{IsA=function(self,path)return path:find('CustomGameLobbySetupScene',1,true)~=nil end,
            IsVisible=function()return setupVisible end,GetDataContext=function()return object('SetupVM /Fixture.SetupVM',{GameLobbyConfig=cfg})end,
            ApplyLobbyConfig=function()record('applyPolicy')end,CloseScene=function()setupVisible=false;record('closeSetup')end})
          play=object('WBP_LobbyPlayButton_C /Fixture.Instance.Play',{bIsLeader=true,IsVisible=function()return true end,
            IsA=function(self,path)return path:find('LobbyPlayButtonWidget',1,true)~=nil end,
            RequestStartGame=function()record('start')end,OpenLobbySetupScene=function()setupVisible=true;record('openSetup')end})
          function ForEachUObject(fn)fn(play);fn(setup)end
          function StaticFindObject(path)
            if path:find('Default__AIF1047BotSpawningComponent',1,true)then
              return object('Default__Spawner',{FindBotSpawningComponent=function()if not missingSpawner or botCreated then return spawning end end})
            end
            if path=='/Game/GameModes/Components/BP_BotSpawner.BP_BotSpawner_C'then return not missingFactory and botClass or nil end
            if path=='/Game/GameModes/Components/BP_BotSpawner.Default__BP_BotSpawner_C'then return botTemplate end
            if path=='/Script/Engine.Actor:AddComponentByClass'or path=='/Script/Engine.Actor:GetTransform'then return object('Function '..path)end
            error('Unexpected static lookup')
          end
          function lobbyContext()ctx.state=object('MainMenuGameState /Fixture.Menu');ctx.mode=nil end
        ''')
        self.encoder=self.lua.execute((ROOT/'json_encode.lua').read_text(encoding='utf-8'))
        self.state=self.lua.execute((ROOT/'host_state.lua').read_text(encoding='utf-8'),name='@C:\\fixture\\Scripts\\host_state.lua')
        self.lua.globals().dofile=self.module
        self.actions=self.lua.execute((ROOT/'host_controls.lua').read_text(encoding='utf-8'),name='@C:\\fixture\\Scripts\\host_controls.lua')
        self.config=self.lua.table_from({'output':'C:\\fixture'})
        self.lua.execute('writes=0')

    def module(self,path):
        if path.endswith('host_state.lua'):return self.state
        if path.endswith('host_layout.lua'):return self.lua.eval("{read=function()return {names={},isFreeForAll=false}end}")
        if path.endswith('json_encode.lua'):return self.encoder
        if path.endswith('host_bot_balance.lua'):return self.lua.eval("{run=function()return true,''end}")
        if path.endswith('hosting.lua'):return self.lua.eval('function(native)return {},ctx end')
        if path.endswith('installed-build.lua'):
            return self.lua.table_from({'gameExecutableSha256':'wrong' if self.lua.globals().badBuild else '619e4753e2f68c721764a19afe61b01daee723beaa946ef94ec6bb4e0c7c5747'})
        raise AssertionError(path)

    def snapshot(self):return json.loads(self.encoder.encode(self.state.read(self.lua.globals().ctx)))
    def body(self,action,target='-',value='-',reason='-',nonce='a'*32,expiry=None):
        s=self.snapshot()
        return '\n'.join(['SGL-HOST-CONTROL-1',nonce,str(expiry or self.lua.eval('os.time()')+10),action,s['instance'],s['code']or '-',s['state']or '-',target,value,reason])+'\n'
    def run_action(self,action,target='-',value='-',reason='-',nonce='a'*32,body=None):
        self.lua.globals().input=body if body is not None else self.body(action,target,value,reason,nonce)
        return json.loads(self.encoder.encode(self.actions.run(nonce,self.config)))

    def test_round_spawner_lookup_skips_inactive_owned_component(self):
        self.lua.execute("""
          spawning.IsActive=function()return false end
          replacement=object('Spawner /Fixture.Round2',{IsA=function()return true end,IsActive=function()return true end,GetOwner=function()return state end})
          state.GetComponentsByClass=function()return {replacement}end
          local old=StaticFindObject;StaticFindObject=function(path)
            if path=='/Script/AIFramework1047.AIF1047BotSpawningComponent'then return object('Class '..path)end
            return old(path)
          end
          ForEachUObject=function()error('Round bot lookup must stay bounded to the GameState')end
        """)
        before=self.lua.globals().writes
        found=self.state.bot(self.lua.globals().ctx)
        self.assertEqual(found.GetAddress(found),self.lua.globals().replacement.GetAddress(self.lua.globals().replacement))
        self.assertEqual(self.lua.globals().writes,before)

    def test_reactivating_owned_spawner_recounts_native_spawns(self):
        self.lua.execute("""
          enabled=false;spawning.IsActive=function()return enabled end
          spawning.Activate=function(self,reset)
            assert(reset==true);enabled=true;record('activateBots')
            botList[#botList+1]=object('Bot /Fixture.NativeRoundBot')
          end
        """)
        reply=self.run_action('bots',value='2')
        self.assertEqual(reply['status'],'verified')
        self.assertEqual(self.lua.globals().calls.activateBots,1)
        self.assertIsNone(self.lua.globals().calls.spawn)

    def test_snapshot_is_read_only_and_tracks_actual_teams_and_host(self):
        s=self.snapshot()
        self.assertEqual(s['phase'],'match');self.assertEqual(s['botCount'],1)
        self.assertEqual([t['id']for t in s['teams']],[0,1,255])
        self.assertTrue(next(p for p in s['players']if p['name']=='Host')['isHost'])
        self.assertEqual(self.lua.globals().writes,0)

    def test_widget_lookup_never_reuses_wrappers_even_when_world_name_repeats(self):
        self.lua.execute("""
          lobbyContext();ctx.world=object('World /Fixture.NewMenu')
          SGLHostWidgetCache={instance=instance:GetFullName(),world=ctx.world:GetFullName(),play={IsValid=function()error('Old wrapper inspected')end}}
        """)
        self.assertIn('start',self.snapshot()['actions'])
        self.assertIsNone(self.lua.globals().SGLHostWidgetCache)

    def test_native_call_retains_explicit_null_object_parameter(self):
        self.lua.execute("obj=object('FunctionOwner /Fixture.Call',{Native=function(self,first,...)assert(select('#',...)==1 and (...)==nil);return first end})")
        ok,value=self.state.call(self.lua.globals().obj,'Native','value',None)
        self.assertTrue(ok);self.assertEqual(value,'value')

    def test_kick_uses_exact_remote_target_and_never_host_or_bot(self):
        r=self.run_action('kick','PlayerState /Fixture.Remote')
        self.assertEqual(r['status'],'requested');self.assertEqual(self.lua.globals().calls.kick,1)
        for target in ['PlayerState /Fixture.Host','PlayerState /Fixture.Bot','Alice']:
            r=self.run_action('kick',target,nonce=('b' if target.endswith('Host')else 'c' if target.endswith('Bot')else 'd')*32)
            self.assertEqual(r['status'],'rejected')
        self.assertEqual(self.lua.globals().calls.kick,1)

    def test_controller_kick_is_preferred_and_works_without_game_session(self):
        self.lua.execute("remotePC.ServerKickForInactivity=function(self)lastKick=self;record('controllerKick')end;mode.GameSession=nil")
        self.assertIn('kick',self.snapshot()['actions'])
        r=self.run_action('kick','PlayerState /Fixture.Remote')
        self.assertEqual(r['status'],'requested')
        self.assertEqual(self.lua.globals().calls.controllerKick,1)
        self.assertIsNone(self.lua.globals().calls.kick)
        self.assertTrue(self.lua.eval('lastKick==remotePC'))

    def test_connection_identity_requires_bidirectional_native_ownership(self):
        self.lua.execute("remotePC.PlayerState=remotePS;connection=object('IpConnection /Engine/Transient.IpConnection_123',{PlayerController=remotePC});remotePC.NetConnection=connection;remotePC.Player=connection")
        def remote():return next(p for p in self.snapshot()['players'] if p['name']=='Alice')
        self.assertEqual(remote()['connectionId'],'IpConnection_123')
        self.assertNotIn('connectionId',next(p for p in self.snapshot()['players'] if p['name']=='Bot'))
        self.lua.execute('connection.PlayerController=hostPC')
        self.assertNotIn('connectionId',remote())
        self.lua.execute('connection.PlayerController=remotePC;remotePC.PlayerState=hostPS')
        self.assertNotIn('connectionId',remote())
        self.lua.execute('remotePC.PlayerState=remotePS;remotePC.Player=hostPC')
        self.assertNotIn('connectionId',remote())

    def test_kick_revalidates_connection_before_native_call(self):
        self.lua.execute("remotePC.PlayerState=remotePS;connection=object('IpConnection /Engine/Transient.IpConnection_123',{PlayerController=remotePC});remotePC.NetConnection=connection;remotePC.Player=connection;remotePC.ServerKickForInactivity=function()record('controllerKick')end")
        self.assertEqual(self.run_action('kick','PlayerState /Fixture.Remote',value='IpConnection_999')['status'],'rejected')
        self.assertEqual(self.run_action('kick','PlayerState /Fixture.Remote',nonce='b'*32)['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.controllerKick)
        self.assertEqual(self.run_action('kick','PlayerState /Fixture.Remote',value='IpConnection_123',nonce='c'*32)['status'],'requested')
        self.assertEqual(self.lua.globals().calls.controllerKick,1)

    def test_controller_kick_failure_does_not_try_a_second_native_action(self):
        for body in ["return false", "error('uncertain native call')"]:
            with self.subTest(body=body):
                self.setUp()
                self.lua.execute("remotePC.ServerKickForInactivity=function()record('controllerKick');"+body+" end")
                r=self.run_action('kick','PlayerState /Fixture.Remote')
                self.assertEqual(r['status'],'rejected')
                self.assertEqual(self.lua.globals().calls.controllerKick,1)
                self.assertIsNone(self.lua.globals().calls.kick)
                self.assertIsNone(self.lua.globals().calls.respawn)

    def test_explicit_native_false_is_not_reported_as_accepted(self):
        self.lua.execute("mode.GameSession.KickPlayer=function()record('kick');return false end")
        self.assertEqual(self.run_action('kick','PlayerState /Fixture.Remote')['status'],'rejected')
        self.lua.execute("lobbyContext();lobbyVM.KickPlayer=function()record('lobbyKick');return false end")
        self.assertEqual(self.run_action('kick','LobbyPlayer /Fixture.Remote',nonce='b'*32)['status'],'rejected')

    def test_controller_kick_replay_and_host_bot_guards(self):
        self.lua.execute("remotePC.ServerKickForInactivity=function()record('controllerKick')end")
        body=self.body('kick','PlayerState /Fixture.Remote')
        self.assertEqual(self.run_action('kick',body=body)['status'],'requested')
        self.assertEqual(self.run_action('kick',body=body)['status'],'requested')
        for target,nonce in [('Host','b'*32),('Bot','c'*32)]:
            self.assertEqual(self.run_action('kick','PlayerState /Fixture.'+target,nonce=nonce)['status'],'rejected')
        self.assertEqual(self.lua.globals().calls.controllerKick,1)
        self.assertIsNone(self.lua.globals().calls.kick)

    def test_missing_both_kick_methods_removes_capability(self):
        self.lua.execute("mode.GameSession=nil")
        self.assertNotIn('kick',self.snapshot()['actions'])
        self.assertEqual(self.run_action('kick','PlayerState /Fixture.Remote')['status'],'rejected')

    def test_replay_does_not_invoke_action_again_and_changed_payload_is_rejected(self):
        body=self.body('kick','PlayerState /Fixture.Remote')
        self.assertEqual(self.run_action('kick',body=body)['status'],'requested')
        self.assertEqual(self.run_action('kick',body=body)['status'],'requested')
        changed=body.replace('PlayerState /Fixture.Remote','PlayerState /Fixture.Host')
        self.assertEqual(self.run_action('kick',body=changed)['status'],'rejected')
        self.assertEqual(self.lua.globals().calls.kick,1)

    def test_stale_context_expiry_arbitrary_commands_and_build_are_rejected(self):
        for body in [self.body('kick','PlayerState /Fixture.Remote').replace('ABC123','OLD123'),
                     self.body('restart',expiry=self.lua.eval('os.time()')-5),self.body('console',value='quit'),self.body('bots',value='65')]:
            self.assertEqual(self.run_action('unused',body=body)['status'],'rejected')
        self.lua.globals().badBuild=True
        self.assertEqual(self.run_action('restart')['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.restart)

    def test_bot_targets_are_bounded_and_disable_removes_actual_bots(self):
        r=self.run_action('bots',value='3');self.assertEqual(r['status'],'verified');self.assertEqual(self.snapshot()['botCount'],3)
        r=self.run_action('bots',value='0',nonce='b'*32);self.assertEqual(r['status'],'verified');self.assertEqual(self.snapshot()['botCount'],0)
        self.assertEqual(self.lua.globals().calls.spawn,2);self.assertEqual(self.lua.globals().calls.clear,1)

    def test_missing_bot_action_does_not_partially_reconfigure_options(self):
        self.lua.execute('spawning.SpawnOneBot=nil;writes=0')
        self.assertEqual(self.run_action('bots',value='3')['status'],'rejected')
        self.assertEqual(self.lua.globals().writes,0)

    def test_total_population_fills_only_remaining_places(self):
        # Two active humans plus an existing bot: total eight needs six bots.
        self.lua.execute('botOptions.bAutoRebalance=false;writes=0')
        self.assertEqual(self.snapshot()['botFillProtocol'],1)
        body=self.body('bots',value='8',reason='fill:balance:on')
        self.assertEqual(self.run_action('bots',body=body)['status'],'verified')
        self.assertEqual(self.snapshot()['botCount'],6)
        self.assertEqual(self.lua.globals().botOptions.MaxBots,6)
        self.assertEqual(self.lua.globals().calls.spawn,5)
        self.run_action('bots',body=body)
        self.assertEqual(self.lua.globals().calls.spawn,5)
        self.assertEqual(self.lua.globals().calls.rebalance,1)

    def test_lobby_toggle_reads_current_size_and_balances_only_active_players(self):
        self.lua.execute('config.MaxPlayerCount=12;botOptions.bAutoRebalance=false')
        self.assertEqual(self.snapshot()['lobbyCapacity'],12)
        self.assertEqual(self.snapshot()['botLobbyProtocol'],1)
        body=self.body('bots',value='1',reason='fill:lobby')
        self.lua.execute('config.MaxPlayerCount=6;remotePS.bIsSpectator=true')
        self.assertEqual(self.run_action('bots',body=body)['status'],'verified')
        self.assertEqual(self.snapshot()['botCount'],5)
        self.assertTrue(self.lua.globals().botOptions.bAutoRebalance)
        self.assertEqual(self.lua.globals().calls.rebalance,1)
        self.lua.execute('remotePS.bIsSpectator=false')
        self.assertEqual(self.run_action('bots',value='1',reason='fill:lobby',nonce='b'*32)['status'],'verified')
        self.assertEqual(self.snapshot()['botCount'],4)
        self.lua.execute('config.MaxPlayerCount=2')
        self.assertEqual(self.run_action('bots',value='1',reason='fill:lobby',nonce='c'*32)['status'],'verified')
        self.assertEqual(self.snapshot()['botCount'],0)

    def test_lobby_toggle_never_guesses_a_size_and_can_always_disable(self):
        for nonce,size in zip('abcde',['nil','0','65','2.5','false']):
            self.lua.execute('config.MaxPlayerCount='+size)
            self.assertNotIn('lobbyCapacity',self.snapshot())
            self.assertEqual(self.run_action('bots',value='1',reason='fill:lobby',nonce=nonce*32)['status'],'rejected')
            self.assertEqual(self.snapshot()['botCount'],1)
        self.assertEqual(self.run_action('bots',value='0',reason='fill:lobby',nonce='f'*32)['status'],'verified')
        self.assertEqual(self.snapshot()['botCount'],0)

    def test_total_population_rechecks_humans_at_dispatch_and_ignores_spectators(self):
        body=self.body('bots',value='4',reason='fill:balance:off')
        self.lua.execute('remotePS.bIsSpectator=true')
        self.assertEqual(self.run_action('bots',body=body)['status'],'verified')
        self.assertEqual(self.snapshot()['botCount'],3)
        self.lua.execute('remotePS.bIsSpectator=false')
        self.assertEqual(self.run_action('bots',value='4',reason='fill:balance:off',nonce='b'*32)['status'],'verified')
        self.assertEqual(self.snapshot()['botCount'],2)
        self.lua.execute('state.PlayerArray=array({hostPS,botPS})')
        self.assertEqual(self.run_action('bots',value='4',reason='fill:balance:off',nonce='c'*32)['status'],'verified')
        self.assertEqual(self.snapshot()['botCount'],3)
        self.assertIsNone(self.lua.globals().calls.kick)

    def test_humans_over_target_only_removes_bots_and_zero_disables(self):
        self.assertEqual(self.run_action('bots',value='1',reason='fill:balance:on')['status'],'verified')
        self.assertEqual(self.snapshot()['botCount'],0)
        self.assertIsNone(self.lua.globals().calls.kick)
        self.assertEqual(self.run_action('bots',value='0',reason='fill:balance:on',nonce='b'*32)['status'],'verified')
        self.assertFalse(self.lua.globals().botOptions.bEnabled)

    def test_full_human_roster_without_spawner_does_not_create_one(self):
        self.initially_disabled_bots()
        self.assertEqual(self.run_action('bots',value='2',reason='fill:balance:on')['status'],'verified')
        self.assertIsNone(self.lua.globals().calls.createBotController)
        self.assertEqual(self.run_action('bots',value='3',reason='fill:balance:on',nonce='b'*32)['status'],'verified')
        self.assertEqual(self.snapshot()['botCount'],1)
        self.assertEqual(self.lua.globals().calls.createBotController,1)

    def test_fill_refuses_missing_host_roster_and_postgame_without_writes(self):
        self.lua.execute('state.PlayerArray=array({remotePS,botPS});writes=0')
        self.assertEqual(self.run_action('bots',value='8',reason='fill:balance:on')['status'],'rejected')
        self.assertEqual(self.lua.globals().writes,0)
        self.lua.execute("state.PlayerArray=array({hostPS,remotePS,botPS});state.CurrentExperienceBlock={TagName='Experience.Name.PostGame'};writes=0")
        self.assertEqual(self.run_action('bots',value='8',reason='fill:balance:on',nonce='b'*32)['status'],'rejected')
        self.assertEqual(self.lua.globals().writes,0)

    def test_auto_balance_uses_native_option_and_one_native_rebalance(self):
        self.lua.execute('botOptions.bAutoRebalance=false;writes=0')
        before=self.snapshot();self.assertFalse(before['botAutoRebalance']);self.assertEqual(before['botSettingsProtocol'],1)
        self.assertEqual(self.lua.globals().writes,0)
        body=self.body('bots',value='3',reason='balance:on')
        self.assertEqual(self.run_action('bots',body=body)['status'],'verified')
        self.assertTrue(self.snapshot()['botAutoRebalance'])
        self.assertEqual(self.lua.globals().calls.rebalance,1)
        self.run_action('bots',body=body)
        self.assertEqual(self.lua.globals().calls.rebalance,1)
        self.assertEqual(self.run_action('bots',value='3',reason='balance:off',nonce='b'*32)['status'],'verified')
        self.assertFalse(self.snapshot()['botAutoRebalance'])
        self.assertEqual(self.lua.globals().calls.rebalance,1)

    def test_missing_native_balance_support_rejects_before_options_change(self):
        self.lua.execute('spawning.RebalanceBots=nil;writes=0')
        self.assertNotIn('botSettingsProtocol',self.snapshot())
        self.assertEqual(self.run_action('bots',value='3',reason='balance:on')['status'],'rejected')
        self.assertEqual(self.lua.globals().writes,0)

    def test_invalid_balance_text_is_not_a_command(self):
        self.assertEqual(self.run_action('bots',value='3',reason='balance:maybe')['status'],'rejected')
        self.assertEqual(self.lua.globals().writes,0)

    def test_disabling_before_bot_controller_exists_updates_native_options_without_creation(self):
        self.initially_disabled_bots()
        self.lua.execute('botOptions.bEnabled=true;writes=0')
        self.assertEqual(self.run_action('bots',value='0',reason='balance:off')['status'],'verified')
        self.assertFalse(self.lua.globals().botOptions.bEnabled)
        self.assertFalse(self.lua.globals().botOptions.bAutoRebalance)
        self.assertEqual(self.lua.globals().botOptions.MaxBots,0)
        self.assertIsNone(self.lua.globals().calls.createBotController)

    def initially_disabled_bots(self):
        self.lua.execute('missingSpawner=true;botOptions.bEnabled=false;state.PlayerArray=array({remotePS,hostPS});for i=#botList,1,-1 do table.remove(botList,i)end;writes=0')

    def test_disabled_bots_offer_initialization_without_creating_on_read(self):
        self.initially_disabled_bots()
        for _ in range(3):
            s=self.snapshot();self.assertIn('bots',s['actions']);self.assertTrue(s['botCanInitialize']);self.assertEqual(s['botCount'],0)
        self.assertIsNone(self.lua.globals().calls.createBotController)
        self.assertEqual(self.lua.globals().writes,0)

    def test_enable_initially_disabled_bots_creates_only_one_native_component(self):
        self.initially_disabled_bots()
        r=self.run_action('bots',value='3');self.assertEqual(r['status'],'verified')
        self.assertEqual(self.lua.globals().calls.createBotController,1)
        self.assertEqual(self.snapshot()['botCount'],3)
        self.assertEqual(self.run_action('bots',value='0',nonce='b'*32)['status'],'verified')
        self.assertEqual(self.run_action('bots',value='2',nonce='c'*32)['status'],'verified')
        self.assertEqual(self.lua.globals().calls.createBotController,1)

    def test_disable_with_no_spawner_does_not_create_one(self):
        self.initially_disabled_bots()
        self.assertEqual(self.run_action('bots',value='0')['status'],'verified')
        self.assertIsNone(self.lua.globals().calls.createBotController)
        self.assertEqual(self.lua.globals().writes,0)

    def test_missing_factory_or_native_transform_withholds_creation(self):
        self.initially_disabled_bots();self.lua.execute('missingFactory=true')
        self.assertNotIn('bots',self.snapshot()['actions'])
        self.assertEqual(self.run_action('bots',value='3')['status'],'rejected')
        self.lua.execute('missingFactory=false;state.GetTransform=function()error("No transform")end;writes=0')
        self.assertEqual(self.run_action('bots',value='3',nonce='b'*32)['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.createBotController);self.assertEqual(self.lua.globals().writes,0)

    def test_uncertain_component_creation_is_not_retried_on_replay(self):
        self.initially_disabled_bots();self.lua.execute('failCreate=true')
        body=self.body('bots',value='3')
        self.assertEqual(self.run_action('bots',body=body)['status'],'rejected')
        self.assertEqual(self.run_action('bots',body=body)['status'],'rejected')
        self.assertEqual(self.lua.globals().calls.createBotController,1)

    def test_unowned_bot_component_and_existing_unmanaged_bots_cannot_create_another(self):
        self.lua.execute("spawning.GetOwner=function()return object('GameState /Fixture.Old')end")
        self.assertNotIn('bots',self.snapshot()['actions'])
        self.assertEqual(self.run_action('bots',value='3')['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.createBotController)

    def test_end_never_calls_two_transition_paths_even_if_first_throws(self):
        self.lua.globals().failEsm=True
        self.assertEqual(self.run_action('end')['status'],'rejected')
        self.assertEqual(self.lua.globals().calls.next,1);self.assertIsNone(self.lua.globals().calls.flow)

    def test_match_team_change_uses_actual_team_id_and_replicates(self):
        r=self.run_action('team','PlayerState /Fixture.Remote','1')
        self.assertEqual(r['status'],'requested');self.assertEqual(self.lua.globals().remotePS.TeamID.TeamID,1)
        self.assertEqual(self.lua.globals().calls.teamRep,1);self.assertEqual(self.lua.globals().calls.respawn,1)

    def test_start_and_lobby_team_actions_require_current_leader_context(self):
        self.lua.execute('lobbyContext()')
        self.assertEqual(self.run_action('start')['status'],'requested');self.assertEqual(self.lua.globals().calls.start,1)
        self.assertEqual(self.run_action('team','LobbyPlayer /Fixture.Remote','255',nonce='b'*32)['status'],'requested')
        self.assertEqual(self.lua.globals().calls.lobbyTeam,1)
        self.lua.execute('ctx.lobby=nil')
        self.assertEqual(self.run_action('start',body=self.lua.globals().input,nonce='c'*32)['status'],'rejected')

    def test_ffa_lobby_includes_its_native_team_as_a_return_destination(self):
        self.lua.execute("lobbyContext();lobbyVM.Teams=array({});lobbyVM.FFATeam=object('Team /Fixture.FFA',{TeamID={TeamID=7},Players=array({remoteLP,hostLP})})")
        s=self.snapshot()
        self.assertEqual(next(t for t in s['teams']if t['id']==7)['name'],'Game')
        self.assertEqual(len(s['players']),2)
        self.assertEqual(self.run_action('team','LobbyPlayer /Fixture.Remote','7')['status'],'requested')

    def test_lobby_uses_native_mode_flag_to_ignore_inactive_ffa_mirror(self):
        self.lua.execute("""
          lobbyContext();lobbyVM.FFATeam=object('Team /Fixture.FFA',{TeamID={TeamID=255},Players=array({remoteLP,hostLP})})
          config.GameConfig=object('GameConfig /Fixture.Game',{GameModeInfo=object('ModeInfo /Fixture.ModeInfo',{GameOptions=object('ModeOptions /Fixture.ModeOptions',{bIsFreeForAll=false})})})
        """)
        snapshot=self.snapshot();self.assertEqual(len(snapshot['players']),2)
        self.assertEqual({p['name']:p['teamId'] for p in snapshot['players']},{'Alice':0,'Host':1})
        self.lua.execute('config.GameConfig.GameModeInfo.GameOptions.bIsFreeForAll=true')
        snapshot=self.snapshot();self.assertEqual(len(snapshot['players']),2)
        self.assertEqual({p['teamId'] for p in snapshot['players']},{255})

    def team_shuffle_lobby(self):
        self.lua.execute("lobbyContext();config.GameConfig=object('GameConfig /Fixture.Game',{GameModeInfo=object('ModeInfo /Fixture.ModeInfo',{GameOptions=object('ModeOptions /Fixture.ModeOptions',{bIsFreeForAll=false})})})")

    def test_join_balance_lobby_rechecks_teams_and_player(self):
        self.team_shuffle_lobby()
        self.assertEqual(self.snapshot()['joinBalanceProtocol'],1)
        def move(n):
            return self.run_action('team','LobbyPlayer /Fixture.Remote','1','SGL-JOIN:0:lobby:H',nonce=n*32)['status']
        self.assertEqual(move('a'),'rejected')  # already balanced
        self.lua.execute("alpha.Players=array({remoteLP,hostLP});bravo.Players=array({})")
        self.assertEqual(move('b'),'requested')
        self.assertTrue(self.lua.eval("lastMove==remoteLP and lastTeam.TeamID==1"))
        self.assertEqual(self.run_action('team','LobbyPlayer /Fixture.Host','1','SGL-JOIN:0:lobby:H',nonce='c'*32)['status'],'rejected')
        self.lua.execute("alpha.Players=array({hostLP});spectator.Players=array({remoteLP})")
        self.assertEqual(move('d'),'rejected')
        self.assertEqual(self.lua.globals().calls.lobbyTeam,1)

    def test_join_balance_match_rechecks_connection_and_live_counts(self):
        self.lua.execute("hostPS.TeamID.TeamID=0;remotePC.PlayerState=remotePS;connection=object('IpConnection /Engine/Transient.IpConnection_123',{PlayerController=remotePC});remotePC.NetConnection=connection;remotePC.Player=connection")
        def move(n,guard):
            return self.run_action('team','PlayerState /Fixture.Remote','1',guard,nonce=n*32)['status']
        self.assertEqual(move('a','SGL-JOIN:0:IpConnection_123:A'),'rejected')  # fixed bot on Bravo
        self.assertEqual(move('b','SGL-JOIN:0:IpConnection_999:H'),'rejected')
        self.assertEqual(move('c','SGL-JOIN:1:IpConnection_123:H'),'rejected')
        self.assertEqual(move('d','SGL-JOIN:0:IpConnection_123:H'),'requested')
        self.assertEqual(self.lua.globals().calls.teamRep,1)

    def test_team_shuffle_capability_and_one_move_without_replay(self):
        self.team_shuffle_lobby()
        self.assertEqual(self.snapshot()['teamShuffleProtocol'],2)
        body=self.body('team','LobbyPlayer /Fixture.Remote','1','SGL-SHUFFLE')
        self.assertEqual(self.run_action('team',body=body)['status'],'requested')
        self.assertEqual(self.run_action('team',body=body)['status'],'requested')
        self.assertEqual(self.lua.globals().calls.lobbyTeam,1)
        self.assertEqual(self.lua.globals().lastTeam.TeamID,1)

    def test_native_team_shuffle_uses_one_parameterless_call_and_no_moves(self):
        self.team_shuffle_lobby()
        body=self.body('shuffle')
        self.assertEqual(self.run_action('shuffle',body=body)['status'],'requested')
        self.assertEqual(self.run_action('shuffle',body=body)['status'],'requested')
        self.assertEqual(self.lua.globals().calls.shuffle,1)
        self.assertIsNone(self.lua.globals().calls.lobbyTeam)

    def test_native_team_shuffle_rejects_ffa_active_match_and_payloads(self):
        self.assertEqual(self.run_action('shuffle')['status'],'rejected')
        self.team_shuffle_lobby()
        self.assertEqual(self.run_action('shuffle',value='1',nonce='b'*32)['status'],'rejected')
        self.lua.execute('config.GameConfig.GameModeInfo.GameOptions.bIsFreeForAll=true')
        self.assertEqual(self.run_action('shuffle',nonce='c'*32)['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.shuffle)

    def test_team_shuffle_never_returns_a_new_spectator_to_play(self):
        self.team_shuffle_lobby()
        body=self.body('team','LobbyPlayer /Fixture.Remote','1','SGL-SHUFFLE')
        self.lua.execute('alpha.Players=array({});spectator.Players=array({remoteLP})')
        self.assertEqual(self.run_action('team',body=body)['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.lobbyTeam)

    def test_team_shuffle_rejects_ffa_or_active_game(self):
        self.assertEqual(self.run_action('team','PlayerState /Fixture.Remote','1','SGL-SHUFFLE')['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.teamRep)
        self.team_shuffle_lobby()
        self.lua.execute('config.GameConfig.GameModeInfo.GameOptions.bIsFreeForAll=true')
        self.assertEqual(self.run_action('team','LobbyPlayer /Fixture.Remote','1','SGL-SHUFFLE',nonce='b'*32)['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.lobbyTeam)

    def test_unknown_mode_with_conflicting_membership_is_still_rejected(self):
        self.lua.execute("lobbyContext();lobbyVM.FFATeam=object('Team /Fixture.FFA',{TeamID={TeamID=255},Players=array({remoteLP,hostLP})})")
        with self.assertRaises(Exception):self.snapshot()

    def test_visibility_commits_only_in_same_lobby_and_never_during_match(self):
        self.assertEqual(self.run_action('visibility',value='2')['status'],'rejected')
        self.lua.execute('lobbyContext()')
        self.assertEqual(self.run_action('visibility',value='2',nonce='b'*32)['status'],'requested')
        self.lua.execute('for _,fn in ipairs(delayed)do fn()end')
        self.assertEqual(self.lua.globals().config.JoinPolicy,2);self.assertEqual(self.lua.globals().calls.applyPolicy,1)

    def test_delayed_visibility_never_retargets_a_changed_lobby(self):
        self.lua.execute('lobbyContext()')
        self.assertEqual(self.run_action('visibility',value='2')['status'],'requested')
        self.lua.execute("ctx.lobby.code='NEW123';for _,fn in ipairs(delayed)do fn()end")
        self.assertEqual(self.lua.globals().config.JoinPolicy,1)
        self.assertIsNone(self.lua.globals().calls.applyPolicy)
        self.assertIn('context changed',self.snapshot()['message'])


if __name__=='__main__':unittest.main()
