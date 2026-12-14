import unittest
import test_host_moderation as moderation
ROOT=moderation.ROOT

class ZeroKillNativeTests(moderation.ModerationNativeTests):
    def setUp(self):
        self.kills=None
        super().setUp()
        self.kills=self.lua.execute((ROOT/'host_kills.lua').read_text(),name='@C:\\fixture\\Scripts\\host_kills.lua')
    def module(self,path):
        if path.endswith('host_kills.lua'):return self.kills
        return super().module(path)
    def test_zero_kill_guard_checks_labeled_final_kills_at_dispatch(self):
        self.lua.execute("state.CurrentExperienceBlock={TagName='Experience.Name.PostGame'};cells=array({'1234','0'});finalBoard.TeamVMs=array({{TeamPlayerVMs=array({{InternalPlayerState=remotePS,InGameStatsVM={ScoreboardStats=cells}}})}})")
        result=self.run_action('kick','PlayerState /Fixture.Remote','IpConnection_123','SGL-AUTO-ZERO')
        self.assertEqual(result['status'],'requested')
        self.assertEqual(self.lua.globals().calls.rpcKick,1)
    def test_zero_kill_guard_rejects_positive_missing_or_unfinished_results(self):
        for i,setup in enumerate(["cells=array({'1234','2'})", "cells=array({'1234','-'})", "labels=array({'XP','Score'})"]):
            self.lua.execute("state.CurrentExperienceBlock={TagName='Experience.Name.PostGame'};"+setup+";finalBoard.ScoreboardStatNames=labels;finalBoard.TeamVMs=array({{TeamPlayerVMs=array({{InternalPlayerState=remotePS,InGameStatsVM={ScoreboardStats=cells}}})}})")
            self.assertEqual(self.run_action('kick','PlayerState /Fixture.Remote','IpConnection_123','SGL-AUTO-ZERO',nonce=chr(98+i)*32)['status'],'rejected')
        self.assertIsNone(self.lua.globals().calls.rpcKick)
    def test_gun_game_ui_zero_is_not_accepted_as_moderation_evidence(self):
        self.lua.execute("state.CurrentExperienceBlock={TagName='Experience.Name.PostGame'};state.GameVariant={VariantName='Gun Game (All Guns)'}")
        self.assertIsNone(self.kills.read(self.lua.globals().ctx))
