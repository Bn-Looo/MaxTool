const BASE = "http://127.0.0.1:9222";
const list = async () => (await fetch(BASE + "/json/list")).json();
function openWs(url) { return new Promise((res, rej) => { const ws = new WebSocket(url); ws.onopen = () => res(ws); ws.onerror = () => rej(new Error("ws error")); }); }
let seq = 1;
function evalIn(ws, expression, timeout = 8000) {
  return new Promise((res, rej) => {
    const id = seq++;
    const timer = setTimeout(() => rej(new Error("timeout")), timeout);
    const onMsg = (ev) => {
      const m = JSON.parse(ev.data);
      if (m.id !== id) return;
      clearTimeout(timer); ws.removeEventListener("message", onMsg);
      if (m.error) return rej(new Error(JSON.stringify(m.error)));
      if (m.result?.exceptionDetails) return rej(new Error(m.result.exceptionDetails.text));
      const r = m.result?.result;
      res(r?.value !== undefined ? r.value : r?.description);
    };
    ws.addEventListener("message", onMsg);
    ws.send(JSON.stringify({ id, method: "Runtime.evaluate", params: { expression, awaitPromise: true, returnByValue: true } }));
  });
}
const out = {};
try {
  const t = await list();
  const c = t.find((x) => x.url.includes("mode=console"));
  const ws = await openWs(c.webSocketDebuggerUrl);
  out.tab = await evalIn(ws, `document.querySelector(".tab-btn.active")?.textContent?.trim() || "?"`);
  out.hits = await evalIn(ws, `(() => {
    const rows = [...document.querySelectorAll("div")].filter(e => /RTSS/.test(e.textContent || "") && (e.textContent||"").length < 400);
    return rows.slice(-6).map(e => ({ cls: e.className, txt: (e.textContent||"").trim().slice(0, 80), n: e.querySelectorAll("[data-rtss-limit]").length }));
  })()`);
  out.anyLimitBtn = await evalIn(ws, `(() => {
    const bs = [...document.querySelectorAll("[data-rtss-limit]")];
    return { count: bs.length, texts: bs.map(b => b.textContent.trim()).slice(0, 10) };
  })()`);
  ws.close();
} catch (e) { out.error = String((e && e.message) || e); }
console.log(JSON.stringify(out, null, 1));
process.exit(0);
