import { button, check, el, note, row, select, status } from './ui.js';

const synth = window.speechSynthesis;
const clips = new Map();
let timer, currentAudio, capture;
let cleared = 0;
const options = { speed: 1, repeats: 1, delay: 2, voice: '', auto: false };

export function setupAudio(container, prefs, save) {
  Object.assign(options, prefs);
  const update = key => value => {
    options[key] = value;
    save(options);
  };
  const panel = el('details', 'sb-settings', el('summary', '', '朗讀與跟讀設定'));
  if (synth && window.SpeechSynthesisUtterance) {
    const list = el('div');
    function loadVoices() {
      const voices = synth.getVoices().filter(v => /^en[-_]?/i.test(v.lang));
      const entries = [['', '裝置預設英文'], ...voices.map(v => [v.voiceURI, v.name])];
      list.replaceChildren(select('英文語音', entries, options.voice, update('voice')));
    }
    loadVoices();
    synth.addEventListener('voiceschanged', loadVoices);
    panel.append(list, row(
      select('語速', [0.6, 0.8, 1, 1.2].map(n => [n, n + ' 倍']), options.speed, update('speed')),
      select('播放次數', [[1, '1 次'], [3, '3 次'], [5, '5 次'], [0, '循環']], options.repeats, update('repeats')),
      select('跟讀間隔', [2, 4, 6].map(n => [n, n + ' 秒']), options.delay, update('delay'))
    ), check('核對後自動朗讀例答', options.auto, update('auto')),
    note('分段或單句按鈕可重播。切換題目、開始錄音或按停止會結束循環。'));
  } else {
    panel.append(note('此裝置沒有朗讀功能，請改用文字或開啟字幕。'));
  }
  panel.append(note('按錄音才會請求麥克風權限。錄音留在這個分頁，重新整理後清除。'));
  container.append(panel);
}

let playback = 0;
export function stopMedia() {
  playback++;
  clearTimeout(timer);
  synth?.cancel();
  currentAudio?.pause();
  currentAudio = null;
  document.querySelectorAll('.sb-playing').forEach(b => b.classList.remove('sb-playing'));
  if (capture) capture.finish();
}

export function speak(text, trigger, done, slow = false) {
  stopMedia();
  if (!synth || !window.SpeechSynthesisUtterance) return;
  const run = playback;
  let count = 0;
  function play() {
    const speech = new SpeechSynthesisUtterance(text);
    speech.voice = synth.getVoices().find(v => v.voiceURI === options.voice) || null;
    speech.lang = speech.voice?.lang || 'en-US';
    speech.rate = slow ? 0.6 : Number(options.speed);
    speech.onend = () => {
      if (playback !== run) return;
      count++;
      if (!done && (!Number(options.repeats) || count < Number(options.repeats))) {
        timer = setTimeout(play, Number(options.delay) * 1000);
      } else {
        trigger?.classList.remove('sb-playing');
        done?.();
      }
    };
    speech.onerror = () => {
      if (run !== playback || !trigger) return;
      trigger.classList.remove('sb-playing');
      trigger.title = '無法播放，請改選英文語音或查看文字';
      if (trigger.nextElementSibling?.classList.contains('sb-audio-error')) return;
      trigger.after(el('small', 'sb-audio-error', trigger.title));
    };
    synth.speak(speech);
  }
  trigger?.classList.add('sb-playing');
  play();
}

export function listen(text, label = '朗讀', slow = false) {
  const b = button(label, () => {
    if (b.classList.contains('sb-playing')) stopMedia();
    else speak(text, b, null, slow);
  }, 'sb-audio');
  b.disabled = !synth || !window.SpeechSynthesisUtterance;
  b.title = b.disabled ? '裝置無法朗讀' : '播放中再按一次即可停止';
  return b;
}

export function autoSpeak(text) {
  if (options.auto) speak(text, null, () => {});
}

export function clearClips() {
  cleared++;
  stopMedia();
  for (const url of clips.values()) URL.revokeObjectURL(url);
  clips.clear();
  syncPlayers();
}

function syncPlayers() {
  for (const panel of document.querySelectorAll('.sb-recorder')) panel.refresh();
}

export function recorder(key, reference) {
  const msg = status();
  const root = el('div', 'sb-recorder');
  const start = button('開始錄音', async () => {
    if (capture?.key === key) return capture.finish();
    stopMedia();
    const take = { key, generation: cleared };
    capture = take;
    const audio = [];
    let stream, recording;
    take.finish = () => {
      capture = null;
      if (recording?.state === 'recording') recording.stop();
      stream?.getTracks().forEach(t => t.stop());
      syncPlayers();
    };
    msg.textContent = '等待麥克風權限…';
    syncPlayers();
    try {
      stream = await navigator.mediaDevices.getUserMedia({ audio: true });
      if (capture !== take) {
        stream.getTracks().forEach(t => t.stop());
        return;
      }
      recording = new MediaRecorder(stream);
      recording.ondataavailable = e => { if (e.data.size) audio.push(e.data); };
      recording.onstop = () => {
        stream.getTracks().forEach(t => t.stop());
        if (capture === take) capture = null;
        if (audio.length && take.generation === cleared) {
          if (clips.has(key)) URL.revokeObjectURL(clips.get(key));
          clips.set(key, URL.createObjectURL(new Blob(audio, { type: recording.mimeType })));
        }
        syncPlayers();
      };
      recording.onerror = () => {
        if (capture === take) take.finish();
        msg.textContent = '錄音失敗，請直接口說。';
      };
      recording.start();
      msg.textContent = '錄音中，完成後請按停止錄音。';
    } catch {
      if (capture === take) {
        take.finish();
        msg.textContent = '無法使用麥克風。可以直接說出來，或輸入你的回答。';
      }
    }
  });
  const play = () => {
    stopMedia();
    if (!clips.has(key)) return;
    currentAudio = new Audio(clips.get(key));
    currentAudio.play().catch(() => { msg.textContent = '請再按一次播放錄音。'; });
  };
  const replay = button('播放我的錄音', play);
  const compare = button('示範 → 我的錄音', () => speak(reference, compare, play));
  const remove = button('刪除錄音', () => {
    stopMedia();
    URL.revokeObjectURL(clips.get(key));
    clips.delete(key);
    syncPlayers();
  });
  root.refresh = () => {
    const active = capture?.key === key;
    start.textContent = active ? '停止錄音' : clips.has(key) ? '重新錄音' : '開始錄音';
    start.classList.toggle('sb-live', active);
    replay.hidden = remove.hidden = active || !clips.has(key);
    compare.hidden = replay.hidden || !reference || !synth;
    if (!active) msg.textContent = '';
  };
  if (navigator.mediaDevices?.getUserMedia && window.MediaRecorder) {
    root.append(row(start, replay, compare, remove), msg);
  } else root.append(note('此裝置無法錄音，可直接開口練習。'));
  root.refresh();
  return root;
}

window.addEventListener('pagehide', clearClips);
