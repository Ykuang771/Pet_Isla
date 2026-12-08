"""Serve Isla's local SQLite ledger over loopback."""
from argparse import ArgumentParser
from contextlib import closing
from datetime import datetime, timedelta, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import sqlite3
import subprocess
import sys
import time
from urllib.parse import parse_qs, urlsplit
from urllib.request import ProxyHandler, build_opener
import webbrowser


ROOT = Path(__file__).resolve().parent
DATA = Path(os.environ.get('LOCALAPPDATA', str(Path.home()))) / 'IslaDesktop' / 'ledger'
APP_ID = 'isla-live-ledger'
SHANGHAI = timezone(timedelta(hours=8))
SOURCES = ('Codex', 'Antigravity', 'DSH')
PERIODS = {'today': 1, '7d': 7, '30d': 30, 'all': None}
ASSETS = {
    '/': ('index.html', 'text/html; charset=utf-8'),
    '/style.css': ('style.css', 'text/css; charset=utf-8'),
    '/app.js': ('app.js', 'text/javascript; charset=utf-8'),
}


def snapshot(path, source, period, now=None):
    now = (now or datetime.now(timezone.utc)).astimezone(SHANGHAI)
    day = (now - timedelta(hours=4)).date()
    days = PERIODS[period]
    where = ['julianday(stamp) IS NOT NULL']
    params = []
    if days is not None:
        start = datetime.combine(day - timedelta(days=days - 1), datetime.min.time(), SHANGHAI)
        where.append('julianday(stamp) >= julianday(?)')
        params.append((start + timedelta(hours=4)).isoformat())
    if source != 'all':
        where.append('source = ?')
        params.append(source)
    with closing(sqlite3.connect(path.resolve().as_uri() + '?mode=ro', uri=True, timeout=3)) as db:
        db.row_factory = sqlite3.Row
        db.execute('PRAGMA query_only=ON')
        db.execute('BEGIN')
        tables = {row[0] for row in db.execute("SELECT name FROM sqlite_master WHERE type='table'")}
        fields = 'stamp, model, input, cached, output, total'
        events = f"SELECT 'Codex' source, {fields}, usd_nanos FROM events"
        if 'external_usage' in tables:
            external = ', '.join('e.' + name.strip() for name in fields.split(','))
            if 'external_usage_estimates' in tables:
                events += f' UNION ALL SELECT e.source, {external}, p.usd_nanos FROM external_usage e LEFT JOIN external_usage_estimates p ON e.id=p.event_id'
            else:
                events += f' UNION ALL SELECT e.source, {external}, NULL FROM external_usage e'
        scope = f"WITH scope AS (SELECT * FROM ({events}) WHERE {' AND '.join(where)}) "
        metrics = ('COUNT(*) requests, SUM(total) tokens, SUM(usd_nanos) usdNanos, '
                   'COALESCE(SUM(CASE WHEN usd_nanos IS NULL THEN total ELSE 0 END),0) unpriced')
        summary = dict(db.execute(scope + f'SELECT {metrics}, SUM(input) input, SUM(cached) cached, MAX(julianday(stamp)) latest FROM scope', params).fetchone())
        latest = summary.pop('latest')
        models = [dict(row) for row in db.execute(scope + f'SELECT source,model,{metrics} FROM scope GROUP BY source,model ORDER BY tokens DESC', params)]
        daily = [dict(row) for row in db.execute(scope + "SELECT date(stamp,'+4 hours') day,source,SUM(total) tokens FROM scope GROUP BY day,source ORDER BY day,source", params)]
        calendar_start = datetime.combine(day - timedelta(days=364), datetime.min.time(), SHANGHAI) + timedelta(hours=4)
        calendar_where = 'julianday(stamp)>=julianday(?) AND julianday(stamp)<=julianday(?)'
        calendar_params = [calendar_start.isoformat(), now.isoformat()]
        if source != 'all':
            calendar_where += ' AND source=?'
            calendar_params.append(source)
        calendar = [dict(row) for row in db.execute(
            f"SELECT date(stamp,'+4 hours') day,SUM(total) tokens,SUM(usd_nanos) usdNanos,COALESCE(SUM(CASE WHEN usd_nanos IS NULL THEN total ELSE 0 END),0) unpriced FROM ({events}) WHERE {calendar_where} GROUP BY day ORDER BY day", calendar_params)]
        recent = [dict(row) for row in db.execute(scope + 'SELECT stamp,source,model,total,input,cached,output,usd_nanos usdNanos FROM scope ORDER BY julianday(stamp) DESC LIMIT 30', params)]
    try:
        reporter = json.loads((path.parent / 'usage-summary.json').read_text(encoding='utf-8'))
        collector_time = datetime.fromisoformat(reporter['updated']).isoformat()
        collector_errors = int(reporter.get('scan_errors', 0))
    except (OSError, ValueError, KeyError, TypeError):
        collector_time, collector_errors = None, None
    return dict(checkedAt=now.isoformat(), collectorAt=collector_time, collectorErrors=collector_errors,
                latestAt=datetime.fromtimestamp((latest - 2440587.5) * 86400, timezone.utc).isoformat() if latest else None,
                summary=summary, models=models, daily=daily, calendar=calendar, calendarEnd=day.isoformat(), recent=recent)


