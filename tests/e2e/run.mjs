// End-to-end run against a live LongTerm7 server (Development, dev login).
import { launch, sleep } from './cdp.mjs';
import { mkdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const BASE = process.env.BASE ?? 'http://localhost:5153';
const OUT = fileURLToPath(new URL('./shots/', import.meta.url));
const SAMPLE = fileURLToPath(new URL('../../samples/sample-courses.csv', import.meta.url));
mkdirSync(OUT, { recursive: true });

const page = await launch({ width: 390, height: 844 });
const J = JSON.stringify;
const results = [];
const check = (name, ok, detail = '') => { results.push({ name, ok, detail }); console.log(`${ok ? 'PASS' : 'FAIL'} ${name} ${detail}`); };
const click = (sel, text) => page.eval(`(() => {
  const els = [...document.querySelectorAll(${J(sel)})];
  const el = ${text ? `els.find(e => e.textContent.includes(${J(text)}))` : 'els[0]'};
  if (!el) throw new Error('no element ' + ${J(sel)} + ' ' + ${J(text ?? '')});
  el.click(); return true; })()`);
const bodyHas = (s) => `document.body.innerText.includes(${J(s)})`;
// 실제 마우스 클릭 (사용자 제스처가 필요한 Clipboard API용)
const realClick = async (sel, index = 0) => {
  const r = await page.eval(`(() => { const el = document.querySelectorAll(${J(sel)})[${index}]; if (!el) return null;
    el.scrollIntoView({ block: 'center' }); const b = el.getBoundingClientRect(); return { x: b.x + b.width / 2, y: b.y + b.height / 2 }; })()`);
  if (!r) throw new Error('no element ' + sel);
  for (const type of ['mousePressed', 'mouseReleased']) await page.send('Input.dispatchMouseEvent', { type, x: r.x, y: r.y, button: 'left', clickCount: 1 });
};
const clipboard = () => page.eval('navigator.clipboard.readText()');
const scheme = (value) => page.send('Emulation.setEmulatedMedia', { features: [{ name: 'prefers-color-scheme', value }] });
const bodyBg = () => page.eval('getComputedStyle(document.body).backgroundColor');
const LIGHT_BG = 'rgb(250, 250, 250)';
const DARK_BG = 'rgb(14, 19, 34)';
const api = (path, init = {}) => page.eval(`fetch(${J(path)}, ${J(init)}).then(async r => ({ status: r.status, body: await r.text() }))`);
// 헤드리스 Chrome에는 소리가 없으므로 speechSynthesis.speak가 받은 문장을 window.__spoken에 모은다. 빈 문장(자동 재생 준비)은 뺀다.
const SPEECH_STUB = `(() => {
  window.__spoken = [];
  if (!('speechSynthesis' in window)) return;
  window.speechSynthesis.speak = (u) => { if (u.text.trim()) window.__spoken.push({ text: u.text, lang: u.lang }); };
})()`;
const spoken = () => page.eval('window.__spoken');

try {
  // 1. 로그인
  await page.send('Browser.grantPermissions', { origin: BASE, permissions: ['clipboardReadWrite', 'clipboardSanitizedWrite'] });
  await page.send('Emulation.setFocusEmulationEnabled', { enabled: true });
  await page.send('Page.addScriptToEvaluateOnNewDocument', { source: SPEECH_STUB });
  await scheme('dark');
  await page.goto(BASE + '/');
  await page.waitFor(bodyHas('개발용 로그인'));
  check('login follows system dark and shows theme toggle',
    (await bodyBg()) === DARK_BG && await page.eval(`document.querySelectorAll('.login .theme-option').length === 3`), await bodyBg());
  await page.shot(OUT + '01-login-dark.png');
  await scheme('light');
  await page.shot(OUT + '01-login.png');
  if (process.env.E2E_EMAIL) {
    // 기존 데이터가 있는 DB에서는 새 사용자로 돌린다
    await page.eval(`(() => { const input = document.querySelector('form.dev input[type=email]');
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(input, ${J(process.env.E2E_EMAIL)});
      input.dispatchEvent(new Event('change', { bubbles: true })); return true; })()`);
  }
  await click('form.dev button[type=submit]');
  await page.waitFor(`!document.querySelector('form.dev') && ${bodyHas('오늘')}`);
  check('dev login shows app shell', true);
  for (const width of [390, 360]) {
    await page.send('Emulation.setDeviceMetricsOverride', { width, height: 844, deviceScaleFactor: 1, mobile: true });
    await sleep(200);
    const bar = await page.eval(`(() => { const t = (s) => document.querySelector(s).getBoundingClientRect().top;
      return { sameRow: Math.abs(t('.who') - t('.brand')) < 12, overflow: document.documentElement.scrollWidth > innerWidth }; })()`);
    check(`topbar fits on one row at ${width}px with theme toggle`, bar.sameRow && !bar.overflow, J(bar));
  }
  await page.shot(OUT + '02-topbar-360.png');
  await page.send('Emulation.setDeviceMetricsOverride', { width: 390, height: 844, deviceScaleFactor: 1, mobile: true });
  await page.shot(OUT + '02-home-empty.png');

  // 2. 여러 코스 CSV 가져오기 (실제 file input)
  await page.goto(BASE + '/courses');
  await page.waitFor(bodyHas('CSV 파일 선택'));
  const { root } = await page.send('DOM.getDocument', { depth: -1, pierce: true });
  const { nodeId } = await page.send('DOM.querySelector', { nodeId: root.nodeId, selector: 'input[type=file]' });
  await page.send('DOM.setFileInputFiles', { nodeId, files: [SAMPLE] });
  await page.waitFor(`${bodyHas('기본동사 get')} && ${bodyHas('SmallTalk')}`);
  check('multi CSV import created both courses', true, await page.eval(`document.querySelector('.import-result')?.innerText ?? ''`));
  await page.fullShot(OUT + '03-courses-imported.png');

  // 3. 진행 시작: 기본동사 get은 진도 8부터, SmallTalk은 진도 1부터
  const courses = JSON.parse((await api('/api/courses')).body);
  const get = courses.find((s) => s.name === '기본동사 get');
  const talk = courses.find((s) => s.name === 'SmallTalk');
  for (const [s, start] of [[get, 8], [talk, 1]]) {
    await page.eval(`(() => {
      const row = [...document.querySelectorAll('a.name')].find(a => a.textContent.trim() === ${J(s.name)}).closest('li.row');
      [...row.querySelectorAll('button')].find(b => b.textContent.includes('진행 시작')).click(); return true; })()`);
    await page.waitFor(`document.querySelector('input.input.num[type=number][min="1"]:not([max])')`);
    await page.eval(`(() => {
      const input = document.querySelector('input.input.num[type=number][min="1"]:not([max])');
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(input, ${J(String(start))});
      input.dispatchEvent(new Event('change', { bubbles: true }));
      input.closest('form').querySelector('button[type=submit]').click(); return true; })()`);
    await page.waitFor(`fetch('/api/courses/${s.id}').then(r => r.json()).then(x => x.isActive && x.progress === ${start})`);
  }
  check('activated courses with chosen start progress', true);
  await page.fullShot(OUT + '04-courses-active.png');

  // 3b. 멈추는 방법 고르기: 목록에서 펼치고, 고르지 않고 닫고, 이번 회차 끝까지로 예약한다
  const rowOf = (name) => `[...document.querySelectorAll('a.name')].find(a => a.textContent.trim() === ${J(name)}).closest('li.row')`;
  const rowText = (name) => page.eval(`${rowOf(name)}.innerText`);
  const openStop = async () => {
    await page.eval(`(() => { [...${rowOf(talk.name)}.querySelectorAll('button')].find(b => b.textContent.includes('진행 멈추기')).click(); return true; })()`);
    await page.waitFor(`document.querySelector('.stop-picker')`);
  };
  const stopChoices = () => page.eval(`[...document.querySelectorAll('.stop-picker button')].map(b => (b.querySelector('b') ?? b).textContent.trim())`);
  const fits = () => page.eval(`document.documentElement.scrollWidth <= innerWidth`);
  const courseNow = async () => JSON.parse((await api(`/api/courses/${talk.id}`)).body);
  const THREE = J(['즉시 멈추기', '이번 회차 끝까지 하고 멈추기', '닫기']);
  const RESERVED = J(['즉시 멈추기', '예약 취소', '닫기']);
  await openStop();
  check('course list offers two ways to stop, each explained',
    J(await stopChoices()) === THREE && await page.eval(`[...document.querySelectorAll('.stop-option span')].every(s => s.textContent.trim().length > 5)`), J(await stopChoices()));
  check('stop choices fit on mobile', await fits());
  await page.fullShot(OUT + '04b-stop-picker-list.png');
  await click('.stop-picker button', '닫기');
  await page.waitFor(`!document.querySelector('.stop-picker')`);
  check('closing the stop choices changes nothing', (await courseNow()).isActive && !(await courseNow()).stopPlan);
  await openStop();
  await click('.stop-picker button', '이번 회차 끝까지');
  await page.waitFor(`!document.querySelector('.stop-picker') && ${bodyHas('이번 회차까지만')}`);
  check('course list shows the reservation', (await rowText(talk.name)).includes('진행 중, 오늘 DAY 001 · 이번 회차까지만')
    && !(await rowText(get.name)).includes('이번 회차까지만'), await rowText(talk.name));
  await page.fullShot(OUT + '04c-stop-reserved-list.png');
  await openStop();
  check('reserved course in the list can be cancelled', J(await stopChoices()) === RESERVED && await fits(), J(await stopChoices()));
  await page.fullShot(OUT + '04c2-stop-cancel-list.png');
  await click('.stop-picker button', '예약 취소');
  await page.waitFor(`!document.querySelector('.stop-picker') && !${bodyHas('이번 회차까지만')}`);
  check('cancelling before the last day keeps the progress', (await rowText(talk.name)).includes('진행 중, 오늘 DAY 001')
    && (await courseNow()).progress === 1 && !(await courseNow()).stopPlan, await rowText(talk.name));
  await openStop();
  await click('.stop-picker button', '이번 회차 끝까지');
  await page.waitFor(`!document.querySelector('.stop-picker') && ${bodyHas('이번 회차까지만')}`);

  // 3c. 새 Day가 끝나면(진도 4 > Day 3) 목록과 상세에 "복습만 남음"이 나오고, 오늘과 영작 화면도 열린다
  await api(`/api/courses/${talk.id}/progress`, { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: J({ progress: 4 }) });
  await page.goto(BASE + '/courses');
  await page.waitFor(bodyHas('복습만 남음 · 28일'));
  check('course list shows only reviews are left', !(await rowText(talk.name)).includes('오늘 DAY'), await rowText(talk.name));
  await page.goto(`${BASE}/courses/${talk.id}`);
  await page.waitFor(bodyHas('복습만 남음 · 28일'));
  check('course detail stays on the last day of the round', (await page.eval(`document.querySelector('.page-head .day').innerText`)).includes('DAY 003'));
  await page.shot(OUT + '04d-review-only-detail.png');
  await page.goto(BASE + '/');
  await page.waitFor(bodyHas('SmallTalk'));
  await page.fullShot(OUT + '04e-review-only-today.png');
  await page.goto(`${BASE}/study/${talk.id}`);
  await page.waitFor(`document.querySelector('textarea#writing')`);
  check('study page opens a review-only course', true);

  // 3c-2. 복습만 남은 코스의 오늘과 영작 화면. 카드 3장(Day 1~3)인 코스를 따로 만들어 진도를 옮겨 가며 보고, 끝나면 지운다
  const json = (method, path, body) => api(path, { method, headers: { 'Content-Type': 'application/json' }, body: J(body) });
  const reservedCourse = async () => {
    const course = JSON.parse((await json('POST', '/api/courses', { name: '복습 코스', dayCapacity: 100 })).body);
    await api(`/api/courses/${course.id}/import`, { method: 'POST', headers: { 'Content-Type': 'text/csv' }, body: 'korean,english\n하나,one\n둘,two\n셋,three' });
    await json('POST', `/api/courses/${course.id}/activate`, { startProgress: 3 });
    await api(`/api/courses/${course.id}/stop-after-round`, { method: 'POST' });
    return course;
  };
  let only = await reservedCourse();
  const onlyAt = (progress) => json('PUT', `/api/courses/${only.id}/progress`, { progress });
  const onlyToday = async () => JSON.parse((await api(`/api/courses/${only.id}/today`)).body);
  const sync = (cardId, grade, scheduleOffset, daysAgo = 0) => json('POST', '/api/sync',
    { clientId: crypto.randomUUID(), cardId, text: 'x', submittedAt: new Date(Date.now() - daysAgo * 86400000).toISOString(), scheduleOffset, grade });
  const homeCard = async () => {
    await page.goto(BASE + '/');
    await page.waitFor(bodyHas('복습 코스'));
    return page.eval(`[...document.querySelectorAll('.today-card')].find(c => c.innerText.includes('복습 코스')).innerText`);
  };
  const studyText = async (query, wait) => {
    await page.goto(`${BASE}/study/${only.id}${query}`);
    await page.waitFor(wait);
    return page.eval(`document.querySelector('.study').innerText`);
  };

  await onlyAt(4);
  let text = await homeCard();
  check('home shows only reviews are left instead of a day', /복습만 남음\s+28일/.test(text) && !/오늘\s+DAY/.test(text) && await fits(), J(text));
  text = await studyText('', `document.querySelector('textarea#writing')`);
  check('study header shows only reviews are left', text.includes('복습만 남음 · 28일') && await fits());
  await page.shot(OUT + '04i-review-only-study.png');

  await onlyAt(10);
  text = await homeCard();
  check('home says there is nothing to review on an empty day',
    text.includes('오늘 복습할 카드가 없습니다') && !text.includes('아직 카드가 없습니다') && !text.includes('시작') && await fits(), J(text));
  await page.fullShot(OUT + '04j-empty-day-today.png');
  text = await studyText('', bodyHas('오늘 복습할 카드가 없습니다'));
  check('study page explains the empty day', text.includes('복습만 남음 · 22일') && !text.includes('카드를 넣거나'), J(text));
  await page.shot(OUT + '04k-empty-day-study.png');

  // 마지막 새 Day(20) 전의 빈 날: 진도 5의 칸은 Day 5, 4, 3, 2인데 카드가 없다
  const gap = JSON.parse((await json('POST', '/api/courses', { name: '빈 Day 코스', dayCapacity: 100 })).body);
  await api(`/api/courses/${gap.id}/import`, { method: 'POST', headers: { 'Content-Type': 'text/csv' }, body: 'day,korean,english\n1,하나,one\n20,스물,twenty' });
  await json('POST', `/api/courses/${gap.id}/activate`, { startProgress: 5 });
  await api(`/api/courses/${gap.id}/stop-after-round`, { method: 'POST' });
  await page.goto(BASE + '/');
  await page.waitFor(bodyHas('빈 Day 코스'));
  text = await page.eval(`[...document.querySelectorAll('.today-card')].find(c => c.innerText.includes('빈 Day 코스')).innerText`);
  check('home says an empty day before the last new day passes', text.includes('공부하지 않아도 내일로 넘어갑니다') && text.includes('DAY 005') && !text.includes('시작'), J(text));
  await page.goto(`${BASE}/study/${gap.id}`);
  await page.waitFor(bodyHas('오늘 복습할 카드가 없습니다'));
  text = await page.eval(`document.querySelector('.study').innerText`);
  check('study says an empty day before the last new day passes', text.includes('공부하지 않아도 내일로 넘어갑니다') && !text.includes('카드를 넣거나') && !text.includes('복습만 남음'), J(text));
  await api(`/api/courses/${gap.id}`, { method: 'DELETE' });

  await onlyAt(31);
  const [lastCard] = (await onlyToday()).cards;
  await sync(lastCard.cardId, 'Good', 28);
  text = await studyText('?done=1', `document.querySelector('.finish')`);
  check('finish on the last day says the course stops', text.includes('자동으로 멈춥니다') && !text.includes('다음 Day'), J(text));
  await page.shot(OUT + '04l-last-day-finish.png');
  await onlyAt(4);
  for (const c of (await onlyToday()).cards) await sync(c.cardId, 'Good', c.offset);
  text = await studyText('?done=1', `document.querySelector('.finish')`);
  check('finish in the review-only period does not promise a new day', text.includes('새 Day 없이 복습만 27일') && !text.includes('다음 Day'), J(text));
  await page.shot(OUT + '04m-review-only-finish.png');
  await onlyAt(3);
  text = await studyText('?done=1', `document.querySelector('.finish')`);
  check('finish on the last new day says only reviews are left', text.includes('새 Day 없이 복습만 28일') && text.includes('DAY 003'), J(text));

  // 빈 날에도 보강은 나온다: 어제 15일 후 칸에서 "다시"로 채점한 카드 (같은 날의 마지막 채점이 이기므로 새 코스 카드로 한다)
  await api(`/api/courses/${only.id}`, { method: 'DELETE' });
  only = await reservedCourse();
  await sync((await onlyToday()).cards[0].cardId, 'Again', 28, 1);
  await onlyAt(10);
  text = await homeCard();
  check('reinforcement on an empty day can be started', /보강\s+0 \/ 1/.test(text) && text.includes('오늘 복습할 카드가 없습니다') && text.includes('시작'), J(text));
  await page.fullShot(OUT + '04n-empty-day-reinforce.png');
  text = await studyText('', `document.querySelector('textarea#writing')`);
  check('study opens the reinforcement card on an empty day', text.includes('보강') && text.includes('복습만 남음 · 22일'));
  await page.send('Emulation.setDeviceMetricsOverride', { width: 1280, height: 844, deviceScaleFactor: 1, mobile: false });
  await homeCard();
  await page.eval(`window.scrollTo(0, document.body.scrollHeight)`);
  check('review-only home fits on desktop', (await page.eval('innerWidth')) === 1280 && await fits());
  await page.shot(OUT + '04o-empty-day-reinforce-desktop.png');
  await page.send('Emulation.setDeviceMetricsOverride', { width: 390, height: 844, deviceScaleFactor: 1, mobile: true });
  await api(`/api/courses/${only.id}`, { method: 'DELETE' });

  // 3d. 상세도 같은 선택지를 쓴다. 즉시 멈추면 예약도 지워지고, 다시 시작하면 예약이 없다
  await page.goto(`${BASE}/courses/${talk.id}`);
  await page.waitFor(bodyHas('진행 멈추기'));
  await click('button', '진행 멈추기');
  await page.waitFor(`document.querySelector('.stop-picker')`);
  for (const [width, mobile, shot] of [[1280, false, '04e2-stop-cancel-detail-desktop.png'], [390, true, '04e3-stop-cancel-detail.png']]) {
    await page.send('Emulation.setDeviceMetricsOverride', { width, height: 844, deviceScaleFactor: 1, mobile });
    await sleep(200);
    check(`reserved course offers stopping now and cancelling at ${width}px`, J(await stopChoices()) === RESERVED && await fits(), J(await stopChoices()));
    await page.shot(OUT + shot);
  }
  // 예약한 끝(Day 3 + 28 = 진도 31)을 넘는 진도는 거절하고, 취소하면 다음 회차 Day 1부터 시작한다
  const setProgress = async (n) => {
    await page.eval(`(() => { const input = document.querySelector('form.actions input[type=number]'); input.value = '${n}';
      input.dispatchEvent(new Event('change', { bubbles: true })); return true; })()`);
    await click('button[type=submit]', '진도 바꾸기');
  };
  await setProgress(32);
  await page.waitFor(bodyHas('예약을 먼저 취소하세요'));
  const refused = await courseNow();
  check('progress past the reserved end is refused with a hint', refused.progress === 4 && refused.stopPlan?.daysLeft === 28, J(refused.stopPlan));
  await page.shot(OUT + '04e4-progress-refused.png');
  await setProgress(10);
  await page.waitFor(bodyHas('복습만 남음 · 22일'));
  check('progress within the reserved end keeps the reservation', (await courseNow()).stopPlan?.afterRound === 1);
  await click('.stop-picker button', '예약 취소');
  await page.waitFor(`!document.querySelector('.stop-picker') && ${bodyHas('진행 중, 오늘 DAY 001 (2회차)')}`);
  check('cancelling while only reviews are left starts the next round', (await courseNow()).progress === 4 && !(await courseNow()).stopPlan);

  await click('button', '진행 멈추기');
  await page.waitFor(`document.querySelector('.stop-picker')`);
  await click('.stop-picker button', '이번 회차 끝까지');
  await page.waitFor(`!document.querySelector('.stop-picker') && ${bodyHas('이번 회차까지만')}`);
  await click('button', '진행 멈추기');
  await page.waitFor(`document.querySelector('.stop-picker')`);
  await click('.stop-picker button', '즉시 멈추기');
  await page.waitFor(`!document.querySelector('.stop-picker') && ${bodyHas('시작 Day')}`);
  check('stop now stops the course', (await courseNow()).isActive === false);
  await click('button[type=submit]', '진행 시작');
  await page.waitFor(`${bodyHas('진행 중, 오늘 DAY 001')}`);
  check('restarted course has no reservation', !(await page.eval(bodyHas('이번 회차까지만'))) && !(await courseNow()).stopPlan);
  for (const [width, mobile, shot] of [[390, true, '04f-stop-picker-detail.png'], [1280, false, '04g-stop-picker-detail-desktop.png']]) {
    await page.send('Emulation.setDeviceMetricsOverride', { width, height: 844, deviceScaleFactor: 1, mobile });
    await click('button', '진행 멈추기');
    await page.waitFor(`document.querySelector('.stop-picker')`);
    check(`course detail offers the same choices at ${width}px`, J(await stopChoices()) === THREE && await fits(), J(await stopChoices()));
    await page.shot(OUT + shot);
    await click('.stop-picker button', '닫기');
    await page.waitFor(`!document.querySelector('.stop-picker')`);
  }
  await page.goto(BASE + '/courses');
  await page.waitFor(bodyHas('SmallTalk'));
  await openStop();
  await page.eval(`(() => { document.querySelector('.stop-picker').scrollIntoView({ block: 'center' }); return true; })()`);
  check('stop choices fit on desktop list', (await page.eval('innerWidth')) === 1280 && await fits());
  await page.shot(OUT + '04h-stop-picker-list-desktop.png');
  await page.send('Emulation.setDeviceMetricsOverride', { width: 390, height: 844, deviceScaleFactor: 1, mobile: true });

  // 3e. 이 기기에 남은 지난 날의 제출은 코스를 읽거나 진행을 바꾸기 전에 먼저 보낸다. 나중에 가면 바꾼 진도를 1 올려 Day 1을 건너뛴다
  only = await reservedCourse();
  const me = JSON.parse((await api('/api/auth/me')).body);
  const [queuedCard] = JSON.parse((await api(`/api/courses/${only.id}/cards`)).body);
  const leaveUnsent = (daysAgo) => page.eval(`(() => {
    const at = new Date(Date.now() - ${daysAgo} * 86400000).toISOString();
    const list = JSON.parse(localStorage.getItem('lt7.queue') ?? '[]');
    list.push({ clientId: crypto.randomUUID(), userId: ${me.id}, courseId: ${only.id}, cardId: ${queuedCard.id}, text: 'late', submittedAt: at, studyDate: at.slice(0, 10), offset: null, grade: 'Good', sent: false });
    localStorage.setItem('lt7.queue', JSON.stringify(list)); return true; })()`);
  const unsent = () => page.eval(`JSON.parse(localStorage.getItem('lt7.queue') ?? '[]').filter(e => !e.sent).length`);
  const onlyNow = async () => JSON.parse((await api(`/api/courses/${only.id}`)).body);
  const onlyRow = rowOf('복습 코스');
  await onlyAt(10);
  await page.goto(BASE + '/settings');
  await page.waitFor(`document.querySelector('.speech-settings')`);
  await leaveUnsent(1);
  await click('.nav a[href="courses"]');
  await page.waitFor(bodyHas('복습 코스'));
  check('course list sends unsent work before loading', (await rowText('복습 코스')).includes('복습만 남음 · 21일') && await unsent() === 0, await rowText('복습 코스'));
  await leaveUnsent(2);
  await page.eval(`(() => { [...${onlyRow}.querySelectorAll('button')].find(b => b.textContent.includes('진행 멈추기')).click(); return true; })()`);
  await page.waitFor(`document.querySelector('.stop-picker')`);
  await click('.stop-picker button', '예약 취소');
  await page.waitFor(`!document.querySelector('.stop-picker') && ${onlyRow}.innerText.includes('(2회차)')`);
  check('cancelling sends unsent work first so day 1 is not skipped', await unsent() === 0 && (await onlyNow()).progress === 4, J([await unsent(), (await onlyNow()).progress]));
  await leaveUnsent(3);
  await click('a.name', '복습 코스');
  await page.waitFor(bodyHas('진도 바꾸기'));
  check('course detail sends unsent work before loading', (await page.eval(`document.querySelector('.course-status').innerText`)).includes('DAY 002 (2회차)') && await unsent() === 0);
  await leaveUnsent(4);
  await setProgress(9);
  await page.waitFor(bodyHas('오늘 진도를 9(으)로 바꿨습니다'));
  check('changing progress sends unsent work first', await unsent() === 0 && (await onlyNow()).progress === 9, J([await unsent(), (await onlyNow()).progress]));

  // 3f. 3회차로 예약한 뒤 Day가 3개에서 12개로 늘면 진도 9는 1회차다. 예약은 그대로 3회차까지다
  await api(`/api/courses/${only.id}/stop-after-round`, { method: 'POST' });
  await api(`/api/courses/${only.id}/import`, { method: 'POST', headers: { 'Content-Type': 'text/csv' }, body: 'day,korean,english\n12,열둘,twelve' });
  await page.goto(BASE + '/courses');
  await page.waitFor(bodyHas('복습 코스'));
  check('reservation names its round when it is not the current one', (await rowText('복습 코스')).includes('진행 중, 오늘 DAY 009 · 3회차까지만'), await rowText('복습 코스'));
  await page.goto(`${BASE}/courses/${only.id}`);
  await page.waitFor(bodyHas('진도 바꾸기'));
  check('reserved course explains that days without cards also count', (await page.eval(`document.querySelector('.hint').innerText`)).includes('복습할 카드가 없는 날'));
  await api(`/api/courses/${only.id}`, { method: 'DELETE' });

  // 4. 오늘 화면
  await page.goto(BASE + '/');
  await page.waitFor(`${bodyHas('기본동사 get')} && ${bodyHas('SmallTalk')}`);
  const today = JSON.parse((await api('/api/today')).body);
  const getToday = today.courses.find((s) => s.name === '기본동사 get');
  check('today set for N=8 is days 8,7,6,5,2', J(getToday.slots.map((x) => x.day)) === J([8, 7, 6, 5, 2]), J(getToday.slots.map((x) => x.day)));
  await page.fullShot(OUT + '05-today.png');

  // 4b. 영어 음성 설정: 이 기기에만 저장하고, 자동 재생을 켠다
  await page.goto(BASE + '/settings');
  await page.waitFor(`document.querySelector('.speech-settings input[type=checkbox]')`);
  await realClick('.speech-settings input[type=checkbox]');
  await page.waitFor(`localStorage.getItem('lt7.tts.auto') === '1'`);
  check('auto-play setting is saved on this device', true);
  await realClick('.speech-settings .actions .btn');
  check('settings can try the english voice', (await spoken()).at(-1)?.text.startsWith('This is how'), J(await spoken()));
  await page.shot(OUT + '05b-settings-speech.png');

  // 5. 영작
  await page.goto(`${BASE}/study/${get.id}`);
  await page.waitFor(`document.querySelector('textarea#writing')`);
  await page.shot(OUT + '06-study-question.png');
  await page.eval(`document.querySelector('textarea#writing').focus()`);
  await page.key('Enter');
  await page.waitFor(bodyHas('내용을 입력해 주세요.'));
  check('empty submit is rejected inline', true);

  // 5a. Clear Draft: Esc와 ✕ 버튼으로 쓰던 문장을 지운다
  const draft = () => page.eval(`document.querySelector('textarea#writing').value`);
  const focused = () => page.eval(`document.activeElement?.id === 'writing'`);
  check('no clear button while the draft is empty', await page.eval(`!document.querySelector('.label-row .clear')`));
  await page.type('I will clear this.');
  await page.waitFor(`document.querySelector('.label-row .clear')`);
  await page.shot(OUT + '06b-study-draft.png');
  await page.key('Escape', 'Escape', 27);
  await page.waitFor(`!document.querySelector('.label-row .clear')`);
  check('esc clears the draft and keeps focus', (await draft()) === '' && await focused(), J(await draft()));
  check('clearing the draft drops the empty-submit message', await page.eval(`!document.querySelector('.field-error')`));
  await page.eval(`document.execCommand('undo')`);
  await page.waitFor(`document.querySelector('.label-row .clear')`);
  check('undo brings the cleared draft back', (await draft()) === 'I will clear this.', J(await draft()));
  await realClick('.label-row .clear');
  await page.waitFor(`!document.querySelector('.label-row .clear')`);
  check('clear button clears the draft and keeps focus', (await draft()) === '' && await focused(), J(await draft()));

  const answers = ['I get stuck in traffic.', 'It is getting colder.', 'Did you get it?', 'How do I get to the stop?', 'I get up at seven.'];
  let firstUrl = '';
  for (let i = 0; i < getToday.cards.length; i++) {
    await page.waitFor(`document.querySelector('textarea#writing') && !document.querySelector('textarea#writing').readOnly`);
    if (i === 0) firstUrl = await page.eval('location.search');
    if (i === 1) {
      const url2 = await page.eval('location.search');
      check('each question has its own URL', /card=\d+/.test(firstUrl) && /card=\d+/.test(url2) && url2 !== firstUrl, `${firstUrl} -> ${url2}`);
      await page.eval('history.back()');
      await page.waitFor(`location.search === ${J(firstUrl)} && document.querySelector('button.rewrite') && document.querySelector('textarea#writing').readOnly`);
      check('back shows the previous question answered',
        (await page.eval(`document.querySelector('textarea#writing').value`)) === answers[0] && await page.eval(`!!document.querySelector('.answer .model')`));
      check('back shows the grade given with key 2 as pressed',
        await page.eval(`document.querySelector('button.grade[data-grade="Hard"]')?.getAttribute('aria-pressed') === 'true'`));
      await page.shot(OUT + '07b-back-answered.png');
      await page.eval('history.forward()');
      await page.waitFor(`location.search === ${J(url2)} && !document.querySelector('textarea#writing').readOnly`);
      await page.eval('location.reload()');
      await page.waitFor(`location.search === ${J(url2)} && document.querySelector('textarea#writing') && !document.querySelector('textarea#writing').readOnly`);
      check('forward and reload keep the current question', true);
    }
    if (i === 0) check('no listen button before answering in korean-to-english', await page.eval(`!document.querySelector('.speak')`));
    await page.eval(`document.querySelector('textarea#writing').focus()`);
    await page.type(answers[i % answers.length]);
    await page.key('Enter', 'Enter', i === 2 ? 229 : 13); // 셋째 카드는 조합 중에 누른 Enter (한글, 모바일 키보드)
    await page.waitFor(bodyHas('추천 답안'));
    if (i === 2) {
      const sent = await page.eval(`document.querySelector('textarea#writing').value`);
      check('enter while composing submits without a newline', sent === answers[i], J(sent));
    }
    if (i === 0) {
      await sleep(400);
      await page.shot(OUT + '07-study-answer.png');
      check('answer shows model answer and my submission in history', await page.eval(`${bodyHas('지난 제출 문장')} || ${bodyHas(answers[0])}`));
      const model = await page.eval(`document.querySelector('.answer .model').textContent.trim()`);
      const last = async () => (await spoken()).at(-1);
      check('auto-play reads the english answer after submit', (await last())?.text === model && /^en/.test((await last()).lang), J(await last()));
      const heard = (await spoken()).length;
      await page.waitFor(`document.querySelector('.answer .tools .speak + .copy')`);
      await realClick('.answer .speak');
      check('listen button next to copy reads the answer', (await spoken()).length === heard + 1 && (await last()).text === model);
      await page.key('r', 'KeyR', 82);
      await sleep(200);
      check('key R reads the answer again', (await spoken()).length === heard + 2 && (await last()).text === model);
      check('key hint shows R', await page.eval(`document.querySelector('.submit-row .keys').textContent.includes('듣기')`));
      await realClick('.answer .copy');
      await page.waitFor(`document.querySelector('.answer .copy.copied')`);
      check('copy recommended answer', (await clipboard()) === model, model);
      await page.waitFor(`document.querySelector('.history li .copy')`);
      await realClick('.history li .copy');
      check('copy past submission', (await clipboard()) === answers[0]);
      await realClick('.label-row .copy');
      check('copy my submitted sentence', (await clipboard()) === answers[0]);
      await realClick('.copyable .copy');
      check('copy korean prompt', (await clipboard()) === await page.eval(`document.querySelector('h1.prompt').textContent.trim()`));
      await sleep(1700);
      check('copy icon returns from check mark', await page.eval(`!document.querySelector('.copy.copied')`));
    }
    if (i === 0) {
      check('grade buttons appear after the answer', await page.eval(`document.querySelectorAll('.grades button.grade').length === 4`));
      check('Good is checked when the answer opens', await page.eval(`document.querySelector('button.grade[data-grade="Good"]').getAttribute('aria-pressed') === 'true'`));
      const at = await page.eval('location.search');
      await page.key('2', 'Digit2', 50); // 어려움을 체크만 한다
      await sleep(400);
      check('first key 2 only checks Hard',
        (await page.eval('location.search')) === at && await page.eval(`document.querySelector('button.grade[data-grade="Hard"]').getAttribute('aria-pressed') === 'true'`));
      await page.key('2', 'Digit2', 50); // 한 번 더 누르면 어려움으로 채점하고 다음 문제
    } else {
      await page.key('Enter'); // 체크된 보통으로 채점하고 다음 문제 / 마치기
    }
    await sleep(300);
  }
  await page.waitFor(bodyHas('오늘 세트를 마쳤습니다'));
  check('finishing the set shows finish screen', (await page.eval('location.search')).includes('done=1'), await page.eval('location.search'));
  await page.shot(OUT + '08-study-finished.png');

  await page.goto(BASE + '/');
  await page.waitFor(bodyHas('기본동사 get'));
  const after = JSON.parse((await api('/api/today')).body).courses.find((s) => s.name === '기본동사 get');
  check('today progress is complete', after.done === after.total && after.total === 5, `${after.done}/${after.total}`);
  const todayAll = JSON.parse((await api('/api/today')).body).courses;
  const sum = (f) => todayAll.reduce((n, c) => n + f(c), 0);
  const totalText = await page.eval(`document.querySelector('.today-total')?.innerText ?? ''`);
  check('home shows overall progress for all courses', totalText.includes(`${sum((c) => c.done + c.reinforceDone)} / ${sum((c) => c.total + c.reinforceTotal)}`), totalText.replace(/\s+/g, ' '));
  await page.fullShot(OUT + '09-today-after.png');

  // 5a. 채점과 카드 목록: 첫 카드는 어려움, 나머지는 Enter로 보통
  const grades = [];
  for (const c of after.cards) {
    const page1 = JSON.parse((await api(`/api/cards/${c.cardId}/submissions`)).body);
    grades.push(page1.items[0]?.grade);
  }
  check('key 2 twice grades Hard and Enter grades Good', J(grades) === J(['Hard', 'Good', 'Good', 'Good', 'Good']), J(grades));
  const [c0, c1, , c3] = after.cards.map((c) => c.cardId);
  await page.goto(`${BASE}/study/${get.id}`); // 다 마친 코스: 완료 화면 → 처음부터 다시
  await page.waitFor(`location.search.includes('done=1') && ${bodyHas('처음부터 다시')}`);
  await page.eval(`(() => { [...document.querySelectorAll('button')].find(b => b.textContent.includes('처음부터 다시')).click(); return true; })()`);
  await page.waitFor(`location.search.includes('card=${c0}') && document.querySelector('.answer .model')`);
  check('restart from the finish screen opens the first card answered', true);
  await page.goto(`${BASE}/study/${get.id}?card=${c0}`);
  await page.waitFor(`document.querySelector('nav.jump a[data-card-id="${c0}"][aria-current="true"]') && document.querySelector('.answer .model')`);
  await page.key('Enter'); // 이미 채점한 카드: 채점은 그대로 두고 목록의 다음 카드로
  await page.waitFor(`location.search.includes('card=${c1}')`);
  const kept = JSON.parse((await api(`/api/cards/${c0}/submissions`)).body).items[0].grade;
  check('enter on a revisited card keeps its grade and goes to the next in list order', kept === 'Hard', kept);
  await page.eval(`(() => { document.querySelector('details.jump-panel').open = true; return true; })()`);
  await page.shot(OUT + '09c-jump-list.png');
  await realClick(`nav.jump a[data-card-id="${c3}"]`);
  await page.waitFor(`location.search.includes('card=${c3}') && document.querySelector('nav.jump a[data-card-id="${c3}"][aria-current="true"]')`);
  check('jump list opens any card directly', true);
  await page.eval('history.back()');
  await page.waitFor(`location.search.includes('card=${c1}')`);
  check('back returns from a jumped card', true);
  // 앱 안에서 나갔다 돌아와도 숫자 키가 먹는다 (예전에는 떠난 영작 화면의 키 처리가 남아서 숫자 키를 가로챘다)
  await realClick('.study-top a');
  await page.waitFor(`location.pathname === '/' && ${bodyHas('기본동사 get')}`);
  await realClick(`a[href="study/${get.id}"]`);
  await page.waitFor(`location.search.includes('done=1') && ${bodyHas('처음부터 다시')}`);
  await click('button', '처음부터 다시');
  await page.waitFor(`location.search.includes('card=${c0}') && document.querySelector('.answer .model')`);
  await sleep(300);
  await page.key('1', 'Digit1', 49);
  await sleep(400);
  check('grade keys work after leaving the study page and coming back',
    await page.eval(`document.querySelector('button.grade[data-grade="Again"]').getAttribute('aria-pressed') === 'true'`));

  // 5b. 코스 상세: 카드가 Day별로 묶여 있다 (SmallTalk: Day 1에 3장, Day 2·3에 2장)
  await page.goto(`${BASE}/courses/${talk.id}`);
  await page.waitFor(`${bodyHas('DAY 001')} && ${bodyHas('DAY 003')}`);
  const dayHeads = await page.eval(`(() => { const t = document.body.innerText; return ['DAY 001', 'DAY 002', 'DAY 003', 'DAY 004'].map(d => t.includes(d)); })()`);
  check('course detail groups cards by day', J(dayHeads) === J([true, true, true, false]), J(dayHeads));
  check('course detail has no horizontal overflow on mobile', !(await page.eval('document.documentElement.scrollWidth > innerWidth')));
  await page.fullShot(OUT + '09b-course-days.png');

  // 6. 지난 제출 문장 무한 스크롤 (25개)
  const cardId = after.cards[0].cardId;
  for (let i = 1; i <= 24; i++) {
    await api('/api/sync', { method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: J({ clientId: crypto.randomUUID(), cardId, text: `practice ${i}`, submittedAt: new Date().toISOString() }) });
  }
  await page.goto(`${BASE}/cards/${cardId}`);
  await page.waitFor(bodyHas('practice 24'));
  const countRows = `document.querySelectorAll('.history li, .history-item, [data-submission]').length`;
  const first = await page.eval(countRows);
  for (let i = 0; i < 6; i++) {
    await page.eval('window.scrollTo(0, document.documentElement.scrollHeight)');
    await sleep(500);
  }
  const last = await page.eval(countRows);
  check('history starts at 10 and grows on scroll to 25', first === 10 && last === 25, `${first} -> ${last}`);
  check('history shows the grade badge', await page.eval(`[...document.querySelectorAll('.history li .grade-badge.hard')].some(b => b.textContent.includes('어려움'))`));
  await page.fullShot(OUT + '10-card-history.png');

  // 7. 내보내기
  const exported = await api('/api/export');
  check('multi export has course header', exported.status === 200 && exported.body.includes('course,day,korean,english,note'));

  // 7b. 출제 방향: SmallTalk을 영→한으로 바꾸면 영어를 보여 주고 한국어 답안을 준다
  await page.goto(`${BASE}/courses/${talk.id}`);
  await page.waitFor(`document.querySelector('.segmented[aria-label="출제 방향"]')`);
  await page.eval(`(() => { const d = [...document.querySelectorAll('details')].find(x => x.querySelector('summary')?.textContent.includes('코스 설정')); d.open = true; return true; })()`);
  await page.eval(`(() => { const label = [...document.querySelectorAll('.segmented[aria-label="출제 방향"] label')].find(l => l.textContent.includes('영→한')); label.querySelector('input').click(); return true; })()`);
  await page.eval(`(() => { [...document.querySelectorAll('button[type=submit]')].find(b => b.textContent.includes('설정 저장')).click(); return true; })()`);
  await page.waitFor(`fetch('/api/courses/${talk.id}').then(r => r.json()).then(x => x.direction === 'EnglishToKorean')`);
  await page.goto(`${BASE}/study/${talk.id}`);
  await page.waitFor(`document.querySelector('h1.prompt') && document.querySelector('textarea#writing')`);
  const talkPrompt = await page.eval(`document.querySelector('h1.prompt').textContent.trim()`);
  check('english-to-korean course prompts english', /^[\x00-\x7F]+$/.test(talkPrompt) && await page.eval(bodyHas('한국어로')), talkPrompt);
  await page.waitFor(`document.querySelector('.copyable .speak')`);
  await realClick('.copyable .speak');
  check('english prompt can be heard before answering', (await spoken()).at(-1)?.text === talkPrompt, J(await spoken()));
  const heardTalk = (await spoken()).length;
  await page.eval(`document.querySelector('textarea#writing').focus()`);
  await page.type('잘 지냈어');
  await page.key('Enter');
  await page.waitFor(bodyHas('추천 답안'));
  const talkAnswer = await page.eval(`document.querySelector('.answer .model').textContent.trim()`);
  check('english-to-korean course answers korean', /[가-힣]/.test(talkAnswer), talkAnswer);
  check('korean answer is not read aloud', await page.eval(`!document.querySelector('.answer .speak')`) && (await spoken()).length === heardTalk);
  await page.shot(OUT + '10b-study-en-ko.png');

  // 8. 데스크톱 폭
  await page.send('Emulation.setDeviceMetricsOverride', { width: 1280, height: 900, deviceScaleFactor: 1, mobile: false });
  await page.goto(BASE + '/');
  await page.waitFor(bodyHas('SmallTalk'));
  await page.shot(OUT + '11-today-desktop.png');
  await page.goto(`${BASE}/study/${talk.id}`);
  await page.waitFor(`document.querySelector('textarea#writing')`);
  await page.shot(OUT + '12-study-desktop.png');
  const overflow = await page.eval('document.documentElement.scrollWidth > window.innerWidth');
  check('no horizontal overflow on desktop study', !overflow);

  // 9. 테마: 시스템 → 라이트 고정 → 다크 고정 → 시스템
  const pressed = () => page.eval(`[...document.querySelectorAll('.topbar .theme-option')].map(b => b.getAttribute('aria-pressed') === 'true' ? b.title : null).filter(Boolean).join()`);
  const stored = () => page.eval(`localStorage.getItem('lt7.theme')`);
  await page.goto(BASE + '/');
  await page.waitFor(`document.querySelector('.topbar .theme-option')`);
  await scheme('dark');
  check('system mode follows OS dark', (await bodyBg()) === DARK_BG && (await pressed()) === '시스템 설정 따르기', await bodyBg());
  await page.shot(OUT + '13-today-dark-desktop.png');
  await scheme('light');
  check('system mode follows OS light', (await bodyBg()) === LIGHT_BG);

  await realClick('.topbar .theme-option[title="다크"]');
  await page.waitFor(`document.documentElement.dataset.theme === 'dark'`);
  check('dark choice overrides light OS', (await bodyBg()) === DARK_BG && (await stored()) === 'dark' && (await pressed()) === '다크');
  await page.goto(`${BASE}/study/${talk.id}`);
  await page.waitFor(`document.querySelector('textarea#writing')`);
  check('dark choice survives reload', (await page.eval(`document.documentElement.dataset.theme`)) === 'dark' && (await bodyBg()) === DARK_BG
    && (await page.eval(`document.querySelector('meta[name=theme-color]').content`)) === '#161d2f');
  await page.eval(`document.querySelector('textarea#writing').focus()`);
  await page.type('Nice to meet you.');
  await page.key('Enter');
  await page.waitFor(bodyHas('추천 답안'));
  await sleep(400);
  await page.shot(OUT + '14-study-answer-dark-desktop.png');

  await scheme('dark');
  await realClick('.topbar .theme-option[title="라이트"]');
  await page.waitFor(`document.documentElement.dataset.theme === 'light'`);
  check('light choice overrides dark OS', (await bodyBg()) === LIGHT_BG && (await stored()) === 'light');

  await realClick('.topbar .theme-option[title="시스템 설정 따르기"]');
  await page.waitFor(`!document.documentElement.hasAttribute('data-theme')`);
  check('system choice clears saved theme and follows OS again', (await stored()) === null && (await bodyBg()) === DARK_BG);
  await page.send('Emulation.setDeviceMetricsOverride', { width: 390, height: 844, deviceScaleFactor: 1, mobile: true });
  await page.goto(`${BASE}/cards/${cardId}`);
  await page.waitFor(bodyHas('practice 24'));
  await sleep(300);
  await page.shot(OUT + '15-card-history-dark-mobile.png');
  await scheme('light');
} catch (e) {
  check('scenario completed without exceptions', false, e.message);
  await page.shot(OUT + '99-failure.png').catch(() => {});
} finally {
  const errors = page.logs.filter((l) => /error|exception/i.test(l));
  check('no console errors', errors.length === 0, errors.join(' | '));
  await page.close();
  const failed = results.filter((r) => !r.ok).length;
  console.log(`\n${results.length - failed}/${results.length} checks passed`);
  process.exit(failed ? 1 : 0);
}
