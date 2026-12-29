import fs from "node:fs";
const BASE = "http://127.0.0.1:9222";
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const list = async () => (await fetch(BASE + "/json/list")).json();

function openWs(url) {
  return new Promise((res, rej) => {
    const ws = new WebSocket(url);
    ws.onopen = () => res(ws);
    ws.onerror = () => rej(new Error("ws error"));
  });
}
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
  const el = [...document.querySelectorAll("*")].find(e => e.children.length === 0 && /RTSS\\s*锁帧/.test(e.textContent || ""));
  if (!el) return { err: "rtss-label-not-found" };
  let row = el.closest(".ck-group-row") || el.closest(".bento-ctrl-row") || el.closest(".qam-labeled-row") || el.parentElement.parentElement;
  const grp = row.querySelector(".seg-group");
  const btns = [...grp.querySelectorAll(".seg-btn")].map(b => (b.textContent||"").trim() + ":" + Math.round(b.getBoundingClientRect().width));
  const rr = row.getBoundingClientRect(), gr = grp.getBoundingClientRect();
  return {
    rowW: Math.round(rr.width), groupW: Math.round(gr.width),
    groupRight: Math.round(gr.right), rowRight: Math.round(rr.right),
    spillRight: Math.round(gr.right - rr.right),
    overflowX: grp.scrollWidth - grp.clientWidth,
    btns: btns.join(" | "),
    docOverflowX: document.documentElement.scrollWidth - document.documentElement.clientWidth
  };
})()`;

const out = { steps: [] };
try {
  const t = await list();
  const c = t.find((x) => x.url.includes("mode=console"));
  const ws = await openWs(c.webSocketDebuggerUrl);

  const goTab = (nav) => `(() => {
    const b = document.querySelector('[data-nav="${nav}"]') || document.querySelector('[data-tab="${nav}"]');
    if (!b) return "no-tab:" + [...document.querySelectorAll("[data-nav]")].map(x=>x.dataset.nav).join(",");
    b.click(); return "ok";
  })()`;

  for (const nav of ["handheld", "opti"]) {
    out.steps.push({ nav, click: await evalIn(ws, goTab(nav)) });
    await sleep(1200);
    out.steps.push({ nav, measure: await evalIn(ws, measure) });
  }
  out.shot = await shot(ws, "C:\\DSH工作区\\_diag\\console-rtss-row.png");

  // 关掉侧栏，恢复原状
  const q = t.find((x) => x.url.includes("mode=qam"));
  if (q) {
    const qws = await openWs(q.webSocketDebuggerUrl);
    out.closeQam = await evalIn(qws, `(() => { const b = [...document.querySelectorAll("button")].find(x => (x.textContent||"").includes("关闭") && x.closest(".qam-rail")); if (b) { b.click(); return "clicked-close"; } return "no-close-btn"; })()`);
    await sleep(600);
    out.closeViaRpc = await evalIn(ws, `(typeof rpc === "function") ? (rpc("toggleQam",{}).then(()=>"rpc-ok").catch(e=>"rpc-err:"+e.message)) : "no-rpc-global"`);
    await sleep(900);
    qws.close();
  }
  out.targetsEnd = (await list()).map((x) => x.url.replace("https://app.maxtool.local/", ""));
  ws.close();
} catch (e) {
  out.error = String((e && e.message) || e);
}
console.log(JSON.stringify(out, null, 1));
process.exit(0);
