import { button, check, el, link, note, row, select } from './ui.js';
import { listen, recorder, stopMedia } from './media.js';

export function vocabulary(root, words) {
  const toggle = check('中文釋義', true, show => root.classList.toggle('sb-hide-zh', !show));
  root.append(row(el('strong', '', '詞彙速查'), toggle));
  for (const category of new Set(words.map(w => w.category))) {
    const entries = words.filter(w => w.category === category);
    const details = el('details', '', el('summary', '', category + ' · ' + entries.length));
    const grid = el('div', 'sb-words');
    if (entries[0].forms) details.append(note('依序為第三人稱單數、過去式、過去分詞、現在分詞。點搭配聽發音。'));
    for (const w of entries) {
      const item = el('div', 'sb-word', row(listen(w.en, w.en), el('span', 'sb-zh', w.zh)));
      if (w.forms) {
        item.classList.add('sb-verb');
        item.append(note(w.forms.join(' · ')), listen(w.use, w.use));
      }
      grid.append(item);
    }
    details.append(grid);
    root.append(details);
  }
}

const topics = {
  verbs: '動名詞與不定詞先記搭配再看意思', modals: '未來表達情態助動詞與命令句',
  clause: '子句修飾名詞表達內容與嵌入問題', present: '現在式頻率與現在進行式',
  linking: '比較連接與句子關係', condition: '條件句與假設語氣一起比較',
  be: 'be-動詞與基本問句', prep: '指示存在與位置'
};
const topicById = [
  'verbs','verbs','modals','verbs','modals','modals','modals','modals','clause','clause',
  'present','be','modals','present','verbs','verbs','modals','modals','verbs','present',
  'modals','present','linking','linking','condition','prep','present','modals','present','present'
];

export function library(root, chunks, grammar, practice) {
  const ch = Number(root.dataset.chunks);
  const items = chunks.filter(c => ch === 2 ? c.id <= 20 : ch === 7 ? c.id > 20 && c.id <= 30 : c.id > 30);
  const card = el('div', 'sb-study');
  let i = 0;
  const options = select('選語塊', items.map((c, n) => [n, (n + 1) + ' · ' + c.frame]), 0, n => show(Number(n)));
  const prev = button('上一組', () => show(i - 1));
  const next = button('下一組', () => show(i + 1));
  root.append(row(options, prev, next), card);
  function show(index) {
    if (card.childElementCount) stopMedia();
    i = index;
    options.querySelector('select').value = i;
    prev.disabled = !i;
    next.disabled = i === items.length - 1;
    const c = items[i];
    const topic = topicById[c.id - 1] || (c.id >= 43 && c.id <= 46 ? 'condition' : 'clause');
    const examples = el('div');
    for (const sentence of c.examples) {
      const start = c.frame.split('…')[0].replace(/[.,]$/, '').trim();
      const line = row(listen(sentence, '整句'), el('span', 'sb-en', sentence));
      const tail = sentence.slice(start.length).replace(/^[, ]+/, '');
      if (sentence.startsWith(start) && tail.length > 1) {
        const segments = el('details', 'sb-segments', el('summary', '', '分段'),
          row(listen(start, start), listen(tail, tail)));
        line.append(segments);
      }
      examples.append(line);
    }
    const title = el('div', 'sb-english', c.frame);
    const grammarNote = el('div', 'sb-explain', c.note);
    const pattern = note('搭配 ' + c.pattern);
    const hide = button('遮住英文', () => {
      stopMedia();
      title.hidden = examples.hidden = options.hidden = pattern.hidden = grammarNote.hidden = !title.hidden;
      hide.textContent = title.hidden ? '顯示英文' : '遮住英文';
    });
    options.hidden = false;
    card.replaceChildren(el('div', 'sb-label', c.category + ' · ' + (i + 1) + ' / ' + items.length),
      title, el('strong', '', c.meaning), pattern, examples,
      grammarNote, row(hide, button('練習這組', () => practice(c.id)),
        link('查文法', grammar + '#' + topics[topic])), recorder('chunk:' + c.id, c.examples[0]));
  }
  show(0);
}
