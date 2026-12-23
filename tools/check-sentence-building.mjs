// Run with node tools/check-sentence-building.mjs. No server or packages required.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

function load(name) {
  const path = new URL('../assets/data/sentence-building/' + name + '.json', import.meta.url);
  return JSON.parse(readFileSync(path, 'utf8'));
}

function unique(values) {
  assert.equal(values.filter(Boolean).length, values.length);
  assert.equal(new Set(values).size, values.length, 'duplicate: ' +
    values.filter((v,i) => values.indexOf(v) !== i).join(', '));
}

const words = load('vocabulary');
const chunks = load('chunks');
const examples = chunks.flatMap(c => c.examples);
const banks = ['beginner','transitional','intermediate'].map(load);
const questions = banks.flat();
unique(words.map(w => w.en));
assert.equal(words.length, 70);
assert.equal(words.filter(w => w.forms?.length === 4 && w.use).length, 20);
assert.equal(chunks.length, 50);
assert.equal(examples.length, 150);
unique(examples);
assert.deepEqual(banks.map(b => b.length), [100,40,60]);
unique(questions.map(q => q.id));
unique(questions.map(q => q.prompt));
unique(questions.map(q => q.answer || q.prompt));
assert.deepEqual([...new Set(questions.map(q => q.mode))].sort(), [1,2,3,4,5,6,7]);
const byChapter = {2:20,3:20,4:20,5:20,6:20,7:10,8:10,9:10,10:6,11:4,13:20,14:10,15:10,16:10,17:6,18:4};
for (const [chapter, count] of Object.entries(byChapter)) {
  assert.equal(questions.filter(q => q.ch === Number(chapter)).length, count);
}
chunks.forEach((chunk, i) => {
  assert.equal(chunk.id, i + 1);
  assert.equal(chunk.examples.length, 3);
  assert.ok(chunk.frame && chunk.pattern && chunk.note);
  assert.deepEqual(questions.filter(q => q.chunk === chunk.id).map(q => q.ch),
    i < 20 ? [2,3] : i < 30 ? [7] : [13]);
});

let turns = 0;
const tokens = text => text.toLowerCase().replace(/[.,?!]/g, '').trim().split(/\s+/);
for (const q of questions) {
  assert.ok(q.id.startsWith(String(q.ch).padStart(2,'0') + '-'), q.id);
  if (q.mode === 7) {
    assert.equal(q.turns.length, q.ch === 11 ? 3 : 5);
    assert.equal(q.turns[1].choices.length, 2);
    for (const turn of q.turns.flatMap(t => t.choices || [t])) {
      assert.ok(turn.question && turn.zh && turn.note && turn.answer, q.id);
    }
    turns += q.turns.length;
    continue;
  }
  assert.ok(q.answer && !q.answer.includes('..'), q.id);
  if (q.mode === 6) assert.equal(q.targets.length, 3);
  if (q.parts) assert.deepEqual(tokens(q.parts.join(' ')), tokens(q.answer), q.id);
  if (q.core) {
    let rest = tokens(q.core).join(' ');
    for (const part of q.parts) {
      const word = tokens(part).join(' ');
      if (rest === word || rest.startsWith(word + ' ')) rest = rest.slice(word.length).trim();
    }
    assert.equal(rest, '', q.id);
  }
  if (q.mode === 4) {
    for (const alt of q.variants || []) {
      assert.deepEqual(tokens(alt).sort(), tokens(q.answer).sort(), q.id);
    }
  }
}
assert.equal(turns, 32);
console.log('OK: 70 words, 50 chunks, 150 examples, 200 tasks in 7 modes, 32 conversational turns.');
