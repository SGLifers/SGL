"""Windows PowerShell 5.1 command transport/end-trigger regression checks.

Uses a temporary fake game log and fake mod response; never touches a game/save.
"""
import json
import os
from pathlib import Path
import queue
import shutil
import subprocess
import tempfile
import threading
import time
import unittest

SCRIPT = Path(__file__).resolve().parents[1] / 'scripts/capture-scoreboard-poc.ps1'
POWERSHELL = shutil.which('powershell.exe')


@unittest.skipUnless(os.name == 'nt' and POWERSHELL, 'Requires Windows PowerShell 5.1')
class WindowsTransportTests(unittest.TestCase):
    def test_replaces_request_and_only_complete_server_postgame_line_triggers(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            output = root / 'SGL/ScoreboardPoC'
            output.mkdir(parents=True)
            (output / 'status.json').write_text('{"ready":true,"protocolVersion":2,"runtimeSession":"test-runtime"}')
            (output / 'request.txt').write_text('capture stale-request')
            (output / 'capture-old.json').write_text('{"success":false}')
            log = root / 'game.log'
            log.write_text('old log\n')
            wrapper = root / 'test.ps1'
            wrapper.write_text('''param($Target,$Log)
# Shadow only the running-game guard; the real capture script remains unchanged.
function Get-Process { [pscustomobject]@{Id=1} }
& $Target -Mode WatchEnd -TimeoutSeconds 30 -LogPath $Log
''')
            env = dict(os.environ, LOCALAPPDATA=str(root))
            process = subprocess.Popen([POWERSHELL, '-NoProfile', '-ExecutionPolicy', 'Bypass',
                '-File', str(wrapper), '-Target', str(SCRIPT), '-Log', str(log)],
                env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
            lines = queue.Queue()
            def read_output():
                for line in process.stdout:
                    lines.put(line)
            reader = threading.Thread(target=read_output, daemon=True)
            reader.start()
            transcript = []
            def read_pending_output():
                while not lines.empty():
                    transcript.append(lines.get_nowait())

            def failure_details():
                read_pending_output()
                return f' (PowerShell exit={process.poll()})\n' + ''.join(transcript)

            try:
                deadline = time.monotonic() + 20
                while time.monotonic() < deadline:
                    try:
                        line = lines.get(timeout=.1)
                    except queue.Empty:
                        if process.poll() is not None:
                            self.fail('Watcher exited before readiness' + failure_details())
                        continue
                    transcript.append(line)
                    if 'Waiting for the next SERVER' in line:
                        break
                else:
                    self.fail('Watcher did not start' + failure_details())
                event = '[2026.11.28-22.50.00:000][123]LogGF1047Experience: Starting experience load (SERVER): Default__EXP_PostGame_Generic_C'
                with log.open('a') as stream:
                    stream.write('LogChat: '+event+'\n')
                time.sleep(.4)
                self.assertEqual((output/'request.txt').read_text(), 'capture stale-request')
                with log.open('a') as stream:
                    stream.write(event)
                time.sleep(.4)
                self.assertEqual((output/'request.txt').read_text(), 'capture stale-request')
                with log.open('a') as stream:
                    stream.write('\n')
                deadline = time.monotonic() + 15
                while (output/'request.txt').read_text() == 'capture stale-request':
                    if process.poll() is not None:
                        self.fail('Watcher exited before capture' + failure_details())
                    if time.monotonic() > deadline:
                        self.fail('Complete event did not request capture' + failure_details())
                    time.sleep(.05)
                request = (output/'request.txt').read_text()
                self.assertRegex(request, r'^capture [a-f0-9]{32} test-runtime$')
                self.assertEqual((output/'request.txt.previous').read_text(), 'capture stale-request')
                # Match the mod's atomic rename of a complete JSON response.
                temporary = output / 'response.tmp'
                request_id = request.split()[1]
                response_name = f'capture-{request_id}.json'
                temporary.write_text(json.dumps({'success':True,'requestId':request_id,'runtimeSession':'test-runtime','data':{'status':'captured','playerCount':8}}))
                temporary.rename(output/response_name)
                self.assertEqual(process.wait(timeout=8), 0)
                reader.join(timeout=2)
                read_pending_output()
                self.assertIn('Captured 8 player rows.', ''.join(transcript))
                self.assertIn(response_name, ''.join(transcript))
            finally:
                if process.poll() is None:
                    process.kill()
                    process.wait(timeout=5)
                process.stdout.close()


if __name__ == '__main__':
    unittest.main()
