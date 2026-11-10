// LongTerm7 브라우저 도우미. BrowserInterop.cs에서만 부른다.

/** sentinel이 화면 근처에 오면 OnSentinelVisible을 부른다 (무한 스크롤). */
export function observeSentinel(element, dotnetRef) {
  const observer = new IntersectionObserver((entries) => {
    if (entries.some((e) => e.isIntersecting)) dotnetRef.invokeMethodAsync('OnSentinelVisible');
  }, { rootMargin: '0px 0px 240px 0px' });
  observer.observe(element);
  return {
    // 새 페이지를 붙인 뒤에도 sentinel이 보이면 콜백이 다시 오지 않으므로 관찰을 새로 건다
    rearm() { observer.unobserve(element); observer.observe(element); },
    disconnect() { observer.disconnect(); },
  };
}

// 영작 화면의 키 처리는 하나만 둔다. 떼지 못한 이전 것이 남으면 그쪽이 먼저 preventDefault해서 숫자 키를 가로챈다.
let activeStudyKeys = null;

/**
 * 영작 입력창: Enter 제출 (Shift+Enter 줄바꿈), Esc는 쓰던 문장 지우기 (Clear Draft), 높이 자동 조절,
 * 답이 열린 뒤 입력창 밖에서 누른 Enter / →는 다음 문제, 숫자 1–4는 채점, R은 영어 문장 듣기.
 * 답이 열리면 입력창이 readonly라서 그 안에서 눌러도 입력 중으로 보지 않는다.
 * 조합 중(한글, 모바일 키보드의 단어 입력)에 누른 Enter는 keydown에서 건너뛰므로,
 * 그 Enter로 줄바꿈이 들어오려 할 때(beforeinput) 막고 제출한다.
 */
export function attachStudyKeys(textarea, dotnetRef) {
  activeStudyKeys?.dispose();
  const grow = () => {
    textarea.style.height = 'auto';
    textarea.style.height = `${textarea.scrollHeight}px`;
  };
  const submit = () => dotnetRef.invokeMethodAsync('OnEnter', textarea.value);
  // 쓰던 문장을 지운다. 브라우저의 편집 명령으로 지워야 Ctrl/Cmd+Z로 되살릴 수 있다. input 이벤트가 나가서 Blazor 쪽 값도 비워진다.
  const clear = () => {
    textarea.focus();
    if (textarea.readOnly || textarea.value === '') return;
    textarea.select();
    if (!document.execCommand('delete') || textarea.value !== '') {
      textarea.value = '';
      textarea.dispatchEvent(new Event('input', { bubbles: true }));
    }
  };
  let shiftEnter = false;
  const onTextareaKey = (e) => {
    shiftEnter = e.key === 'Enter' && e.shiftKey;
    // 조합 중의 Esc는 브라우저가 조합을 취소하는 데 쓰므로 건드리지 않는다
    if (e.key === 'Escape' && !e.isComposing && e.keyCode !== 229 && !e.shiftKey && !e.altKey && !e.ctrlKey && !e.metaKey
      && !textarea.readOnly && textarea.value !== '') {
      e.preventDefault();
      clear();
      return;
    }
    if (e.key !== 'Enter' || e.shiftKey || e.isComposing || e.keyCode === 229) return;
    e.preventDefault();
    submit();
  };
  const onBeforeInput = (e) => {
    if (shiftEnter || (e.inputType !== 'insertLineBreak' && e.inputType !== 'insertParagraph')) return;
    e.preventDefault();
    submit();
  };
  const onDocumentKey = (e) => {
    if (e.defaultPrevented || e.isComposing || e.altKey || e.ctrlKey || e.metaKey) return;
    const t = e.target;
    const editing = t instanceof HTMLElement
      && (t.isContentEditable || ((t.tagName === 'TEXTAREA' || t.tagName === 'INPUT' || t.tagName === 'SELECT') && !t.readOnly));
    if (editing) return;
    const onControl = t instanceof HTMLButtonElement || t instanceof HTMLAnchorElement;
    if (e.key === 'ArrowRight' || (e.key === 'Enter' && !onControl)) {
      e.preventDefault();
      dotnetRef.invokeMethodAsync('OnNextKey');
    } else if (e.key >= '1' && e.key <= '4' && e.key.length === 1) {
      e.preventDefault();
      dotnetRef.invokeMethodAsync('OnGradeKey', Number(e.key));
    } else if (e.code === 'KeyR' && !e.shiftKey) {
      // 한글 입력 상태에서는 e.key가 'ㄱ'이므로 자판 위치로 본다
      e.preventDefault();
      dotnetRef.invokeMethodAsync('OnSpeakKey');
    }
  };
  textarea.addEventListener('keydown', onTextareaKey);
  textarea.addEventListener('beforeinput', onBeforeInput);
  textarea.addEventListener('input', grow);
  document.addEventListener('keydown', onDocumentKey);
  grow();
  const handle = {
    grow,
    focus() { textarea.focus(); },
    clear,
    dispose() {
      textarea.removeEventListener('keydown', onTextareaKey);
      textarea.removeEventListener('beforeinput', onBeforeInput);
      textarea.removeEventListener('input', grow);
      document.removeEventListener('keydown', onDocumentKey);
      if (activeStudyKeys === handle) activeStudyKeys = null;
    },
  };
  activeStudyKeys = handle;
  return handle;
}

