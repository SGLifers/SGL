"""Pure Lua adapter checks; no game process, filesystem capture or cloud access."""
import json
from pathlib import Path
import unittest
from lupa import LuaRuntime, LuaError

ROOT = Path(__file__).resolve().parents[1] / 'mods/SGLStatsPoC/Scripts'


class ScoreboardTests(unittest.TestCase):
    def setUp(self):
        self.lua = LuaRuntime(unpack_returned_tuples=True)
        self.encoder = self.lua.execute((ROOT / 'json_encode.lua').read_text())
        self.capture = self.lua.execute((ROOT / 'scoreboard.lua').read_text())
        self.fixture = self.lua.eval('''function(phase)
          local function object(fields)
            fields.IsValid=function() return true end
            return setmetatable({}, {__index=fields,__newindex=function() error('Game object was modified') end})
          end
          local function array(items)
            return object({GetArrayNum=function() return #items end,
              ForEach=function(self,callback) for i,value in ipairs(items) do callback(i,{get=function() return value end}) end end})
          end
          local world=object({GetAddress=function() return 1 end,GetFullName=function() return 'World /MAP_Core/Core_Main.Core_Main' end,
            AuthorityGameMode=object({}),GameState=object({CurrentExperienceBlock={TagName=phase}})})
          local function player(name,bot)
            return object({InternalPlayerState=object({PlayerNamePrivate=name,PlayerId=0,bIsABot=bot}),
              InGameStatsVM=object({ScoreboardStats=array({'1,200','2','0','1'}),Score=1200,KillPlusAssistCount=2,
                GetFullName=function() return name..'-stats' end}),
              bIsLocalPlayer=not bot,GameScore=0,RoundScore=0})
          end
          local team=object({TeamPlayerVMs=array({player('Same name',false),player('Same name',true)}),
            GameScore=1,RoundScore=0,GetFullName=function() return 'team' end})
          local function board(component)
            return object({GetWorld=function() return world end,
              GetFullName=function() return 'VM world.'..component..'.vm' end,
              ScoreboardStatNames=array({'XP','Kills','Damage','Deaths'}),TeamVMs=array({team}),CurrentRoundNumber=1,bIsFreeForAll=false})
          end
          return world,board('BPC_GS_VMC_PostGame_C_1'),board('BPC_GS_VMC_Common_C_1'),object,array
        end''')

    def result(self, boards, world):
        return json.loads(self.encoder.encode(self.capture(self.lua.table_from(boards), world, self.encoder)))

    def test_end_snapshot_has_one_board_duplicate_names_and_exact_display_values(self):
        world, post, common, *_ = self.fixture('Experience.Name.PostGame')
        data = self.result([common, post], world)
        self.assertEqual(data['status'], 'captured')
        self.assertEqual(data['playerCount'], 2)
        self.assertEqual(data['map'], 'Core')
        self.assertEqual(data['mapAsset'], '/MAP_Core/Core_Main')
        self.assertEqual(len(data['boards']), 1)
        self.assertFalse(data['boards'][0]['isFreeForAll'])
        rows = data['boards'][0]['teams'][0]['players']
        self.assertNotEqual(rows[0]['rowId'], rows[1]['rowId'])
        self.assertEqual(rows[0]['gameName'], rows[1]['gameName'])
        self.assertFalse(rows[0]['isBot'])
        self.assertTrue(rows[1]['isBot'])
        self.assertEqual([c['text'] for c in rows[0]['cells']], ['1,200', '2', '0', '1'])
        self.assertEqual(rows[0]['cells'][2]['label'], 'Damage')
        self.assertEqual(rows[0]['rawCounters']['GameScore'], 0)

    def test_does_not_read_scoreboard_values_during_play(self):
        world, *_ = self.fixture('Experience.Name.Primary')
        board = self.lua.eval("setmetatable({}, {__index=function() error('Scoreboard was polled during play') end})")
        data = self.result([board], world)
        self.assertEqual(data['status'], 'not_ready')
        self.assertEqual(data['boards'], [])

    def test_team_names_are_read_from_display_data_and_missing_names_stay_optional(self):
        world, board, _, obj, array = self.fixture('Experience.Name.PostGame')
        players = self.lua.eval('function(a) local t; a:ForEach(function(i,e) t=e:get() end); return t.TeamPlayerVMs end')(board.TeamVMs)
        for name in ['Green', 'Équipe bleue', '', 'bad\nname', None]:
            team = obj(self.lua.table_from({'TeamData': self.lua.table_from({'Name':name}),
                'TeamPlayerVMs':players}))
            named = obj(self.lua.table_from({'GetWorld':board.GetWorld,'GetFullName':board.GetFullName,
                'ScoreboardStatNames':board.ScoreboardStatNames,'TeamVMs':array(self.lua.table_from([team])), 'bIsFreeForAll':False}))
            result = self.result([named],world)['boards'][0]['teams'][0]
            self.assertEqual(result.get('name'), name if name and '\n' not in name else None)

    def test_actual_team_id_is_optional_bounded_and_independent_of_display_order(self):
        world, board, _, obj, array = self.fixture('Experience.Name.PostGame')
        players = self.lua.eval('function(a) local t; a:ForEach(function(i,e) t=e:get() end); return t.TeamPlayerVMs end')(board.TeamVMs)
        for value in [7, 0, 31, -1, 32, True, '7', 1.5, None]:
            team = obj(self.lua.table_from({'TeamID':self.lua.table_from({'TeamID':value}), 'TeamPlayerVMs':players}))
            named = obj(self.lua.table_from({'GetWorld':board.GetWorld,'GetFullName':board.GetFullName,
                'ScoreboardStatNames':board.ScoreboardStatNames,'TeamVMs':array(self.lua.table_from([team])), 'bIsFreeForAll':False}))
            result = self.result([named],world)['boards'][0]['teams'][0]
            self.assertEqual(result['index'],1)
            self.assertEqual(result.get('gameTeamId'),value if type(value) is int and 0<=value<=31 else None)
            ffa = obj(self.lua.table_from({'GetWorld':board.GetWorld,'GetFullName':board.GetFullName,
                'ScoreboardStatNames':board.ScoreboardStatNames,'TeamVMs':array(self.lua.table_from([team])), 'bIsFreeForAll':True}))
            self.assertNotIn('gameTeamId', self.result([ffa],world)['boards'][0]['teams'][0])

    def test_two_postgame_boards_are_ambiguous(self):
        world, board, *_ = self.fixture('Experience.Name.PostGame')
        self.assertEqual(self.result([board, board], world)['status'], 'not_ready')

    def test_same_name_world_from_an_earlier_match_cannot_supply_a_scoreboard(self):
        world, board, _, obj, _ = self.fixture('Experience.Name.PostGame')
        stale=obj(self.lua.table_from({'GetFullName':world.GetFullName,'GetAddress':self.lua.eval('function() return 2 end')}))
        old_board=obj(self.lua.table_from({'GetWorld':self.lua.eval('function(w) return function() return w end end')(stale),
            'GetFullName':board.GetFullName}))
        self.assertEqual(self.result([old_board],world)['status'],'not_ready')

    def test_unlabeled_extra_value_is_preserved_without_guessing(self):
        world, board, _, obj, array = self.fixture('Experience.Name.PostGame')
        shorter = obj(self.lua.table_from({'GetWorld':board.GetWorld,'GetFullName':board.GetFullName,
            'ScoreboardStatNames':array(self.lua.table_from(['XP','Kills','Damage'])),
            'TeamVMs':board.TeamVMs,'CurrentRoundNumber':1}))
        row = self.result([shorter],world)['boards'][0]['teams'][0]['players'][0]
        self.assertTrue(row['cells'][3]['unlabeled'])
        self.assertNotIn('label',row['cells'][3])
        self.assertEqual(row['cells'][3]['text'],'1')

    def test_oversized_arrays_are_rejected_without_partial_capture(self):
        world, board, _, obj, array = self.fixture('Experience.Name.PostGame')
        oversized = obj(self.lua.table_from({'GetWorld':board.GetWorld,'GetFullName':board.GetFullName,
            'ScoreboardStatNames':array(self.lua.table_from(['x']*33)),
            'TeamVMs':board.TeamVMs,'CurrentRoundNumber':1}))
        with self.assertRaises(LuaError): self.result([oversized],world)

    def test_missing_player_state_is_rejected_without_partial_success(self):
        world, board, _, obj, array = self.fixture('Experience.Name.PostGame')
        missing_player = obj(self.lua.table_from({}))
        team = obj(self.lua.table_from({'TeamPlayerVMs':array(self.lua.table_from([missing_player]))}))
        incomplete = obj(self.lua.table_from({'GetWorld':board.GetWorld,'GetFullName':board.GetFullName,
            'ScoreboardStatNames':board.ScoreboardStatNames,'TeamVMs':array(self.lua.table_from([team])),
            'CurrentRoundNumber':1}))
        with self.assertRaises(LuaError): self.result([incomplete],world)

    def test_wrong_world_and_non_host_do_not_capture(self):
        world, board, _, obj, _ = self.fixture('Experience.Name.PostGame')
        other = obj(self.lua.table_from({'GetFullName':self.lua.eval("function() return 'other-world' end"),
          'AuthorityGameMode':world.AuthorityGameMode,'GameState':world.GameState}))
        self.assertEqual(self.result([board], other)['status'], 'not_ready')
        nonhost = obj(self.lua.table_from({'GetFullName':world.GetFullName,'GameState':world.GameState}))
        self.assertEqual(self.result([board], nonhost)['reason'], 'Not a host world')

    def test_json_keeps_unicode_null_arrays_zero_false_and_rejects_cycles(self):
        other_encoder = self.lua.execute((ROOT / 'json_encode.lua').read_text())
        value = self.lua.table_from({'name':'Renee 雪\n"', 'empty':self.encoder.array(),
          'nil':other_encoder.null, 'zero':0, 'flag':False})
        data = json.loads(self.encoder.encode(value))
        self.assertEqual(data, {'name':'Renee 雪\n"','empty':[],'nil':None,'zero':0,'flag':False})
        cyclic = self.lua.table(); cyclic.self = cyclic
        with self.assertRaises(LuaError): self.encoder.encode(cyclic)

    def test_all_lua_files_compile(self):
        for file in ROOT.glob('*.lua'):
            self.lua.compile(file.read_text(), name=str(file))

    def test_main_correlates_nonce_and_runtime_and_ignores_stale_requests(self):
        self.lua.execute('''
          files={['out\\\\request.txt']='capture stale-session'}; reads=0; bindings={}
          io={open=function(path,mode)
            if mode=='rb' and files[path]==nil then return nil end
            return {read=function() return files[path] end,write=function(self,body) files[path]=body end,close=function() end}
          end}
          os.remove=function(path) files[path]=nil end
          os.rename=function(from,to) files[to]=files[from];files[from]=nil;return true end
          LoopAsync=function(interval,callback) commandLoop=callback end
          ExecuteInGameThread=function(callback) callback() end
          RegisterKeyBind=function(key,callback) bindings[key]=callback end
          Key={F6=6,F8=8};print=function() end
        ''')
        def module(path):
            if path.endswith('json_encode.lua'): return self.encoder
            if path.endswith('config.lua'): return self.lua.table_from({'output':'out'})
            if path.endswith('worker.lua'): return self.lua.eval("function() reads=reads+1;return {status='captured'} end")
            if path.endswith('host_selection.lua'): return self.lua.eval("{tick=function() selectionTicks=(selectionTicks or 0)+1;SGLHostSelection.continue=nil end}")
            raise RuntimeError(path)
        self.lua.globals().dofile=module
        self.lua.execute((ROOT/'main.lua').read_text(),name='@C:\\poc\\Scripts\\main.lua')
        files=self.lua.globals().files
        ready=json.loads(files['out\\status.json'])
        self.assertEqual(ready['protocolVersion'],2)
        runtime=ready['runtimeSession']
        self.assertRegex(runtime,r'^[A-Za-z0-9_-]{1,96}$')
        loop=self.lua.globals().commandLoop
        self.lua.execute("os.clock=function()return 0 end;SGLHostSelection={status='pending',continue=function()end,due=os.time()}")
        loop();self.assertEqual(self.lua.globals().selectionTicks,1)
        self.lua.execute("selectionTicks=0")
        loop();self.assertEqual(self.lua.globals().reads,0)
        nonce='a'*32
        files['out\\request.txt']=f'capture {nonce} other-runtime';loop()
        self.assertEqual(self.lua.globals().reads,0)
        files['out\\request.txt']=f'capture {nonce} {runtime}';loop()
        report=json.loads(files[f'out\\capture-{nonce}.json'])
        self.assertEqual(report['requestId'],nonce)
        self.assertEqual(report['runtimeSession'],runtime)
        loop();self.assertEqual(self.lua.globals().reads,1)
        self.assertEqual(json.loads(files['out\\status.json'])['hostingProtocol'], 1)
        files['out\\hosting-request.txt']=f'hosting {nonce} stale-runtime';loop()
        self.assertEqual(self.lua.globals().reads,1)
        files['out\\hosting-request.txt']=f'hosting {nonce} {runtime}';loop()
        hosting=json.loads(files[f'out\\hosting-{nonce}.json'])
        self.assertEqual(hosting['command'],'hosting')
        self.assertEqual(hosting['runtimeSession'],runtime)
        self.assertEqual(files['out\\request.txt'],f'capture {nonce} {runtime}')
        loop();self.assertEqual(self.lua.globals().reads,2)
        self.assertEqual(ready['hostControlProtocol'],1)
        files['out\\control-request.txt']=f'hostcontrol {nonce} stale-runtime';loop()
        self.assertEqual(self.lua.globals().reads,2)
        files['out\\control-request.txt']=f'hostcontrol {nonce} {runtime}';loop()
        control=json.loads(files[f'out\\hostcontrol-{nonce}.json'])
        self.assertEqual(control['command'],'hostcontrol')
        self.assertEqual(control['runtimeSession'],runtime)
        self.assertEqual(files['out\\request.txt'],f'capture {nonce} {runtime}')
        loop();self.assertEqual(self.lua.globals().reads,3)
        self.lua.execute("SGLHostSelection={status='pending',due=-1,continue=function()end}")
        loop();self.assertEqual(self.lua.globals().selectionTicks,1)
        self.assertEqual(self.lua.globals().reads,3)
        loop();self.assertEqual(self.lua.globals().selectionTicks,1)

    def test_worker_scans_live_boards_when_findallof_would_miss_them(self):
        world, post, common, obj, _ = self.fixture('Experience.Name.PostGame')
        cls = obj(self.lua.table_from({'GetFullName':self.lua.eval(
            "function() return 'Class /Script/PortalWarsUI.PortalWarsUIMatchStatusViewModel' end")}))
        def reflected(board):
            return obj(self.lua.table_from({'GetClass':self.lua.eval('function(cls) return function() return cls end end')(cls),
                'GetFullName':board.GetFullName,'GetWorld':board.GetWorld,
                'TeamVMs':board.TeamVMs,'ScoreboardStatNames':board.ScoreboardStatNames,'CurrentRoundNumber':1}))
        objects = self.lua.table_from([reflected(common),reflected(post)])
        self.lua.globals().ForEachUObject = self.lua.eval('function(objects) return function(callback) for _,o in ipairs(objects) do callback(o) end end end')(objects)
        self.lua.globals().FindAllOf = self.lua.eval("function() error('FindAllOf must not select the scoreboard') end")
        self.lua.globals().FindFirstOf = self.lua.eval('function() return nil end')
        self.lua.globals().require = self.lua.eval('function() return {GetWorld=function() return nil end} end')
        def module(path):
            if path.endswith('json_encode.lua'): return self.encoder
            if path.endswith('scoreboard.lua'): return self.capture
            raise RuntimeError('No optional installed-build metadata in test')
        self.lua.globals().dofile = module
        worker = self.lua.execute((ROOT/'worker.lua').read_text(), name='@C:\\poc\\Scripts\\worker.lua')
        result = json.loads(self.encoder.encode(worker('capture',self.lua.table())))
        self.assertEqual(result['status'],'captured')
        self.assertEqual(result['playerCount'],2)
        self.assertEqual(len(result['boards']),1)


if __name__ == '__main__': unittest.main()
