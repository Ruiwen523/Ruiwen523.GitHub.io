export function el(tag, cls = '', ...children) {
  const node = document.createElement(tag);
  node.className = cls;
  node.append(...children);
  return node;
}

export const row = (...items) => el('div', 'sb-row', ...items);
export const note = (text) => el('div', 'sb-note', text);
export function button(label, handler, cls = '') {
  const b = el('button', cls, label);
  b.type = 'button';
  b.addEventListener('click', handler);
  return b;
}

export function select(title, entries, value, change) {
  const s = el('select');
  s.setAttribute('aria-label', title);
  for (const [id, label] of entries) s.add(new Option(label, id));
  s.value = value;
  s.addEventListener('change', () => change(s.value));
  return el('label', 'sb-field', title, s);
}

export function check(label, on, handler) {
  const input = el('input');
  input.type = 'checkbox';
  input.checked = on;
  input.addEventListener('change', () => handler(input.checked));
  return el('label', 'sb-check', input, label);
}

export function link(title, href) {
  const a = el('a', '', title);
  a.href = href;
  return a;
}

export function status() {
  const box = el('div', 'sb-status');
  box.setAttribute('role', 'status');
  return box;
}

export function shuffle(items) {
  const list = items.slice();
  for (let i = list.length - 1; i > 0; i--) {
    const at = Math.floor(Math.random() * (i + 1));
    [list[i], list[at]] = [list[at], list[i]];
  }
  return list;
}

export const modes = ['聆聽跟讀', '遮蔽回想', '替換變化', '句子組合', '無提示造句', '情境口說', '模擬對話'];
export const levels = ['初級基礎', '初級延伸', '中級實戰'];
export const level = q => q.ch < 7 ? 0 : q.ch < 13 ? 1 : 2;
export const grades = ['尚未練習', '還要多練', '提示完成', '獨立完成'];

export function normalize(text) {
  return text.toLowerCase().replaceAll('’', "'").replace(/[,.?!]/g, '')
    .replace(/\b(i'm|she's|he's|they're|we're|you're|it's|i'd|i'll|we'll|won't|can't|don't|didn't|doesn't|isn't|aren't)\b/g,
      word => ({
        "i'm": 'i am', "she's": 'she is', "he's": 'he is', "it's": 'it is',
        "they're": 'they are', "we're": 'we are', "you're": 'you are',
        "i'd": 'i would', "i'll": 'i will', "we'll": 'we will', "won't": 'will not',
        "can't": 'cannot', "don't": 'do not', "didn't": 'did not',
        "doesn't": 'does not', "isn't": 'is not', "aren't": 'are not'
      })[word]).trim().replace(/\s+/g, ' ');
}

export const matches = (q, value) =>
  [q.answer, ...(q.variants || [])].some(a => normalize(a) === normalize(value));
