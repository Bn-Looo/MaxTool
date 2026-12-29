(function (root, factory) {
  const api = factory();
  if (typeof module === "object" && module.exports) module.exports = api;
  else root.MaxToolEgpuUiContract = api;
})(typeof globalThis === "object" ? globalThis : this, function () {
  "use strict";
  // The settings confirmation and the separately observed service state are not one receipt.
  function createDriverIntent({ send, render = () => {}, warn = () => {}, settled = () => {} }) {
    let confirmed = null, desired = null, caption = null, running = false;
    let intent = 0, view = 0, readId = 0, acceptedRead = 0, revision = null;
    const show = () => render({ known: confirmed !== null, desired, pending: running, caption });
    const confirmedValue = raw => {
      const enabled = typeof raw?.autoDriverEnabled === "boolean" ? raw.autoDriverEnabled : null;
      const pause = typeof raw?.autoPause === "boolean" ? raw.autoPause : null;
      return enabled !== null && pause !== null && enabled !== pause ? null : enabled ?? pause;
    };
    const rev = raw => Number.isSafeInteger(raw?.autoDriverRevision) && raw.autoDriverRevision >= 0 ? raw.autoDriverRevision : null;
    function revisionAccept(raw) {
      const observed = rev(raw);
      if (observed === null || (revision !== null && observed < revision)) return false;
      if (observed !== null) revision = observed;
      return true;
    }
    function invalidateView() {
      ++view; acceptedRead = 0; caption = null;
      // An explicit in-flight write still owns its last user intent even if the panel closes.
      if (!running) confirmed = desired = null;
      show();
    }
    function beginRead() { return { view, intent, id: ++readId }; }
    function ownsRead(ticket) {
      return !!ticket && ticket.view === view && ticket.intent === intent && ticket.id > acceptedRead && !running;
    }
    function acceptRead(ticket, raw) {
      if (!ownsRead(ticket)) return false;
      if (raw?.ok === true && rev(raw) !== null && !revisionAccept(raw)) return false;
      acceptedRead = ticket.id;
      confirmed = raw?.ok === true && rev(raw) !== null ? confirmedValue(raw) : null;
      desired = confirmed;
      caption = raw?.ok === true && typeof raw.backgroundCaption === "string" ? raw.backgroundCaption : null;
      show(); return true;
    }
    function failRead(ticket) { return acceptRead(ticket, null); }
    function toggle() {
      if (confirmed === null || desired === null) return false;
      desired = !desired; ++intent; caption = null;
      if (!running) { running = true; show(); void drain(); }
      else show();
      return true;
    }
    async function drain() {
      try {
        while (confirmed !== null && desired !== confirmed) {
          const target = desired, started = intent;
          let raw;
          try { raw = await send(target); }
          catch (error) {
            // A transport failure is not a negative acknowledgement: actual persistence is unknown.
            confirmed = desired = null; warn(error?.message || null); break;
          }
          const value = confirmedValue(raw);
          if (!revisionAccept(raw) || value === null) {
            confirmed = desired = null; warn(raw?.message || null); break;
          }
          confirmed = value;
          // A real ack may be failure with an explicitly confirmed retained setting.
          if (raw?.ok !== true || value !== target) {
            warn(raw?.message || null);
            if (started === intent) desired = confirmed;
          }
          show();
        }
      } finally {
        running = false; show(); settled();
      }
    }
    return { invalidateView, beginRead, acceptRead, failRead, toggle, state: () => ({ known: confirmed !== null, confirmed, desired, pending: running, caption }) };
  }
  function frayxelUiSignature(value) {
    const f = value || {};
    return [f.available === true, f.running === true, f.ready === true, f.lastError || "", f.targetTitle || "", f.targetToken || "", f.runningToken || "",
      f.multiplier || 0, f.mode || "", f.effectiveMode || "", f.adaptiveEnabled === true, f.targetFps || 0, f.gpuLuid || "",
      f.smartGuard !== false, f.hdrActive === true, f.autoDowngraded === true, f.smartNotice || "",
      (Array.isArray(f.availableGpus) ? f.availableGpus : []).map(g => [g?.luid || "", g?.name || "", g?.roleLabel || ""])];
  }
  function frayxelSelection(value) {
    const f = value || {}, selected = String(f.gpuLuid || "").toLowerCase();
    const seen = new Set();
    const options = (Array.isArray(f.availableGpus) ? f.availableGpus : []).filter(g => {
      const id = String(g?.luid || "").toLowerCase();
      if (!id || seen.has(id)) return false;
      seen.add(id); return true;
    });
    return { selected, options, awaiting: !!selected && !seen.has(selected) };
  }
  return { createDriverIntent, frayxelUiSignature, frayxelSelection };
});
