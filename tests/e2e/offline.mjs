// 오프라인 모드 (docs/design.md D13). publish 빌드(서비스 워커가 켜진 빌드)에서 CDP로 네트워크를 끊었다 이으며 확인한다.
import { launch, sleep } from './cdp.mjs';
import { mkdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const BASE = process.env.BASE ?? 'http://localhost:5154';
const EMAIL = process.env.E2E_EMAIL ?? `offline-${Date.now()}@test.dev`;
const OUT = fileURLToPath(new URL('./shots/', import.meta.url));
mkdirSync(OUT, { recursive: true });

const page = await launch({ width: 390, height: 844 });
const J = JSON.stringify;
const results = [];
const check = (name, ok, detail = '') => { results.push({ name, ok, detail }); console.log(`${ok ? 'PASS' : 'FAIL'} ${name} ${detail}`); };
const bodyHas = (s) => `document.body.innerText.includes(${J(s)})`;
// 페이지 안에서 부르는 fetch는 서비스 워커를 거친다 (오프라인이면 캐시)
const api = (path, init = {}) => page.eval(`fetch(${J(path)}, ${J(init)}).then(async r => ({ status: r.status, body: await r.text() }))`);
const postJson = (path, body) => api(path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: J(body) });
// 서버에 바로 묻는다 (브라우저의 네트워크 차단과 서비스 워커 캐시를 거치지 않는다)
const cookie = async () => (await page.send('Network.getCookies', { urls: [BASE] })).cookies.map((c) => `${c.name}=${c.value}`).join('; ');
const server = async (path, init = {}) => {
  const r = await fetch(BASE + path, { ...init, headers: { ...(init.headers ?? {}), cookie: await cookie() } });
  return { status: r.status, body: await r.text() };
};
const serverToday = async (id) => JSON.parse((await server(`/api/courses/${id}/today`)).body);
const serverHistory = async (cardId) => JSON.parse((await server(`/api/cards/${cardId}/submissions`)).body).items;
const queue = () => page.eval(`JSON.parse(localStorage.getItem('lt7.queue') ?? '[]')`);
const pending = async () => (await queue()).filter((e) => !e.sent);
const badge = () => page.eval(`document.querySelector('.sync-badge')?.innerText.replace(/\\s+/g, ' ').trim() ?? ''`);
const snackbars = () => page.eval(`[...document.querySelectorAll('.snackbar > span')].map(s => s.innerText).join(' | ')`);
const reload = async () => { await page.eval('location.reload()'); await sleep(300); };
const openStudy = async (courseId) => {
  await page.goto(`${BASE}/study/${courseId}`);
  await page.waitFor(`document.querySelector('textarea#writing') && !document.querySelector('textarea#writing').readOnly`);
};
// 지금 문제에 답을 내고 채점한다. grade가 없으면 Enter(체크된 보통), 있으면 숫자 키를 두 번 누른다.
const answer = async (text, grade) => {
  const cardId = Number(new URLSearchParams(await page.eval('location.search')).get('card'));
  await page.waitFor(`document.querySelector('textarea#writing') && !document.querySelector('textarea#writing').readOnly`);
  await page.eval(`document.querySelector('textarea#writing').focus()`);
  await page.type(text);
  await page.key('Enter');
  await page.waitFor(`document.querySelector('.answer .model')`);
  if (grade) {
    const key = String({ Again: 1, Hard: 2, Good: 3, Easy: 4 }[grade]);
    await page.key(key, `Digit${key}`, 48 + Number(key));
    await page.key(key, `Digit${key}`, 48 + Number(key));
  } else {
    await page.key('Enter');
  }
  await page.waitFor(`!location.search.includes('card=${cardId}')`);
  return cardId;
};

