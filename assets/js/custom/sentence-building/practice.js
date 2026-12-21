import { button, check, el, grades, link, matches, modes, note, row, select, shuffle, status } from './ui.js';
import { grade, record, changed, unsubscribe } from './progress.js';
import { autoSpeak, listen, recorder, stopMedia } from './media.js';
import { buildSentence } from './builder.js';
import { conversation } from './conversation.js';

function cues(q, chunk) {
  const words = q.answer.split(' ');
  const frame = chunk?.frame || words.slice(0, 2).join(' ');
  const masked = words.map((w, i) => i % 3 === 1 ? '____' : w).join(' ');
  const key = words.filter(w => w.length > 3).slice(-2).join(' · ');
  return [
    q.targets?.join('、') || chunk?.meaning || q.note,
    key || words.at(-1),
    frame + ' …',
    masked
  ];
}

function shadow(root, q, repeat, hint) {
  const text = el('div', 'sb-english', q.answer);
  const parts = row(...q.parts.map(part => listen(part, part)));
  const controls = row(listen(q.answer, '完整朗讀'), listen(q.answer, '慢速', true));
  const hide = button('遮住英文', () => {
    stopMedia();
    text.hidden = parts.hidden = !text.hidden;
    if (repeat) controls.hidden = text.hidden;
    hide.textContent = text.hidden ? '顯示英文' : '遮住英文';
    if (!text.hidden && repeat) hint();
  });
  if (repeat) {
    text.hidden = parts.hidden = controls.hidden = true;
    hide.textContent = '顯示英文';
  }
  root.append(text, parts, controls, hide);
}

function respond(root, q, chunk, retry, finish, help) {
  const form = el('div');
  if (q.mode === 1) shadow(form, q, retry, help);
  const field = el('textarea');
  field.rows = q.ch === 16 || q.mode === 6 ? 4 : 2;
  field.placeholder = '先開口，再選擇是否輸入剛才的回答';
  field.setAttribute('aria-label', '我的英文回答');
  const guidance = status();
  const steps = cues(q, chunk);
  let index = 0;
  if (q.mode === 2) {
    const levels = [['0','只看中文'], ['1','語塊開頭'], ['2','部分英文'], ['3','完整英文']];
    const reveal = select('顯示程度', levels, '0', value => {
      stopMedia();
      if (value !== '0') help();
      guidance.textContent = ['', steps[2], steps[3], q.answer][Number(value)];
    });
    form.append(reveal);
  }
  const hint = button('需要提示', () => {
    help();
    guidance.textContent = steps[index++];
    hint.textContent = index === steps.length ? '已用完提示' : '再多一點提示';
    hint.disabled = index === steps.length;
  });
  const confirm = button(q.mode === 1 && !retry ? '完成跟讀' : '我說完了，核對例答', () => {
    const answer = field.value.trim();
    if (answer) {
      const exact = matches(q, answer);
      root.append(note(exact ? '文字符合例答' : '你的文字與例答不同，請比較意思與語序。'), el('p', 'sb-my', answer));
    }
    form.remove();
    finish('聽聽自己的回答，再看例答。');
  }, 'sb-primary');
  form.append(recorder(q.id), field, row(confirm));
  if (q.mode !== 1) {
    form.append(row(hint, button('查看例答', () => { help(); confirm.click(); })), guidance);
  }
  root.append(form);
}

