"""Bounded existing-name lookup; no game process or live names are accessed."""
import unittest
from pathlib import Path
from lupa import LuaRuntime, LuaError

SOURCE = Path(__file__).resolve().parents[1] / 'mods/SGLStatsPoC/Scripts/counter_names.lua'


class CounterNameTests(unittest.TestCase):
    def setUp(self):
        self.lua = LuaRuntime(unpack_returned_tuples=True)
        self.lua.execute('''
          body='100 0\\n200 3'; reads=0; EFindName={FNAME_Find=0}
          io.open=function(path,mode)
            assert(path=='fixture\\\\names-'..string.rep('a',32)..'.txt' and mode=='rb')
            return {read=function(self,bound)assert(bound==32769);return body end,close=function()end}
          end
          function FName(index,find)
            assert(find==EFindName.FNAME_Find);reads=reads+1
            return {ToString=function()return 'ExistingName' end}
          end
        ''')
        self.resolve = self.lua.execute(SOURCE.read_text(encoding='utf-8'))
        self.config = self.lua.table_from({'output': 'fixture'})

    def test_existing_names_and_number_suffix(self):
        result = self.resolve('a'*32, self.config)
        self.assertEqual(result.profile, 'native-context-names-v1')
        self.assertEqual(result.names[1].text, 'ExistingName')
        self.assertEqual(result.names[2].text, 'ExistingName_2')
        self.assertEqual(self.lua.globals().reads, 2)

    def test_invalid_identifier_duplicate_bounds_and_empty(self):
        for body in ('', '100 0\n100 0', '-1 0', '4294967296 0', '100 x', 'x'*32769,
                     '\n'.join(f'{i} 0' for i in range(1025))):
            with self.subTest(body=body[:30]), self.assertRaises(LuaError):
                self.lua.globals().body = body
                self.resolve('a'*32, self.config)
        with self.assertRaises(LuaError):
            self.resolve('../bad', self.config)

    def test_invalid_resolved_text_is_rejected(self):
        self.lua.execute("FName=function()return {ToString=function()return 'bad\\nname' end}end")
        with self.assertRaises(LuaError):
            self.resolve('a'*32, self.config)
