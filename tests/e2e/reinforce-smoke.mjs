// 보강 카드 화면 확인: 기본동사 get의 Day 3 카드에 어제 15일 후 칸에서 '다시'로 채점한 제출을 DB에 넣은 뒤 실행한다.
import { launch, sleep } from './cdp.mjs';
import { mkdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
const BASE = process.env.BASE ?? 'http://localhost:5153';
const OUT = fileURLToPath(new URL('./shots/', import.meta.url));
mkdirSync(OUT, { recursive: true });
const J = JSON.stringify;
const page = await launch({ width: 390, height: 844 });
const api = (path) => page.eval(`fetch(${J(path)}).then(r => r.json())`);
try {
  await page.goto(BASE + '/');
  await page.waitFor(`document.querySelector('form.dev') || document.querySelector('.today-total')`);
  if (await page.eval(`!!document.querySelector('form.dev')`)) {
    await page.eval(`document.querySelector('form.dev button[type=submit]').click(), true`);
  }
  await page.waitFor(`document.querySelector('.reinforce-line')`);
  const get = (await api('/api/today')).courses.find((c) => c.name === '기본동사 get');
  console.log('reinforce', get.reinforceDone, get.reinforceTotal, get.reinforceBacklog, J(get.cards.filter((c) => c.reinforce)));
  console.log('home line:', await page.eval(`document.querySelector('.reinforce-line').innerText`));
  await page.fullShot(OUT + '20-home-reinforce.png');
  const card = get.cards.find((c) => c.reinforce);
  await page.goto(`${BASE}/study/${get.courseId}?card=${card.cardId}`);
  await page.waitFor(`document.querySelector('h1.prompt')`);
  await page.eval(`(() => { document.querySelector('details.jump-panel').open = true; return true; })()`);
  await sleep(300);
  console.log('jump groups:', await page.eval(`[...document.querySelectorAll('nav.jump')].map(n => n.innerText.replace(/\\s+/g, ' ')).join(' | ')`));
  await page.fullShot(OUT + '21-study-reinforce.png');
} finally {
  await page.close();
}
