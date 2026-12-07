// Fork widgets.
//  - now: what the AI coding session that matters most is doing right now, in one quiet card: the tool it comes from,
//    its state, the current step in plain words and the file or command, and a short line for any other live session.
import { D, api, cfg, h } from '../main.js';
import { W } from '../registry.js';

const SOURCE = {
  claude: 'Claude Code', codex: 'Codex', cursor: 'Cursor', opencode: 'OpenCode', antigravity: 'Antigravity',
  grok: 'Grok', workbuddy: 'WorkBuddy', pi: 'Pi', 'gentle-shell': 'Gentle Shell', vibe: 'Mistral Vibe',
};
const RANK = { busy: 0, waiting: 1 };

const STATE = (s) => s.status === 'busy' ? 'Работает' : s.status === 'waiting' ? 'Ждёт тебя'
  : s.status === 'failed' || s.outcome === 'failed' ? 'Ошибка'
  : s.status === 'completed' || s.outcome === 'completed' ? 'Готово' : s.status === 'stopped' ? 'Остановлен' : 'Простаивает';

const FILE_TOOLS = new Set(['Read', 'Edit', 'MultiEdit', 'Write', 'NotebookEdit']);
function verb(tool) {
  if (!tool) return '';
  if (tool === 'Read') return 'Читает файл';
  if (FILE_TOOLS.has(tool)) return 'Правит файл';
  if (/^(Bash|PowerShell|shell|exec|exec_command|local_shell)$/i.test(tool)) return 'Выполняет команду';
  if (/^(Grep|Glob|LS|search|find)$/i.test(tool)) return 'Ищет в коде';
  if (/^Web(Fetch|Search)$/.test(tool)) return 'Смотрит в интернете';
  if (tool === 'Task' || tool === 'Agent') return 'Работает субагент';
  if (tool === 'TodoWrite') return 'Обновляет план';
  if (tool === 'Skill') return 'Читает скилл';
  if (tool.startsWith('mcp__')) return 'Инструмент · ' + tool.slice(5).split('__').pop();
  return tool;
}
const clip = (s, n) => (s && s.length > n ? s.slice(0, n - 1) + '…' : s || '');
const base = (p) => String(p).split(/[\\/]/).filter(Boolean).pop() || p;
const two = (n) => String(n).padStart(2, '0');
function clock(ms) {
  const s = Math.max(0, Math.floor(ms / 1000));
  const hr = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60);
  return hr ? `${hr}:${two(m)}:${two(s % 60)}` : `${m}:${two(s % 60)}`;
}

W.now = {
  needs: ['work', 'tick'],
  create(box) {
    box.classList.add('now-w');
    const src = h('span', 'now-src'), st = h('span', 'now-st'), timer = h('span', 'now-time');
    const verbEl = h('div', 'now-verb'), detail = h('div', 'now-detail'), where = h('div', 'now-where');
    const others = h('div', 'now-others');
    box.append(h('div', 'now-head', src, st, timer), verbEl, detail, where, others);

    let cur = null, step = null, stepFor = null, asked = 0, busy = false;

    const pick = () => {
      const all = (D.work?.sessions || []).slice();
      all.sort((a, b) => (RANK[a.status] ?? 2) - (RANK[b.status] ?? 2) || (b.since || 0) - (a.since || 0));
      return all;
    };

    const fetchStep = async (s) => {
      if (busy || s.tool !== 'claude' || cfg.claude?.shareConversation !== true) return;
      if (Date.now() - asked < 2500) return;
      busy = true; asked = Date.now();
      try {
        const d = await api('/work/conversation?id=' + encodeURIComponent(s.id), 'GET', 5000);
        const steps = d?.steps || [];
        const last = steps.find((x) => x.running) || steps[steps.length - 1] || null;
        if (stepFor === s.id || cur?.id === s.id) { step = last; stepFor = s.id; render(); }
      } catch (_) { /* keep the last step */ } finally { busy = false; }
    };

    const render = () => {
      const list = pick();
      cur = list[0] || null;
      if (!cur) {
        src.textContent = ''; st.textContent = ''; st.className = 'now-st'; timer.textContent = '';
        verbEl.textContent = 'Нет активных сессий';
        verbEl.classList.add('quiet');
        detail.textContent = ''; where.textContent = ''; others.replaceChildren();
        return;
      }
      verbEl.classList.remove('quiet');
      if (stepFor !== cur.id) { step = null; stepFor = cur.id; }
      src.textContent = SOURCE[cur.tool] || cur.tool;
      st.textContent = STATE(cur);
      st.className = 'now-st ' + (cur.status || '');
      const live = cur.status === 'busy';
      const tool = step?.tool || cur.lastTool || '';
      if (cur.status === 'waiting') {
        verbEl.textContent = 'Ждёт твоего ответа';
        detail.textContent = clip(cur.waitingFor || '', 140);
      } else if (live) {
        verbEl.textContent = verb(tool) || 'Думает…';
        const d = step?.detail || '';
        detail.textContent = clip(FILE_TOOLS.has(tool) ? base(d) : d, 140);
      } else {
        verbEl.textContent = STATE(cur);
        detail.textContent = '';
      }
      where.textContent = [cur.title, cur.project].filter(Boolean).filter((v, i, a) => a.indexOf(v) === i).join(' · ');
      const rest = list.slice(1).filter((s) => s.status === 'busy' || s.status === 'waiting').slice(0, 3);
      others.replaceChildren(...rest.map((s) => h('div', 'o',
        h('span', 'now-st ' + s.status, STATE(s)),
        h('span', 'o-name', clip(s.title || s.project || s.name || '', 60)),
        h('span', 'o-src', SOURCE[s.tool] || s.tool))));
      tickTimer();
    };

    const tickTimer = () => {
      if (!cur) return;
      const from = cur.status === 'busy' ? (cur.turnStartedAt || cur.since) : cur.since;
      timer.textContent = from ? (cur.status === 'busy' ? clock(Date.now() - from) : clock(Date.now() - from) + ' назад') : '';
    };

    return {
      update(kind) {
        if (kind === 'work') render();
        else if (kind === 'tick') {
          tickTimer();
          if (cur && cur.status === 'busy') fetchStep(cur);
        }
      },
    };
  },
};
