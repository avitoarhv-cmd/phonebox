// Fork additions to the panel (loaded by main.js; can be replaced live from %APPDATA%\PhoneBox\panel\widgets\fork.js).
//  - the calm look (styles injected below), black edges, no glow, no overview / pause buttons on the page bar
//  - the mouse wheel and the Left / Right keys turn the pages with a short slide
//  - now:     what Claude Code is doing right now (only Claude), with the task it was given, and the desktop app
//  - fork-pc: CPU, GPU and RAM in one quiet card (types starting with "fork-" need no catalog entry in the agent)
//  - a small "microphone off" note at the bottom right while the microphone is muted
import { D, METRICS, api, cfg, curPage, goPage, gpusOf, h, pages } from '../main.js';
import { W } from '../registry.js';

// ------------------------------------------------------------------ look
const CSS = `
body[data-theme="calm"] {
  --bg: #000; --card-rgb: 255, 255, 255; --card-alpha: .035; --card-hi: rgba(255,255,255,.06); --line: rgba(255,255,255,.045);
  --text: #e4e6ea; --muted: #8b9099; --dim: #565b63;
  --cpu: #8fb0c0; --gpu: #9fb592; --ram: #ab9fc6; --net: #c4ab86;
  --ok: #86ad91; --err: #c48585; --warn: #c9ab77; --info: #8fa8c4;
  --accent: #9aa6b4;
  --pad-l: 7px; --pad-r: 7px;
}
body[data-theme="calm"]::before { display: none !important; }
body[data-theme="calm"] .page { padding: 7px var(--pad-r) 16px var(--pad-l); }
body[data-theme="calm"] .grid { gap: 7px; }
body[data-theme="calm"] .card { border-radius: 18px; border-color: var(--line); box-shadow: none !important; }
body[data-theme="calm"] .w-title { color: var(--muted); font-weight: 600; letter-spacing: .14em; }
/* page bar: plain small dots, no glow, no overview / pause buttons */
#dots .page-all, #dots .page-pause { display: none !important; }
#dots i, #dots i.on { box-shadow: none !important; filter: none !important; }
body[data-theme="calm"] #dots i { background: rgba(255,255,255,.16); }
body[data-theme="calm"] #dots i.on { background: rgba(255,255,255,.55); }
*:focus, *:focus-visible { outline: none !important; }
#dots .dot:focus-visible i { box-shadow: none !important; }
#dots .dot.on, #dots .dot { background: transparent !important; box-shadow: none !important; }
/* the clock's status line: only the charge, the bolt in grey */
.bat-only { color: var(--muted); font-variant-numeric: tabular-nums; filter: grayscale(1) brightness(1.1); }
/* the "now" card */
.now-w { display: flex; flex-direction: column; gap: .3em; padding: 1.1em 1.3em; overflow: hidden; font-size: clamp(11px, 3.2cqmin, 18px); }
.now-head { display: flex; align-items: center; gap: .8em; font-size: .9em; color: var(--muted); }
.now-src { padding: .15em .7em; border-radius: 999px; background: rgba(255,255,255,.055); color: var(--text); }
.now-st { white-space: nowrap; }
.now-st::before { content: ''; display: inline-block; width: .55em; height: .55em; border-radius: 50%; background: var(--dim); margin-right: .45em; vertical-align: .05em; }
.now-st.busy::before { background: var(--ok); }
.now-st.waiting::before { background: var(--warn); }
.now-st.failed::before { background: var(--err); }
.now-time { margin-left: auto; font-variant-numeric: tabular-nums; }
.now-verb { margin-top: .5em; font-size: 2.3em; font-weight: 500; line-height: 1.12; color: var(--text); }
.now-verb.quiet { font-size: 1.4em; font-weight: 400; color: var(--muted); }
.now-detail { font-size: 1.1em; color: var(--muted); font-family: ui-monospace, "Cascadia Mono", Consolas, monospace; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.now-task { margin-top: auto; padding-top: .7em; border-top: 1px solid var(--line); color: var(--muted); font-size: .95em; line-height: 1.35;
  display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; }
.now-task b { color: var(--dim); font-weight: 500; margin-right: .5em; }
.now-task:empty { display: none; }
.now-where { font-size: .85em; color: var(--dim); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.now-others { display: flex; flex-direction: column; gap: .25em; font-size: .85em; color: var(--muted); }
.now-others:empty { display: none; }
.now-others .o { display: flex; gap: .8em; align-items: center; min-width: 0; }
.now-others .o-name { flex: 1; min-width: 0; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
/* the PC card */
.pcm { display: grid; grid-template-columns: repeat(3, 1fr); height: 100%; padding: 0 .4em; font-size: clamp(10px, 9cqh, 17px); }
.pcm-c { display: flex; flex-direction: column; justify-content: center; gap: .35em; padding: 0 1em; min-width: 0; }
.pcm-c + .pcm-c { border-left: 1px solid var(--line); }
.pcm-top { display: flex; align-items: baseline; gap: .6em; }
.pcm-l { font-size: .78em; letter-spacing: .14em; color: var(--muted); }
.pcm-v { margin-left: auto; font-size: 1.9em; font-weight: 300; color: var(--text); font-variant-numeric: tabular-nums; line-height: 1; }
.pcm-v small { font-size: .5em; color: var(--muted); margin-left: .1em; }
.pcm-bar { height: 3px; border-radius: 2px; background: rgba(255,255,255,.06); overflow: hidden; }
.pcm-bar i { display: block; height: 100%; width: 0; border-radius: 2px; background: var(--c); transition: width .6s ease; }
.pcm-s { font-size: .75em; color: var(--dim); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
/* microphone off */
#fork-mic { position: fixed; bottom: 4px; right: 12px; z-index: 40; display: flex; align-items: center; gap: 6px;
  padding: 3px 11px 3px 9px; border-radius: 999px; background: rgba(196,133,133,.13); color: #d29a9a; font-size: 12px; letter-spacing: .02em;
  pointer-events: none; transition: opacity .25s; }
#fork-mic[hidden] { display: flex !important; opacity: 0; }
#fork-mic svg { width: 13px; height: 13px; }
`;
const style = document.createElement('style');
style.textContent = CSS;
document.head.append(style);

