import fs from "node:fs";
const BASE = "http://127.0.0.1:9222";
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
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
function shot(ws, path) {
  return new Promise((res, rej) => {
    const id = seq++;
    const onMsg = (ev) => {
      const m = JSON.parse(ev.data);
      if (m.id !== id) return;
      ws.removeEventListener("message", onMsg);
      if (!m.result?.data) return rej(new Error("no shot"));
      fs.writeFileSync(path, Buffer.from(m.result.data, "base64"));
      res(path);
    };
    ws.addEventListener("message", onMsg);
    ws.send(JSON.stringify({ id, method: "Page.captureScreenshot", params: { format: "png" } }));
  });
}

const measure = `(() => {
  const btns = [...document.querySelectorAll("[data-rtss-limit]")];
  if (!btns.length) return { err: "no-rtss-buttons", tab: document.querySelector(".tab-btn.active")?.textContent?.trim() };
  const grp = btns[0].parentElement;
  const row = grp.closest(".ck-group-row") || grp.closest(".bento-ctrl-row") || grp.parentElement.parentElement;
  const rr = row.getBoundingClientRect(), gr = grp.getBoundingClientRect();
  return {
    rows: new Set(btns.map(b => b.parentElement)).size,
    btns: btns.map(b => (b.textContent||"").trim() + ":" + Math.round(b.getBoundingClientRect().width) + (b.classList.contains("active") ? "*" : "")).join(" | "),
    rowW: Math.round(rr.width), groupW: Math.round(gr.width),
    spillRight: Math.round(gr.right - rr.right), overflowX: grp.scrollWidth - grp.clientWidth,
    docOverflowX: document.documentElement.scrollWidth - document.documentElement.clientWidth,
    rowClass: row.className
  };
})()`;

const out = {};
try {
  const t = await list();
  const c = t.find((x) => x.url.includes("mode=console"));
  const ws = await openWs(c.webSocketDebuggerUrl);
  out.go = await evalIn(ws, `(() => {
    const b = document.querySelector('[data-nav="handheld"]') || [...document.querySelectorAll(".tab-btn")].find(x => (x.textContent||"").includes("快捷总控"));
    if (!b) return "no-nav"; b.click(); return "ok:" + (b.textContent||"").trim();
  })()`);
  await sleep(1600);
  out.tab = await evalIn(ws, `document.querySelector(".tab-btn.active")?.textContent?.trim() || "?"`);
  out.measure = await evalIn(ws, measure);
  out.shot = await shot(ws, "C:\\DSH工作区\\_diag\\console-handheld-rtss.png");
  ws.close();
} catch (e) { out.error = String((e && e.message) || e); }
console.log(JSON.stringify(out, null, 1));
process.exit(0);
