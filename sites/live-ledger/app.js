const element = id => document.getElementById(id);
const number = new Intl.NumberFormat('zh-CN');
const compact = new Intl.NumberFormat('zh-CN', {notation: 'compact', maximumFractionDigits: 2});
const dollars = new Intl.NumberFormat('en-US', {style: 'currency', currency: 'USD', maximumFractionDigits: 4});
const time = new Intl.DateTimeFormat('zh-CN', {
  timeZone: 'Asia/Shanghai', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false,
});
let source = 'all';
let activeRequest;

const money = nanos => nanos == null ? '—' : dollars.format(nanos / 1e9);
const model = name => name === 'unknown' ? '未识别' : name;
const formattedTime = stamp => stamp ? time.format(new Date(stamp)) : '—';

function table(id, rows, columns, values) {
  const body = element(id);
  const fragment = document.createDocumentFragment();
  if (!rows.length) {
    const cell = fragment.appendChild(document.createElement('tr')).insertCell();
    cell.className = 'empty';
    cell.colSpan = columns;
    cell.textContent = '这段时间没有用量记录。';
  }
  for (const row of rows) {
    const target = fragment.appendChild(document.createElement('tr'));
    for (const value of values(row)) target.insertCell().textContent = value;
  }
  body.replaceChildren(fragment);
}

let calendarKey;
function trend(rows, end) {
  const key = JSON.stringify([rows, end]);
  if (calendarKey === key) return;
  calendarKey = key;
  const target = element('trend');
  const tooltip = element('heatmap-tooltip');
  tooltip.hidden = true;
  const grouped = new Map(rows.map(row => [row.day, row]));
  const last = new Date(end + 'T00:00:00Z');
  const first = new Date(last); first.setUTCDate(first.getUTCDate() - 364);
  const start = new Date(first); start.setUTCDate(start.getUTCDate() - start.getUTCDay());
  const fragment = document.createDocumentFragment();
  for (const metric of ['usdNanos', 'tokens']) {
    const isMoney = metric === 'usdNanos';
    const section = fragment.appendChild(document.createElement('section'));
    section.className = 'calendar ' + (isMoney ? 'calendar-money' : 'calendar-tokens');
    const header = section.appendChild(document.createElement('div')); header.className = 'calendar-heading';
    const heading = header.appendChild(document.createElement('h3'));
    heading.textContent = isMoney ? '每日参考费用' : '每日 Token';
    const total = rows.reduce((sum, row) => sum + (row[metric] || 0), 0);
    header.appendChild(document.createElement('span')).textContent = '近一年合计 ' + (isMoney ? money(total) : compact.format(total) + ' Token');
    const scroll = section.appendChild(document.createElement('div')); scroll.className = 'calendar-scroll';
    const grid = scroll.appendChild(document.createElement('div')); grid.className = 'calendar-grid';
    const weeks = Math.floor((last - start) / 86400000 / 7) + 1;
    grid.style.setProperty('--weeks', weeks);
    const months = grid.appendChild(document.createElement('div')); months.className = 'calendar-months';
    const weekdays = grid.appendChild(document.createElement('div')); weekdays.className = 'calendar-weekdays';
    for (const label of ['日', '一', '二', '三', '四', '五', '六']) weekdays.appendChild(document.createElement('span')).textContent = label;
    const cells = grid.appendChild(document.createElement('div')); cells.className = 'calendar-cells';
    const max = Math.max(1, ...rows.map(row => row[metric] || 0));
    let previousMonth = '';
    for (let index = 0; index < weeks * 7; index++) {
      const date = new Date(start); date.setUTCDate(start.getUTCDate() + index);
      const day = date.toISOString().slice(0, 10);
      if (index % 7 === 0) {
        const monthKey = day.slice(0, 7);
        const label = months.appendChild(document.createElement('span'));
        if (index > 0 && monthKey !== previousMonth) label.textContent = date.getUTCMonth() + 1 + '月';
        previousMonth = monthKey;
      }
      if (date < first || date > last) {
        const blank = cells.appendChild(document.createElement('span')); blank.className = 'calendar-blank'; continue;
      }
      const row = grouped.get(day);
      const value = row?.[metric] || 0;
      const cell = cells.appendChild(document.createElement('button'));
      cell.type = 'button'; cell.className = 'calendar-cell';
      cell.dataset.level = value > 0 ? String(Math.min(4, Math.ceil(Math.sqrt(value / max) * 4))) : '0';
      const amount = isMoney ? (row && row.usdNanos == null ? '尚未计价' : money(value)) : number.format(value) + ' Token';
      const text = day + ' · ' + amount + (isMoney && row?.unpriced ? '（另有 ' + number.format(row.unpriced) + ' Token 未计价）' : '');
      cell.setAttribute('aria-label', text);
      const show = () => {
        tooltip.textContent = text; tooltip.hidden = false;
        cell.setAttribute('aria-describedby', 'heatmap-tooltip');
        const rect = cell.getBoundingClientRect();
        tooltip.style.left = Math.max(8, Math.min(rect.left + rect.width / 2 - tooltip.offsetWidth / 2, window.innerWidth - tooltip.offsetWidth - 8)) + 'px';
        tooltip.style.top = (rect.top > tooltip.offsetHeight + 16 ? rect.top - tooltip.offsetHeight - 8 : rect.bottom + 8) + 'px';
      };
      const hide = () => { tooltip.hidden = true; cell.removeAttribute('aria-describedby'); };
      cell.addEventListener('pointerenter', show); cell.addEventListener('pointerleave', hide);
      cell.addEventListener('focus', show); cell.addEventListener('blur', hide); cell.addEventListener('click', show);
      cell.addEventListener('keydown', event => { if (event.key === 'Escape') hide(); });
    }
    const legend = section.appendChild(document.createElement('div')); legend.className = 'calendar-legend';
    legend.appendChild(document.createElement('span')).textContent = '少';
    for (let level = 0; level <= 4; level++) { const swatch = legend.appendChild(document.createElement('i')); swatch.className = 'calendar-cell'; swatch.dataset.level = level; swatch.setAttribute('aria-hidden', 'true'); }
    legend.appendChild(document.createElement('span')).textContent = '多';
    requestAnimationFrame(() => { scroll.scrollLeft = scroll.scrollWidth; });
  }
  target.replaceChildren(fragment);
}
window.addEventListener('scroll', () => { element('heatmap-tooltip').hidden = true; }, true);

