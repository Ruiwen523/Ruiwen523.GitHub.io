(() => {
  'use strict';

  const groups = new WeakMap();
  let voiceURI = readPreference('grammarSpeechVoiceURI');
  let autoplay = false;
  let sound = false;
  let audioContext;
  let serial = 0;

  function readPreference(key) {
    try { return window.localStorage.getItem(key) || ''; } catch { return ''; }
  }

  function savePreference(key, value) {
    try { window.localStorage.setItem(key, value); } catch { /* Optional preference. */ }
  }

  function json(value, fallback) {
    try { return value ? JSON.parse(value) : fallback; } catch { return fallback; }
  }

  function objectData(value) {
    const parsed = json(value, {});
    return parsed && typeof parsed === 'object' && !Array.isArray(parsed) ? parsed : {};
  }

  function element(tag, className, text) {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined) node.textContent = text;
    return node;
  }

  function button(className, text) {
    const node = element('button', className, text);
    node.type = 'button';
    return node;
  }

  function answerList(value) {
    return (value || '').split('|').map((answer) => answer.trim()).filter(Boolean);
  }

  function sentence(card, answer) {
    const explicit = objectData(card.dataset.speechSentences)[answer];
    if (typeof explicit === 'string' && explicit.trim()) return explicit.trim();
    const template = card.querySelector('.question-audio-button')?.dataset.questionTemplate ||
      card.querySelector('.question-text')?.textContent.trim() || '';
    const blanks = (template.match(/___/g) || []).length;
    if (!blanks) return answer.trim(); // Whole-sentence rewriting questions.
    const parts = blanks === 1 ? [answer] : answer.split(/\s*\/\s*/);
    if (parts.length !== blanks) return '';
    let index = 0;
    return template.replace(/___/g, () => parts[index++].trim());
  }

  function voices() {
    try {
      return window.speechSynthesis.getVoices().filter((voice) => /^en(?:[-_]|$)/i.test(voice.lang));
    } catch { return []; }
  }

  function speechSupported() {
    return Boolean(window.speechSynthesis && window.SpeechSynthesisUtterance);
  }

  function stopSpeech() {
    document.querySelectorAll('.question-audio-button.is-speaking').forEach((node) => node.classList.remove('is-speaking'));
    try { window.speechSynthesis?.cancel(); } catch { /* Optional audio. */ }
  }

  function speak(audioButton) {
    const text = audioButton?.dataset.speakSentence;
    if (!speechSupported() || !text || text.includes('___')) return;
    const stop = () => audioButton.classList.remove('is-speaking');
    try {
      stopSpeech();
      const utterance = new window.SpeechSynthesisUtterance(text);
      const available = voices();
      const voice = available.find((item) => item.voiceURI === voiceURI) || available.find((item) => item.default) || available[0];
      if (voice) utterance.voice = voice;
      utterance.lang = voice?.lang || 'en-US';
      utterance.rate = 0.8;
      utterance.onend = stop;
      utterance.onerror = stop;
      audioButton.classList.add('is-speaking');
      window.speechSynthesis.speak(utterance);
    } catch { stop(); } // Playback failure must never block grading.
  }

  function correctSound() {
    const Audio = window.AudioContext || window.webkitAudioContext;
    if (!sound || !Audio) return;
    try {
      audioContext ||= new Audio();
      if (audioContext.state === 'suspended') audioContext.resume()?.catch(() => {});
      const tone = audioContext.createOscillator();
      const gain = audioContext.createGain();
      const now = audioContext.currentTime;
      tone.frequency.value = 660;
      gain.gain.setValueAtTime(0.08, now);
      gain.gain.exponentialRampToValueAtTime(0.001, now + 0.15);
      tone.connect(gain);
      gain.connect(audioContext.destination);
      tone.start(now);
      tone.stop(now + 0.15);
    } catch { /* Correct-answer sound is optional. */ }
  }

  function initializeVoiceControl(firstGroup) {
    const control = element('section', 'grammar-voice-control');
    control.setAttribute('aria-label', '練習語音設定');
    const label = element('label', 'grammar-voice-control__label', '英文朗讀語音');
    label.htmlFor = 'grammarVoiceSelect';
    const select = element('select', 'grammar-voice-control__select');
    select.id = 'grammarVoiceSelect';
    const populate = () => {
      const available = voices();
      select.replaceChildren(new Option('裝置預設英文語音', ''));
      available.forEach((voice) => select.add(new Option(`${voice.name} (${voice.lang})`, voice.voiceURI)));
      // Some browsers publish voices asynchronously. Keep the saved choice until it appears.
      select.value = available.some((voice) => voice.voiceURI === voiceURI) ? voiceURI : '';
    };
    select.addEventListener('change', () => {
      voiceURI = select.value;
      savePreference('grammarSpeechVoiceURI', voiceURI);
    });
    control.append(label, select);
    const addToggle = (id, text, change) => {
      const toggleLabel = element('label', 'grammar-voice-control__toggle');
      const checkbox = element('input');
      checkbox.type = 'checkbox';
      checkbox.id = id;
      checkbox.addEventListener('change', () => change(checkbox.checked));
      toggleLabel.append(checkbox, document.createTextNode(text));
      control.append(toggleLabel);
      return checkbox;
    };
    const auto = addToggle('grammarAutoplay', '答對後自動朗讀', (checked) => { autoplay = checked; });
    addToggle('grammarCorrectSound', '答對提示音', (checked) => { sound = checked; });
    const note = element('p', 'grammar-voice-control__note');
    if (speechSupported()) {
      populate();
      try { window.speechSynthesis.addEventListener('voiceschanged', populate); } catch { /* No voice-change events. */ }
      note.textContent = '可先作答，再按喇叭朗讀正確例句。語音與口音取決於裝置；進度僅保留在本頁。';
    } else {
      select.add(new Option('此瀏覽器未提供語音', ''));
      select.disabled = true;
      auto.disabled = true;
      note.textContent = '此瀏覽器未提供語音，仍可完整使用作答、中文翻譯與句構解析。進度僅保留在本頁。';
    }
    control.append(note);
    firstGroup.before(control);
  }

  function renderAnalysis(card, selected, canonical) {
    const target = card.querySelector('.analysis');
    if (!target) return;
    target.replaceChildren();
    const data = json(target.dataset.analysis, []);
    if (!Array.isArray(data)) return;
    const canonicalSentence = sentence(card, canonical);
    target.append(element('p', 'grammar-analysis-label', `句構解析（以例答為準）：${canonicalSentence || canonical}`));
    const breakdown = element('div', 'grammar-breakdown');
    const description = element('div', 'grammar-desc');
    description.id = `grammar-description-${++serial}`;
    description.hidden = true;
    const notesByAnswer = objectData(card.dataset.analysisNotes);
    const normalizeNotes = (notes) => Array.isArray(notes) ? notes.slice() : typeof notes === 'string' ? [notes] : [];
    const notes = normalizeNotes(notesByAnswer[canonical]);
    const tailNotes = [];
    const colors = { S: 'subject', Subj: 'subject', Poss: 'possessive', Obj: 'object', Be: 'beverb', Art: 'article', N: 'noun', V: 'verb', Adj: 'adj', Prep: 'prep', Time: 'time', Place: 'place' };
    data.forEach((item) => {
      if (!item || typeof item !== 'object') return;
      if (item.label === 'Note') {
        tailNotes.push(notes.shift() || item.desc || item.word || '');
        return;
      }
      const token = button(`grammar-token grammar-${colors[item.label] || 'default'}`, '');
      token.append(element('span', 'word', item.word || ''));
      if (item.kk) token.append(element('span', 'kk', item.kk));
      token.append(element('small', '', item.label || '說明'));
      token.setAttribute('aria-expanded', 'false');
      token.setAttribute('aria-controls', description.id);
      const close = () => {
        token.setAttribute('aria-expanded', 'false');
        description.hidden = true;
      };
      token.addEventListener('click', () => {
        const wasOpen = token.getAttribute('aria-expanded') === 'true';
        breakdown.querySelectorAll('button').forEach((node) => node.setAttribute('aria-expanded', 'false'));
        if (wasOpen) { close(); return; }
        token.setAttribute('aria-expanded', 'true');
        description.textContent = `${item.word || ''}${item.kk ? ` · ${item.kk}` : ''}：${item.desc || '請參考本節說明。'}`;
        description.hidden = false;
      });
      token.addEventListener('keydown', (event) => {
        if (event.key === 'Escape') { close(); event.stopPropagation(); }
      });
      breakdown.append(token);
    });
    target.append(breakdown, description);
    tailNotes.push(...notes);
    if (selected !== canonical) tailNotes.push(...normalizeNotes(notesByAnswer[selected]));
    [...new Set(tailNotes.filter(Boolean).map(String))].forEach((note) => target.append(element('div', 'grammar-note', note)));
  }

  function updateProgress(state) {
    const attempted = state.cards.filter((card) => card.dataset.attempted === 'true').length;
    const correct = state.cards.filter((card) => card.dataset.outcome === 'correct').length;
    state.status.textContent = `第 ${state.index + 1} / ${state.cards.length} 題・已作答 ${attempted}/${state.cards.length}・答對 ${correct}/${state.cards.length}`;
    state.prev.disabled = state.index === 0;
    state.next.disabled = state.index === state.cards.length - 1;
  }

  function showCard(state, index) {
    const focusInCard = state.cards.some((card) => card.contains(document.activeElement));
    const nextIndex = Math.max(0, Math.min(index, state.cards.length - 1));
    if (nextIndex !== state.index) stopSpeech();
    state.index = nextIndex;
    state.cards.forEach((card, i) => {
      const inactive = i !== state.index;
      card.hidden = inactive;
      card.toggleAttribute('inert', inactive);
      card.setAttribute('aria-hidden', String(inactive));
    });
    updateProgress(state);
    if (focusInCard) state.cards[state.index].querySelector('.grammar-card__title')?.focus({ preventScroll: true });
  }

  function grade(option) {
    const card = option.closest('.grammar-card');
    if (!card) return;
    stopSpeech();
    const selected = option.dataset.answerOption || option.textContent.trim();
    const canonical = card.dataset.answer || answerList(card.dataset.correctAnswers)[0];
    const correct = answerList(card.dataset.correctAnswers).includes(selected);
    const acceptable = answerList(card.dataset.acceptableAnswers).includes(selected);
    const passed = correct || acceptable;
    card.dataset.attempted = 'true';
    card.dataset.outcome = passed ? 'correct' : 'wrong';
    card.querySelectorAll('.options button').forEach((node) => {
      node.classList.remove('correct', 'wrong');
      node.setAttribute('aria-pressed', String(node === option));
    });
    option.classList.add(passed ? 'correct' : 'wrong');
    const answer = passed ? selected : canonical;
    const fullSentence = sentence(card, answer);
    const result = card.querySelector('.result');
    const message = passed ? acceptable && card.dataset.acceptableMessage ? card.dataset.acceptableMessage : '答對了！' : '再試一次。';
    result.textContent = `${message} ${passed ? '本次正確例句' : '參考例答'}：${fullSentence || answer}`;
    const progress = card.querySelector('.grammar-card__progress');
    progress.textContent = passed ? '答對' : '再試';
    const translation = card.querySelector('.question-translation');
    if (translation) {
      translation.textContent = passed ? objectData(card.dataset.answerTranslations)[selected] || translation.dataset.fullTranslation : translation.dataset.promptTranslation;
      translation.classList.toggle('is-revealed', passed);
    }
    const audio = card.querySelector('.question-audio-button');
    if (audio) {
      audio.dataset.speakSentence = fullSentence;
      audio.hidden = !speechSupported() || !fullSentence;
    }
    renderAnalysis(card, selected, canonical);
    const state = groups.get(card.closest('.grammar-card-group'));
    if (state) updateProgress(state);
    if (passed) {
      if (autoplay) speak(audio);
      correctSound();
    }
  }

  function resetCard(card) {
    delete card.dataset.attempted;
    delete card.dataset.outcome;
    card.querySelectorAll('.options button').forEach((node) => {
      node.classList.remove('correct', 'wrong');
      node.setAttribute('aria-pressed', 'false');
    });
    card.querySelector('.result').textContent = '';
    card.querySelector('.analysis').replaceChildren();
    card.querySelector('.grammar-card__progress').textContent = '未作答';
    const translation = card.querySelector('.question-translation');
    if (translation) {
      translation.textContent = translation.dataset.promptTranslation;
      translation.classList.remove('is-revealed');
    }
    const audio = card.querySelector('.question-audio-button');
    if (audio) { audio.hidden = true; audio.dataset.speakSentence = ''; audio.classList.remove('is-speaking'); }
  }

  function initializeGroup(group) {
    const cards = Array.from(group.querySelectorAll('.grammar-card'));
    if (!cards.length) return;
    group.classList.add('grammar-carousel');
    group.setAttribute('aria-label', '文法互動練習');
    const controls = element('div', 'grammar-carousel__controls');
    const prev = button('grammar-carousel__button', '上一題');
    const next = button('grammar-carousel__button', '下一題');
    const reset = button('grammar-carousel__reset', '重做本組');
    const status = element('div', 'grammar-carousel__status');
    status.setAttribute('role', 'status');
    status.setAttribute('aria-live', 'polite');
    controls.append(prev, next, reset);
    group.append(status, controls);
    const state = { cards, index: 0, prev, next, status };
    groups.set(group, state);
    prev.addEventListener('click', () => showCard(state, state.index - 1));
    next.addEventListener('click', () => showCard(state, state.index + 1));
    reset.addEventListener('click', () => {
      cards.forEach(resetCard);
      stopSpeech();
      showCard(state, 0);
    });
    group.addEventListener('keydown', (event) => {
      if (event.altKey || event.ctrlKey || event.metaKey || event.shiftKey ||
        event.target.isContentEditable ||
        event.target.closest('input, select, textarea, [contenteditable]:not([contenteditable="false"])')) return;
      if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {
        event.preventDefault();
        showCard(state, state.index + (event.key === 'ArrowRight' ? 1 : -1));
      }
    });
    cards.forEach((card) => {
      card.querySelectorAll('.options button').forEach((option) => option.addEventListener('click', () => grade(option)));
      card.querySelector('.question-audio-button')?.addEventListener('click', (event) => speak(event.currentTarget));
      resetCard(card);
    });
    showCard(state, 0);
  }

  function initialize() {
    const allGroups = Array.from(document.querySelectorAll('.grammar-card-group'));
    if (!allGroups.length || document.querySelector('.grammar-voice-control')) return;
    initializeVoiceControl(allGroups[0]);
    allGroups.forEach(initializeGroup);
  }

  // Preserve compatibility with any old inline card markup while new templates use listeners.
  window.checkAnswer = (option) => grade(option);
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', initialize, { once: true });
  else initialize();
})();
