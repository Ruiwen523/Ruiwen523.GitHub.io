import { button, el, level, levels, grades, note, row, shuffle } from './ui.js';

const key = 'sentence-building-v1';
function read() {
  try {
    return JSON.parse(localStorage.getItem(key)) || {};
  } catch { return {}; }
}
const saved = read();
export const settings = saved.settings || {};
const scores = saved.scores || {};
const checks = saved.checks || {};
const subscribers = new Set();

function save() {
  try {
    localStorage.setItem(key, JSON.stringify({ scores, settings, checks }));
  } catch {
    const warning = document.querySelector('#sb-storage');
    if (warning) warning.textContent = '無法寫入本機儲存。進度只保留在本頁。';
  }
  for (const update of subscribers) update();
}

export function preference(name, value) {
  settings[name] = value;
  save();
}

export const grade = q => scores[q.id]?.grade || 0;
export const changed = update => subscribers.add(update);
export const unsubscribe = update => subscribers.delete(update);

export function record(q, value, helped) {
  const old = scores[q.id];
  const grade = helped ? Math.min(2, value) : value;
  const streak = grade === 3 ? (old?.streak || 0) + 1 : 0;
  const next = [0, 0, 10 / 1440, 1][grade] * Math.min(streak || 1, 7);
  scores[q.id] = {
    grade, streak, helped, hints: (old?.hints || 0) + Number(helped),
    at: Date.now(), due: Date.now() + next * 86400000
  };
  save();
}

export function prioritize(items, review) {
  const priority = q => {
    const score = scores[q.id];
    if (!score) return 1;
    if (score.due <= Date.now()) return score.grade < 3 ? 0 : 2;
    return score.grade < 3 ? 3 : 4;
  };
  return shuffle(items.filter(q => !review || (grade(q) && priority(q) !== 4)))
    .sort((a, b) => priority(a) - priority(b));
}

export function overview(root, questions, clean) {
  const details = el('details', 'sb-settings');
  const stats = el('div');
  const summary = el('summary');
  const clear = button('清除本機練習紀錄與錄音', () => {
    if (!confirm('清除這個網站的造句進度、自評與本頁錄音？')) return;
    clean();
    for (const obj of [scores, checks]) for (const id of Object.keys(obj)) delete obj[id];
    save();
    document.querySelectorAll('.sb [data-self]').forEach(b => b.checked = false);
  });
  function update() {
    const done = questions.filter(grade);
    const recent = Math.max(...done.map(q => scores[q.id].at));
    summary.textContent = '學習進度　' + done.length + ' / ' + questions.length + ' 題';
    stats.replaceChildren();
    for (const [i, label] of levels.entries()) {
      const items = questions.filter(q => level(q) === i);
      const chunks = items.filter(q => q.chunk && q.ch !== 3);
      const n = items.filter(grade).length;
      const progress = el('progress');
      progress.max = items.length;
      progress.value = n;
      progress.setAttribute('aria-label', label);
      stats.append(el('div', 'sb-meter', label, progress, n + ' / ' + items.length),
        note('已練語塊 ' + chunks.filter(grade).length + ' / ' + chunks.length));
    }
    stats.append(row(...grades.map((s, i) => note(s + ' ' + questions.filter(q => grade(q) === i).length))),
      note('曾用提示 ' + done.filter(q => scores[q.id].hints).length + ' 題 · 建議複習 ' +
        prioritize(questions, true).length + ' 題' + (done.length ? ' · 最近練習 ' +
        new Date(recent).toLocaleDateString('zh-TW') : '')));
  }
  details.append(summary, stats, clear);
  root.append(details);
  changed(update);
  update();
}

export function assessment(root, items, practice) {
  const basic = root.dataset.check === 'beginner';
  const group = items.filter(q => basic ? q.ch <= 11 : q.ch > 11);
  const labels = basic ? ['能換主詞與受詞，連動調整動詞', '能切換時態、否定句和問句', '能保留骨架，補上時間和地點',
    '能用連接詞說明理由或轉折', '不看英文就能說三至五句話'] :
    ['能運用語塊表達把握程度', '能分辨條件與「是否」的語序', '能聽懂問題並即時回應', '能連說三至五句並達成溝通目的'];
  const text = note('');
  const list = el('div', 'sb-goals');
  labels.forEach((name, i) => {
    const k = root.dataset.check + i;
    const input = el('input');
    input.type = 'checkbox';
    input.dataset.self = k;
    input.checked = Boolean(checks[k]);
    input.onchange = () => { checks[k] = input.checked; save(); };
    list.append(el('label', 'sb-check', input, name));
  });
  const review = button('複習這一階段', () => practice(prioritize(group, true)));
  const update = () => {
    const due = prioritize(group, true).length;
    text.textContent = '獨立完成 ' + group.filter(q => grade(q) === 3).length + ' / ' + group.length +
      ' 題 · 可複習 ' + due + ' 題';
    review.disabled = !due;
  };
  changed(update);
  update();
  root.append(text, list, review);
}