// ------------------------------------------------------------------ pages: wheel and arrows, with a short slide
let turning = false, lastTurn = 0;
function turn(dir) {
  const n = pages.length;
  if (n < 2 || turning) return;
  const now = Date.now();
  if (now - lastTurn < 380) return; // one wheel notch, one page
  lastTurn = now;
  const to = (curPage + dir + n) % n;
  const pager = document.getElementById('pager');
  if (!pager || typeof pager.animate !== 'function') { goPage(to, true); return; }
  turning = true;
  const at = (s) => `translateX(${s * 6}%)`;
  const out = pager.animate([{ transform: 'none', opacity: 1 }, { transform: at(-dir), opacity: 0 }],
    { duration: 130, easing: 'cubic-bezier(.4,0,1,1)', fill: 'forwards' });
  out.onfinish = () => {
    goPage(to, true);
    const back = pager.animate([{ transform: at(dir), opacity: 0 }, { transform: 'none', opacity: 1 }],
      { duration: 220, easing: 'cubic-bezier(0,0,.2,1)' });
    out.cancel();
    back.onfinish = back.oncancel = () => { turning = false; };
  };
}
window.addEventListener('wheel', (e) => {
  // a list that can scroll keeps the wheel
  for (let el = e.target; el && el !== document.body; el = el.parentElement)
    if (el.scrollHeight > el.clientHeight + 4 && /(auto|scroll)/.test(getComputedStyle(el).overflowY)) return;
  e.preventDefault();
  const d = Math.abs(e.deltaY) >= Math.abs(e.deltaX) ? e.deltaY : e.deltaX;
  if (d) turn(d > 0 ? 1 : -1);
}, { passive: false, capture: true });
window.addEventListener('keydown', (e) => {
  if (e.key !== 'ArrowLeft' && e.key !== 'ArrowRight') return;
  const t = e.target;
  if (t && (t.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(t.tagName))) return;
  e.preventDefault();
  e.stopImmediatePropagation();
  turn(e.key === 'ArrowRight' ? 1 : -1);
}, { capture: true });

// ------------------------------------------------------------------ now: Claude Code right now
const STATE = (s) => s.status === 'busy' ? 'Работает' : s.status === 'waiting' ? 'Ждёт тебя'
  : s.status === 'failed' || s.outcome === 'failed' ? 'Ошибка'
  : s.status === 'completed' || s.outcome === 'completed' ? 'Готово' : s.status === 'stopped' ? 'Остановлен' : 'Простаивает';
