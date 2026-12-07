// Fork additions to the panel (loaded by main.js; can be replaced live from %APPDATA%\PhoneBox\panel\widgets\fork.js).
//  - the calm look (styles injected below), black edges, no glow, no overview / pause buttons on the page bar
//  - the mouse wheel and the Left / Right keys turn the pages with a short slide
//  - now:     what Claude Code is doing right now (only Claude), with the task it was given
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
/* the PC card: room around the "Memory & disks" look */
.fork-pc { display: flex; flex-direction: column; gap: .5em; padding: .75em 1em .85em; }
.fork-pc .s-head { line-height: 1.3; }
/* the microphone card */
.fmic { display: flex; flex-direction: column; justify-content: center; gap: .6em; height: 100%; padding: .75em 1em; }
.fmic-head { display: flex; align-items: baseline; gap: .6em; font-size: 11px; letter-spacing: .12em; color: var(--muted); font-weight: 600; }
.fmic-state { margin-left: auto; letter-spacing: 0; font-weight: 400; color: var(--dim); }
.fmic.off .fmic-state { color: #d29a9a; }
.fmic-row { display: flex; align-items: center; gap: .8em; }
.fmic-slider { flex: 1; min-width: 0; height: 26px; accent-color: var(--accent); }
.fmic.off .fmic-slider { opacity: .35; }
.fmic-meter { height: 4px; border-radius: 2px; background: rgba(255,255,255,.06); overflow: hidden; }
.fmic-meter i { display: block; height: 100%; width: 0; border-radius: 2px; background: var(--ok); transition: width .08s linear; }
.fmic.off .fmic-meter i { width: 0 !important; }
.fmic-mute { flex: none; width: 38px; height: 38px; border-radius: 50%; display: grid; place-items: center; color: var(--muted);
  background: rgba(255,255,255,.05); border: 1px solid var(--line); }
.fmic.off .fmic-mute { color: #d29a9a; background: rgba(196,133,133,.12); border-color: rgba(196,133,133,.25); }
.fmic-mute svg { width: 18px; height: 18px; }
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
      if (!cur) {
        src.textContent = 'Claude Code'; st.textContent = ''; st.className = 'now-st'; timer.textContent = '';
        verbEl.textContent = 'Claude Code сейчас ничего не делает';
        verbEl.classList.add('quiet');
        detail.textContent = ''; where.textContent = ''; others.replaceChildren(); task.replaceChildren();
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
      others.replaceChildren(...rest.map((s) => h('div', 'o', h('span', 'now-st ' + s.status, STATE(s)), h('span', 'o-name', clip(s.title || s.project || s.name || '', 70)))));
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
        else if (kind === 'tick') { tickTimer(); if (cur) fetchConv(cur, false); }
      },
    };
  },
};

// ------------------------------------------------------------------ fork-pc: CPU / GPU / RAM, in the "Memory & disks" look
W['fork-pc'] = W.pcmini = {
  needs: ['state'],
  create(box) {
    box.classList.add('fork-pc');
    const up = h('span', 's-name');
    const list = h('div', 'meters');
    box.append(h('div', 's-head', h('span', 's-label', 'Компьютер'), up), list);
    const row = (label, color) => {
      const val = h('span', null, '—'), bar = h('i');
      const e = h('div', 'meter', h('div', 'm-row', h('span', null, label), val), h('div', 'track', bar));
      e.style.setProperty('--c', `var(${color})`);
      list.append(e);
      return { val, bar };
    };
    const cpu = row('CPU', '--cpu'), gpu = row('GPU', '--gpu'), ram = row('ОЗУ', '--ram');
    const set = (r, pct, text) => {
      r.val.textContent = text;
      r.bar.style.width = (pct == null || isNaN(pct) ? 0 : Math.max(0, Math.min(100, pct))) + '%';
    };
    const deg = (v) => (v != null ? ` · ${Math.round(v)}°` : '');
    return {
      update() {
        const s = D.state, pc = s?.pc;
        if (!pc) return;
        const sec = pc.uptimeSec || 0, d = Math.floor(sec / 86400), hr = Math.floor((sec % 86400) / 3600), m = Math.floor((sec % 3600) / 60);
        up.textContent = 'работает ' + (d ? `${d} д ${hr} ч` : hr ? `${hr} ч ${m} мин` : `${m} мин`);
        let c = null, g = null, gt = null;
        try { c = METRICS.cpu.val(s); } catch (_) {}
        try { g = METRICS.gpu.val(s); gt = (gpusOf(s) || []).find((x) => !x.integrated)?.temp ?? (gpusOf(s) || [])[0]?.temp; } catch (_) {}
        set(cpu, c, c == null ? '—' : `${Math.round(c)}%${deg(pc.cpuTemp)}`);
        set(gpu, g, g == null ? '—' : `${Math.round(g)}%${deg(gt)}`);
        set(ram, pc.ramTotalGb ? (pc.ramUsedGb / pc.ramTotalGb) * 100 : null,
          pc.ramTotalGb ? `${pc.ramUsedGb.toFixed(1)} / ${Math.round(pc.ramTotalGb)} ГБ` : '—');
      },
    };
  },
};

