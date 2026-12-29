// 在指定的 MaxTool 页面（console / qam）上执行一段 JS，返回 JSON 结果。
// 用法: node cdp-eval.mjs <表达式> [console|qam]
const expr = process.argv[2];
const mode = process.argv[3] || "console";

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
const res = await call("Runtime.evaluate", {
  expression: expr,
  returnByValue: true,
  awaitPromise: true,
});
if (res.exceptionDetails) {
  console.error(JSON.stringify(res.exceptionDetails));
  process.exit(3);
}
console.log(JSON.stringify(res.result?.value));
ws.close();