const FILE_TOOLS = new Set(['Read', 'Edit', 'MultiEdit', 'Write', 'NotebookEdit']);
function verb(tool) {
  if (!tool) return '';
  if (tool === 'Read') return 'Читает файл';
  if (FILE_TOOLS.has(tool)) return 'Правит файл';
  if (/^(Bash|PowerShell)$/i.test(tool)) return 'Выполняет команду';
  if (/^(Grep|Glob|LS)$/i.test(tool)) return 'Ищет в коде';
  if (/^Web(Fetch|Search)$/.test(tool)) return 'Смотрит в интернете';
  if (tool === 'Task' || tool === 'Agent') return 'Работает субагент';
  if (tool === 'TodoWrite') return 'Обновляет план';
  if (tool === 'Skill') return 'Читает скилл';
  if (tool === 'AskUserQuestion') return 'Задаёт вопрос';
  if (tool.startsWith('mcp__')) return 'Инструмент · ' + tool.slice(5).split('__').pop();
  return tool;
}
const clip = (s, n) => (s && s.length > n ? s.slice(0, n - 1) + '…' : s || '');
const base = (p) => String(p).split(/[\\/]/).filter(Boolean).pop() || p;
const two = (n) => String(n).padStart(2, '0');
const clock = (ms) => { const s = Math.max(0, Math.floor(ms / 1000)), hr = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60); return hr ? `${hr}:${two(m)}:${two(s % 60)}` : `${m}:${two(s % 60)}`; };
const RANK = { busy: 0, waiting: 1 };

W.now = {
  needs: ['work', 'tick'],
  create(box, { o }) {
    const only = o.tools || ['claude'];
    box.classList.add('now-w');
    const src = h('span', 'now-src'), st = h('span', 'now-st'), timer = h('span', 'now-time');
    const verbEl = h('div', 'now-verb'), detail = h('div', 'now-detail'), where = h('div', 'now-where');
    const others = h('div', 'now-others'), task = h('div', 'now-task');
    box.append(h('div', 'now-head', src, st, timer), verbEl, detail, where, others, task);
    let cur = null, conv = null, convFor = null, asked = 0, busy = false;
    let app = null, appAsked = 0; // the Claude desktop app: { running, busy }
    const fetchApp = async () => {
      if (Date.now() - appAsked < 3000) return;
      appAsked = Date.now();
      try { app = await api('/fork/claude-desktop', 'GET', 4000); render(); } catch (_) {}
    };

    const list = () => (D.work?.sessions || []).filter((s) => only.includes(s.tool))
      .sort((a, b) => (RANK[a.status] ?? 2) - (RANK[b.status] ?? 2) || (b.since || 0) - (a.since || 0));

    const fetchConv = async (s, force) => {
      if (busy || s.tool !== 'claude' || cfg.claude?.shareConversation !== true) return;
      if (!force && Date.now() - asked < (s.status === 'busy' ? 2500 : 15000)) return;
      busy = true; asked = Date.now();
      try {
        const d = await api('/work/conversation?id=' + encodeURIComponent(s.id), 'GET', 5000);
        if (cur?.id === s.id) { conv = d; convFor = s.id; render(); }
      } catch (_) { /* keep the last one */ } finally { busy = false; }
    };

    const render = () => {
      const all = list();
      const prev = cur?.id;
      cur = all[0] || null;
      const appLine = app?.running ? h('div', 'o', h('span', 'now-st ' + (app.busy ? 'busy' : ''), app.busy ? 'Работает' : 'Открыт'), h('span', 'o-name', 'Приложение Claude')) : null;
      if (!cur) {
        timer.textContent = ''; detail.textContent = ''; where.textContent = ''; others.replaceChildren(); task.replaceChildren();
        if (app?.running) {
          src.textContent = 'Приложение Claude';
          st.textContent = app.busy ? 'Работает' : 'Открыто';
          st.className = 'now-st ' + (app.busy ? 'busy' : '');
          verbEl.classList.toggle('quiet', !app.busy);
          verbEl.textContent = app.busy ? 'Claude отвечает или выполняет задачу' : 'Claude ждёт';
          detail.textContent = '';
          where.textContent = 'Что именно происходит в чате приложения, снаружи не видно';
        } else {
          src.textContent = 'Claude'; st.textContent = ''; st.className = 'now-st';
          verbEl.textContent = 'Claude сейчас ничего не делает';
          verbEl.classList.add('quiet');
        }
        return;
      }
      if (prev !== cur.id) { conv = null; fetchConv(cur, true); }
      verbEl.classList.remove('quiet');
      src.textContent = 'Claude Code';
      st.textContent = STATE(cur);
      st.className = 'now-st ' + (cur.status || '');
      const steps = convFor === cur.id ? conv?.steps || [] : [];
      const step = steps.find((x) => x.running) || steps[steps.length - 1] || null;
      if (cur.status === 'waiting') {
        verbEl.textContent = 'Ждёт твоего ответа';
        detail.textContent = clip(cur.waitingFor || '', 160);
      } else if (cur.status === 'busy') {
        verbEl.textContent = verb(step?.tool) || 'Думает…';
        const d = step?.detail || '';
        detail.textContent = clip(FILE_TOOLS.has(step?.tool) ? base(d) : d, 160);
      } else {
        verbEl.textContent = STATE(cur);
        detail.textContent = '';
      }
      where.textContent = [cur.title, cur.project].filter(Boolean).filter((v, i, a) => a.indexOf(v) === i).join(' · ');
      const msgs = convFor === cur.id ? conv?.messages || [] : [];
      const lastUser = [...msgs].reverse().find((m) => m.role === 'user');
      task.replaceChildren(...(lastUser ? [h('b', null, 'Задача'), clip(lastUser.text.replace(/\s+/g, ' ').trim(), 220)] : []));
      const rest = all.slice(1).filter((s) => s.status === 'busy' || s.status === 'waiting').slice(0, 2);
      others.replaceChildren(...rest.map((s) => h('div', 'o', h('span', 'now-st ' + s.status, STATE(s)), h('span', 'o-name', clip(s.title || s.project || s.name || '', 70)))),
        ...(appLine ? [appLine] : []));
      tickTimer();
    };

    const tickTimer = () => {
      if (!cur) return;
      const from = cur.status === 'busy' ? (cur.turnStartedAt || cur.since) : cur.since;
      timer.textContent = from ? clock(Date.now() - from) + (cur.status === 'busy' ? '' : ' назад') : '';
    };

    return {
      update(kind) {
        if (kind === 'work') render();
        else if (kind === 'tick') { tickTimer(); if (cur) fetchConv(cur, false); if (box.isConnected) fetchApp(); }
      },
    };
  },
};

