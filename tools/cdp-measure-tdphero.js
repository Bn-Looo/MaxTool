(() => {
  const el = document.querySelector('.ac-tdp-hero strong') || document.querySelector('.ac-tdp-hero');
  if (!el) return JSON.stringify({ err: 'not found' });
  const cs = getComputedStyle(el);
  const b = el.getBoundingClientRect();
  const host = el.closest('.ac-tdp-hero');
  const hb = host ? host.getBoundingClientRect() : null;
  return JSON.stringify({
    cls: el.className,
    text: el.textContent.trim(),
    fontSize: cs.fontSize,
    lineHeight: cs.lineHeight,
    fontWeight: cs.fontWeight,
    rect: { x: Math.round(b.left), y: Math.round(b.top), w: Math.round(b.width), h: Math.round(b.height) },
    hostRect: hb ? { x: Math.round(hb.left), y: Math.round(hb.top), w: Math.round(hb.width), h: Math.round(hb.height) } : null
  }, null, 1);
})()
