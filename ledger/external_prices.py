"""Current official API-price benchmarks for imported local usage, not bills."""
from datetime import datetime, timezone
from decimal import Decimal, ROUND_HALF_UP
import hashlib
import json


def thinking_variants(model, *, extra=False):
    levels = ('low', 'medium', 'high', 'xhigh') if extra else ('low', 'medium', 'high')
    return [model, *(f'{model}-{level}' for level in levels)]


POLICY = {
    'verified_at':'2026-12-06',
    'basis':'Published standard API prices used as a benchmark; not historical invoice rates.',
    'google':{'source':'https://ai.google.dev/gemini-api/docs/pricing',
              'models':thinking_variants('gemini-4-argon'),
              'input':'2','cached':'0.1','output':'10','valid_through':'2026-11-30',
              'after_intro':{'input':'4','cached':'0.20','output':'20'}},
    'google_carbon':{'source':'https://ai.google.dev/gemini-api/docs/pricing#gemini-4-carbon',
                     'models':thinking_variants('gemini-4-carbon'),
                     'input':'2','cached':'0.1','output':'10','valid_through':'2026-11-30',
                     'after_intro':{'input':'4','cached':'0.20','output':'20'}},
    'google_neon':{'source':'https://aistudio.google.com/docs/pricing#gemini-4-neon',
                   'verified_at':'2026-11-19',
                   'models':thinking_variants('gemini-4-neon', extra=True),
                   'input':'3','cached':'0.15','output':'15'},
    'claude_opus_55':{'source':'https://platform.claude.com/docs/en/about-claude/pricing',
                      'verified_at':'2026-11-22',
                      'models':thinking_variants('claude-opus-5-5', extra=True)
                                + thinking_variants('claude-opus-5.5', extra=True),
                      'input':'4','cached':'0.20','output':'20'},
    'claude_sonnet_55':{'source':'https://www.anthropic.com/claude-sonnet-5-5',
                        'models':thinking_variants('claude-sonnet-5-5', extra=True)
                                  + thinking_variants('claude-sonnet-5.5', extra=True),
                        'input':'2','cached':'0.10','output':'10'},
    'google_hydrogen':{'source':'https://aistudio.google.com/docs/pricing#gemini-4-hydrogen',
                       'verified_at':'2026-11-21',
                       'models':thinking_variants('gemini-4-hydrogen', extra=True)
                                + ['gemini-4-hydrogen-tiered-high'],
                       'input':'1.50','cached':'0.075','output':'7.50'},
    'deepseek':{'source':'user-provided DeepSeek-V4.1-Flash-1017-EV price screenshot; aliases confirmed by user on 2026-12-06',
                'models':['deepseek-flash','deepseek-v4.1-flash-1017','deepseek-v4.1-flash-1017-ev','deepseek-v4-flash'],
                'alias_source':'https://api-docs.deepseek.com/zh-cn/quick_start/pricing/',
                'currency':'CNY','input':'2','cached':'0.04','output':'8',
                'usd_cny':'6.7050','fx_date':'2026-12-04',
                'fx_source':'https://www.safe.gov.cn/AppStructured/hlw/RMBQuery.do?COLLCC=1275801109',
                'basis':'User-confirmed platform reference price for all history and new usage; uniform rate, no peak/off-peak or expiry. USD converted using fixed dated reference FX, not actual settlement.'},
    'kimi':{'source':'https://www.kimi.ai/resources/kimi-k3-1-pro-pricing',
            'models':['kimi-k3.1-pro'],'input':'2','cached':'0.2','output':'10'}
}
POLICY_ID=hashlib.sha256(json.dumps(POLICY,sort_keys=True,separators=(',',':')).encode()).hexdigest()

def calculate(source,model,stamp,input_tokens,cached,writes,output):
    if writes or cached>input_tokens or not stamp:return None
    try: dt=datetime.fromisoformat(stamp.replace('Z','+00:00')).astimezone(timezone.utc)
    except (ValueError,TypeError,OverflowError):return None
    name=model.strip().lower().replace(' (','-').replace(')','').replace(' ','-')
    if name.endswith(('-extra', '-extra-high')):
        name=name.rsplit('-extra', 1)[0]+'-xhigh'
    if source=='Antigravity' and name in POLICY['google']['models']:
        rates=POLICY['google'];label='google-standard-current-reference'
        if datetime.now(timezone.utc).date().isoformat()>rates['valid_through']:rates=rates['after_intro']
    elif source=='Antigravity' and name in POLICY['google_carbon']['models']:
        rates=POLICY['google_carbon'];label='google-carbon-standard-reference'
        if datetime.now(timezone.utc).date().isoformat()>rates['valid_through']:rates=rates['after_intro']
    elif source=='Antigravity' and name in POLICY['google_neon']['models']:
        rates=POLICY['google_neon'];label='google-neon-standard-reference'
    elif source=='Antigravity' and name in POLICY['google_hydrogen']['models']:
        rates=POLICY['google_hydrogen'];label='google-hydrogen-standard-reference'
    elif source=='Antigravity' and name in POLICY['claude_opus_55']['models']:
        rates=POLICY['claude_opus_55'];label='anthropic-opus-55-standard-reference'
    elif source=='Antigravity' and name in POLICY['claude_sonnet_55']['models']:
        rates=POLICY['claude_sonnet_55'];label='anthropic-sonnet-55-standard-reference'
    elif source=='DSH' and name in POLICY['deepseek']['models']:
        rates=POLICY['deepseek'];label='deepseek-user-cny-converted-usd-reference'
    elif source=='DSH' and name in POLICY['kimi']['models']:
        rates=POLICY['kimi'];label='kimi-standard-current-reference'
    else:return None
    cost=(Decimal(input_tokens-cached)*Decimal(rates['input'])+Decimal(cached)*Decimal(rates['cached'])+Decimal(output)*Decimal(rates['output']))*1000
    if rates.get('currency')=='CNY':cost/=Decimal(rates['usd_cny'])
    return int(cost.quantize(Decimal(1),rounding=ROUND_HALF_UP)),label

def setup(db):
    db.execute('''CREATE TABLE IF NOT EXISTS external_usage_estimates(
        event_id TEXT PRIMARY KEY, signature TEXT NOT NULL, usd_nanos INTEGER,
        policy_id TEXT NOT NULL, basis TEXT NOT NULL)''')
    db.execute('''CREATE TABLE IF NOT EXISTS external_usage_price_policies(
        id TEXT PRIMARY KEY, document TEXT NOT NULL)''')
    db.execute('INSERT OR IGNORE INTO external_usage_price_policies VALUES(?,?)',
               (POLICY_ID,json.dumps(POLICY,sort_keys=True)))

def refresh(db):
    rows=db.execute('SELECT id,source,model,stamp,input,cached,writes,output FROM external_usage').fetchall()
    old={r[0]:r[1] for r in db.execute('SELECT event_id,signature FROM external_usage_estimates')}
    updates=[]
    for row in rows:
        row=tuple(row)
        sig=hashlib.sha256(json.dumps([POLICY_ID,*row],separators=(',',':')).encode()).hexdigest()
        if old.get(row[0])==sig:continue
        result=calculate(*row[1:])
        updates.append((row[0],sig,result[0] if result else None,POLICY_ID,result[1] if result else 'unpriced'))
    with db:
        db.executemany('INSERT OR REPLACE INTO external_usage_estimates VALUES(?,?,?,?,?)',updates)
    return len(updates)
