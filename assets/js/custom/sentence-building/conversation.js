import { button, el, row, note } from './ui.js';
import { listen, recorder, stopMedia } from './media.js';

export function conversation(root, q, finish, hint) {
  const board = el('div');
  const history = [];
  const log = el('details', 'sb-settings', el('summary', '', '回顧本次對話'));
  root.append(board);
  function ask(step) {
    stopMedia();
    const index = history.length;
    const key = q.id + ':' + index;
    const answers = el('div');
    const field = el('textarea');
    field.placeholder = '也可以在此輸入你的回答';
    field.setAttribute('aria-label', field.placeholder);
    const caption = el('div', 'sb-english', step.question);
    const meaning = note(step.zh);
    caption.hidden = Boolean(window.speechSynthesis);
    meaning.hidden = true;
    const english = button('英文字幕', () => { caption.hidden = !caption.hidden; });
    const chinese = button('中文意思', () => {
      meaning.hidden = !meaning.hidden;
      if (!meaning.hidden) hint();
    });
    const done = button('完成回答', () => {
      stopMedia();
      const text = field.value.trim();
      history.push(step);
      const review = el('div', 'sb-turn', el('strong', '', step.question), note(step.zh));
      if (text) review.append(el('p', '', text));
      review.append(note('這回合要做到「' + step.note + '」'), el('p', 'sb-english', step.answer),
        row(listen(step.answer, '參考回答'), listen(step.question, '重聽問題')), recorder(key, step.answer));
      const next = q.turns[history.length];
      if (!next) {
        board.replaceChildren();
        log.append(review);
        log.open = true;
        board.append(log);
        finish('回聽各回合，你的回答有接續上一句嗎？');
        return;
      }
      const go = (target) => {
        log.append(review);
        ask(target);
      };
      const actions = next.choices ? row(...next.choices.map(c => button(c.label, () => go(c), 'sb-primary'))) :
        row(button('下一回合', () => go(next), 'sb-primary'));
      board.replaceChildren(review, note(next.choices ? '依照你剛才的回答選擇路線。' : '準備好再繼續。'), actions);
    }, 'sb-primary');
    answers.append(row(listen(step.question, '播放問題'), english, chinese),
      caption, meaning, recorder(key), field, done);
    board.replaceChildren(note('第 ' + (index + 1) + ' / ' + q.turns.length + ' 回合 · 先聽問題，再用自己的話回答。'), answers);
  }
  ask(q.turns[0]);
}
