"""Read local Antigravity and DSH usage without persisting conversation text.

Token conventions and stable identities follow CC Switch's agy integration and
session_usage_dsh.rs. Costs remain unknown until a suitable price is verified.
"""
import hashlib
import json
import os
import re
from pathlib import Path
import subprocess
import sqlite3
from datetime import datetime, timezone

HERE = Path(__file__).resolve().parent


def setup(db):
    db.executescript('''
        CREATE TABLE IF NOT EXISTS external_usage (
          id TEXT PRIMARY KEY, source TEXT NOT NULL, stamp TEXT NOT NULL,
          model TEXT NOT NULL, input INTEGER NOT NULL, cached INTEGER NOT NULL,
          writes INTEGER NOT NULL, output INTEGER NOT NULL, reasoning INTEGER NOT NULL,
          total INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS external_usage_stamp ON external_usage(stamp);
        CREATE TABLE IF NOT EXISTS external_usage_files (
          path TEXT PRIMARY KEY, size INTEGER NOT NULL, mtime INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS external_usage_model_rules (
          source TEXT NOT NULL, local_date TEXT NOT NULL, model TEXT NOT NULL,
          evidence TEXT NOT NULL, created_at TEXT NOT NULL,
          PRIMARY KEY(source,local_date));
        CREATE TABLE IF NOT EXISTS external_usage_model_attributions (
          event_id TEXT PRIMARY KEY, original_model TEXT NOT NULL, model TEXT NOT NULL,
          evidence TEXT NOT NULL, local_date TEXT NOT NULL, attributed_at TEXT NOT NULL);
    ''')


def stable(*parts):
    return hashlib.sha256(json.dumps(parts, ensure_ascii=True, separators=(',', ':')).encode()).hexdigest()


def count(value):
    if isinstance(value, bool) or not isinstance(value, int) or value < 0:
        raise ValueError('Invalid token count')
    return value


def safe_model(value):
    if not isinstance(value, str) or not re.fullmatch(r'[A-Za-z0-9_.() /-]{1,100}', value):
        return 'unknown'
    return value.strip() or 'unknown'


def agy_rows(path):
    session = path.parents[2].name
    steps = {}
    with path.open('rb') as stream:
        for raw in stream:
            if not raw.endswith(b'\n'):
                break
            try:
                row = json.loads(raw)
            except (ValueError, UnicodeError):
                continue
            if isinstance(row.get('step_index'), int):
                steps[row['step_index']] = row
    current_model = 'unknown'
    for step, row in sorted(steps.items()):
        if row.get('type') == 'USER_INPUT' and isinstance(row.get('content'), str):
            match = re.search(r'Model Selection`? from .*? to ([^\n`]+?)(?:\. |$)', row['content'])
            if match:
                current_model = safe_model(match.group(1).strip().strip('.'))
        if row.get('type') != 'PLANNER_RESPONSE' or row.get('status') != 'DONE' or 'input_tokens' not in row or not row.get('created_at'):
            continue
        fresh = count(row['input_tokens'])
        cached = count(row.get('cache_read_tokens', 0))
        writes = count(row.get('cache_write_tokens', 0))
        output = count(row.get('output_tokens', 0))
        if fresh + cached + writes + output == 0:
            continue
        model = safe_model(row.get('model') or current_model)
        yield (stable('antigravity', session, step), 'Antigravity', row['created_at'],
               model, fresh + cached + writes, cached, writes, output, 0,
               fresh + cached + writes + output)