try {
  // 1. 로그인과 코스 준비: Day 1에 3장, Day 2에 4장, 진도 2에서 시작 → 오늘 세트는 Day 2(0일차), Day 1(1일차)의 7장
  await page.send('Emulation.setFocusEmulationEnabled', { enabled: true });
  await page.goto(BASE + '/');
  await page.waitFor(bodyHas('개발용 로그인'));
  check('dev login', (await postJson('/api/auth/dev-login', { email: EMAIL, name: '오프라인' })).status === 204);
  const course = JSON.parse((await postJson('/api/courses', { name: '오프라인 코스', dayCapacity: 100 })).body);
  const csv = 'day,korean,english\n' + [1, 1, 1, 2, 2, 2, 2].map((d, i) => `${d},한글 ${i + 1},English ${i + 1}`).join('\n');
  await api(`/api/courses/${course.id}/import`, { method: 'POST', headers: { 'Content-Type': 'text/csv' }, body: csv });
  await postJson(`/api/courses/${course.id}/activate`, { startProgress: 2 });

  // 2. 온라인으로 오늘 화면을 열면 서비스 워커가 앱 파일을 받아 두고, 오늘 세트와 최근 제출, 설정을 미리 받는다
  await page.goto(BASE + '/');
  await page.waitFor(bodyHas('오프라인 코스'));
  await page.waitFor('navigator.serviceWorker.controller !== null', 60000);
  const set = await serverToday(course.id);
  const today = set.today;
  check('today set has seven cards with answers and offsets', set.cards.length === 7 && set.cards.every((c) => c.answer && c.offset !== undefined), J(set.cards.map((c) => c.offset)));
  const wanted = ['/api/auth/me', '/api/courses', `/api/courses/${course.id}/today`, ...set.cards.map((c) => `/api/cards/${c.cardId}/submissions?limit=10`)];
  await page.waitFor(`caches.open('lt7-api').then(c => c.keys()).then(keys => {
    const have = keys.map(k => { const u = new URL(k.url); return u.pathname + u.search; });
    return ${J(wanted)}.every(w => have.includes(w)); })`, 60000);
  check('online visit caches the app, settings, courses, today set and each card history', true);
  check('font is served from the app', await page.eval(`document.fonts.check('16px "Pretendard Variable"') && [...document.styleSheets].every(s => !s.href || s.href.startsWith(location.origin))`));

  // 3. 네트워크를 끊고 새로고침해도 앱과 오늘 세트가 뜬다
  await page.setOffline(true);
  await reload();
  await page.waitFor(`${bodyHas('오늘 복습')} && ${bodyHas('오프라인 코스')} && ${bodyHas('0 / 7')}`, 30000);
  check('offline reload opens the app and the cached today set', true);
  await sleep(1500);
  check('going offline shows no snackbar (the top bar is enough)', (await snackbars()) === '', await snackbars());
  await page.shot(OUT + 'off-01-home-offline.png');

  // 4. 오프라인에서 두 장을 풀고 채점한다. 화면은 기다리지 않고 넘어가고, 대기열에 쌓인다.
  await openStudy(course.id);
  const first = await answer('I write offline.', 'Hard');
  const second = await answer('Still offline.');
  check('top bar shows two waiting', (await badge()) === '대기 2', await badge());
  const waiting = await pending();
  const offsetOf = (id) => set.cards.find((c) => c.cardId === id).offset;
  check('queue keeps both with grades and slot offsets',
    J(waiting.map((e) => [e.cardId, e.grade, e.offset])) === J([[first, 'Hard', offsetOf(first)], [second, 'Good', offsetOf(second)]]), J(waiting));
  check('device study day matches the server (StudyClock in the browser)', waiting.every((e) => e.studyDate === today), `${waiting[0]?.studyDate} vs ${today}`);
  check('server has nothing yet', (await serverToday(course.id)).done === 0);
  await page.shot(OUT + 'off-02-study-offline.png');

  // 5. 오프라인으로 새로고침해도 푼 카드는 완료로 남고, 지난 제출에 "대기"가 붙는다
  await page.goto(`${BASE}/study/${course.id}?card=${first}`);
  await page.waitFor(`document.querySelector('.answer .model') && document.querySelector('.jump-panel summary')`);
  check('offline reload keeps the answered cards done', (await page.eval(`document.querySelector('.jump-panel summary').innerText`)).includes('2 / 7'));
  check('revisited card shows the offline answer and grade',
    (await page.eval(`document.querySelector('textarea#writing').value`)) === 'I write offline.'
    && await page.eval(`document.querySelector('button.grade[data-grade="Hard"]').getAttribute('aria-pressed') === 'true'`));
  check('history tags the unsent submission', await page.eval(`[...document.querySelectorAll('.history li')].some(li => li.innerText.includes('I write offline.') && li.querySelector('.pending-tag'))`));

  // 5b. 대기가 남은 오프라인에서도 코스 목록은 열린다. 진행을 바꾸면 오류만 보이고 대기열은 그대로다
  await page.goto(`${BASE}/courses`);
  await page.waitFor(`document.querySelector('a.name')?.innerText.includes('오프라인 코스')`, 30000);
  check('course list opens offline with work waiting', (await pending()).length === 2);
  await page.eval(`(() => { [...document.querySelectorAll('button')].find(b => b.textContent.includes('진행 멈추기')).click(); return true; })()`);
  await page.waitFor(`document.querySelector('.stop-picker')`);
  await page.eval(`(() => { [...document.querySelectorAll('.stop-picker button')].find(b => b.textContent.includes('즉시 멈추기')).click(); return true; })()`);
  await page.waitFor(bodyHas('서버에 연결하지 못했습니다'), 30000);
  check('stopping offline fails with a message and keeps the queue', (await pending()).length === 2 && (await serverToday(course.id)).progress === 2);

  // 6. 다시 연결되면 뒤에서 보낸다. 2건 이상 쌓였던 것을 다 보냈을 때만 알린다 (다시 연결됐다는 알림은 없다).
  await page.setOffline(false);
  await page.waitFor(`!document.querySelector('.sync-badge')`, 30000);
  await page.waitFor(bodyHas('2건을 서버에 보냈습니다'));
  check('back online sends the queue and says so once', (await snackbars()) === '이 기기에 남아 있던 2건을 서버에 보냈습니다.', await snackbars());
  const synced = await serverToday(course.id);
  check('server counts both cards done', synced.done === 2, `${synced.done}/${synced.total}`);
  check('server keeps the offline grade', (await serverHistory(first))[0]?.grade === 'Hard' && (await serverHistory(second))[0]?.grade === 'Good');
  check('sent items stay on the device for the day', (await queue()).filter((e) => e.sent).length === 2);

  // 온라인에서 내고 채점하면 바로 보내지고 아무것도 알리지 않는다
  await openStudy(course.id);
  const quiet = await answer('Online and quiet.', 'Easy');
  await page.waitFor(`JSON.parse(localStorage.getItem('lt7.queue') ?? '[]').every(e => e.sent)`, 30000);
  await sleep(500);
  check('online submit and grade show no snackbar', (await snackbars()) === '' && (await serverHistory(quiet))[0]?.grade === 'Easy', await snackbars());

  // 7. 오프라인인 사이 다른 기기에서 카드를 지우면 영구 실패: 그 항목을 빼고 알린다
  await page.goto(`${BASE}/study/${course.id}`);
  await page.waitFor(`document.querySelector('textarea#writing') && !document.querySelector('textarea#writing').readOnly`);
  await page.setOffline(true);
  const doomed = await answer('Soon gone.');
  check('third card waits', (await badge()) === '대기 1', await badge());
  check('card deleted on the server meanwhile', (await server(`/api/cards/${doomed}`, { method: 'DELETE' })).status === 204);
  await page.setOffline(false);
  await page.waitFor(bodyHas('저장하지 못해 대기열에서 뺐습니다'), 30000);
  check('permanent failure drops the item and tells only that', (await pending()).length === 0 && (await badge()) === ''
    && (await snackbars()).startsWith('제출 하나를 저장하지 못해') && !(await snackbars()).includes('|'), await snackbars());
  await openStudy(course.id); // 온라인으로 다시 받아서 지운 카드가 없는 세트를 캐시에 둔다

  // 8. 오프라인인 채로 새벽 4시를 넘기면 어제 세트를 이어서 푼다. 7차 칸 offset은 비우고, 서버는 실제 시각(오늘)으로 저장한다.
  await page.setOffline(true);
  const { identifier } = await page.send('Page.addScriptToEvaluateOnNewDocument', {
    source: `(() => { const real = Date.now.bind(Date); Date.now = () => real() + 24 * 3600 * 1000; })()`,
  });
  await page.goto(BASE + '/');
  await page.waitFor(`${bodyHas('오늘 복습')} && document.querySelector('.notice')`, 30000);
  check('home says it is yesterday\'s set', (await page.eval(`document.querySelector('.notice').innerText`)).includes(`어제(${today})`));
  await openStudy(course.id);
  check('study says it is yesterday\'s set', await page.eval(`document.querySelector('.notice')?.innerText.includes('어제') ?? false`));
  await page.shot(OUT + 'off-03-yesterdays-set.png');
  const late = await answer('After four.');
  const lateEntry = (await pending()).find((e) => e.cardId === late);
  check('submission on yesterday\'s set has no slot offset', lateEntry && lateEntry.offset === null && lateEntry.studyDate > today, J(lateEntry));
  await page.send('Page.removeScriptToEvaluateOnNewDocument', { identifier });
  await page.setOffline(false);
  await page.goto(BASE + '/');
  await page.waitFor(`${bodyHas('오늘 복습')} && !document.querySelector('.sync-badge')`, 30000);
  const lateSaved = (await serverHistory(late))[0];
  check('server stores it on today by its own clock', lateSaved?.text === 'After four.' && lateSaved.studyDate === today, J(lateSaved));
  check('a single waiting item is sent without a snackbar', !(await snackbars()).includes('보냈습니다'), await snackbars());

  // 9. 동기화가 401이면 대기열을 둔 채 로그인을 요구하고, 다시 로그인하면 이어서 보낸다
  await openStudy(course.id);
  await page.setOffline(true);
  const relogin = await answer('Signed out meanwhile.');
  await page.send('Network.deleteCookies', { name: 'lt7.auth', url: BASE });
  await page.setOffline(false);
  await page.waitFor(`document.querySelector('form.dev')`, 30000);
  await page.waitFor(bodyHas('로그인이 끊겼습니다'));
  check('401 asks to sign in and keeps the queue', (await pending()).length === 1, await snackbars());
  await page.shot(OUT + 'off-04-signed-out.png');
  await page.eval(`(() => { const input = document.querySelector('form.dev input[type=email]');
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(input, ${J(EMAIL)});
    input.dispatchEvent(new Event('change', { bubbles: true })); document.querySelector('form.dev button[type=submit]').click(); return true; })()`);
  await page.waitFor(`!document.querySelector('form.dev') && document.querySelector('.topbar')`);
  await page.waitFor(`JSON.parse(localStorage.getItem('lt7.queue') ?? '[]').every(e => e.sent)`, 30000);
  check('signing in again sends what was waiting', (await serverHistory(relogin))[0]?.text === 'Signed out meanwhile.');

  // 10. 대기열이 남은 채 로그아웃하면 보내고 나갈지 버리고 나갈지 고른다
  await openStudy(course.id);
  await page.setOffline(true);
  const dropped = await answer('Never sent.');
  await page.eval(`[...document.querySelectorAll('.who button')].find(b => b.textContent.includes('로그아웃')).click()`);
  await page.waitFor(`document.querySelector('.modal')`);
  check('logout with a queue asks first', (await page.eval(`document.querySelector('.modal').innerText`)).includes('1건'));
  await page.eval(`[...document.querySelectorAll('.modal button')].find(b => b.textContent.includes('보내고')).click()`);
  await page.waitFor(`document.querySelector('.modal .alert')`, 30000);
  check('send-then-logout stays when it cannot send', await page.eval(`!!document.querySelector('.topbar')`));
  await page.shot(OUT + 'off-05-logout-choice.png');
  await page.eval(`[...document.querySelectorAll('.modal button')].find(b => b.textContent.includes('버리고')).click()`);
  await page.waitFor(`document.querySelector('main.login') && !document.querySelector('.topbar')`); // 오프라인이라 로그인 방법 목록은 못 받는다
  check('discard-then-logout clears this user\'s queue', (await queue()).length === 0);
  const leftover = await page.eval(`caches.has('lt7-api').then(async (has) => has ? (await (await caches.open('lt7-api')).keys()).map((r) => r.url) : [])`);
  check('logout clears cached api responses', leftover.length === 0, leftover.join(' '));
  await page.setOffline(false);
  check('discarded submission never reached the server', (await serverHistory(dropped)).length === 0);
} catch (e) {
  check('scenario completed without exceptions', false, e.message);
  console.log('state at failure:', J({ badge: await badge().catch(() => '?'), snackbars: await snackbars().catch(() => '?'), queue: await queue().catch(() => '?'), online: await page.eval('navigator.onLine').catch(() => '?') }));
  await page.shot(OUT + 'off-99-failure.png').catch(() => {});
} finally {
  const errors = page.logs.filter((l) => /error|exception/i.test(l));
  check('no console errors', errors.length === 0, errors.join(' | '));
  await page.close();
  const failed = results.filter((r) => !r.ok).length;
  console.log(`\n${results.length - failed}/${results.length} checks passed`);
  process.exit(failed ? 1 : 0);
}