/** 같은 origin의 CSV를 받아 파일로 저장한다. 실패하면 서버 메시지를 돌려준다. */
export async function download(url, fallbackName) {
  let response;
  try {
    response = await fetch(url, { credentials: 'same-origin' });
  } catch {
    return { ok: false, status: 0, message: '' };
  }
  if (!response.ok) {
    let message = '';
    try {
      const problem = await response.json();
      message = problem.detail || problem.title || '';
    } catch { /* 본문이 JSON이 아니다 */ }
    return { ok: false, status: response.status, message };
  }
  const blob = await response.blob();
  const name = fileNameOf(response.headers.get('Content-Disposition')) || fallbackName;
  const link = document.createElement('a');
  link.href = URL.createObjectURL(blob);
  link.download = name;
  document.body.appendChild(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(link.href), 1000);
  return { ok: true, status: response.status, message: '' };
}

function fileNameOf(header) {
  if (!header) return null;
  const encoded = /filename\*\s*=\s*utf-8''([^;]+)/i.exec(header);
  if (encoded) {
    try { return decodeURIComponent(encoded[1].trim().replace(/^"|"$/g, '')); } catch { /* 아래로 */ }
  }
  const plain = /filename\s*=\s*"?([^";]+)"?/i.exec(header);
  return plain ? plain[1].trim() : null;
}

/** 브라우저의 연결 상태가 바뀌면 OnNetwork(online)을 부른다 (오프라인 모드, SyncQueue). 지금 상태를 돌려준다. */
export function watchNetwork(dotnetRef) {
  addEventListener('online', () => dotnetRef.invokeMethodAsync('OnNetwork', true));
  addEventListener('offline', () => dotnetRef.invokeMethodAsync('OnNetwork', false));
  return navigator.onLine;
}

/**
 * 새 버전 알림 (D13). 새 서비스 워커가 설치를 마치고 기다리면 OnNewVersion을 부른다.
 * 바꾸는 것은 사용자가 고를 때(applyAppUpdate)뿐이다. 한 시간마다, 그리고 화면으로 돌아올 때 새 버전을 확인한다.
 */
export async function watchAppUpdates(dotnetRef) {
  if (!('serviceWorker' in navigator)) return;
  const reg = await navigator.serviceWorker.ready;
  const notify = () => dotnetRef.invokeMethodAsync('OnNewVersion');
  const track = (worker) => worker?.addEventListener('statechange', () => {
    if (worker.state === 'installed' && navigator.serviceWorker.controller) notify();
  });
  if (reg.waiting && navigator.serviceWorker.controller) notify();
  track(reg.installing);
  reg.addEventListener('updatefound', () => track(reg.installing));
  const check = () => reg.update().catch(() => { /* 오프라인 */ });
  setInterval(check, 60 * 60 * 1000);
  document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible') check(); });
}