def dsh_rows(path):
    if path.suffix == '.zstd':
        result = subprocess.run(['node', str(HERE / 'dsh_decode.js'), str(path)],
                                stdout=subprocess.PIPE, stderr=subprocess.PIPE, check=True,
                                creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
        content = result.stdout
    else:
        content = path.read_bytes()
    session = path.parent.name.removeprefix('session-')
    for raw in content.splitlines(keepends=True):
        if not raw.endswith(b'\n'): break
        try: row = json.loads(raw)
        except (ValueError, UnicodeError): continue
        if row.get('type') != 'assistant/message': continue
        data = row.get('data') or {}
        usage = data.get('usage')
        if not isinstance(usage, dict): continue
        message = data.get('message') or {}
        src = message.get('source') or {}
        if not isinstance(src, dict): src = {}
        fresh = count(usage.get('inputTokens', 0))
        cached = count(usage.get('cacheReadTokens', 0))
        writes = count(usage.get('cacheWriteTokens', 0))
        output = count(usage.get('outputTokens', 0))
        if fresh + cached + writes + output == 0: continue
        timestamp = row.get('time')
        if not isinstance(timestamp, int): continue
        stamp = datetime.fromtimestamp(timestamp / 1000, timezone.utc).isoformat()
        identity = message.get('id') or stable(row)
        model = safe_model(src.get('model'))
        yield (stable('dsh', session, identity), 'DSH', stamp, model,
               fresh + cached + writes, cached, writes, output, 0,
               fresh + cached + writes + output)


def inherit_parent_models(db, sources, gemini):
    """Apply user-stated inheritance only where a parent and its prior model are known."""
    parents={}
    for root in ('antigravity','antigravity-cli','antigravity-ide'):
        index=gemini/root/'conversation_summaries.db'
        try:
            if not index.exists():continue
            connection=sqlite3.connect(index.resolve().as_uri()+'?mode=ro',uri=True,timeout=0)
            try:
                for child,parent in connection.execute("SELECT conversation_id,parent_conversation_id FROM conversation_summaries WHERE parent_conversation_id<>''"):
                    if child and parent:parents.setdefault(child,parent)
            finally:connection.close()
        except (OSError, sqlite3.Error):
            continue
    if not parents:return 0
    paths={p.parents[2].name:p for p,parse in sources if parse is agy_rows}
    stored={r[0]:(r[1],r[2]) for r in db.execute("SELECT id,model,stamp FROM external_usage WHERE source='Antigravity'")}
    cache={}
    def time_of(value):
        try:return datetime.fromisoformat(value.replace('Z','+00:00')).timestamp()
        except (ValueError,TypeError,OverflowError):return None
    def rows(session):
        if session not in cache:
            try:cache[session]=list(agy_rows(paths[session])) if session in paths else []
            except (OSError,ValueError,TypeError):cache[session]=[]
        return cache[session]
    attributed=[]
    for child,parent in parents.items():
        child_rows=rows(child)
        start=min((t for t in (time_of(r[2]) for r in child_rows) if t is not None),default=None)
        if start is None:continue
        candidates=[]
        seen={child}
        while parent and parent not in seen:
            seen.add(parent)
            for row in rows(parent):
                stamp=time_of(row[2]);model=stored.get(row[0],(row[3],row[2]))[0]
                if stamp is not None and stamp<=start and model!='unknown':candidates.append((stamp,model))
            if candidates:break
            parent=parents.get(parent)
        if not candidates:continue
        model=max(candidates,key=lambda item:item[0])[1]
        for row in child_rows:
            old=stored.get(row[0])
            if old and old[0]=='unknown':attributed.append((row[0],model))
    with db:
        for event_id,model in attributed:
            db.execute('''INSERT OR IGNORE INTO external_usage_model_attributions
                SELECT id,model,?,'inherited_parent_user_policy',date(stamp,'+8 hours'),datetime('now')
                FROM external_usage WHERE id=? AND model='unknown' ''',(model,event_id))
            db.execute('''UPDATE external_usage SET model=(SELECT model FROM external_usage_model_attributions WHERE event_id=?)
                WHERE id=? AND model='unknown' AND EXISTS (SELECT 1 FROM external_usage_model_attributions WHERE event_id=?)''',(event_id,event_id,event_id))
    return len(attributed)


def scan(db, home=None):
    home = Path(home or Path.home())
    sources = []
    counts = {'files': 0, 'changed': 0, 'errors': 0}
    seen_sessions = set()
    gemini = Path(os.environ.get('ISLA_GEMINI_HOME', home / '.gemini'))
    for root in ('antigravity', 'antigravity-cli', 'antigravity-ide'):
        brain = gemini / root / 'brain'
        try:
            for path in brain.glob('*/.system_generated/logs/transcript_full.jsonl'):
                session = path.parents[2].name
                if session in seen_sessions or not path.resolve().is_relative_to(brain.resolve()):
                    continue
                seen_sessions.add(session)
                sources.append((path, agy_rows))
        except OSError:
            counts['errors'] += 1
    dsh = Path(os.environ.get('DSH_HOME', home / '.dsh')) / 'sessions'
    try:
        sources.extend((path, dsh_rows) for path in dsh.glob('*/*/session*.jsonl*') if path.name.endswith(('.jsonl', '.jsonl.zstd')))
    except OSError:
        counts['errors'] += 1
    counts['files'] = len(sources)
    for path, parse in sources:
        try:
            stat = path.stat()
            previous = db.execute('SELECT size,mtime FROM external_usage_files WHERE path=?', (str(path),)).fetchone()
            if previous and tuple(previous) == (stat.st_size, stat.st_mtime_ns): continue
            rows = list(parse(path))
            after = path.stat()
            if (stat.st_size, stat.st_mtime_ns) != (after.st_size, after.st_mtime_ns): continue
            with db:
                db.executemany('INSERT OR REPLACE INTO external_usage VALUES (?,?,?,?,?,?,?,?,?,?)', rows)
                db.execute('INSERT OR REPLACE INTO external_usage_files VALUES (?,?,?)', (str(path),stat.st_size,stat.st_mtime_ns))
            counts['changed'] += 1
        except (OSError, ValueError, TypeError, subprocess.SubprocessError):
            counts['errors'] += 1
    # User-supplied day rules fill only unknown model names, preserving stronger
    # explicit source labels and an audit trail. Beijing calendar days are used.
    with db:
        db.execute('''INSERT OR IGNORE INTO external_usage_model_attributions
            SELECT e.id,e.model,r.model,r.evidence,r.local_date,datetime('now')
            FROM external_usage e JOIN external_usage_model_rules r
              ON e.source=r.source AND date(e.stamp,'+8 hours')=r.local_date
            WHERE e.model='unknown' ''')
        db.execute('''UPDATE external_usage SET model=(
            SELECT a.model FROM external_usage_model_attributions a WHERE a.event_id=external_usage.id)
            WHERE model='unknown' AND id IN (SELECT event_id FROM external_usage_model_attributions)''')
    counts['inherited']=inherit_parent_models(db,sources,gemini)
    return counts
