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
 * 영작 입력창: Enter 제출 (Shift+Enter 줄바꿈), 높이 자동 조절,
 * 답이 열린 뒤 입력창 밖에서 누른 Enter / →는 다음 문제, 숫자 1–4는 채점.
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
  let shiftEnter = false;
  const onTextareaKey = (e) => {
    shiftEnter = e.key === 'Enter' && e.shiftKey;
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

export function timeZone() {
  return Intl.DateTimeFormat().resolvedOptions().timeZone || '';
}

export function confirmAction(message) {
  return window.confirm(message);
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
