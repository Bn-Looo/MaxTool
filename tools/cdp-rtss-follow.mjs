// 验证侧栏 RTSS 锁帧行「跟随全局」按钮：布局是否溢出 + 点击发出 limit=0
import fs from "node:fs";
const BASE = "http://127.0.0.1:9222";

async function list() {
  const r = await fetch(BASE + "/json/list");
  return r.json();
}

function openWs(url) {
  return new Promise((res, rej) => {
    const ws = new WebSocket(url);
    ws.onopen = () => res(ws);
    ws.onerror = (e) => rej(new Error("ws error"));
  });
}

let seq = 1;
function evalIn(ws, expr, timeout = 8000) {
  return new Promise((res, rej) => {
    const id = seq++;
    const timer = setTimeout(() => rej(new Error("eval timeout")), timeout);
    const onMsg = (ev) => {
      const m = JSON.parse(ev.data);
      if (m.id !== id) return;
      clearTimeout(timer);
      ws.removeEventListener("message", onMsg);
      if (m.error) return rej(new Error(JSON.stringify(m.error)));
      const r = m.result?.result;
      if (m.result?.exceptionDetails) return rej(new Error(m.result.exceptionDetails.text + " " + (r?.description || "")));
      res(r?.value !== undefined ? r.value : r?.description);
    };
    ws.addEventListener("message", onMsg);
    ws.send(JSON.stringify({ id, method: "Runtime.evaluate", params: { expression: expr, awaitPromise: true, returnByValue: true } }));
  });
}

function shot(ws, path) {
  return new Promise((res, rej) => {
    const id = seq++;
    const timer = setTimeout(() => rej(new Error("shot timeout")), 10000);
    const onMsg = (ev) => {
      const m = JSON.parse(ev.data);
      if (m.id !== id) return;
      clearTimeout(timer);
      ws.removeEventListener("message", onMsg);
      if (m.error || !m.result?.data) return rej(new Error(JSON.stringify(m.error || "no data")));
      fs.writeFileSync(path, Buffer.from(m.result.data, "base64"));
      res(path);
    };
    ws.addEventListener("message", onMsg);
    ws.send(JSON.stringify({ id, method: "Page.captureScreenshot", params: { format: "png" } }));
  });
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

const out = {};
try {
  const targets = await list();
  out.targets = targets.map((t) => ({ type: t.type, url: t.url.slice(0, 80) }));
  const consoleT = targets.find((t) => t.url.includes("mode=console")) || targets.find((t) => t.type === "page");
  if (!consoleT) throw new Error("no console page target");
  out.consoleUrl = consoleT.url;

  const cws = await openWs(consoleT.webSocketDebuggerUrl);
  out.appJsSrc = await evalIn(cws, `[...document.scripts].map(s=>s.src).filter(s=>s.includes("app.js")).join(",")`);
  // 打开侧栏：点顶栏「快捷侧栏」按钮
  out.openQam = await evalIn(cws, `(() => {
    const btns = [...document.querySelectorAll("button")];
    const b = btns.find(x => (x.textContent || "").includes("快捷侧栏"));
    if (!b) return "no-qam-button:" + btns.map(x=>(x.textContent||"").trim()).slice(0,12).join("|");
    b.click(); return "clicked";
  })()`);
  await sleep(1800);

  const t2 = await list();
  out.targetsAfter = t2.map((t) => ({ type: t.type, url: t.url.slice(0, 80) }));
  const qamT = t2.find((t) => t.url !== consoleT.url && (t.url.includes("qam") || t.url.includes("mode=qam") || t.type === "page"));
  if (!qamT) throw new Error("no qam target after toggle");
  out.qamUrl = qamT.url;

  const qws = await openWs(qamT.webSocketDebuggerUrl);
  out.qamBodyMode = await evalIn(qws, `document.body.className`);
  // 确保在 handheld 页签
  out.tab = await evalIn(qws, `(() => {
    const b = document.querySelector('[data-qam-tab="handheld"]') || document.querySelector('[data-nav="handheld"]');
    if (b) { b.click(); return "switched:" + b.className; }
    return "no-handheld-tab; tabs=" + [...document.querySelectorAll("[data-qam-tab],[data-nav]")].map(x=>x.getAttribute("data-qam-tab")||x.getAttribute("data-nav")).join(",");
  })()`);
  await sleep(900);

  out.measure = await evalIn(qws, `(() => {
    const label = [...document.querySelectorAll(".qam-row-label")].find(e => (e.textContent||"").includes("RTSS"));
    if (!label) return "no-rtss-label";
    const row = label.closest(".qam-labeled-row");
    const group = row.querySelector(".seg-group");
    const btns = [...group.querySelectorAll(".seg-btn")].map(b => ({ t: (b.textContent||"").trim(), w: Math.round(b.getBoundingClientRect().width), active: b.classList.contains("active") }));
    const rr = row.getBoundingClientRect(), gr = group.getBoundingClientRect(), br = row.getBoundingClientRect();
    const overflowX = group.scrollWidth - group.clientWidth;
    return {
      rowW: Math.round(rr.width), groupW: Math.round(gr.width),
      groupRight: Math.round(gr.right), rowRight: Math.round(br.right),
      overflowX, btns,
      labelWrapped: row.scrollHeight > row.clientHeight + 1,
      viewportW: window.innerWidth
    };
  })()`);

  // 点击「跟随全局」，看发出的请求参数
  out.clickFollow = await evalIn(qws, `(() => {
    window.__rtssCalls = [];
    const orig = window.rpc;
    if (typeof orig === "function") {
      window.rpc = async (method, payload) => {
        if (String(method).includes("Rtss")) window.__rtssCalls.push({ method, payload });
        return orig(method, payload);
      };
    }
    const label = [...document.querySelectorAll(".qam-row-label")].find(e => (e.textContent||"").includes("RTSS"));
    const row = label.closest(".qam-labeled-row");
    const b = [...row.querySelectorAll("[data-rtss-limit]")].find(x => (x.textContent||"").includes("跟随全局"));
    if (!b) return "no-follow-btn; all=" + [...row.querySelectorAll("[data-rtss-limit]")].map(x=>x.dataset.rtssLimit+":"+(x.textContent||"").trim()).join(",");
    b.click();
    return "clicked:" + b.dataset.rtssLimit + " wrappedRpc=" + (typeof orig === "function");
  })()`);
  await sleep(2200);
  out.calls = await evalIn(qws, `JSON.stringify(window.__rtssCalls || [])`);
  out.toast = await evalIn(qws, `(() => { const t = document.querySelector(".toast, #toastHost, .toast-host"); return t ? (t.textContent||"").trim().slice(0,120) : "no-toast-node"; })()`);
  out.stateAfter = await evalIn(qws, `(() => {
    const s = (window.state && window.state.snapshot) || {};
    return JSON.stringify({ limit: s?.systemControl?.rtssFpsLimit, setting: s?.settings?.rtssFpsLimit });
  })()`);

  out.shot = await shot(qws, "C:\\DSH工作区\\_diag\\qam-rtss-follow.png");
} catch (e) {
  out.error = String(e && e.message || e);
}
console.log(JSON.stringify(out, null, 1));
