// Small Chrome driver over the DevTools protocol (node's own WebSocket).
const { spawn } = require('child_process'); const fs = require('fs'); const path = require('path');
exports.open = async (dir, port) => {
  const ch = spawn('C:/Program Files/Google/Chrome/Application/chrome.exe', ['--headless=new', '--hide-scrollbars', '--remote-debugging-port=' + port, '--user-data-dir=' + path.join(dir, 'prof_' + port), '--allow-file-access-from-files', '--force-color-profile=srgb', 'about:blank'], { stdio: 'ignore' });
  let list; for (let i = 0; i < 60 && !list; i++) { await new Promise(r => setTimeout(r, 200)); try { list = await (await fetch(`http://127.0.0.1:${port}/json`)).json(); } catch (e) { } }
  const ws = new WebSocket(list.find(t => t.type === 'page').webSocketDebuggerUrl); await new Promise(r => ws.onopen = r);
  let id = 0; const wait = {}, ev = {}; ws.onmessage = m => { const d = JSON.parse(m.data); if (d.id && wait[d.id]) { wait[d.id](d.result || d.error); delete wait[d.id]; } else if (d.method && ev[d.method]) ev[d.method](d.params); };
  const send = (method, params = {}) => new Promise(r => { wait[++id] = r; ws.send(JSON.stringify({ id, method, params })); });
  await send('Page.enable'); await send('Runtime.enable');
  return {
    send, size: (w, h, s = 1) => send('Emulation.setDeviceMetricsOverride', { width: w, height: h, deviceScaleFactor: s, mobile: false }),
    go: async url => { const p = new Promise(r => ev['Page.loadEventFired'] = r); await send('Page.navigate', { url }); await p; await send('Runtime.evaluate', { expression: 'document.fonts.ready.then(()=>Promise.all([...document.images].map(i=>i.decode().catch(()=>0))))', awaitPromise: true }); },
    eval: async e => { const r = await send('Runtime.evaluate', { expression: e, awaitPromise: true, returnByValue: true }); if (r.exceptionDetails) throw new Error(JSON.stringify(r.exceptionDetails)); return r.result.value; },
    shot: async (file, o = {}) => { const r = await send('Page.captureScreenshot', { format: o.format || 'png', quality: o.quality, clip: o.clip }); const b = Buffer.from(r.data, 'base64'); if (file) fs.writeFileSync(file, b); return b; },
    close: async () => { await send('Browser.close').catch(() => 0); setTimeout(() => ch.kill(), 500); },
  };
};