/**
 * 서비스 워커가 이 화면의 요청을 받을 때까지 기다린다 (처음 설치할 때는 앱 파일을 다 받은 뒤에야 맡는다).
 * 그래야 미리 받는 응답이 캐시에 남는다. 서비스 워커가 없거나 30초 안에 맡지 않으면 false.
 */
export function offlineCacheReady() {
  if (!('serviceWorker' in navigator)) return false;
  if (navigator.serviceWorker.controller) return true;
  return new Promise((resolve) => {
    const timer = setTimeout(() => resolve(false), 30000);
    navigator.serviceWorker.addEventListener('controllerchange', () => { clearTimeout(timer); resolve(true); }, { once: true });
  });
}

/** 기다리던 새 버전으로 바꾸고 새로고침한다. */
export async function applyAppUpdate() {
  const reg = await navigator.serviceWorker?.getRegistration();
  if (!reg?.waiting) {
    location.reload();
    return;
  }
  navigator.serviceWorker.addEventListener('controllerchange', () => location.reload(), { once: true });
  reg.waiting.postMessage({ type: 'SKIP_WAITING' });
}

export function timeZone() {
  return Intl.DateTimeFormat().resolvedOptions().timeZone || '';
}

export function confirmAction(message) {
  return window.confirm(message);
}

// 영어 문장 읽기 (Web Speech API, 이 기기의 음성). 고른 음성, 속도, 자동 재생은 이 기기에만 저장한다.
const SPEECH_KEYS = { voice: 'lt7.tts.voice', rate: 'lt7.tts.rate', auto: 'lt7.tts.auto' };
const SPEECH_RATES = [0.8, 1];

const store = {
  get(key) {
    try { return localStorage.getItem(key); } catch { return null; } // 저장소가 막힌 브라우저
  },
  set(key, value) {
    try {
      if (value === null || value === '') localStorage.removeItem(key);
      else localStorage.setItem(key, value);
    } catch { /* 저장하지 못하면 기본값으로 쓴다 */ }
  },
};

export function canSpeak() {
  return 'speechSynthesis' in window && typeof SpeechSynthesisUtterance === 'function';
}

const englishVoices = () => window.speechSynthesis.getVoices().filter((v) => /^en([-_]|$)/i.test(v.lang));

// Chrome은 처음에 빈 목록을 주고 voiceschanged 뒤에 채운다. 미리 한 번 불러 둔다.
if (canSpeak()) window.speechSynthesis.getVoices();

// Apple의 장난 음성과 옛 음성. 시스템 음성이 영어가 아닌 Mac의 Chrome에서는 영어 음성이 이름순으로 와서 Albert가 맨 앞이다.
const ODD_VOICE = /^(Albert|Bad News|Bahh|Bells|Boing|Bubbles|Cellos|Good News|Jester|Organ|Superstar|Trinoids|Whisper|Wobble|Zarvox|Fred|Junior|Kathy|Ralph|Eddy|Flo|Grandma|Grandpa|Reed|Rocko|Sandy|Shelley)\b/;

/** 고른 음성 → 기본 미국 영어 → 미국 영어 → 아무 영어 (자동으로 고를 때는 장난 음성을 뺀다). 하나도 없으면 null이고 lang만 보고 브라우저가 고른다. */
function pickVoice(voices) {
  const saved = store.get(SPEECH_KEYS.voice);
  const us = (v) => /^en[-_]US$/i.test(v.lang);
  const plain = voices.filter((v) => !ODD_VOICE.test(v.name));
  return voices.find((v) => v.voiceURI === saved)
    ?? plain.find((v) => us(v) && v.default) ?? plain.find(us) ?? plain[0] ?? voices[0] ?? null;
}

function speechRate() {
  const rate = Number(store.get(SPEECH_KEYS.rate));
  return SPEECH_RATES.includes(rate) ? rate : 1;
}

