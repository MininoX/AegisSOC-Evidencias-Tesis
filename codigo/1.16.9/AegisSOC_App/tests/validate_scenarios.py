#!/usr/bin/env python3
"""Reproducible pre-validation with simulated sources and real collectors/API/rules.

Never disrupts the laboratory. Creates a disposable local PostgreSQL database,
private log files and HTTP(S) source simulators. Results are NOT real-tool or SUS
results. Run after building Checks.csproj, with the local dev environment loaded.
"""
import argparse
import base64
import datetime as dt
import hashlib
import http.cookiejar
import json
import os
import pathlib
import random
import secrets
import ssl
import statistics
import subprocess
import tempfile
import threading
import time
import urllib.error
import urllib.request
import uuid
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from zoneinfo import ZoneInfo

ROOT = pathlib.Path(__file__).resolve().parents[2]


def run(args, **kwargs):
    return subprocess.run(args, check=True, capture_output=True, text=True, **kwargs)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=pathlib.Path, required=True)
    parser.add_argument('--repetitions', type=int, default=10)
    args = parser.parse_args()
    if args.repetitions < 10:
        parser.error('At least ten repetitions per scenario are required')
    if os.environ.get('POSTGRES_HOST', '127.0.0.1') not in ('localhost', '127.0.0.1', '::1'):
        raise RuntimeError('Local PostgreSQL required')
    token = uuid.uuid4().hex[:12]
    database = 'aegissoc_check_' + token
    pg = ['sudo', '-n', '-u', 'postgres']
    api = None
    servers = []
    secret = None
    wazuh = None
    network_dir = pathlib.Path('/var/log/aegissoc-check-' + token)
    rows = []
    rng = random.Random(20261108)
    state_lock = threading.Lock()
    hosts = {}
    vms = {}
    slow_entered = threading.Event()
    slow_completed = threading.Event()
    release_slow = threading.Event()

    def sql(statement):
        return run(pg + ['psql', '-X', '-At', '-v', 'ON_ERROR_STOP=1', '-d', database], input=statement).stdout.strip()

    def literal(value):
        return "'" + str(value).replace("'", "''") + "'"

    def wait_for(predicate, description, timeout=20):
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            if predicate():
                return
            time.sleep(.1)
        raise AssertionError(description)

    class Source(BaseHTTPRequestHandler):
        def reply(self, body):
            data = json.dumps(body).encode()
            self.send_response(200)
            self.send_header('Content-Type', 'application/json')
            self.end_headers()
            try:
                self.wfile.write(data)
            except (BrokenPipeError, ssl.SSLEOFError):
                pass

        def do_POST(self):
            self.reply('disposable-session')

        def do_DELETE(self):
            self.reply(None)

        def do_GET(self):
            if self.path == '/api/tags':
                slow_entered.set()
                release_slow.wait(10)  # Deliberately slower than the target.
                slow_completed.set()
                self.reply({'models': []})
                return
            with state_lock:
                if '/host/collections/' in self.path:
                    self.reply({'value': [{'id': name, 'extensions': {'name': name, 'state': status, 'address': ip}}
                                          for name, (status, ip) in hosts.items()]})
                elif '/service/collections/' in self.path:
                    self.reply({'value': []})
                elif self.path == '/api/vcenter/vm':
                    self.reply([{'vm': name, 'name': name, 'power_state': power} for name, power in vms.items()])
                elif '/guest/identity' in self.path:
                    self.reply({})
                else:
                    self.send_error(404)

        def log_message(self, *unused):
            pass

    try:
        with tempfile.TemporaryDirectory(prefix='aegissoc-validation-') as temp_name:
            temp = pathlib.Path(temp_name)
            run(pg + ['createdb', '-O', os.environ.get('POSTGRES_USER', 'aegissoc'), database])
            for migration in [ROOT / 'scripts/001_init.sql'] + sorted((ROOT / 'AegisSOC_App/database').glob('*.sql')):
                sql(migration.read_text())
            sql('UPDATE integration_config SET enabled=false; UPDATE correlation_rule SET enabled=false;')
            # Existing allowed directories; no real log or credential is overwritten.
            wazuh = pathlib.Path('/var/ossec/logs/alerts/aegissoc-check-' + token + '.json')
            secret = pathlib.Path('/home/aegissoc/secrets/aegissoc-check-' + token)
            for parent in (wazuh.parent, secret.parent):
                if not parent.is_dir() or not os.access(parent, os.W_OK):
                    raise RuntimeError('Writable test directory required: ' + str(parent))
            wazuh.touch(mode=0o600, exist_ok=False)
            with secret.open('x') as stream:
                stream.write('qa\ndisposable-simulator-secret\n')
            secret.chmod(0o600)
            run(['sudo', '-n', 'install', '-d', '-m', '0700', '-o', str(os.getuid()), '-g', str(os.getgid()), str(network_dir)])
            network = network_dir / 'network.log'
            network.touch(mode=0o600)
            http_server = ThreadingHTTPServer(('127.0.0.1', 0), Source)
            https_server = ThreadingHTTPServer(('127.0.0.1', 0), Source)
            servers.extend([http_server, https_server])
            run(['openssl', 'req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-keyout', str(temp / 'key.pem'),
                 '-out', str(temp / 'cert.pem'), '-days', '1', '-subj', '/CN=localhost'])
            context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
            context.load_cert_chain(temp / 'cert.pem', temp / 'key.pem')
            https_server.socket = context.wrap_socket(https_server.socket, server_side=True)
            for server in servers:
                threading.Thread(target=server.serve_forever, daemon=True).start()
            http_url = 'http://127.0.0.1:' + str(http_server.server_port)
            https_url = 'https://127.0.0.1:' + str(https_server.server_port)
            for kind, endpoint, config in [('wazuh', None, {'logFile': str(wazuh)}),
                                           ('pfsense-suricata', None, {'logFile': str(network), 'timezone': 'America/Santiago'}),
                                           ('checkmk', http_url, {}), ('vmware', https_url, {'verifyTls': False}),
                                           ('ollama', http_url, {})]:
                sql('INSERT INTO integration_config(name,type,endpoint,config,enabled,secret_ref) VALUES (' +
                    ','.join([literal('QA ' + kind), literal(kind), literal(endpoint) if endpoint else 'NULL',
                              literal(json.dumps(config)) + '::jsonb', 'true', literal('file:' + str(secret))]) + ')')
            thresholds = {'VMWARE_VM_POWERED_OFF': 1, 'CHECKMK_HOST_DOWN': 1, 'PFSENSE_BLOCK_BURST': 3,
                          'WAZUH_SURICATA_SAME_ASSET': 2, 'WAZUH_AUTH_FAILURE_BURST': 5, 'SURICATA_HIGH_ALERT': 1,
                          'CHECKMK_SECURITY_DOWNTIME': 2}
            for key, threshold in thresholds.items():
                sql('UPDATE correlation_rule SET enabled=true,rule_json=jsonb_set(rule_json,\'{threshold}\',' +
                    literal(str(threshold)) + '::jsonb) WHERE rule_key=' + literal(key))
            password = secrets.token_urlsafe(24)
            salt = secrets.token_bytes(16)
            digest = hashlib.pbkdf2_hmac('sha256', password.encode(), salt, 600000)
            stored = 'pbkdf2-sha256$600000$' + base64.b64encode(salt).decode() + '$' + base64.b64encode(digest).decode()
            sql("INSERT INTO app_user(username,display_name,password_hash,role) VALUES ('qa_admin','Validation'," + literal(stored) + ",'admin')")
            # Reserve the port until the service is ready to start.
            import socket
            with socket.socket() as reserve:
                reserve.bind(('127.0.0.1', 0))
                port = reserve.getsockname()[1]
            base = f'http://127.0.0.1:{port}/'
            env = {**os.environ, 'POSTGRES_HOST': '127.0.0.1', 'POSTGRES_DB': database,
                   'ASPNETCORE_ENVIRONMENT': 'Development', 'ASPNETCORE_URLS': base,
                   'AEGISSOC_RUN_COLLECTORS': 'true', 'AEGISSOC_REMOTE_LOG_SSH': '',
                   'AEGISSOC_KEYRING': str(temp / 'keys'), 'AEGISSOC_RETENTION_DAYS': '0',
                   'AEGISSOC_POLL_SECONDS': '2', 'AEGISSOC_CORRELATION_SECONDS': '1', 'AEGISSOC_OLLAMA_POLL_SECONDS': '30'}
            jar = http.cookiejar.CookieJar()
            client = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar))

            def request(path, data=None):
                headers = {'Content-Type': 'application/json'}
                result = client.open(urllib.request.Request(base + path, data=json.dumps(data).encode() if data is not None else None,
                                                           headers=headers), timeout=10)
                return json.loads(result.read())

            def healthy():
                try:
                    return request('health')['status'] == 'ok'
                except (OSError, urllib.error.URLError):
                    return False

            with (temp / 'api.log').open('w') as log:
                api = subprocess.Popen(['dotnet', str(ROOT / 'AegisSOC_App/api/bin/Debug/net10.0/AegisSoc.Api.dll')],
                                       cwd=ROOT / 'AegisSOC_App/api', env=env, stdout=log, stderr=log)
                wait_for(healthy, 'API startup')
                request('api/v1/auth/login', {'username': 'qa_admin', 'password': password})
                assert slow_entered.wait(5), 'Slow source was not exercised'

                def append(path, lines):
                    with path.open('a') as stream:
                        stream.write('\n'.join(lines) + '\n')

                def filter_line(ip, number):
                    stamp = dt.datetime.now(ZoneInfo('America/Santiago')).strftime('%b %e %H:%M:%S')
                    return f'{stamp} qa filterlog[1]: 1,6,,1000000103,vmx0,match,block,in,4,0x0,,64,{number},0,DF,17,udp,233,{ip},8.8.8.8,{4000+number},443,213'

                def wazuh_line(name, ip, number, when=None):
                    return json.dumps({'id': name + '-' + str(number), 'timestamp': when or dt.datetime.now(dt.timezone.utc).isoformat(),
                                       'agent': {'id': name, 'name': name, 'ip': ip},
                                       'rule': {'id': '5710', 'level': 5, 'description': 'Controlled authentication failure',
                                                'groups': ['authentication_failed']}, 'data': {'srcip': '8.8.8.8', 'srcuser': 'qa'}})

                for scenario in ('availability', 'network', 'security'):
                    for repetition in range(args.repetitions):
                        name = f'qa-{scenario}-{repetition}'
                        ip = f'10.240.{1 if scenario == "availability" else 2 if scenario == "network" else 3}.{repetition + 1}'
                        if scenario != 'security':
                            with state_lock:
                                hosts[name] = (0, ip)
                                if scenario == 'availability':
                                    vms[name] = 'POWERED_ON'
                            wait_for(lambda: int(sql('SELECT count(*) FROM integration_item_state WHERE item_key IN (' +
                                                     literal('host:' + name) + ',' + literal('vm:' + name) + ')')) == (2 if scenario == 'availability' else 1), 'Healthy baseline')
                        time.sleep(rng.uniform(0, 2))  # Vary phase relative to the poll.
                        expected = []
                        start_utc = dt.datetime.now(dt.timezone.utc).isoformat()
                        start = time.monotonic()
                        if scenario == 'availability':
                            with state_lock:
                                hosts[name] = (1, ip)
                                vms[name] = 'POWERED_OFF'
                            count = 2
                            expected = [('CHECKMK_HOST_DOWN', 'checkmk'), ('VMWARE_VM_POWERED_OFF', 'vmware')]
                        elif scenario == 'network':
                            with state_lock:
                                hosts[name] = (1, ip)
                            append(network, [filter_line(ip, n) for n in range(3)])
                            count = 4
                            expected = [('CHECKMK_HOST_DOWN', 'checkmk')] + [('PFSENSE_BLOCK_BURST', 'pfsense-suricata')] * 3
                        else:
                            append(wazuh, [wazuh_line(name, ip, n) for n in range(5)])
                            # Wait for the endpoint's IP alias before emitting network evidence.
                            wait_for(lambda: sql('SELECT count(*) FROM asset_alias WHERE alias_value=' + literal(ip)) == '1', 'Endpoint identity alias')
                            stamp = dt.datetime.now(ZoneInfo('America/Santiago')).strftime('%b %e %H:%M:%S')
                            append(network, [f'{stamp} qa suricata[1]: [1:900{repetition}:1] QA alert [Classification: Test] [Priority: 2] {{TCP}} 8.8.8.8:443 -> {ip}:8080'])
                            count = 6
                            expected = [('WAZUH_AUTH_FAILURE_BURST', 'wazuh')] * 5 + [('SURICATA_HIGH_ALERT', 'pfsense-suricata')] + [('WAZUH_SURICATA_SAME_ASSET', 'wazuh')] * 5 + [('WAZUH_SURICATA_SAME_ASSET', 'pfsense-suricata')]
                        # Two-second sampling models the visible table's refresh interval.
                        deadline = time.monotonic() + 20
                        observed = []
                        while time.monotonic() < deadline:
                            events = request('api/v1/browse/events?asset=' + name)['items']
                            if len(events) >= count:
                                observed = events
                                break
                            time.sleep(2)
                        visible = time.monotonic() - start
                        wait_for(lambda: int(sql('SELECT count(*) FROM incident_event ie JOIN normalized_event e ON e.id=ie.event_id WHERE e.asset_key=' + literal(name))) >= len(expected), 'Expected correlation links')
                        actual = json.loads(sql("SELECT COALESCE(json_agg(json_build_array(r.rule_key,e.source)),'[]') FROM incident_event ie JOIN incident i ON i.id=ie.incident_id JOIN correlation_rule r ON r.id=i.rule_id JOIN normalized_event e ON e.id=ie.event_id WHERE e.asset_key=" + literal(name)))
                        from collections import Counter
                        predicted, oracle = Counter(map(tuple, actual)), Counter(expected)
                        tp = sum((predicted & oracle).values())
                        fn = sum((oracle - predicted).values())
                        fp = sum((predicted - oracle).values())
                        row = {'scenario': scenario, 'repetition': repetition + 1, 'source_mutation_utc': start_utc,
                               'visible_seconds': round(visible, 4), 'correlated_seconds': round(time.monotonic() - start, 4),
                               'expected_events': count, 'observed_events': len(observed), 'tp': tp, 'fn': fn, 'fp': fp,
                               'event_ids': [e['id'] for e in observed], 'expected_links': expected, 'actual_links': actual}
                        rows.append(row)
                        if len(rows) == 1:
                            assert not slow_completed.is_set(), 'A slow Ollama source blocked collection or correlation'
                            release_slow.set()
                        print(json.dumps({k: row[k] for k in ('scenario', 'repetition', 'visible_seconds', 'observed_events', 'tp', 'fn', 'fp')}), flush=True)
                # Repeated evaluation must not duplicate evidence or cases.
                prior = sql('SELECT count(*) FROM incident')
                time.sleep(3)
                assert sql('SELECT count(*) FROM incident') == prior, 'Repeated evidence generated duplicate cases'
                summary = {}
                for scenario in ('availability', 'network', 'security'):
                    group = [r for r in rows if r['scenario'] == scenario]
                    times = [r['visible_seconds'] for r in group]
                    tp, fn, fp = (sum(r[key] for r in group) for key in ('tp', 'fn', 'fp'))
                    summary[scenario] = {'repetitions': len(group), 'min_seconds': min(times), 'median_seconds': statistics.median(times),
                                         'max_seconds': max(times), 'recall_percent': 100 * tp / (tp + fn),
                                         'precision_percent': 100 * tp / (tp + fp),
                                         'missing_events': sum(max(0, r['expected_events'] - r['observed_events']) for r in group)}
                result = {'kind': 'simulated-source prevalidation', 'generated_utc': dt.datetime.now(dt.timezone.utc).isoformat(),
                          'commit': run(['git', 'rev-parse', 'HEAD'], cwd=ROOT).stdout.strip(),
                          'working_tree_diff_sha256': hashlib.sha256(run(['git', 'diff'], cwd=ROOT).stdout.encode()).hexdigest(),
                          'poll_seconds': 2, 'correlation_seconds': 1, 'visibility_sample_seconds': 2,
                          'seed': 20261108, 'summary': summary, 'runs': rows,
                          'slow_source_isolation': True,
                          'limitations': ['Simulated tools; no real outage, attack, or packet capture.',
                                          'API polling models the UI refresh; no rendered-browser measurement.',
                                          'Security test waits for the endpoint IP alias before network input.',
                                          'Source timestamp is simulator mutation time, not an actual Checkmk/VMware observation timestamp.',
                                          'SUS requires real participants and is not measured here.']}
                args.output.parent.mkdir(parents=True, exist_ok=True)
                args.output.write_text(json.dumps(result, indent=2) + '\n')
                assert all(s['median_seconds'] <= 5 and s['recall_percent'] >= 90 and s['precision_percent'] >= 85 and s['missing_events'] == 0 for s in summary.values()), 'Prevalidation thresholds not met; inspect output'
                print('PASS simulated prevalidation: ' + str(args.output), flush=True)
    finally:
        release_slow.set()
        if api:
            api.terminate()
            try:
                api.wait(timeout=20)
            except subprocess.TimeoutExpired:
                api.kill()
                api.wait()
        for server in servers:
            server.shutdown()
            server.server_close()
        for path in (wazuh, secret):
            if path:
                path.unlink(missing_ok=True)
        if network_dir.exists():
            for child in network_dir.iterdir():
                child.unlink()
            run(['sudo', '-n', 'rmdir', str(network_dir)])
        run(pg + ['dropdb', '--if-exists', database])


if __name__ == '__main__':
    main()