class Handler(BaseHTTPRequestHandler):
    def reply(self, status, content_type, data):
        self.send_response(status)
        self.send_header('Content-Type', content_type)
        self.send_header('Content-Length', str(len(data)))
        self.send_header('Cache-Control', 'no-store')
        self.send_header('X-Content-Type-Options', 'nosniff')
        self.send_header('Cross-Origin-Resource-Policy', 'same-origin')
        self.send_header('Content-Security-Policy', "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'")
        self.end_headers()
        if self.command != 'HEAD':
            self.wfile.write(data)

    def json(self, status, data):
        self.reply(status, 'application/json; charset=utf-8', json.dumps(data, ensure_ascii=False).encode())

    def do_GET(self):
        expected = f'127.0.0.1:{self.server.server_port}'
        if self.headers.get_all('Host') != [expected] or self.headers.get('Origin', 'http://' + expected) != 'http://' + expected:
            self.json(403, {'error': '请从本机地址打开账本。'})
            return
        if self.headers.get('Sec-Fetch-Site') == 'cross-site' and self.headers.get('Sec-Fetch-Mode') != 'navigate':
            self.json(403, {'error': '请直接打开本机账本。'})
            return
        url = urlsplit(self.path)
        if url.path == '/health':
            self.json(200, {'app': APP_ID})
        elif url.path in ASSETS:
            self.server.last_active = time.monotonic()
            name, content_type = ASSETS[url.path]
            self.reply(200, content_type, (ROOT / name).read_bytes())
        elif url.path == '/api/usage':
            self.server.last_active = time.monotonic()
            query = parse_qs(url.query)
            source = query.get('source', ['all'])[0]
            period = query.get('period', ['7d'])[0]
            if source not in (*SOURCES, 'all') or period not in PERIODS:
                self.json(400, {'error': '无法识别该筛选条件。'})
                return
            try:
                payload = snapshot(self.server.db_path, source, period)
            except (sqlite3.Error, OSError):
                self.json(503, {'error': '暂时无法读取本机账本，稍后会重试。'})
            else:
                self.json(200, payload)
        else:
            self.json(404, {'error': '页面不存在。'})

    do_HEAD = do_GET

    def log_message(self, format, *args):
        pass


def main():
    arguments = ArgumentParser()
    arguments.add_argument('--db', type=Path)
    arguments.add_argument('--port', type=int, default=8765)
    arguments.add_argument('--open', action='store_true')
    arguments.add_argument('--idle-seconds', type=int, default=180)
    options = arguments.parse_args()
    url = f'http://127.0.0.1:{options.port}/'
    try:
        server = ThreadingHTTPServer(('127.0.0.1', options.port), Handler)
    except OSError as error:
        if not options.open:
            raise
        try:
            with build_opener(ProxyHandler({})).open(url + 'health', timeout=2) as response:
                existing = json.load(response)
        except (OSError, ValueError):
            raise SystemExit('本机账本端口无法使用。') from error
        if existing != {'app': APP_ID}:
            raise SystemExit('本机账本端口已被其他程序使用。')
        webbrowser.open(url)
        return
    with server:
        server.timeout = 1
        server.db_path = options.db or DATA / 'usage.sqlite3'
        server.last_active = time.monotonic()
        print(url, flush=True)
        if options.open:
            webbrowser.open(url)
        project = ROOT.parents[1]
        source = project / 'ledger' / 'usage_ledger.py'
        if not source.is_file():
            source = project / 'isla-desktop' / 'ledger' / 'usage_ledger.py'
        collector = None
        retry_at = 0
        try:
            while time.monotonic() - server.last_active < options.idle_seconds:
                now = time.monotonic()
                if options.db is None and now >= retry_at and (collector is None or collector.poll() is not None):
                    retry_at = now + 15
                    try:
                        latest = (DATA / 'usage-summary.json').stat().st_mtime
                    except OSError:
                        latest = 0
                    if time.time() - latest > 15 and source.is_file():
                        python = Path(sys.executable)
                        console = python.with_name('python.exe')
                        if python.name.lower() == 'pythonw.exe' and console.is_file():
                            python = console
                        try:
                            collector = subprocess.Popen(
                                [str(python), '-B', '-X', 'utf8', str(source), '--data', str(DATA)],
                                stdin=subprocess.PIPE, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                                creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0),
                            )
                        except OSError:
                            collector = None
                server.handle_request()
        finally:
            if collector is not None and collector.stdin is not None:
                collector.stdin.close()


if __name__ == '__main__':
    main()