function render(data) {
  const {summary, checkedAt, collectorAt, collectorErrors, latestAt} = data;
  const behind = collectorAt && Date.parse(checkedAt) - Date.parse(collectorAt) > 60000;
  const status = element('status');
  status.textContent = behind ? '桌宠账本暂未更新' : collectorErrors ? '部分日志读取异常' : '本机账本已连接';
  status.toggleAttribute('data-error', Boolean(behind || collectorErrors));
  element('updated').textContent = `最近读取 ${formattedTime(checkedAt)} · 最新记录 ${formattedTime(latestAt)}`;
  element('tokens').textContent = number.format(summary.tokens ?? 0);
  element('requests').textContent = `${number.format(summary.requests)} 条用量事件`;
  element('cost').textContent = money(summary.usdNanos);
  element('unpriced').textContent = summary.unpriced ? `${number.format(summary.unpriced)} Token 尚未计价` : '已计价部分';
  element('hit').textContent = summary.input ? `${(summary.cached / summary.input * 100).toFixed(1)}%` : '—';
  element('cached').textContent = `${number.format(summary.cached ?? 0)} Token 命中缓存`;
  trend(data.calendar, data.calendarEnd);
  table('models', data.models, 5, row => [row.source, model(row.model), number.format(row.requests), number.format(row.tokens), money(row.usdNanos)]);
  table('recent', data.recent, 7, row => [formattedTime(row.stamp), row.source, model(row.model), number.format(row.input), number.format(row.cached), number.format(row.output), money(row.usdNanos)]);
}

async function refresh() {
  activeRequest?.abort();
  const controller = new AbortController();
  activeRequest = controller;
  const query = new URLSearchParams({source, period: element('period').value});
  try {
    const response = await fetch(`/api/usage?${query}`, {signal: AbortSignal.any([controller.signal, AbortSignal.timeout(8000)])});
    if (!response.ok) throw new Error('无法读取本机账本');
    const data = await response.json();
    if (activeRequest === controller) render(data);
  } catch {
    if (activeRequest !== controller || controller.signal.aborted) return;
    const status = element('status');
    status.textContent = '暂时无法读取账本，稍后重试';
    status.setAttribute('data-error', '');
  } finally {
    if (activeRequest === controller) activeRequest = undefined;
  }
}

for (const button of element('sources').querySelectorAll('button')) {
  button.addEventListener('click', () => {
    source = button.dataset.source;
    for (const item of element('sources').querySelectorAll('button')) item.setAttribute('aria-pressed', String(button === item));
    refresh();
  });
}
element('period').addEventListener('change', refresh);
element('refresh').addEventListener('click', refresh);
document.addEventListener('visibilitychange', () => {
  if (!document.hidden) refresh();
});
setInterval(() => { if (!activeRequest && !document.hidden) refresh(); }, 10000);
refresh();
