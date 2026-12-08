from contextlib import closing
import json
from pathlib import Path
import sqlite3
import tempfile
import threading
import time
import unittest
from urllib.error import HTTPError
from urllib.request import ProxyHandler, Request, build_opener

import server as ledger


class LiveLedgerTest(unittest.TestCase):
    def test_running_server_reads_new_commits_and_filters_by_source(self):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / 'usage.sqlite3'
            with closing(sqlite3.connect(path)) as writer:
                writer.execute('PRAGMA journal_mode=WAL')
                writer.executescript('''
                    CREATE TABLE events(stamp,model,input,cached,output,total,usd_nanos);
                    CREATE TABLE external_usage(id,source,stamp,model,input,cached,output,total);
                    CREATE TABLE external_usage_estimates(event_id,usd_nanos);
                    INSERT INTO events VALUES('2026-11-19T02:00:00Z','codex',10,3,2,12,1000);
                    INSERT INTO external_usage VALUES(1,'DSH','2026-11-19T02:00:00Z','deepseek-flash',5,2,1,6);
                    INSERT INTO external_usage VALUES(2,'Antigravity','2026-11-19T03:00:00Z','argon',20,10,5,25);
                    INSERT INTO external_usage_estimates VALUES(2,4000);
                ''')
                with ledger.ThreadingHTTPServer(('127.0.0.1', 0), ledger.Handler) as server:
                    server.db_path = path
                    server.last_active = time.monotonic()
                    thread = threading.Thread(target=server.serve_forever)
                    thread.start()
                    try:
                        url = f'http://127.0.0.1:{server.server_port}'
                        client = build_opener(ProxyHandler({}))

                        def fetch(path):
                            with client.open(url + path, timeout=4) as response:
                                return json.load(response)

                        with client.open(url + '/', timeout=4) as response:
                            self.assertIn('Antigravity', response.read().decode('utf-8'))
                        all_usage = fetch('/api/usage?period=all')
                        self.assertEqual(all_usage['summary']['tokens'], 43)
                        self.assertEqual(all_usage['summary']['unpriced'], 6)
                        self.assertEqual(sum(r['tokens'] for r in all_usage['calendar']), 43)
                        self.assertEqual(sum(r['usdNanos'] or 0 for r in all_usage['calendar']), 5000)
                        self.assertEqual(sum(r['unpriced'] for r in all_usage['calendar']), 6)
                        filtered = fetch('/api/usage?period=all&source=Antigravity')
                        self.assertEqual(filtered['summary']['usdNanos'], 4000)
                        self.assertEqual(sum(r['tokens'] for r in filtered['calendar']), 25)
                        self.assertEqual([r['model'] for r in filtered['models']], ['argon'])
                        writer.execute("INSERT INTO external_usage VALUES(3,'DSH','2026-11-19T03:00:00Z','second',8,1,2,10)")
                        writer.commit()
                        self.assertEqual(fetch('/api/usage?period=all&source=DSH')['summary']['tokens'], 16)
                        with self.assertRaises(HTTPError) as result:
                            client.open(Request(url + '/api/usage', headers={'Origin':'https://example.test'}), timeout=4)
                        self.assertEqual(result.exception.code, 403)
                    finally:
                        server.shutdown()
                        thread.join()


if __name__ == '__main__':
    unittest.main()
