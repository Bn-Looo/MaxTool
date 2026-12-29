// 调 MaxTool 前端 rpc 通道（chrome.webview.postMessage）并等待 response。
// 用法: node maxtool-rpc.mjs <method> [payloadJson] [console|qam]
// 例:   node maxtool-rpc.mjs egpuApplyTuning '{"voltCapMv":1050,"coreOffsetMhz":50,"memOffsetMhz":0}'
const method = process.argv[2];
const payloadRaw = process.argv[3] || "{}";
const mode = process.argv[4] || "console";
if (!method) {
  console.error("用法: node maxtool-rpc.mjs <method> [payloadJson] [console|qam]");
  process.exit(1);
}

let payloadText = payloadRaw;
// 以 @ 开头表示从文件读 payload，绕开 PowerShell 传参吃掉双引号的问题
if (payloadRaw.startsWith("@")) {
  const fs = await import("node:fs");
  payloadText = fs.readFileSync(payloadRaw.slice(1), "utf8").replace(/^\uFEFF/, "").trim();
}
let payload;
try {
  payload = JSON.parse(payloadText);
} catch (err) {
  console.error("payload 不是合法 JSON: " + err.message + " | 原文: " + payloadText.slice(0, 200));
  process.exit(1);
}

const list = await (await fetch("http://127.0.0.1:9222/json")).json();
const page = list.find((t) => t.type === "page" && String(t.url).includes("mode=" + mode));
if (!page) {
  console.error("找不到 mode=" + mode + " 的页面");
  process.exit(2);
}

const ws = new WebSocket(page.webSocketDebuggerUrl);
let id = 0;
const pending = new Map();
const call = (m, params = {}) =>
  new Promise((resolve, reject) => {
    const mid = ++id;
    pending.set(mid, { resolve, reject });
    ws.send(JSON.stringify({ id: mid, method: m, params }));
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

const rpcId = "rpc_" + Date.now() + "_" + Math.floor(Math.random() * 1000);
const expr = `
new Promise((resolve) => {
  const id = ${JSON.stringify(rpcId)};
  const h = (e) => {
    const m = e.data;
    if (m && m.type === 'response' && m.id === id) {
      window.chrome.webview.removeEventListener('message', h);
      resolve(JSON.stringify(m));
    }
  };
  window.chrome.webview.addEventListener('message', h);
  window.chrome.webview.postMessage(${JSON.stringify({ id: rpcId, method, payload })});
  setTimeout(() => {
    window.chrome.webview.removeEventListener('message', h);
    resolve(JSON.stringify({ type: 'timeout', id }));
  }, 30000);
})
`;

const res = await call("Runtime.evaluate", {
  expression: expr,
  returnByValue: true,
  awaitPromise: true,
});

if (res.exceptionDetails) {
  console.error(JSON.stringify(res.exceptionDetails));
  ws.close();
  process.exit(3);
}

const raw = res.result && res.result.value;
ws.close();
if (!raw) {
  console.error("无返回");
  process.exit(4);
}
const msg = JSON.parse(raw);
if (msg.type === "timeout") {
  console.error("等待响应超时");
  process.exit(5);
}
console.log(JSON.stringify(msg.ok ? msg.result : { error: msg.error }));
process.exit(msg.ok ? 0 : 6);
