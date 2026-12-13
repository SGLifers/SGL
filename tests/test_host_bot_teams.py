import unittest
import test_host_roster as roster

ROOT=roster.ROOT

class BotTeamBalanceTests(unittest.TestCase):
    snapshot=roster.HostRosterNativeTests.snapshot
    body=roster.HostRosterNativeTests.body
    run_action=roster.HostRosterNativeTests.run_action
    refresh=roster.HostRosterNativeTests.refresh
    def module(self,path):
        if path.endswith('host_bot_balance.lua'):return self.balance
        return roster.HostRosterNativeTests.module(self,path)
    def setUp(self):
        self.balance=None
        roster.HostRosterNativeTests.setUp(self)
        self.balance=self.lua.execute((ROOT/'host_bot_balance.lua').read_text(),name='@C:\\fixture\\Scripts\\host_bot_balance.lua')
        self.lua.execute('''
          players={remotePS,hostPS};botList={};serial=0
          state.PlayerArray=array(players);spawning.SpawnedBotList=array(botList)
          board.TeamVMs=array({{TeamID={TeamID=0},TeamData={Name='Alpha'}},{TeamID={TeamID=1},TeamData={Name='Bravo'}}})
          function addBot(team)
            serial=serial+1;local pc,ps
            pc=object('Controller /Fixture.Bot'..serial,{IsLocalPlayerController=function()return false end,UnPossess=function()record('botUnpossess')end})
            ps=object('PlayerState /Fixture.Bot'..serial,{bIsABot=true,bIsSpectator=false,TeamID={TeamID=team},
              GetPlayerName=function()return 'Bot '..serial end,GetOwner=function()return pc end,
              SetTeam=function(self,t)self.TeamID=t;record('botTeam')end,OnRep_TeamID=function()end,ForceNetUpdate=function()end})
            pc.PlayerState=ps;players[#players+1]=ps;botList[#botList+1]=pc;return ps,pc
          end
          for i=1,6 do addBot(i<=4 and 0 or 1)end
          spawning.SpawnOneBot=function()addBot(0);record('spawn')end
          spawning.RemoveOneBot=function()
            -- The game's count-only removal can select a bot on the smaller
            -- team. SGL must check sizes after removal rather than assume it.
            local index=#botList;for i,pc in ipairs(botList)do if pc.PlayerState.TeamID.TeamID==1 then index=i;break end end
            local pc=table.remove(botList,index)
            for i,ps in ipairs(players)do if ps==pc.PlayerState then table.remove(players,i);break end end
            record('remove')
          end
          spawning.RebalanceBots=function()record('rebalance')end
        ''')
        self.refresh()
    def counts(self):
        result={t['id']:0 for t in self.snapshot()['teams']if not t['isSpectator']}
        for p in self.snapshot()['players']:
            if not p['isSpectator']:result[p['teamId']]=result.get(p['teamId'],0)+1
        return result
    def test_corrects_five_vs_three_with_no_human_moves_or_dead_bot_respawn(self):
        self.assertEqual(self.counts(),{0:5,1:3})
        reply=self.run_action('bots',value='8',reason='fill:balance:on')
        self.assertEqual(reply['status'],'verified')
        self.assertEqual(self.counts(),{0:4,1:4})
        self.assertEqual(self.lua.globals().remotePS.TeamID.TeamID,0)
        self.assertEqual(self.lua.globals().hostPS.TeamID.TeamID,1)
        self.assertEqual(self.lua.globals().calls.botTeam,1)
        self.assertIsNone(self.lua.globals().calls.respawn)
    def test_alpha_to_spectators_to_alpha_stays_four_vs_four_after_count_changes(self):
        self.lua.execute('remotePS.bIsSpectator=true;remotePS.bOnlySpectator=true;remotePS.TeamID={TeamID=255}')
        self.assertEqual(self.run_action('bots',value='8',reason='fill:balance:on')['status'],'verified')
        self.assertEqual(self.counts(),{0:4,1:4})
        self.lua.execute('remotePS.bIsSpectator=false;remotePS.bOnlySpectator=false;remotePS.TeamID={TeamID=0}')
        self.assertEqual(self.run_action('bots',value='8',reason='fill:balance:on',nonce='b'*32)['status'],'verified')
        self.assertEqual(self.counts(),{0:4,1:4})
        self.assertEqual(self.snapshot()['botCount'],6)
    def test_three_teams_and_odd_totals_are_as_even_as_possible(self):
        self.lua.execute("charlie=object('Team /Fixture.Charlie',{TeamID={TeamID=2},TeamName='Charlie'});lobbyVM.Teams=array({alpha,bravo,charlie});board.TeamVMs=array({{TeamID={TeamID=0},TeamData={Name='Alpha'}},{TeamID={TeamID=1},TeamData={Name='Bravo'}},{TeamID={TeamID=2},TeamData={Name='Charlie'}}})")
        self.refresh()
        self.assertEqual(self.run_action('bots',value='8',reason='fill:balance:on')['status'],'verified')
        self.assertEqual(sorted(self.counts().values()),[2,3,3])
    def test_ffa_and_disabled_balance_do_not_move_bot_teams(self):
        self.lua.execute('board.bIsFreeForAll=true');self.refresh()
        self.assertEqual(self.run_action('bots',value='8',reason='fill:balance:on')['status'],'verified')
        self.assertIsNone(self.lua.globals().calls.botTeam)
        self.lua.execute('board.bIsFreeForAll=false');self.refresh()
        self.assertEqual(self.run_action('bots',value='8',reason='fill:balance:off',nonce='b'*32)['status'],'verified')
        self.assertIsNone(self.lua.globals().calls.botTeam)
    def test_live_owned_bot_uses_existing_team_respawn_path(self):
        self.lua.execute('''
          local pc=botList[1];pc.PlayerState.PawnPrivate=object('Pawn /Fixture.BotPawn',{Controller=pc,IsAlive=function()return true end,K2_DestroyActor=function()record('botPawnRemoved')end})
        ''')
        self.assertEqual(self.run_action('bots',value='8',reason='fill:balance:on')['status'],'verified')
        self.assertEqual(self.lua.globals().calls.botPawnRemoved,1)
        self.assertEqual(self.lua.globals().calls.respawn,1)
    def test_unmanaged_controller_is_never_chosen_by_name_or_bot_flag(self):
        self.lua.execute('botList[1]=object("Controller /Fixture.Unrelated")')
        reply=self.run_action('bots',value='8',reason='fill:balance:on')
        # Other exact managed bots may still safely move; no unmatched player
        # can be chosen merely by its name or by bIsABot alone.
        self.assertEqual(self.lua.globals().players[3].TeamID.TeamID,0)
        self.assertIn(reply['status'],['verified','requested'])
    def test_stacked_humans_do_not_cause_extra_bots_or_human_moves(self):
        self.lua.execute('''
          remotePS.TeamID={TeamID=0};hostPS.TeamID={TeamID=0}
          players={remotePS,hostPS};botList={};state.PlayerArray=array(players);spawning.SpawnedBotList=array(botList)
          for i=1,3 do
            local pc=object('Controller /Fixture.Human'..i,{IsLocalPlayerController=function()return false end})
            local ps=object('PlayerState /Fixture.Human'..i,{TeamID={TeamID=0},bIsABot=false,bIsSpectator=false,GetPlayerName=function()return 'Human'..i end,GetOwner=function()return pc end})
            players[#players+1]=ps
          end
          for i=1,3 do addBot(1)end
        ''')
        reply=self.run_action('bots',value='8',reason='fill:balance:on')
        self.assertEqual(reply['status'],'verified')
        self.assertEqual(self.counts(),{0:5,1:3})
        self.assertIn('without moving humans',reply['message'])
        self.assertIsNone(self.lua.globals().calls.spawn)
        self.assertIsNone(self.lua.globals().calls.botTeam)

if __name__=='__main__':unittest.main()