/**
 * 영어 문장을 읽는다. 앞에 읽던 것은 끊는다.
 * 기다리지 않고 바로 speak를 부른다: iOS Safari는 누른 순간 안에서 불러야 소리를 낸다.
 * lang을 정하지 않으면 한국어 기기에서 한국어 음성이 영어를 읽는다.
 */
export function speak(text) {
  if (!canSpeak() || !text) return false;
  const synth = window.speechSynthesis;
  if (synth.speaking || synth.pending) synth.cancel();
  if (synth.paused) synth.resume(); // 탭을 오래 비운 뒤 멈춘 채로 남는 경우가 있다
  const utterance = new SpeechSynthesisUtterance(text);
  const voice = pickVoice(englishVoices());
  if (voice) utterance.voice = voice;
  utterance.lang = voice?.lang ?? 'en-US';
  utterance.rate = speechRate();
  synth.speak(utterance);
  return true;
}

export function stopSpeaking() {
  if (canSpeak()) window.speechSynthesis.cancel();
}

/** waitForVoices(설정 화면)면 음성 목록이 아직 비어 있을 때 voiceschanged를 잠깐 기다린다. */
export async function speechSettings(waitForVoices) {
  if (!canSpeak()) return { supported: false, voice: null, rate: 1, autoPlay: false, voices: [] };
  let voices = englishVoices();
  if (voices.length === 0 && waitForVoices) {
    await new Promise((resolve) => {
      const done = () => { window.speechSynthesis.removeEventListener('voiceschanged', done); resolve(); };
      window.speechSynthesis.addEventListener('voiceschanged', done);
      setTimeout(done, 1500);
    });
    voices = englishVoices();
  }
  return {
    supported: true,
    // 지금 목록에 없어도(음성이 늦게 오는 Android 등) 고른 값을 그대로 둔다. 속도만 바꿔도 지워지지 않게.
    voice: store.get(SPEECH_KEYS.voice) || null,
    rate: speechRate(),
    autoPlay: store.get(SPEECH_KEYS.auto) === '1',
    voices: voices.map((v) => ({ id: v.voiceURI, name: v.name, lang: v.lang })),
  };
}

/** voice가 null이면 자동으로 고른다. */
export function setSpeechSettings(voice, rate, autoPlay) {
  store.set(SPEECH_KEYS.voice, voice);
  store.set(SPEECH_KEYS.rate, SPEECH_RATES.includes(rate) && rate !== 1 ? String(rate) : null);
  store.set(SPEECH_KEYS.auto, autoPlay ? '1' : null);
}

/**
 * 자동 재생을 켠 기기에서 부른다. 답은 제출을 기다린 뒤에 열리므로 누른 순간 밖에서 읽게 된다.
 * iOS Safari는 처음 한 번은 누른 순간 안에서 읽어야 그 뒤로 소리를 내므로, 첫 입력 때 빈 문장을 읽어 둔다.
 * 터치의 pointerdown은 누른 순간으로 치지 않고 스크롤에도 생기므로 click을 쓴다.
 */
let speechPrimed = false;
export function primeSpeech() {
  if (speechPrimed || !canSpeak()) return;
  speechPrimed = true;
  const prime = () => {
    document.removeEventListener('click', prime, true);
    document.removeEventListener('keydown', prime, true);
    const silent = new SpeechSynthesisUtterance(' ');
    silent.volume = 0;
    window.speechSynthesis.speak(silent);
  };
  document.addEventListener('click', prime, true);
  document.addEventListener('keydown', prime, true);
}

/** 글을 클립보드에 복사한다. Clipboard API가 막혀 있으면(보안 컨텍스트가 아닌 http 등) 예전 방식으로 한 번 더 시도한다. */
export async function copyText(text) {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    const active = document.activeElement;
    const area = document.createElement('textarea');
    area.value = text;
    area.setAttribute('readonly', '');
    area.style.position = 'fixed';
    area.style.opacity = '0';
    document.body.appendChild(area);
    area.select();
    let ok = false;
    try { ok = document.execCommand('copy'); } catch { /* 복사할 방법이 없다 */ }
    area.remove();
    if (active instanceof HTMLElement) active.focus();
    return ok;
  }
}