// Each deck keeps only the current exercise mounted, including in daily practice.
export function deck(root, items, chunks, { minutes = 0, daily = false } = {}) {
  const head = el('div', 'sb-top');
  const name = el('strong');
  const position = note('');
  const meter = el('progress');
  meter.setAttribute('aria-label', '已評估題數');
  const clock = note('');
  const summary = status();
  const card = el('div', 'sb-card');
  card.tabIndex = -1;
  const controls = row();
  const filters = el('div');
  let index = 0;
  let list = items;
  let current;
  let interval;
  let deadline;
  let done = false;
  const remaining = new Set(items.map(q => q.id));
  const retried = new Set();
  const update = () => {
    const completed = items.filter(grade).length;
    meter.max = items.length;
    meter.value = completed;
    position.textContent = '已評估 ' + completed + ' / ' + items.length;
    if (current && !done) summary.textContent = '這一題 · ' + grades[grade(current)];
  };
  const destroy = () => {
    clearInterval(interval);
    unsubscribe(update);
    stopMedia();
  };
  changed(update);
  head.append(name, position);
  root.replaceChildren(head, meter, clock, filters, card, summary, controls);
  const prev = button('上一題', () => move(index - 1));
  const next = button('下一題', () => {
    if (index + 1 < list.length) move(index + 1);
    else end();
  });
  const retry = button('重新挑戰', () => move(index, current.mode === 1));
  const random = button('隨機抽題', () => move(Math.floor(Math.random() * list.length)));
  const jump = select('選題', items.map((q, i) => [i, '第 ' + (i + 1) + ' 題']), 0, v => move(Number(v)));
  const picker = jump.querySelector('select');
  function tick() {
    const left = Math.max(0, Math.ceil((deadline - Date.now()) / 1000));
    clock.textContent = left ? '剩餘 ' + Math.floor(left / 60) + ' 分 ' + left % 60 + ' 秒' :
      '時間到了，完成這一題再結束即可。';
    if (!left) clearInterval(interval);
  }
  function restart(first = false) {
    remaining.clear();
    items.forEach(q => remaining.add(q.id));
    retried.clear();
    list = items;
    if (minutes > 0) {
      deadline = Date.now() + minutes * 60000;
      tick();
      interval = setInterval(tick, 1000);
    }
    move(0, false, first);
  }
  controls.append(prev, retry, next);
  if (!daily) filters.append(row(jump, random));
  else {
    filters.append(row(button('結束本輪', end), button('停止播放', stopMedia)));
  }
  function end() {
    done = true;
    stopMedia();
    clearInterval(interval);
    controls.hidden = true;
    const unresolved = items.filter(q => grade(q) < 3);
    const results = daily ? '本輪已自評 ' + (items.length - remaining.size) + ' / ' + items.length + ' 題。' :
      '本章已獨立完成 ' + (items.length - unresolved.length) + ' / ' + items.length + ' 題。';
    card.replaceChildren(el('strong', '', results), note('可再練 ' + unresolved.length + ' 題，包含尚未作答的題目。'),
      row(button('重做本組', () => restart()), link('回每日練習台', '#daily-practice')));
    summary.textContent = '';
    card.focus({preventScroll:true});
  }
  function move(n, repeat = false, first = false) {
    if (n < 0 || n >= list.length) return;
    if (!first) stopMedia();
    done = false;
    index = n;
    const q = current = list[index];
    const chunk = chunks[q.chunk - 1];
    let helped = q.mode === 1 && !repeat;
    function help() { helped = true; }
    const body = el('div');
    const prompt = el('div', 'sb-prompt', repeat && q.core ?
      '回想剛才的完整句子，先說骨架再補回其他資訊。' + q.prompt : q.prompt);
    const caption = el('div', 'sb-label', '第 ' + (index + 1) + ' / ' + list.length + ' 題');
    name.textContent = modes[q.mode - 1];
    picker.value = index;
    controls.hidden = false;
    next.textContent = index + 1 === list.length ? '本組回顧' : '下一題';
    prev.disabled = index === 0;
    card.replaceChildren(caption, prompt, body);
    if (q.mode <= 2) caption.append(check('中文', true, on => { prompt.hidden = !on; }));
    update();
    function finish(message, correct = false) {
      stopMedia();
      const panel = el('div', 'sb-result');
      panel.append(note(message));
      if (q.mode !== 7) {
        panel.append(el('div', 'sb-english', q.answer));
        for (const variant of q.variants || []) panel.append(el('div', 'sb-alt', '另一種說法 · ', variant));
        if (q.note || chunk) panel.append(el('div', 'sb-explain', q.note || chunk.note));
        if (q.targets) for (const t of q.targets) panel.append(check(t, false, () => {}));
        panel.append(row(listen(q.answer, '朗讀例答'), listen(q.answer, '慢速', true),
          button('停止播放', stopMedia)), recorder(q.id, q.answer));
        autoSpeak(q.answer);
      }
      const grading = row();
      const independent = button('獨立完成', () => assess(3));
      independent.disabled = helped;
      const info = status();
      function assess(value) {
        record(q, value, helped);
        remaining.delete(q.id);
        info.textContent = '已記錄 · ' + grades[grade(q)];
        if (daily && value < 3 && !retried.has(q.id) && list.length - index >= 4) {
          retried.add(q.id);
          list = list.slice();
          list.splice(index + 4, 0, q);
          info.textContent += '。三題後再挑戰。';
        }
      }
      grading.append(button('還要多練', () => assess(1)), button('提示完成', () => assess(2)), independent);
      panel.append(note(helped ? '本次有示範或提示。重新挑戰後，可再評估能否獨立完成。' : '對照原意、語序與表達目的，自評這一次。'),
        grading, info, button(q.mode === 7 ? '重練對話' : '遮住重說', () => move(index, true)));
      body.append(panel);
      if (correct) assess(helped ? 2 : 3);
    }
    if (q.mode === 4 && !repeat) {
      buildSentence(body, q, (msg, ok) => {
        body.replaceChildren();
        finish(msg, ok);
      }, help);
    } else if (q.mode === 7) conversation(body, q, finish, help);
    else respond(body, q, chunk, repeat, finish, help);
    if (!first) {
      card.focus({preventScroll:true});
      if (card.getBoundingClientRect().top < 0) card.scrollIntoView({block:'start'});
    }
  }
  restart(true);
  return destroy;
}
