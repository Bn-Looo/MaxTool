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
  const cand = [...document.querySelectorAll("span,div")].filter(e => (e.textContent || "").trim() === "RTSS 锁帧");
  if (!cand.length) return { err: "label-not-found" };
  const lab = cand.find(e => e.children.length === 0) || cand[0];
  const row = lab.closest(".ck-group-row") || lab.closest(".bento-ctrl-row") || lab.closest(".qam-labeled-row") || lab.parentElement.parentElement;
  const grp = row.querySelector(".seg-group");
  if (!grp) return { err: "no-seg-group", rowClass: row.className };
  const btns = [...grp.querySelectorAll(".seg-btn")].map(b => (b.textContent||"").trim() + ":" + Math.round(b.getBoundingClientRect().width));
  const rr = row.getBoundingClientRect(), gr = grp.getBoundingClientRect();
  return {
    rowClass: row.className, rowW: Math.round(rr.width), groupW: Math.round(gr.width),
    spillRight: Math.round(gr.right - rr.right), overflowX: grp.scrollWidth - grp.clientWidth,
    docOverflowX: document.documentElement.scrollWidth - document.documentElement.clientWidth,
    btns: btns.join(" | ")
  };
})()`;

const clickText = (txt) => `(() => {
  const b = [...document.querySelectorAll("button")].find(x => (x.textContent||"").trim() === "${txt}");
  if (!b) return "no-btn:${txt}";
  b.click(); return "clicked:${txt}";
})()`;

const out = { steps: [] };
try {
  const t = await list();
  const c = t.find((x) => x.url.includes("mode=console"));
  const ws = await openWs(c.webSocketDebuggerUrl);

  // 先关掉侧栏
  out.closeQam = await evalIn(ws, clickText("快捷侧栏"));
  await sleep(1200);
  out.targets = (await list()).map((x) => x.url.replace("https://app.maxtool.local/index.html", ""));

  // 快捷总控
  out.goHandheld = await evalIn(ws, `(() => {
    const b = document.querySelector('[data-nav="handheld"]') || [...document.querySelectorAll("button")].find(x => (x.textContent||"").trim() === "快捷总控");
    if (!b) return "no-nav"; b.click(); return "ok";
  })()`);
  await sleep(1400);
  out.handheld = await evalIn(ws, measure);
  await shot(ws, "C:\\DSH工作区\\_diag\\console-handheld-rtss.png");

  // 游戏超分 -> 游戏配置与超分
  out.goOpti = await evalIn(ws, `(() => {
    const b = document.querySelector('[data-nav="opti"]') || [...document.querySelectorAll("button")].find(x => (x.textContent||"").trim() === "游戏超分");
    if (!b) return "no-nav"; b.click(); return "ok";
  })()`);
  await sleep(1200);
  out.goSub = await evalIn(ws, `(() => {
    const b = [...document.querySelectorAll("button")].find(x => (x.textContent||"").trim() === "游戏配置与超分");
    if (!b) return "no-subbtn:" + [...document.querySelectorAll("button")].map(x=>(x.textContent||"").trim()).slice(0,20).join(",");
    b.click(); return "ok";
  })()`);
  await sleep(1400);
  out.opti = await evalIn(ws, measure);
  await shot(ws, "C:\\DSH工作区\\_diag\\console-opti-rtss.png");

  ws.close();
} catch (e) {
  out.error = String((e && e.message) || e);
}
console.log(JSON.stringify(out, null, 1));
process.exit(0);
