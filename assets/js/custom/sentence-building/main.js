import { button, check, el, level, levels, modes, note, row, select, shuffle, status } from './ui.js';
import { setupAudio, clearClips, stopMedia } from './media.js';
import { deck } from './practice.js';
import { library, vocabulary } from './library.js';
import { assessment, overview, preference, prioritize, settings } from './progress.js';

const hub = document.getElementById('sb-dashboard');
async function data(file) {
  const url = new URL('../../../data/sentence-building/' + file + '.json', import.meta.url);
  const result = await fetch(url);
  if (!result.ok) throw Error(file + ' ' + result.status);
  return result.json();
}

function dashboard(questions, chunks) {
  const session = el('div', 'sb-session');
  const info = status();
  const storage = status();
  storage.id = 'sb-storage';
  let dispose;
  function practice(items, minutes = 0) {
    if (!items.length) {
      info.textContent = '這個範圍暫時沒有符合的題目。請調整階段或模式。';
      hub.scrollIntoView({block:'center'});
      return;
    }
    dispose?.();
    stopMedia();
    info.textContent = '';
    dispose = deck(session, items, chunks, {minutes, daily: true});
    session.scrollIntoView({block:'start'});
    session.querySelector('.sb-card').focus({preventScroll:true});
  }
  const pick = (key, fallback) => settings[key] ?? fallback;
  let stage = pick('stage', '0');
  let duration = pick('duration', '10');
  let selected = pick('selected', modes.map((_, i) => i + 1));
  const stageSelect = select('範圍', [...levels.map((t,i) => [i, t]), ['all','全部階段']],
    stage, value => preference('stage', stage = value));
  const amount = el('input');
  amount.type = 'number';
  amount.min = 1;
  amount.max = questions.length;
  amount.value = 10;
  const count = el('label', 'sb-field', '題數', amount);
  count.hidden = duration !== '0';
  const timeSelect = select('時間', [[5, '5 分鐘'], [10, '10 分鐘'], [20, '20 分鐘'], [0, '自訂題數']],
    duration, value => {
      preference('duration', duration = value);
      count.hidden = value !== '0';
    });
  const menu = el('details', 'sb-settings');
  const legend = el('summary');
  function label() { legend.textContent = '練習模式 · 已選 ' + selected.length + ' / 7'; }
  label();
  menu.append(legend);
  const choices = el('div', 'sb-choices');
  modes.forEach((mode, i) => {
    const id = i + 1;
    choices.append(check(mode, selected.includes(id), on => {
      selected = on ? selected.concat(id) : selected.filter(n => n !== id);
      preference('selected', selected);
      label();
    }));
  });
  menu.append(choices);
  const pool = () => questions.filter(q =>
    (stage === 'all' || level(q) === Number(stage)) && selected.includes(q.mode));
  function start(type) {
    const filtered = pool();
    const ordered = type === 'random' ? shuffle(filtered) : prioritize(filtered, type === 'review');
    const total = Math.max(1, Math.min(200, Math.floor(Number(amount.value)) || 10));
    if (Number(duration)) {
      // Interleave short drills with longer speaking tasks, keeping due items first per mode.
      const queues = modes.map((_, i) => ordered.filter(q => q.mode === i + 1));
      const mix = [];
      while (mix.length < ordered.length) {
        for (const queue of queues) if (queue.length) mix.push(queue.shift());
      }
      practice(type === 'random' ? ordered : mix, Number(duration));
    } else practice(ordered.slice(0, total));
  }
  hub.replaceChildren(el('div', 'sb-top', el('strong', '', '每日練習台'), note('200 題 · 7 種模式')),
    row(stageSelect, timeSelect, count), menu,
    row(button('開始練習', () => start('practice'), 'sb-primary'),
      button('隨機挑戰', () => start('random')), button('複習弱項', () => start('review'))),
    info, session);
  overview(hub, questions, clearClips);
  setupAudio(hub, settings.audio, prefs => preference('audio', prefs));
  hub.append(storage);
  return practice;
}

async function init() {
  const [words, chunks, ...banks] = await Promise.all(
    ['vocabulary','chunks','beginner','transitional','intermediate'].map(data));
  const questions = banks.flat();
  const practice = dashboard(questions, chunks);
  vocabulary(document.getElementById('sb-vocabulary'), words);
  for (const container of document.querySelectorAll('[data-deck]')) {
    deck(container, questions.filter(q => q.ch === Number(container.dataset.deck)), chunks);
  }
  for (const container of document.querySelectorAll('[data-chunks]')) {
    library(container, chunks, hub.dataset.grammar, id => practice(questions.filter(q => q.chunk === id)));
  }
  for (const container of document.querySelectorAll('[data-check]')) {
    assessment(container, questions, practice);
  }
  // A direct chapter link must still land on its heading after the decks are mounted.
  if (!location.hash) return;
  const target = document.querySelectorAll('article h2[id], article h3[id]');
  const heading = [...target].find(h => '#' + encodeURIComponent(h.id) === location.hash);
  heading?.scrollIntoView({block:'start', behavior:'instant'});
}
init().catch(error => {
  console.error(error);
  hub.replaceChildren(note('練習資料載入失敗，請確認連線後重試。'), button('重新整理', () => location.reload()));
});
