import fs from "node:fs";
const BASE = "http://127.0.0.1:9222";
const SETTINGS = "C:\\Users\\Administrator\\AppData\\Local\\MaxTool\\settings.json";

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const list = async () => (await fetch(BASE + "/json/list")).json();
const limitNow = () => {
  try {
    const j = JSON.parse(fs.readFileSync(SETTINGS, "utf8"));
    return { limit: j.rtssFpsLimit, mtime: fs.statSync(SETTINGS).mtimeMs };
  } catch (e) { return { error: String(e.message) }; }
};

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

const clickLimit = (v) => `(() => {
  const label = [...document.querySelectorAll(".qam-row-label")].find(e => (e.textContent||"").includes("RTSS"));
  if (!label) return "no-label";
  const row = label.closest(".qam-labeled-row");
  const b = [...row.querySelectorAll("[data-rtss-limit]")].find(x => x.dataset.rtssLimit === "${v}");
  if (!b) return "no-btn";
  b.click();
  return "clicked ${v}";
})()`;

const activeLabel = `(() => {
  const label = [...document.querySelectorAll(".qam-row-label")].find(e => (e.textContent||"").includes("RTSS"));
  const row = label && label.closest(".qam-labeled-row");
  if (!row) return "no-row";
  const a = [...row.querySelectorAll("[data-rtss-limit]")].filter(x => x.classList.contains("active")).map(x => x.dataset.rtssLimit);
  return a.join(",") || "none-active";
})()`;

const out = { steps: [] };
try {
  const t = await list();
  const qam = t.find((x) => x.url.includes("mode=qam"));
  if (!qam) throw new Error("qam not open");
  const ws = await openWs(qam.webSocketDebuggerUrl);

  out.steps.push({ before: limitNow(), active: await evalIn(ws, activeLabel) });

  out.steps.push({ click60: await evalIn(ws, clickLimit("60")) });
  await sleep(2500);
  out.steps.push({ after60: limitNow(), active: await evalIn(ws, activeLabel) });

  out.steps.push({ clickFollow: await evalIn(ws, clickLimit("0")) });
  await sleep(2500);
  out.steps.push({ afterFollow: limitNow(), active: await evalIn(ws, activeLabel) });

  out.shot = await shot(ws, "C:\\DSH工作区\\_diag\\qam-rtss-after-follow.png");
  ws.close();
} catch (e) {
  out.error = String((e && e.message) || e);
}
console.log(JSON.stringify(out, null, 1));
process.exit(0);
