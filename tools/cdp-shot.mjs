// 用 CDP 直接截取 MaxTool 页面内某个元素的清晰画面，避免桌面截图被其他窗口遮挡。
// 用法: node cdp-shot.mjs <输出png路径> [选择器] [scale] [console|qam]
import fs from "node:fs";

const out = process.argv[2] || "shot.png";
const selector = process.argv[3] || "body";
const scale = Number(process.argv[4] || 2);
const mode = process.argv[5] || "console";

const list = await (await fetch("http://127.0.0.1:9222/json")).json();
const page = list.find((t) => t.type === "page" && String(t.url).includes("mode=" + mode));
if (!page) {
  console.error("找不到 mode=" + mode + " 的页面");
  process.exit(2);
}

const ws = new WebSocket(page.webSocketDebuggerUrl);
let id = 0;
const pending = new Map();
const call = (method, params = {}) =>
  new Promise((resolve, reject) => {
    const mid = ++id;
    pending.set(mid, { resolve, reject });
    ws.send(JSON.stringify({ id: mid, method, params }));
  });

ws.addEventListener("message", (ev) => {
  const msg = JSON.parse(ev.data);
  if (!msg.id || !pending.has(msg.id)) return;
  const { resolve, reject } = pending.get(msg.id);
  pending.delete(msg.id);
  if (msg.error) reject(new Error(JSON.stringify(msg.error)));
  else resolve(msg.result);
});

await new Promise((r) => ws.addEventListener("open", r));
await call("Page.enable");
const rectRes = await call("Runtime.evaluate", {
  expression: `(() => { const el = document.querySelector(${JSON.stringify(selector)}); if (!el) return null; const r = el.getBoundingClientRect(); return { x: r.x + scrollX, y: r.y + scrollY, w: r.width, h: r.height }; })()`,
  returnByValue: true
});
const rect = rectRes.result?.value;
if (!rect) {
  console.error("找不到元素: " + selector);
  process.exit(3);
}
const shot = await call("Page.captureScreenshot", {
  format: "png",
  captureBeyondViewport: true,
  clip: { x: rect.x, y: rect.y, width: rect.w, height: rect.h, scale }
});
fs.writeFileSync(out, Buffer.from(shot.data, "base64"));
console.log(JSON.stringify({ out, rect, bytes: fs.statSync(out).size }));
ws.close();
