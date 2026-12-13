"""Writes tests/fixtures/1.99-extra: files as a future Visual Logic (protocol 1.99) might write them, with fields,
lists, capabilities and result codes this app has never heard of. The app must still show everything it knows."""
import json, os, sys

def fnv(body):
    h = 2166136261
    for b in body.encode('utf-16-le'):
        h = ((h ^ b) * 16777619) & 0xFFFFFFFF
    return '%08x' % h

def wrap(kind, seq, obj):
    body = json.dumps(obj, separators=(',', ':'), ensure_ascii=False)
    return 'VLC1 %s %d %d %s\n%s' % (kind, seq, len(body.encode('utf-16-le')) // 2, fnv(body), body)

out = os.path.join(os.path.dirname(__file__), '..', 'tests', 'fixtures', '1.99-extra')
os.makedirs(out, exist_ok=True)
files = {
  'vlc-mod.txt': wrap('mod', 1, {"mod": "Visual Logic", "modVersion": "9.0.0", "majors": [1, 2], "session": "s-0099", "active": True, "atMs": 1797176206425, "hint": "new"}),
  'vlc1-mod.txt': wrap('mod', 7, {"mod": "Visual Logic", "modVersion": "9.0.0", "protocol": "1.99", "session": "s-0099", "world": "Test World", "player": "Engineer",
      "role": "dedicated-client", "capabilities": ["dashboards", "dashboard.press", "dashboard.switch", "warp.drive"], "remote": "full",
      "heartbeatMs": 1797176206425, "intervalMs": 5000, "appSeen": "a-0099", "active": True, "theme": {"accent": "#ff00ff"}}),
  'vlc1-state.txt': wrap('state', 40, {"session": "s-0099", "atMs": 1797176206425, "gameTimeS": 12.5, "simSpeed": 0.98, "truncated": False, "weather": "storm",
      "constructs": [{"id": "77000000000000000", "name": "Rig", "grids": 2, "drills": 1, "drillsOn": 1, "cargoFill": 50, "power": 0.7}],
      "dashboards": [{"id": "1/Main/3", "block": "1", "blockName": "Logic", "project": "Main", "node": 3, "screen": "Block:LCD", "live": True, "warning": None, "theme": "dark"}],
      "readings": [{"id": "1/Main/3/in0", "dashboard": "1/Main/3", "name": "Heat", "value": "hot", "unit": "", "colour": "purple", "trend": [1, 2]}],
      "buttons": [{"id": "1/Main/3/0", "dashboard": "1/Main/3", "name": "Go", "confirm": True}],
      "switches": [], "sliders": [{"id": "1/Main/3/1", "dashboard": "1/Main/3", "name": "Knob", "type": "knob", "value": 2, "min": 0, "max": 5, "unit": "", "auto": False, "step": 0.5}],
      "blocks": [{"id": "5", "name": "Laser", "type": "laser", "construct": "77000000000000000", "enabled": True, "working": True}],
      "logicBlocks": [{"id": "1", "name": "Logic", "buttons": [{"number": 1, "name": "Go", "icon": "play"}]}],
      "turrets": [{"id": "9", "name": "T"}]}),
  'vlc1-results.txt': wrap('results', 3, {"instance": "a-0099", "handledUpTo": 3, "results": [
      {"id": 1, "ok": True, "code": "ok", "message": ""},
      {"id": 2, "ok": False, "code": "throttled", "message": "Slow down", "retryMs": 500},
      {"id": 3, "ok": False, "code": "sent", "message": ""}], "stats": {"run": 3}}),
}
for name, text in files.items():
    with open(os.path.join(out, name), 'w', encoding='utf-8', newline='') as f:
        f.write(text)
print('wrote', len(files), 'files to', os.path.normpath(out))
