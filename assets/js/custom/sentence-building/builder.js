import { button, el, matches, normalize, note, row, shuffle, status } from './ui.js';

export function buildSentence(root, q, finish, help) {
  const board = el('div', 'sb-builder');
  root.append(board);
  function exercise(trimming) {
    const pool = [...q.parts, ...(q.extra || [])].map(s => s.replace(/[,?.]$/, ''));
    const sequence = pool.map((_, i) => i);
    const order = shuffle(sequence);
    if (order.every((v, i) => v === i)) order.reverse();
    const picked = trimming ? sequence.slice() : [];
    const tray = el('div', 'sb-bank');
    const line = el('div', 'sb-line');
    const info = status();
    const history = [];
    function draw() {
      line.textContent = picked.length ? '' : '點選下方片段組句';
      tray.replaceChildren();
      for (const i of picked) line.append(button(pool[i], () => {
        history.push(picked.slice());
        picked.splice(picked.indexOf(i), 1);
        draw();
      }, 'sb-piece'));
      for (const i of order) {
        if (picked.includes(i)) continue;
        tray.append(button(pool[i], () => {
          history.push(picked.slice());
          picked.push(i);
          if (trimming) picked.sort((a, b) => a - b);
          draw();
        }, 'sb-piece'));
      }
      info.textContent = '';
    }
    const undo = button('撤銷', () => {
      if (history.length) picked.splice(0, picked.length, ...history.pop());
      draw();
    });
    const submit = button(trimming ? '確認骨架' : '確認排列', () => {
      const value = picked.map(i => pool[i]).join(' ');
      if (trimming ? normalize(value) === normalize(q.core) : matches(q, value)) {
        if (trimming) exercise(false);
        else finish('排列符合例答。', true);
      } else {
        info.textContent = trimming ? '再看一次哪些資訊必須保留。' :
          '和收錄的語序不同。可再試一次，或查看例答自行比對。';
      }
    }, 'sb-primary');
    const reveal = button(trimming ? '提示骨架' : '查看例答', () => {
      help();
      if (trimming) info.textContent = q.core;
      else finish('請對照上面的排列，再遮住重說。');
    });
    board.replaceChildren(note(trimming ? '先縮句，點選要拿掉的片段。點下方片段可放回。' :
      q.core ? '再擴展，重建剛才的完整句子。' : '點選片段組句，點已選片段可退回。有些題會多給選項。'),
    line, tray, row(undo, button('重排', () => exercise(trimming)), submit, reveal), info);
    draw();
  }
  exercise(Boolean(q.core));
}
