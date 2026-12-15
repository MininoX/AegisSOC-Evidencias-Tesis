#!/usr/bin/env python3
"""Temporary real TCP control destination for lab egress reachability only."""
import datetime,json,socket,time
from pathlib import Path
root=Path.home()/'.local/state/aegissoc/validation/2026-11-08/segment-egress';root.mkdir(mode=0o700,exist_ok=True)
with (root/'control-listener.jsonl').open('x') as log,socket.socket() as server:
 (root/'control-listener.jsonl').chmod(0o600);server.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1);server.bind(('192.168.250.110',45680));server.listen(20);server.settimeout(1)
 deadline=time.monotonic()+2400
 print('LAB_TCP_CONTROL_READY 192.168.250.110:45680',flush=True)
 while time.monotonic()<deadline:
  try:c,addr=server.accept()
  except TimeoutError:continue
  with c:
   allowed=addr[0] in ['192.168.250.254','192.168.254.5','192.168.254.105']
   # pfSense's normal NAT may expose the WAN address, not the original LAN IP.
   if allowed:
    try:c.sendall(b'AEGISSOC LAB CONNECTIVITY CONTROL\r\n')
    except OSError:pass
   log.write(json.dumps({'accepted_utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'source_ip':addr[0],'source_port':addr[1],'allowed':allowed})+'\n');log.flush()
