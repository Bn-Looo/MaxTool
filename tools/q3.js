(()=>{
  try {
    if (!window.__errLog) {
      window.__errLog = [];
      window.addEventListener('error', e => window.__errLog.push('ERROR: ' + (e.message || '') + ' @ ' + (e.filename || '') + ':' + e.lineno + ':' + e.colno));
      window.addEventListener('unhandledrejection', e => window.__errLog.push('REJECT: ' + (e.reason && (e.reason.stack || e.reason.message || e.reason))));
    }
    const out = { errsBefore: window.__errLog.slice(), bodyLen: document.body.innerHTML.length,
      mainLen: (document.querySelector('#mainView, .main-view, #view, main') || { innerHTML: '' }).innerHTML.length,
      ids: [...document.querySelectorAll('[id]')].map(e => e.id).slice(0, 25) };
    // 触发一次重渲染：点当前已激活的导航按钮
    const btn = document.querySelector('.tab-btn[data-nav].active') || document.querySelector('.tab-btn[data-nav]');
    if (btn) btn.click();
    return JSON.stringify(out);
  } catch (err) { return 'ERR ' + err; }
})()