// ------------------------------------------------------------------ pcmini: CPU / GPU / RAM in one card
W['fork-pc'] = W.pcmini = {
  needs: ['state'],
  create(box) {
    const cols = [
      { key: 'cpu', label: 'CPU', pct: (s) => METRICS.cpu.val(s), sub: (s) => s.pc?.cpuTemp != null ? Math.round(s.pc.cpuTemp) + '°' : '' },
      { key: 'gpu', label: 'GPU', pct: (s) => METRICS.gpu.val(s), sub: (s) => { const g = (gpusOf(s) || [])[0]; return g?.temp != null ? Math.round(g.temp) + '°' : ''; } },
      { key: 'ram', label: 'RAM', pct: (s) => METRICS.ram.pct(s), sub: (s) => s.pc?.ramTotalGb ? `${(s.pc.ramUsedGb).toFixed(1)} / ${Math.round(s.pc.ramTotalGb)} ГБ` : '' },
    ].map((c) => {
      const v = h('span', 'pcm-v', '—'), bar = h('i'), sub = h('div', 'pcm-s');
      const el = h('div', 'pcm-c', h('div', 'pcm-top', h('span', 'pcm-l', c.label), v), h('div', 'pcm-bar', bar), sub);
      el.style.setProperty('--c', `var(--${c.key})`);
      return { ...c, v, bar, sub, el };
    });
    box.append(h('div', 'pcm', ...cols.map((c) => c.el)));
    return {
      update() {
        const s = D.state;
        if (!s) return;
        for (const c of cols) {
          let p = null;
          try { p = c.pct(s); } catch (_) {}
          if (p == null || isNaN(p)) { c.v.textContent = '—'; c.bar.style.width = '0'; }
          else { c.v.replaceChildren(String(Math.round(p)), h('small', null, '%')); c.bar.style.width = Math.max(0, Math.min(100, p)) + '%'; }
          let sub = '';
          try { sub = c.sub(s) || ''; } catch (_) {}
          c.sub.textContent = sub;
        }
      },
    };
  },
};

// ------------------------------------------------------------------ microphone off
const MIC_SVG = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M9 9v3a3 3 0 0 0 5.1 2.1M15 9.3V5a3 3 0 0 0-5.9-.7"/><path d="M19 10v2a7 7 0 0 1-.7 3M5 10v2a7 7 0 0 0 12 5"/><path d="M12 19v3M3 3l18 18"/></svg>';
const mic = h('div', null);
mic.id = 'fork-mic';
mic.innerHTML = MIC_SVG + '<span>Микрофон выключен</span>';
mic.hidden = true;
document.body.append(mic);
async function checkMic() {
  if (document.hidden) return;
  try {
    const d = await api('/fork/mic', 'GET', 4000);
    mic.hidden = d?.muted !== true;
  } catch (_) { /* keep it as it was */ }
}
setInterval(checkMic, 1500);
setTimeout(checkMic, 800);
