(() => {
  const q = (s) => document.querySelector(s);
  const r = (el) => { if (!el) return null; const b = el.getBoundingClientRect(); return { x: Math.round(b.left), y: Math.round(b.top), w: Math.round(b.width), h: Math.round(b.height) }; };
  const out = {};
  out.cols = r(q('.ac-cols'));
  out.col3Display = q('.ac-col3') ? getComputedStyle(q('.ac-col3')).display : 'none';
  out.cards = [...document.querySelectorAll('.ac-cols > section, .ac-col3 > section')].map(function (e) {
    return Object.assign({ cls: e.className.split(' ').slice(0, 3).join(' ') }, r(e));
  });
  out.fanFoot = q('.ac-fan-foot') ? r(q('.ac-fan-foot')) : 'no-foot';
  out.fanGap = getComputedStyle(q('.ac-fan-card')).gap;
  out.preview = r(q('.ac-fan-preview'));
  out.svg = r(q('.ac-fan-preview svg'));
  const kRow = q('.ac-row.ac-osd-row-2col');
  out.osdRow = kRow ? [...kRow.children].map(function (e) { return { cls: e.className, x: r(e).x, w: r(e).w }; }) : 'none';
  out.scroll = { sh: q('.ac-home').scrollHeight, ch: q('.ac-home').clientHeight };
  return JSON.stringify(out, null, 1);
})()