// ------------------------------------------------------------------ microphone: the note and the card share one reading
const MIC_ON_SVG = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="9" y="2" width="6" height="12" rx="3"/><path d="M5 10v2a7 7 0 0 0 14 0v-2M12 19v3"/></svg>';
const MIC_OFF_SVG = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M9 9v3a3 3 0 0 0 5.1 2.1M15 9.3V5a3 3 0 0 0-5.9-.7"/><path d="M19 10v2a7 7 0 0 1-.7 3M5 10v2a7 7 0 0 0 12 5"/><path d="M12 19v3M3 3l18 18"/></svg>';
let micState = null; // { muted, volume, name }
const micListeners = new Set();
const micEmit = () => { for (const f of micListeners) f(micState); };

const note = h('div', null);
note.id = 'fork-mic';
note.innerHTML = MIC_OFF_SVG + '<span>Микрофон выключен</span>';
note.hidden = true;
document.body.append(note);
// not on the main page: its microphone card says it already
const onHome = () => (pages[curPage]?.id || '') === 'home' || curPage === 0;
const showNote = () => { note.hidden = micState?.muted !== true || onHome(); };
micListeners.add(showNote);
setInterval(showNote, 400);

async function checkMic() {
  if (document.hidden) return;
  try { micState = await api('/fork/mic', 'GET', 4000); micEmit(); } catch (_) { /* keep it as it was */ }
}
setInterval(checkMic, 1500);
setTimeout(checkMic, 800);

async function setMic(q) {
  try { micState = await api('/fork/mic?' + q, 'POST', 4000); micEmit(); } catch (_) {}
}

W['fork-mic'] = {
  needs: ['tick'],
  create(box) {
    const state = h('span', 'fmic-state');
    const slider = h('input', 'fmic-slider');
    slider.type = 'range'; slider.min = '0'; slider.max = '100'; slider.step = '1';
    const mute = h('button', 'fmic-mute');
    const level = h('i');
    const root = h('div', 'fmic', h('div', 'fmic-head', h('span', null, 'МИКРОФОН'), state), h('div', 'fmic-row', slider, mute),
      h('div', 'fmic-meter', level));
    box.append(root);
    let dragging = false, sendTimer = 0;
    slider.addEventListener('input', () => {
      dragging = true;
      clearTimeout(sendTimer);
      sendTimer = setTimeout(() => setMic('volume=' + slider.value), 120);
    });
    slider.addEventListener('change', () => { dragging = false; setMic('volume=' + slider.value); });
    mute.addEventListener('click', () => setMic('muted=' + (micState?.muted ? 'false' : 'true')));
    let seen = false;
    const show = (m) => {
      if (root.isConnected) seen = true;
      else if (seen) { micListeners.delete(show); return; } // the layout was rebuilt without this card
      if (!m) { state.textContent = 'нет данных'; return; }
      const off = m.muted === true;
      root.classList.toggle('off', off);
      state.textContent = off ? 'выключен' : (m.name || '').replace(/^Микрофон\s*\((.*)\)$/, '$1');
      mute.innerHTML = off ? MIC_OFF_SVG : MIC_ON_SVG;
      if (!dragging && m.volume != null) slider.value = String(m.volume);
    };
    micListeners.add(show);
    show(micState);
    // the voice level, ~10 times a second while this card is on the page on screen
    let polling = false;
    const pollLevel = async () => {
      if (polling) return;
      polling = true;
      try {
        while (root.isConnected && !document.hidden && micState?.id && root.closest('.page') === document.querySelectorAll('.page')[curPage]) {
          try {
            const d = await api('/controls/levels', 'GET', 2000);
            const peak = (d?.devices || []).find((x) => x.id === micState.id)?.peak ?? 0;
            level.style.width = Math.min(100, Math.sqrt(Math.max(0, peak)) * 100) + '%';
          } catch (_) { await new Promise((r) => setTimeout(r, 1000)); }
          await new Promise((r) => setTimeout(r, 90));
        }
      } finally { polling = false; level.style.width = '0'; }
    };
    return { update() { pollLevel(); } };
  },
};
