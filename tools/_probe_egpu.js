(async () => {
  const id = "probe_egpu" + Date.now();
  const resp = await new Promise((res) => {
    const h = (e) => {
      const d = e.data;
      if (d && d.id === id) { window.chrome.webview.removeEventListener("message", h); res(d); }
    };
    window.chrome.webview.addEventListener("message", h);
    window.chrome.webview.postMessage({ id: id, method: "getEgpu", payload: {} });
    setTimeout(() => { try { window.chrome.webview.removeEventListener("message", h); } catch (x) {} res({ timeout: true }); }, 8000);
  });
  return JSON.stringify(resp).slice(0, 1500);
})()
