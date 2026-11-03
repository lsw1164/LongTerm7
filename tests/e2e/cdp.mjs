// Minimal Chrome DevTools Protocol driver (no deps; Node 22+ global WebSocket).
import { spawn } from 'node:child_process';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const CHROME = process.env.CHROME ?? '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';

export async function launch({ width = 390, height = 844 } = {}) {
  const profile = mkdtempSync(join(tmpdir(), 'lt7-chrome-'));
  const port = 9300 + Math.floor(Math.random() * 500);
  const proc = spawn(CHROME, [
    '--headless=new', `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`,
    '--no-first-run', '--no-default-browser-check', `--window-size=${width},${height}`, 'about:blank',
  ], { stdio: 'ignore' });
  let target;
  for (let i = 0; i < 50 && !target; i++) {
    await sleep(200);
    try {
      const list = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
      target = list.find((t) => t.type === 'page');
    } catch { /* not up yet */ }
  }
  if (!target) throw new Error('chrome did not start');
  const ws = new WebSocket(target.webSocketDebuggerUrl);
  await new Promise((r, j) => { ws.onopen = r; ws.onerror = j; });
  let id = 0;
  const pending = new Map();
  const listeners = [];
  ws.onmessage = (m) => {
    const msg = JSON.parse(m.data);
    if (msg.id && pending.has(msg.id)) {
      const { resolve, reject } = pending.get(msg.id);
      pending.delete(msg.id);
      msg.error ? reject(new Error(JSON.stringify(msg.error))) : resolve(msg.result);
    } else if (msg.method) listeners.forEach((l) => l(msg));
  };
  // sessionId가 있으면 그 타깃(Target.attachToTarget flatten, 예: 서비스 워커)에 보낸다
  const send = (method, params = {}, sessionId) => new Promise((resolve, reject) => {
    const n = ++id;
    pending.set(n, { resolve, reject });
    ws.send(JSON.stringify({ id: n, method, params, ...(sessionId ? { sessionId } : {}) }));
  });
  const workerSessions = new Map();
  const logs = [];
  listeners.push((m) => {
    if (m.method === 'Runtime.consoleAPICalled') logs.push(`${m.params.type}: ${m.params.args.map((a) => a.value ?? a.description).join(' ')}`);
    if (m.method === 'Runtime.exceptionThrown') logs.push(`exception: ${m.params.exceptionDetails.exception?.description ?? m.params.exceptionDetails.text}`);
  });
  await send('Page.enable');
  await send('Runtime.enable');
  await send('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile: width < 600 });

  const page = {
    send, logs,
    async goto(url) { await send('Page.navigate', { url }); await sleep(300); },
    async eval(expr) {
      const r = await send("Runtime.evaluate", { expression: expr, awaitPromise: true, returnByValue: true });
      if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description ?? r.exceptionDetails.text);
      return r.result.value;
    },
    async waitFor(expr, timeout = 15000) {
      const start = Date.now();
      while (Date.now() - start < timeout) {
        try { if (await page.eval(`(async () => !!(await (${expr})))()`)) return; } catch { /* page navigating */ }
        await sleep(150);
      }
      throw new Error(`timeout waiting for: ${expr}\nlogs:\n${logs.join('\n')}`);
    },
    async text() { return page.eval('document.body.innerText'); },
    async shot(file) {
      const { data } = await send('Page.captureScreenshot', { format: 'png', captureBeyondViewport: false });
      writeFileSync(file, Buffer.from(data, 'base64'));
    },
    async fullShot(file) {
      const h = await page.eval('Math.ceil(document.documentElement.scrollHeight)');
      await send('Emulation.setDeviceMetricsOverride', { width, height: Math.max(h, height), deviceScaleFactor: 1, mobile: width < 600 });
      await sleep(200);
      await page.shot(file);
      await send('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile: width < 600 });
    },
    // Type into the focused element via real key events (exercises Blazor bindings).
    async type(text) { await send('Input.insertText', { text }); },
    async key(key, code = key, keyCode = 13) {
      for (const type of ['keyDown', 'keyUp']) {
        await send('Input.dispatchKeyEvent', { type, key, code, windowsVirtualKeyCode: keyCode, ...(key === 'Enter' && type === 'keyDown' ? { text: '\r' } : {}) });
      }
    },
    /**
     * 이 페이지와 서비스 워커의 네트워크를 끊거나 다시 잇는다. 페이지에 건 조건은 서비스 워커의 fetch에는 걸리지 않으므로
     * 서비스 워커 타깃에도 붙어서 같은 조건을 건다. navigator.onLine과 online/offline 이벤트도 따라 바뀐다.
     */
    async setOffline(offline) {
      const conditions = { offline, latency: 0, downloadThroughput: -1, uploadThroughput: -1 };
      // 다시 이을 때는 서비스 워커를 먼저 잇는다. online 이벤트 뒤에 화면이 다시 받는 /api GET이 서비스 워커를 지나기 때문이다.
      // (POST처럼 서비스 워커가 넘기는 요청은 페이지 쪽 조건을 따른다.)
      const page = async () => {
        await send('Network.enable');
        await send('Network.emulateNetworkConditions', conditions);
      };
      if (offline) await page();
      const { targetInfos } = await send('Target.getTargets');
      for (const t of targetInfos.filter((x) => x.type === 'service_worker')) {
        let sessionId = workerSessions.get(t.targetId);
        if (!sessionId) {
          sessionId = (await send('Target.attachToTarget', { targetId: t.targetId, flatten: true })).sessionId;
          workerSessions.set(t.targetId, sessionId);
          await send('Network.enable', {}, sessionId);
          await send('Runtime.runIfWaitingForDebugger', {}, sessionId);
        }
        await send('Network.emulateNetworkConditions', conditions, sessionId);
      }
      if (!offline) await page();
    },
    async close() {
      ws.close();
      const exited = new Promise((r) => proc.once('exit', r));
      proc.kill();
      await exited;
      rmSync(profile, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 }); // Chrome이 서비스 워커 캐시를 늦게 쓴다
    },
  };
  return page;
}

export const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
