// 在指定 CDP 页面按页面坐标做真实鼠标点击（会触发 pointerdown/up），用于验证拖拽类交互
// 用法: node cdp-click.mjs <x> <y> [console|qam]
import fs from "node:fs";

const [x, y, which = "console"] = process.argv.slice(2);
const px = Number(x);
const py = Number(y);
if (!Number.isFinite(px) || !Number.isFinite(py)) {
  console.error("用法: node cdp-click.mjs <x> <y> [console|qam]");
  process.exit(2);
}

const targets = await (await fetch("http://127.0.0.1:9222/json")).json();
const page = targets.find((t) => t.type === "page" && t.url.includes("mode=" + which));
if (!page) {
  console.error("找不到页面: " + which);
  process.exit(1);
}

const ws = new WebSocket(page.webSocketDebuggerUrl);
let seq = 0;
const waiting = new Map();
ws.addEventListener("message", (e) => {
  const msg = JSON.parse(e.data);
  if (msg.id && waiting.has(msg.id)) {
    const { resolve, reject } = waiting.get(msg.id);
    waiting.delete(msg.id);
    msg.error ? reject(new Error(JSON.stringify(msg.error))) : resolve(msg.result);
  }
});
const send = (method, params = {}) =>
  new Promise((resolve, reject) => {
    const id = ++seq;
    waiting.set(id, { resolve, reject });
    ws.send(JSON.stringify({ id, method, params }));
  });

await new Promise((r) => ws.addEventListener("open", r, { once: true }));
await send("Input.dispatchMouseEvent", { type: "mouseMoved", x: px, y: py, button: "none" });
await send("Input.dispatchMouseEvent", { type: "mousePressed", x: px, y: py, button: "left", clickCount: 1 });
await new Promise((r) => setTimeout(r, 60));
await send("Input.dispatchMouseEvent", { type: "mouseReleased", x: px, y: py, button: "left", clickCount: 1 });
await new Promise((r) => setTimeout(r, 200));
console.log(JSON.stringify({ out: `clicked ${px},${py}` }));
ws.close();
