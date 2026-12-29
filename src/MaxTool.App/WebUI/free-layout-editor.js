/* MaxTool v0.66m · High-Customization Widget & Free-Layout Engine (Home + QAM)
 * - Live floating ghost drag for EVERY sub-widget, shortcut tile & telemetry cell:
 *   * Reorder/swap inside original card, OR drag outside onto canvas to DETACH as a standalone mini widget card ("脱壳"),
 *   * OR drag into Custom Group cards ("自定义组合卡"), OR drop back onto original parent card / click ↩ to dock back!
 * - Telemetry strip full customization: drag cells horizontally to reorder (synced with 编辑监控),
 *   drag single meters out onto canvas as live readout widgets, or dock strip at Top / Bottom / Free-Floating.
 * - Per-card style popover (⚙ or right-click in edit mode): Standard/Compact/Mini, Hide Header, Glass/Bare/Solid backdrop.
 * - Multi-profile Layout Manager (方案 ▾): built-in presets, custom saved profiles, auto Desktop/Handheld scene memory, JSON export/import.
 * - Fixed battery card false mini-collapse & live battery/limit readout; moved card edit pills cleanly off header buttons.
 * - Keeps all v0.66k guards: mistouch lock, 25-step Undo (button + Ctrl+Z), Esc/click-outside close, 6-axis snap, Align, u53 sync, QAM fixes.
 */
(function (root) {
  "use strict";

  const HOME_KEY = "maxTool.homeFreeCanvas.v1";
  const HOME_SUBS_KEY = "maxTool.homeHiddenSubItems.v1";
  const HOME_SUB_ORDER_KEY = "maxTool.homeSubOrder.v1";
  const HOME_SUB_POS_KEY = "maxTool.homeSubFreePos.v1";
  const HOME_PROFILES_KEY = "maxTool.homeLayoutProfiles.v1";
  const QAM_KEY = "maxTool.qamFreeGrid.v4";
  const MAX_UNDO = 25;

  let activeDragDepth = 0;
  function beginDrag() { activeDragDepth++; }
  function endDrag() { activeDragDepth = Math.max(0, activeDragDepth - 1); }
  function isDragging() { return activeDragDepth > 0; }
  function nextCardZ(st) {
    let z = (Number(st.topZ) || 12) + 1;
    if (z >= 48) {
      const entries = Object.values(st.cards || {}).filter(c => c && typeof c === "object");
      entries.sort((a, b) => (Number(a.z) || 1) - (Number(b.z) || 1));
      entries.forEach((c, idx) => { c.z = Math.min(40, 2 + idx); });
      z = Math.min(46, 2 + entries.length);
    }
    st.topZ = z;
    return z;
  }

  const HOME_META = {
    power:      { label: "功耗与性能", ico: "⚡", stat: () => txt("#bentoTdpHeroVal", String(root.__maxtoolQuickAct?.getState?.()?.watts || "--")) + "W" },
    fan:        { label: "风扇与散热", ico: "🌀", stat: () => txt("#homeFanInlineText", txt("#acFanRpm", "--")) },
    osd:        { label: "监控悬浮窗", ico: "📊", stat: () => txt(".ac-osd-card .ac-seg-btn.active, .ac-osd-card .seg-btn.active", root.__maxtoolQuickAct?.getState?.()?.overlayLabel || "关") },
    av:         {
      label: "影音与显示",
      ico: "🔊",
      stat: () => {
        const qa = root.__maxtoolQuickAct?.getState?.();
        const hzTxt = qa?.refreshHz ? `${qa.refreshHz}Hz` : "";
        return txt(".ac-av-card .seg-btn.active", hzTxt || txt("#homeVolumeVal", qa?.volumePct >= 0 ? `${qa.volumePct}%` : "显示"));
      }
    },
    quickinput: { label: "快捷轮盘与手柄", ico: "🎮", stat: () => txt(".ac-quickinput-card .seg-btn.active", root.__maxtoolQuickAct?.getState?.()?.gamepadLabel || "原装") },
    charge:     {
      label: "电池保护",
      ico: "🔋",
      stat: () => {
        const qa = root.__maxtoolQuickAct?.getState?.();
        const inp = document.getElementById("inputChargeLimitPct");
        const limVal = inp && inp.value !== "" ? Number(inp.value) : (qa?.chargeLimitPct || 0);
        const batPct = Number.isFinite(qa?.batteryPct) && qa.batteryPct >= 0 ? Math.round(qa.batteryPct) : -1;
        if (qa?.chargeLimitOn && limVal > 0 && limVal < 100) {
          return batPct >= 0 ? `上限 ${limVal}% · ${batPct}%` : `上限 ${limVal}%`;
        }
        if (batPct >= 0) return `电量 ${batPct}%`;
        return limVal > 0 ? `${limVal}%` : "满电";
      }
    },
    display:    {
      label: "快捷锁定与工具",
      ico: "🔒",
      stat: () => {
        const domCnt = document.querySelectorAll(".ac-card-slim .pill-btn.active").length;
        const qa = root.__maxtoolQuickAct?.getState?.();
        return (domCnt || qa?.locksOn || 0) + " 开";
      }
    },
    toolbox:    { label: "快捷工具箱", ico: "🧰", stat: () => "工具" },
    eco:        { label: "省电与待机", ico: "🌙", stat: () => "待机" },
    enhance:    { label: "沉浸与加速", ico: "✨", stat: () => "增强" },
    peripherals:{ label: "外设电量", ico: "🔋", stat: () => txt('[data-peri-badge="home"]', "外设") },
    egpu:       { label: "显卡坞与独显", ico: "🎮", stat: () => "独显" },
    framegen:   { label: "内置插帧与游戏", ico: "🎞", stat: () => "插帧" },
    quickapps:  { label: "自定义快捷程序", ico: "🚀", stat: () => "启动" },
    cpupower:   { label: "软关核与 CPU 降压", ico: "🧩", stat: () => "能效" },
    asusrog:    { label: "华硕 ROG 专属", ico: "🦅", stat: () => "ROG" },
    telemetry:  { label: "实时监控条", ico: "📈", stat: () => txt("#mtHomeFps", "--") + " FPS" }
  };

  /* Expanded catalog of hideable, reorderable & DETACHABLE sub-items across all Home cards */
  const HOME_SUB_ITEMS = [
    { id: "power.hero",       card: "power",      label: "功耗 · 主滑条",       ico: "⚡", sel: '[data-home-card="power"] .ac-tdp-hero-row', noHide: true, defaultW: 460 },
    { id: "power.chips",      card: "power",      label: "功耗 · 瓦数快捷档",   ico: "⚡", sel: '[data-home-card="power"] .ac-chips', defaultW: 460 },
    { id: "power.linkage",    card: "power",      label: "功耗 · 插拔电预设",   ico: "🔌", sel: '[data-home-card="power"] .ac-linkage-left', splitRow: "linkage", defaultW: 270 },
    { id: "power.boost",      card: "power",      label: "功耗 · CPU 睿频",     ico: "🚀", sel: '[data-home-card="power"] .ac-linkage-right:not(.ac-hybrid-right)', splitRow: "linkage", defaultW: 230 },
    { id: "power.stage",      card: "power",      label: "功耗 · 三级功耗",     ico: "📊", sel: '[data-home-card="power"] .ac-stage-left', splitRow: "stage", defaultW: 360 },
    { id: "power.smartfps",   card: "power",      label: "功耗 · 联动锁帧",     ico: "🎯", sel: '[data-home-card="power"] .ac-smart-fps-slot', splitRow: "stage", defaultW: 210 },
    { id: "power.freq",       card: "power",      label: "功耗 · CPU 限频",     ico: "📈", sel: '[data-home-card="power"] .ac-row-freq', defaultW: 430 },
    { id: "power.epp",        card: "power",      label: "功耗 · CPU 能效偏好", ico: "⚖", sel: '[data-home-card="power"] .ac-row-epp', defaultW: 430 },
    { id: "power.igpu",       card: "power",      label: "功耗 · 核显频率",     ico: "🖥", sel: '[data-home-card="power"] .ac-igpu-left', splitRow: "igpu", defaultW: 260 },
    { id: "power.hybrid",     card: "power",      label: "功耗 · 核心调度",     ico: "🧩", sel: '[data-home-card="power"] .ac-hybrid-right', splitRow: "igpu", defaultW: 270 },
    { id: "power.asus",       card: "power",      label: "功耗 · 华硕独显功耗", ico: "🎮", sel: '[data-home-card="power"] .mt-asus-gpu-pwr-box', defaultW: 460 },
    { id: "osd.preset",       card: "osd",        label: "悬浮窗 · 预设档位",   ico: "📊", sel: '[data-home-card="osd"] .ac-osd-level-row[data-osd-row="preset"], [data-home-card="osd"] .ac-osd-level-row:nth-of-type(1)', noHide: true, noRowReorder: true, defaultW: 380 },
    { id: "osd.custom",       card: "osd",        label: "悬浮窗 · 自定义布局", ico: "📊", sel: '[data-home-card="osd"] .ac-osd-level-row[data-osd-row="custom"], [data-home-card="osd"] .ac-osd-level-row:nth-of-type(2)', noRowReorder: true, defaultW: 360 },
    { id: "osd.backend",      card: "osd",        label: "悬浮窗 · 显示与 GPU", ico: "🖥", sel: '[data-home-card="osd"] .ac-osd-split', defaultW: 430 },
    { id: "fan.presets",      card: "fan",        label: "风扇 · 曲线快捷档",   ico: "🌀", sel: '[data-home-card="fan"] .ac-fan-presets-row', noRowReorder: true, defaultW: 280 },
    { id: "fan.mode",         card: "fan",        label: "风扇 · 模式切换",     ico: "🌀", sel: '[data-home-card="fan"] > .ac-seg', defaultW: 340 },
    { id: "av.refresh",       card: "av",         label: "影音 · 屏幕刷新率",   ico: "🖥", sel: '[data-home-card="av"] .ac-av-refresh-inline', noRowReorder: true, defaultW: 340 },
    { id: "av.hdrcal",        card: "av",         label: "影音 · HDR 与校色",   ico: "🎨", sel: '[data-home-card="av"] .ac-av-head-btns', noRowReorder: true, defaultW: 190 },
    { id: "av.volume",        card: "av",         label: "影音 · 音量滑条",     ico: "🔊", sel: '[data-home-card="av"] .ac-row:has(#homeVolumeRange)', defaultW: 400 },
    { id: "av.bright",        card: "av",         label: "影音 · 亮度滑条",     ico: "☀", sel: '[data-home-card="av"] .ac-row:has(#homeBrightnessRange)', defaultW: 400 },
    { id: "quickinput.btns",  card: "quickinput", label: "手柄 · 轮盘与屏幕键", ico: "🎮", sel: '[data-home-card="quickinput"] .ac-quickinput-head-btns', noRowReorder: true, defaultW: 270 },
    { id: "quickinput.proto", card: "quickinput", label: "手柄 · 协议切换",     ico: "🎮", sel: '[data-home-card="quickinput"] .ac-quickinput-row', defaultW: 360 },
    { id: "eco.steady",       card: "eco",        label: "省电 · 稳态省电",     ico: "🌙", sel: '[data-home-card="eco"] .ac-row:has([data-home-steady-eco])', defaultW: 320 },
    { id: "eco.sleep",        card: "eco",        label: "省电 · 睡眠守护",     ico: "🌙", sel: '[data-home-card="eco"] .ac-row:has(#swHomeSleepGuard)', defaultW: 320 }
  ];

  const TILE_CARD_SPECS = [
    { card: "display", label: "快捷锁定", gridSel: ".ac-kbl-row, .ac-locks-grid, .ac-quick-grid, .ac-slim-grid" },
    { card: "toolbox", label: "工具箱",   gridSel: ".ac-toolbox-grid" },
    { card: "enhance", label: "沉浸加速", gridSel: ".ac-enhance-grid" }
  ];

  const QAM_CARD_META = {
    sec0: { label: "功耗与散热", ico: "⚡", stat: () => txt("#qamTdpReadout", "性能") },
    sec1: { label: "声光与刷新率", ico: "🔊", stat: () => txt("#qamVolumeVal", "--") },
    sec2: { label: "悬浮窗与锁帧", ico: "📊", stat: () => txt('[data-osd-level].active', "关") },
    sec3: { label: "输入法与快捷", ico: "🎮", stat: () => "快捷工具" },
    peri: { label: "外设电量", ico: "🔋", stat: () => txt('[data-peri-badge="qam"]', "外设") },
    extra_locks: { label: "锁定与任务", ico: "🔒", stat: () => "工具" },
    extra_scenes: { label: "性能切档", ico: "🚀", stat: () => txt("#qamTdpReadout", "切档") }
  };

  const QAM_EXTRA_CARDS = [
    { id: "extra_locks", label: "快捷锁定与任务", ico: "🔒" },
    { id: "extra_scenes", label: "快速性能切档", ico: "🚀" }
  ];

  let homeEditing = false;
  let qamEditing = false;
  let homeAddOpen = false;
  let homeProfileOpen = false;
  let homeImportOpen = false;
  let qamAddOpen = false;
  let activeStyleCardId = "";
  let activeQamStyleCardId = "";
  let lastRestoredCardId = "";
  let detachedMeterObserver = null;
  let resizeSceneTimer = null;
  const homeUndoStack = [];
  const qamUndoStack = [];

  function txt(sel, fb) {
    const el = document.querySelector(sel);
    const t = el ? (el.textContent || "").trim() : "";
    return t || fb;
  }
  function escHtml(s) {
    return String(s == null ? "" : s).replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", "\"": "&quot;", "'": "&#39;" }[c]));
  }
  function load(k, fb) {
    try { const v = JSON.parse(localStorage.getItem(k) || "null"); return v && typeof v === "object" ? v : fb; }
    catch { return fb; }
  }
  function save(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); } catch {} }
  function clamp(n, lo, hi) { return Math.max(lo, Math.min(hi, n)); }
  function clampInt(n, lo, hi) { return Math.max(lo, Math.min(hi, Math.round(n))); }

  /* ================= Global Mistouch Lock + Esc + Ctrl+Z + Click-Outside + Scene Watch ================= */
  function installGlobalGuards() {
    if (root.__mtFreeGlobalGuards) return;
    root.__mtFreeGlobalGuards = true;

    const isAllowedEditControl = (t) => !!(
      t?.closest?.(
        ".mt-edge, .mt-edge-hide, .mt-edge-style, .mt-edge-dockback, .mt-card-edit-pills, " +
        ".mt-sub-hide, .mt-sub-grip, .mt-sub-dockback, .mt-sub-resize, .mt-tile-hide, .mt-in-mini, " +
        ".mt-card-style-pop, .mt-profile-pop, .mt-free-add-menu, " +
        ".mt-qam-card-ctrl, .mt-qam-edge-s, .mt-qam-mini-face, .mt-free-toolbar, .mt-free-add-wrap, " +
        "#btnFreeLayoutToggle, #mtHomeUndoBtn, #mtHomeAlignBtn, #mtHomeResetBtn, #mtHomeNewGroupBtn, #mtHomeProfileWrap, #btnQamFreeEdit"
      )
    );

    const blockMistouch = (ev) => {
      const t = ev.target;
      if (!t || isAllowedEditControl(t)) return;
      if (homeEditing && t.closest?.("#mainView .ac-home [data-home-card]")) {
        ev.preventDefault();
        ev.stopImmediatePropagation();
        return;
      }
      if (qamEditing && t.closest?.("#mainView .qam-body .qam-section")) {
        ev.preventDefault();
        ev.stopImmediatePropagation();
      }
    };

    window.addEventListener("click", blockMistouch, true);
    window.addEventListener("input", blockMistouch, true);
    window.addEventListener("change", blockMistouch, true);

    /* Right-click any card in edit mode opens its Per-Card Style popover */
    window.addEventListener("contextmenu", (ev) => {
      if (homeEditing) {
        const card = ev.target?.closest?.("#mainView .ac-home [data-home-card]");
        if (card?.dataset?.homeCard) {
          ev.preventDefault();
          ev.stopPropagation();
          openCardStylePopover(card.dataset.homeCard, card, ev.clientX, ev.clientY);
          return;
        }
      }
      if (qamEditing) {
        const sec = ev.target?.closest?.("#mainView .qam-body .qam-section");
        if (sec?.dataset?.qamCardId) {
          ev.preventDefault();
          ev.stopPropagation();
          openQamStylePopover(sec.dataset.qamCardId, sec, ev.clientX, ev.clientY);
        }
      }
    }, true);

    /* Close popovers & dropdowns when clicking anywhere outside */
    window.addEventListener("pointerdown", (ev) => {
      if (homeAddOpen && !ev.target?.closest?.("#mtHomeAddWrap")) {
        homeAddOpen = false;
        applyHome();
      }
      if (homeProfileOpen && !ev.target?.closest?.("#mtHomeProfileWrap")) {
        homeProfileOpen = false;
        homeImportOpen = false;
        applyHome();
      }
      if (activeStyleCardId && !ev.target?.closest?.("#mtCardStylePopover, .mt-edge-style")) {
        closeCardStylePopover();
      }
      if (activeQamStyleCardId && !ev.target?.closest?.("#mtQamStylePopover, [data-qact='style']")) {
        closeQamStylePopover();
      }
      if (qamAddOpen && !ev.target?.closest?.(".mt-free-add-wrap")) {
        qamAddOpen = false;
        applyQam();
      }
    }, true);

    /* Keyboard shortcuts while editing: Esc closes popover/menu or exits edit mode; Ctrl+Z undoes */
    window.addEventListener("keydown", (ev) => {
      if (ev.target?.closest?.("input, textarea, select")) {
        if (ev.key === "Escape") {
          closeCardStylePopover();
          homeProfileOpen = false;
          homeImportOpen = false;
          applyHome();
        }
        return;
      }
      if (ev.key === "Escape") {
        if (activeStyleCardId) { closeCardStylePopover(); ev.preventDefault(); return; }
        if (activeQamStyleCardId) { closeQamStylePopover(); ev.preventDefault(); return; }
        if (homeProfileOpen) { homeProfileOpen = false; homeImportOpen = false; applyHome(); ev.preventDefault(); return; }
        if (homeAddOpen) { homeAddOpen = false; applyHome(); ev.preventDefault(); return; }
        if (qamAddOpen) { qamAddOpen = false; applyQam(); ev.preventDefault(); return; }
        if (homeEditing) { homeEditing = false; applyHome(); ev.preventDefault(); return; }
        if (qamEditing) { qamEditing = false; applyQam(); ev.preventDefault(); return; }
      }
      if ((ev.ctrlKey || ev.metaKey) && !ev.shiftKey && ev.key.toLowerCase() === "z") {
        if (homeEditing && homeUndoStack.length > 0) {
          ev.preventDefault();
          undoHome();
        } else if (qamEditing && qamUndoStack.length > 0) {
          ev.preventDefault();
          undoQam();
        }
      }
    });

    /* Auto Screen / eGPU Scene Profile Switcher + Responsive Free-Canvas Reflow */
    window.addEventListener("resize", () => {
      if (document.body.classList.contains("mode-qam")) return;
      clearTimeout(resizeSceneTimer);
      resizeSceneTimer = setTimeout(() => {
        try { checkAutoSceneProfileSwitch(); } catch {}
        try { reflowFreeCanvasForViewport(); } catch {}
      }, 240);
    });

    /* Re-fit free-canvas card inner zoom when user changes UI font scale (body is where app.js writes data-ui-font-scale!) */
    try {
      const fontScaleObs = new MutationObserver(() => {
        if (document.body.classList.contains("mode-qam") || isDragging()) return;
        requestAnimationFrame(() => { try { reflowFreeCanvasForViewport(); } catch {} });
      });
      if (document.body) fontScaleObs.observe(document.body, { attributes: true, attributeFilter: ["data-ui-font-scale", "style"] });
      fontScaleObs.observe(document.documentElement, { attributes: true, attributeFilter: ["data-ui-font-scale", "style"] });
    } catch {}
  }

  /* ================= Home State, Profiles & Undo Stack ================= */
  function readHomePrefs() {
    const hl = root.MaxToolHomeLayout;
    if (hl && typeof hl.read === "function") {
      try { return hl.read(() => root.localStorage); } catch {}
    }
    return { layout: "standard", hidden: [], columns: [[], []], stripOrder: [], stripHidden: [] };
  }
  function commitHomePrefs(nextPrefs, preserveFreeCanvas = true) {
    const hl = root.MaxToolHomeLayout;
    if (hl && typeof hl.commit === "function") {
      try { hl.commit(() => root.localStorage, nextPrefs, undefined, { preserveFreeCanvas }); } catch {}
    }
  }
  function sanitizeCanvasState(raw) {
    const r = raw && typeof raw === "object" ? raw : {};
    const cleanCards = {};
    if (r.cards && typeof r.cards === "object") {
      for (const [k, v] of Object.entries(r.cards)) {
        if (typeof k !== "string" || !k || !v || typeof v !== "object") continue;
        const xPct = Number(v.xPct), wPct = Number(v.wPct), y = Number(v.y), h = Number(v.h);
        if (!Number.isFinite(xPct) || !Number.isFinite(wPct) || !Number.isFinite(y) || !Number.isFinite(h)) continue;
        cleanCards[k] = {
          ...v,
          xPct: clamp(xPct, 0, 96),
          wPct: clamp(wPct, 6, 100),
          y: Math.max(0, Math.round(y)),
          h: clamp(Math.round(h), 32, 1200),
          z: clamp(Math.round(Number(v.z) || 2), 1, 46),
          zoom: Number.isFinite(Number(v.zoom)) ? clamp(Number(v.zoom), 0.5, 1.5) : 1
        };
      }
    }
    const cleanDetached = {};
    if (r.detached && typeof r.detached === "object") {
      for (const [k, v] of Object.entries(r.detached)) {
        if (typeof k !== "string" || !k || !v || typeof v !== "object") continue;
        cleanDetached[k] = { ...v, cardId: typeof v.cardId === "string" && v.cardId ? v.cardId : `w:${k}` };
      }
    }
    const cleanGroups = Array.isArray(r.groups)
      ? r.groups
          .filter(g => g && typeof g === "object" && typeof g.id === "string" && g.id.trim().length > 0)
          .map(g => ({
            id: g.id.trim(),
            title: typeof g.title === "string" && g.title.trim() ? g.title.trim().slice(0, 24) : "自定义组合卡",
            items: Array.isArray(g.items) ? g.items.filter(x => typeof x === "string" && x.length > 0) : []
          }))
      : [];
    const cleanStyles = {};
    if (r.cardStyles && typeof r.cardStyles === "object") {
      for (const [k, v] of Object.entries(r.cardStyles)) {
        if (typeof k !== "string" || !v || typeof v !== "object") continue;
        cleanStyles[k] = {
          look: ["glass", "bare", "solid"].includes(v.look) ? v.look : "glass",
          hideHead: !!v.hideHead,
          density: ["normal", "compact", "mini"].includes(v.density) ? v.density : "normal"
        };
      }
    }
    return {
      canvasMode: !!r.canvasMode,
      canvasMinH: Number.isFinite(Number(r.canvasMinH)) ? Math.max(0, Math.round(Number(r.canvasMinH))) : 0,
      topZ: clamp(Math.round(Number(r.topZ) || 12), 12, 46),
      telemetryDock: ["top", "bottom", "free"].includes(r.telemetryDock) ? r.telemetryDock : "top",
      cards: cleanCards,
      detached: cleanDetached,
      groups: cleanGroups,
      cardStyles: cleanStyles
    };
  }
  const LAYOUT_BACKUP_KEYS = [
    HOME_KEY,
    HOME_SUBS_KEY,
    HOME_SUB_ORDER_KEY,
    HOME_PROFILES_KEY,
    "maxTool.homePresentation.v2",
    QAM_KEY,
    "maxTool.consoleNavPosition",
    "maxtool.fanCalibration.v2"
  ];
  let diskBackupTimer = null;
  let diskHydrateAttempted = false;
  let diskHydrateInFlight = false;
  let diskHydratePromise = null;
  let diskBackupTail = Promise.resolve(true);
  let diskBackupQueued = false;
  let diskBackupDirty = false;
  let lastBackupWarnAt = 0;

  function collectLayoutBackupEntries() {
    const entries = {};
    for (const k of LAYOUT_BACKUP_KEYS) {
      try {
        const v = localStorage.getItem(k);
        if (typeof v === "string" && v.length > 0) entries[k] = v;
      } catch {}
    }
    return entries;
  }

  function notifyLayoutBackupFailure(msg) {
    const now = Date.now();
    if (now - lastBackupWarnAt < 4000) return;
    lastBackupWarnAt = now;
    try {
      if (typeof root.__maxtoolShowToast === "function") {
        root.__maxtoolShowToast(msg || "排版磁盘备份失败，仅保存在当前缓存", "warn");
      }
    } catch {}
  }

  function queueDiskBackup(strict = false) {
    // Serialize on this view so an older debounced payload cannot overwrite a newer one.
    // Debounced normal saves can coalesce while an earlier write is awaiting its
    // receipt; queue at most one pending normal write, collecting its payload late.
    if (!strict && diskBackupQueued) return diskBackupTail;
    if (!strict) diskBackupQueued = true;
    const run = async () => {
      if (!strict) diskBackupQueued = false;
      const rpc = root.__maxtoolRpc;
      if (typeof rpc !== "function") return false;
      try {
        let entries;
        if (strict) {
          entries = {};
          for (const k of LAYOUT_BACKUP_KEYS) {
            const value = localStorage.getItem(k);
            if (typeof value === "string" && value.length > 0) entries[k] = value;
          }
          if (!entries["maxTool.homePresentation.v2"]) return false;
        } else {
          entries = collectLayoutBackupEntries();
        }
        const res = await rpc("saveUiLayoutBackup", { entries });
        if (res?.ok !== true || (strict && res.count !== Object.keys(entries).length)) {
          notifyLayoutBackupFailure("排版磁盘备份未保存：" + (res?.message || res?.error || "写入被拒绝"));
          return false;
        }
        diskBackupDirty = false;
        return true;
      } catch (err) {
        notifyLayoutBackupFailure("排版磁盘备份失败：" + (err?.message || "桌面连接异常"));
        return false;
      }
    };
    diskBackupTail = diskBackupTail.then(run, run);
    return diskBackupTail;
  }

  function scheduleDiskBackup() {
    if (diskHydrateInFlight) return;
    diskBackupDirty = true;
    clearTimeout(diskBackupTimer);
    diskBackupTimer = setTimeout(() => {
      diskBackupTimer = null;
      void queueDiskBackup();
    }, 450);
  }

  async function prepareVerifiedLayout() {
    hydrateFromDiskBackupOnce();
    if (diskHydratePromise) await diskHydratePromise;
    // Don't replace the fallback with an incomplete local set after a failed load.
    // The user's wizard remains open; a retry can safely attempt hydration again.
    if (!diskHydrateAttempted || diskHydrateInFlight) throw new Error("HOME_LAYOUT_HYDRATION_FAILED");
  }

  function flushVerifiedLayoutBackup() {
    clearTimeout(diskBackupTimer);
    diskBackupTimer = null;
    return queueDiskBackup(true);
  }

  function hydrateFromDiskBackupOnce() {
    if (diskHydrateAttempted || diskHydrateInFlight) return;
    const rpc = root.__maxtoolRpc;
    if (typeof rpc !== "function") return;
    const hasAll = LAYOUT_BACKUP_KEYS.every(k => {
      try { return !!localStorage.getItem(k); } catch { return false; }
    });
    if (hasAll) {
      diskHydrateAttempted = true;
      return;
    }
    diskHydrateInFlight = true;
    diskHydratePromise = rpc("loadUiLayoutBackup", {}).then(res => {
      diskHydrateInFlight = false;
      if (res?.ok === false) return; // 明确失败不锁死 attempted，后续允许重试
      diskHydrateAttempted = true;
      if (!res?.found || !res.entries || typeof res.entries !== "object") return;
      let restored = 0;
      for (const [k, v] of Object.entries(res.entries)) {
        if (!LAYOUT_BACKUP_KEYS.includes(k) || typeof v !== "string" || !v) continue;
        try {
          if (!localStorage.getItem(k)) {
            localStorage.setItem(k, v);
            restored++;
          }
        } catch {}
      }
      if (restored > 0) {
        try { root.__maxtoolApplyConsoleNavPosition?.(); } catch {}
        if (typeof root.__maxtoolTriggerRender === "function") root.__maxtoolTriggerRender();
        else apply();
      }
    }).catch(() => {
      // R01：首次失败复位 inFlight 且不锁死 attempted，待网络/桥接恢复后可再次尝试恢复
      diskHydrateInFlight = false;
    });
  }

  function readHomeCanvas() {
    return sanitizeCanvasState(load(HOME_KEY, {}));
  }
  function saveHomeCanvas(st) {
    save(HOME_KEY, st);
    syncCurrentSceneSnapshot();
    scheduleDiskBackup();
  }

  function readHiddenSubs() {
    try {
      const a = JSON.parse(localStorage.getItem(HOME_SUBS_KEY) || "[]");
      return Array.isArray(a) ? a.filter(x => typeof x === "string") : [];
    } catch { return []; }
  }
  function saveHiddenSubs(arr) {
    try { localStorage.setItem(HOME_SUBS_KEY, JSON.stringify([...new Set(arr)])); } catch {}
    syncCurrentSceneSnapshot();
    scheduleDiskBackup();
  }
  function readSubOrder() {
    const r = load(HOME_SUB_ORDER_KEY, {});
    return {
      rows: r.rows && typeof r.rows === "object" ? { ...r.rows } : {},
      swaps: r.swaps && typeof r.swaps === "object" ? { ...r.swaps } : {},
      tiles: r.tiles && typeof r.tiles === "object" ? { ...r.tiles } : {},
      itemRow: r.itemRow && typeof r.itemRow === "object" ? { ...r.itemRow } : {},
      rowItems: r.rowItems && typeof r.rowItems === "object" ? { ...r.rowItems } : {},
      subScales: r.subScales && typeof r.subScales === "object" ? { ...r.subScales } : {}
    };
  }
  function saveSubOrder(st) {
    save(HOME_SUB_ORDER_KEY, st);
    syncCurrentSceneSnapshot();
    scheduleDiskBackup();
  }

  function readProfileStore() {
    const r = load(HOME_PROFILES_KEY, {});
    return {
      activeProfileId: typeof r.activeProfileId === "string" ? r.activeProfileId : "",
      autoSceneEnabled: !!r.autoSceneEnabled,
      lastScene: r.lastScene === "handheld" ? "handheld" : "desktop",
      sceneSnapshots: r.sceneSnapshots && typeof r.sceneSnapshots === "object" ? { ...r.sceneSnapshots } : {},
      profiles: Array.isArray(r.profiles) ? r.profiles.filter(p => p && p.id && p.data) : []
    };
  }
  function saveProfileStore(store) {
    save(HOME_PROFILES_KEY, store);
    scheduleDiskBackup();
  }

  function detectScreenScene() {
    const qa = root.__maxtoolQuickAct?.getState?.();
    const isWide = (window.innerWidth >= 1460) || (window.screen && window.screen.width >= 2000 && window.innerWidth >= 1220);
    return (isWide || qa?.egpuConnected) ? "desktop" : "handheld";
  }

  function captureFullHomeBundle() {
    return {
      v: 2,
      canvas: readHomeCanvas(),
      subs: readHiddenSubs(),
      subOrder: readSubOrder(),
      prefs: readHomePrefs()
    };
  }

  function applyFullHomeBundle(bundle, recordUndo = true) {
    if (!bundle || typeof bundle !== "object") return false;
    const previous = new Map();
    try {
      if (recordUndo) pushHomeUndo();
      const changes = bundle.canvas ? [
        [HOME_KEY, sanitizeCanvasState(bundle.canvas)],
        [HOME_SUBS_KEY, Array.isArray(bundle.subs) ? bundle.subs.filter(x => typeof x === "string") : []],
        [HOME_SUB_ORDER_KEY, bundle.subOrder && typeof bundle.subOrder === "object" ? bundle.subOrder : { rows: {}, swaps: {}, tiles: {} }]
      ] : [];
      for (const [key, value] of changes) {
        const encoded = JSON.stringify(value);
        previous.set(key, localStorage.getItem(key));
        localStorage.setItem(key, encoded);
        if (localStorage.getItem(key) !== encoded) throw new Error("layout readback");
      }
      if (bundle.prefs && !root.MaxToolHomeLayout?.commit?.(() => root.localStorage, bundle.prefs, undefined,
          { preserveFreeCanvas: true, requireVerifiedStorage: true })) throw new Error("prefs write");
    } catch {
      for (const [key, value] of [...previous].reverse()) {
        try { if (value == null) localStorage.removeItem(key); else localStorage.setItem(key, value); } catch {}
      }
      return false;
    }
    syncCurrentSceneSnapshot();
    scheduleDiskBackup();
    if (typeof root.__maxtoolTriggerRender === "function") root.__maxtoolTriggerRender();
    else applyHome();
    return true;
  }

  function syncCurrentSceneSnapshot() {
    const store = readProfileStore();
    if (!store.autoSceneEnabled) return;
    const scene = detectScreenScene();
    store.lastScene = scene;
    store.sceneSnapshots[scene] = {
      v: 2,
      canvas: readHomeCanvas(),
      subs: readHiddenSubs(),
      subOrder: readSubOrder(),
      prefs: readHomePrefs()
    };
    saveProfileStore(store);
  }

  function checkAutoSceneProfileSwitch() {
    const store = readProfileStore();
    if (!store.autoSceneEnabled) return;
    const nextScene = detectScreenScene();
    if (nextScene === store.lastScene) return;
    store.sceneSnapshots[store.lastScene] = captureFullHomeBundle();
    store.lastScene = nextScene;
    saveProfileStore(store);
    if (store.sceneSnapshots[nextScene]) {
      applyFullHomeBundle(store.sceneSnapshots[nextScene], false);
    }
  }

  function pushHomeUndo() {
    const snap = {
      canvas: JSON.stringify(readHomeCanvas()),
      subs: JSON.stringify(readHiddenSubs()),
      order: JSON.stringify(readSubOrder()),
      prefs: JSON.stringify(readHomePrefs())
    };
    const prev = homeUndoStack[homeUndoStack.length - 1];
    if (prev && prev.canvas === snap.canvas && prev.subs === snap.subs && prev.order === snap.order && prev.prefs === snap.prefs) return;
    homeUndoStack.push(snap);
    if (homeUndoStack.length > MAX_UNDO) homeUndoStack.shift();
  }

  function undoHome() {
    const snap = homeUndoStack.pop();
    if (!snap) return;
    try { localStorage.setItem(HOME_KEY, snap.canvas); } catch {}
    try { localStorage.setItem(HOME_SUBS_KEY, snap.subs); } catch {}
    try { localStorage.setItem(HOME_SUB_ORDER_KEY, snap.order); } catch {}
    try {
      const nextPrefs = JSON.parse(snap.prefs);
      if (nextPrefs && typeof nextPrefs === "object") commitHomePrefs(nextPrefs, true);
    } catch {}
    closeCardStylePopover();
    syncCurrentSceneSnapshot();
    scheduleDiskBackup();
    if (typeof root.__maxtoolTriggerRender === "function") root.__maxtoolTriggerRender();
    else applyHome();
  }

  function pushQamUndo(tabId) {
    const snap = { tabId, data: JSON.stringify(readQamTab(tabId)) };
    const prev = qamUndoStack[qamUndoStack.length - 1];
    if (prev && prev.tabId === snap.tabId && prev.data === snap.data) return;
    qamUndoStack.push(snap);
    if (qamUndoStack.length > MAX_UNDO) qamUndoStack.shift();
  }

  function undoQam() {
    const snap = qamUndoStack.pop();
    if (!snap) return;
    try { saveQamTab(snap.tabId, JSON.parse(snap.data)); } catch {}
    closeQamStylePopover();
    if (typeof root.__maxtoolTriggerRender === "function") root.__maxtoolTriggerRender();
    else applyQam();
  }

  function getPageZoom(el) {
    const shell = document.getElementById("appShell");
    const page = el?.closest?.(".ac-home") || document.querySelector("#mainView .ac-home");
    const szRaw = Number(shell?.dataset?.uiScale || shell?.style?.zoom || 1);
    const sz = Number.isFinite(szRaw) && szRaw > 0.2 ? szRaw : 1;
    const pzRaw = Number(page?.style?.zoom || 1);
    const pz = Number.isFinite(pzRaw) && pzRaw > 0.2 ? pzRaw : 1;
    return sz * pz;
  }

  function getCardLabelById(id, st) {
    if (HOME_META[id]) return HOME_META[id].label;
    if (id.startsWith("w:")) {
      const wid = id.slice(2);
      return st?.detached?.[wid]?.label || HOME_SUB_ITEMS.find(x => x.id === wid)?.label || wid;
    }
    if (id.startsWith("g:")) {
      return st?.groups?.find(g => g.id === id)?.title || "自定义组合";
    }
    return id;
  }

  function getCardIconById(id, st) {
    if (HOME_META[id]) return HOME_META[id].ico;
    if (id.startsWith("w:")) {
      const wid = id.slice(2);
      if (wid.startsWith("meter.")) return "📈";
      return HOME_SUB_ITEMS.find(x => x.id === wid)?.ico || "🧩";
    }
    if (id.startsWith("g:")) return "🗂";
    return "📦";
  }

  /* Dynamic canvas height: shrinks cleanly back up when cards move up or get hidden */
  function computeCanvasMinH(colsEl, st) {
    let maxBottom = 520;
    colsEl.querySelectorAll(":scope > [data-home-card]").forEach(c => {
      const id = c.dataset.homeCard;
      if (!id || c.hidden || c.getAttribute("data-mod-hidden") === "1") return;
      if (id === "telemetry" && st.telemetryDock !== "free") return;
      const cfg = st.cards[id];
      if (cfg && Number.isFinite(cfg.y) && Number.isFinite(cfg.h)) {
        maxBottom = Math.max(maxBottom, Math.round(cfg.y + cfg.h + 18));
      }
    });
    return maxBottom;
  }

  /* Snapshot current 2-col coordinates into free canvas with ZERO visual jump (zoom-compensated) */
  function ensureFreeCanvas(cols, st) {
    if (st.canvasMode && cols.dataset.freeCanvas === "1") return st;
    const zoomScale = getPageZoom(cols);
    const colsRect = cols.getBoundingClientRect();
    const colsW = Math.max(400, colsRect.width / zoomScale);
    const cards = [...cols.querySelectorAll("[data-home-card]")].filter(c => {
      const id = c.dataset.homeCard;
      return id && (id !== "telemetry" || st.telemetryDock === "free");
    });

    const measured = [];
    for (const c of cards) {
      if (c.hidden || c.getAttribute("data-mod-hidden") === "1") continue;
      const r = c.getBoundingClientRect();
      const id = c.dataset.homeCard;
      const x = Math.max(0, (r.left - colsRect.left) / zoomScale);
      const y = Math.max(0, (r.top - colsRect.top) / zoomScale);
      const w = Math.max(120, Math.ceil(r.width / zoomScale));
      const h = Math.max((id === "charge" || id === "peripherals") ? 54 : 44, Math.ceil(r.height / zoomScale) + ((id === "charge" || id === "peripherals") ? 4 : 1));
      c.dataset.naturalW = String(Math.round(w));
      c.dataset.naturalH = String(Math.round(h));
      measured.push({
        el: c, id,
        xPct: (x / colsW) * 100,
        y: Math.round(y),
        wPct: (w / colsW) * 100,
        h: Math.round(h),
        natW: Math.round(w),
        natH: Math.round(h)
      });
    }

    st.canvasMode = true;
    st.topZ = Math.max(st.topZ || 12, 12);
    for (const m of measured) {
      const prev = st.cards[m.id] || {};
      st.cards[m.id] = {
        xPct: Number(m.xPct.toFixed(3)),
        y: m.y,
        wPct: Number(m.wPct.toFixed(3)),
        h: m.h,
        natW: prev.natW || m.natW,
        natH: prev.natH || m.natH,
        zoom: prev.zoom || 1,
        mini: !!prev.mini,
        z: prev.z || (++st.topZ)
      };
    }
    st.canvasMinH = computeCanvasMinH(cols, st);
    saveHomeCanvas(st);
    applyFreeCanvasLayout(cols, st);
    return st;
  }

  /* Per-card style visual attributes (works in BOTH standard 2-col and free canvas!) */
  function applyCardVisualStyle(card, id, st) {
    const styleCfg = st?.cardStyles?.[id] || {};
    const look = ["bare", "solid"].includes(styleCfg.look) ? styleCfg.look : "glass";
    const density = ["compact", "mini"].includes(styleCfg.density) ? styleCfg.density : "normal";
    const hideHead = !!styleCfg.hideHead;

    card.dataset.mtCardLook = look;
    card.dataset.mtCardHideHead = hideHead ? "1" : "0";
    card.dataset.mtCardDensity = density;
    if (density === "mini") {
      card.dataset.cardMode = "mini";
      ensureHomeMiniFace(card, id, st);
    }
  }

  function applyElementEffectiveZoom(el, cardFitZoom) {
    const subSc = Number(el?.dataset?.mtSubScale);
    const baseSub = Number.isFinite(subSc) && subSc >= 0.58 && subSc <= 1.38 ? subSc : 1;
    const finalZ = cardFitZoom * baseSub;
    if (Math.abs(finalZ - 1) >= 0.015) el.style.zoom = finalZ.toFixed(3);
    else el.style.removeProperty("zoom");
  }

  /* Reflow-first + Overflow-only Auto-Fit Card Scaling (preserves per-sub-item subScales & never mis-collapses slim cards!) */
  function applyCardInnerZoom(card, id, cfg, st) {
    const innerEls = [...card.children].filter(el =>
      !el.classList.contains("mt-edge") &&
      !el.classList.contains("mt-card-edit-pills") &&
      !el.classList.contains("mt-edge-hide") &&
      !el.classList.contains("mt-in-mini") &&
      !el.classList.contains("mt-scale-pill")
    );
    const styleCfg = st?.cardStyles?.[id] || {};
    const curW = card.clientWidth || 0;
    const natH = Number(cfg?.natH || card.dataset.naturalH) || 120;
    const isDetachedOrSlim = id === "charge" || id === "peripherals" || id === "telemetry" || id.startsWith("w:");
    const miniThresholdH = isDetachedOrSlim ? Math.min(38, Math.round(natH * 0.6)) : Math.min(62, Math.max(44, Math.round(natH * 0.55)));
    const miniThresholdW = isDetachedOrSlim ? 104 : 156;
    const isMini = styleCfg.density === "mini" || !!cfg?.mini ||
      (cfg && Number(cfg.h) > 0 && Number(cfg.h) < miniThresholdH && Number(cfg.h) < natH - 12) ||
      (cfg && curW > 0 && curW < miniThresholdW);

    if (isMini) {
      card.dataset.cardMode = "mini";
      ensureHomeMiniFace(card, id, st);
      innerEls.forEach(el => applyElementEffectiveZoom(el, 1));
      return 1;
    }
    if (!cfg) {
      card.removeAttribute("data-card-mode");
      const baseZ = styleCfg.density === "compact" ? 0.88 : 1;
      innerEls.forEach(el => applyElementEffectiveZoom(el, baseZ));
      return baseZ;
    }

    innerEls.forEach(el => applyElementEffectiveZoom(el, 1));
    const availW = Math.max(72, card.clientWidth - 2);
    const availH = Math.max(32, card.clientHeight - 2);
    const scrollW = card.scrollWidth;
    const scrollH = card.scrollHeight;
    let fitZoom = styleCfg.density === "compact" ? 0.88 : 1;
    // Free-floating telemetry wraps smoothly via CSS grid; only fit vertically if wrapped rows exceed box height!
    if (id === "telemetry") {
      if (scrollH > availH + 4) {
        fitZoom = clamp((availH / scrollH) * 0.96, 0.54, 1);
      }
    } else if (scrollW > availW + 6 || scrollH > availH + 6) {
      const zw = scrollW > availW + 6 ? (availW / scrollW) : 1;
      const zh = scrollH > availH + 6 ? (availH / scrollH) : 1;
      fitZoom = clamp(Math.min(fitZoom, zw, zh) * 0.985, 0.58, 1);
    }

    if (fitZoom < 0.99) {
      card.dataset.cardMode = fitZoom < 0.85 ? "compact" : "full";
      innerEls.forEach(el => applyElementEffectiveZoom(el, fitZoom));
    } else {
      card.removeAttribute("data-card-mode");
      innerEls.forEach(el => applyElementEffectiveZoom(el, 1));
    }
    return fitZoom;
  }

  /* Find a clean visible open slot in free canvas when restoring a hidden card or creating a new group */
  function findVisibleSlotForCard(cols, st, wPct, h) {
    const zoomScale = getPageZoom(cols);
    const colsW = Math.max(400, cols.getBoundingClientRect().width / zoomScale);
    const cardW = (wPct / 100) * colsW;
    const peers = collectPeerBoxes(cols, st, "", colsW);
    const overlapsAny = (x, y) => peers.some(p =>
      x < p.x + p.w - 4 && x + cardW > p.x + 4 && y < p.y + p.h - 4 && y + h > p.y + 4
    );
    const startY = Math.max(0, Math.round((cols.closest("#mainView")?.scrollTop || 0) / 10) * 10);
    for (let y = startY; y <= startY + 900; y += 24) {
      for (const x of [0, Math.max(0, colsW - cardW), Math.max(0, (colsW - cardW) / 2)]) {
        if (!overlapsAny(x, y)) return { xPct: Number(((x / colsW) * 100).toFixed(3)), y };
      }
    }
    const bottom = computeCanvasMinH(cols, st);
    return { xPct: 0, y: Math.max(0, bottom - 4) };
  }

  function applyFreeCanvasLayout(cols, st) {
    const page = cols.closest(".ac-home");
    if (!st.canvasMode) {
      cols.removeAttribute("data-free-canvas");
      cols.style.removeProperty("min-height");
      page?.classList.remove("has-free-canvas");
      page?.querySelectorAll("[data-home-card]").forEach(card => {
        const id = card.dataset.homeCard;
        if (!id) return;
        ["left", "top", "width", "height", "min-height", "max-height", "z-index", "overflow"].forEach(p => card.style.removeProperty(p));
        applyCardVisualStyle(card, id, st);
        applyCardInnerZoom(card, id, null, st);
      });
      return;
    }

    let layoutChanged = false;
    cols.dataset.freeCanvas = "1";
    page?.classList.add("has-free-canvas");
    if (page && page.style.zoom) page.style.zoom = "";
    const cards = [...cols.querySelectorAll("[data-home-card]")].filter(c => {
      const id = c.dataset.homeCard;
      return id && (id !== "telemetry" || st.telemetryDock === "free");
    });
    for (const card of cards) {
      if (card.parentElement !== cols) cols.appendChild(card);
    }

    for (const card of cards) {
      const id = card.dataset.homeCard;
      if (card.hidden || card.getAttribute("data-mod-hidden") === "1") continue;
      let cfg = st.cards[id];
      if (!cfg) {
        const wPct = id.startsWith("w:") ? 28 : id.startsWith("g:") ? 34 : 49;
        const h = id.startsWith("w:") ? 68 : id.startsWith("g:") ? 140 : 176;
        const slot = findVisibleSlotForCard(cols, st, wPct, h);
        cfg = { xPct: slot.xPct, y: slot.y, wPct, h, natW: 0, natH: h, zoom: 1, mini: false, z: ++st.topZ };
        st.cards[id] = cfg;
        layoutChanged = true;
      }
      const minCardH = (id === "charge" || id === "peripherals" || id.startsWith("w:") || id === "telemetry") ? 38 : 52;
      const hClamped = clampInt(cfg.h, minCardH, 820);
      card.style.setProperty("left", `${clamp(cfg.xPct, 0, 96).toFixed(3)}%`, "important");
      card.style.setProperty("top", `${Math.max(0, Math.round(cfg.y))}px`, "important");
      card.style.setProperty("width", `${clamp(cfg.wPct, 10, 100).toFixed(3)}%`, "important");
      card.style.setProperty("height", `${hClamped}px`, "important");
      card.style.setProperty("min-height", `${hClamped}px`, "important");
      card.style.setProperty("max-height", `${hClamped}px`, "important");
      // Keep overflow visible during edit mode or when non-mini cards have popups/tooltips so bubbles & badges never clip!
      const isPopupBearingCard = id === "power" || id === "fan";
      const wantVisible = homeEditing || (isPopupBearingCard && !cfg.mini && st.cardStyles?.[id]?.density !== "mini");
      card.style.setProperty("overflow", wantVisible ? "visible" : "hidden", "important");
      card.style.setProperty("z-index", String(cfg.z || 10), "important");
      if (id === "charge") {
        card.dataset.chargeSlim = hClamped <= 78 ? "1" : "0";
      }
      applyCardVisualStyle(card, id, st);
      applyCardInnerZoom(card, id, cfg, st);
      if (id === "fan") {
        try { root.__maxtoolSyncFanPreview?.(); } catch {}
      }
      if (lastRestoredCardId === id) {
        card.classList.add("mt-just-restored");
        setTimeout(() => card.classList.remove("mt-just-restored"), 1100);
        lastRestoredCardId = "";
      }
    }
    const nextMinH = computeCanvasMinH(cols, st);
    st.canvasMinH = nextMinH;
    cols.style.setProperty("min-height", `${nextMinH}px`, "important");

    /* Auto-untangle pre-existing overlapping cards (e.g. buried 电池保护 behind 功耗与性能) */
    if (!isDragging() && hasAnyCanvasOverlap(cols, st)) {
      if (resolveCanvasOverlaps(cols, st, lastRestoredCardId || "")) layoutChanged = true;
    }
    if (layoutChanged) saveHomeCanvas(st);
  }

  function reflowFreeCanvasForViewport() {
    const page = document.querySelector("#mainView .ac-home");
    const cols = page?.querySelector(".ac-cols");
    if (!page || !cols) return;
    const st = readHomeCanvas();
    if (!st.canvasMode) return;
    cols.querySelectorAll(":scope > [data-home-card]").forEach(card => {
      const id = card.dataset.homeCard;
      if (!id || card.hidden || card.getAttribute("data-mod-hidden") === "1") return;
      if (id === "telemetry" && st.telemetryDock !== "free") return;
      const cfg = st.cards[id];
      if (!cfg) return;
      applyCardInnerZoom(card, id, cfg, st);
    });
    if (hasAnyCanvasOverlap(cols, st) && resolveCanvasOverlaps(cols, st, "")) {
      saveHomeCanvas(st);
    }
  }

  function showScalePill(card, text) {
    let pill = card.querySelector(":scope > .mt-scale-pill");
    if (!pill) {
      pill = document.createElement("div");
      pill.className = "mt-scale-pill";
      card.appendChild(pill);
    }
    pill.textContent = text;
  }
  function hideScalePill(card) { card.querySelector(":scope > .mt-scale-pill")?.remove(); }

  function clearSnapGuides(cols) {
    cols.querySelectorAll(":scope > .mt-snap-guide-x, :scope > .mt-snap-guide-y").forEach(el => el.remove());
  }
  function showSnapGuide(cols, axis, px, kind = "edge") {
    const g = document.createElement("div");
    g.className = (axis === "x" ? "mt-snap-guide-x" : "mt-snap-guide-y") + (kind === "center" ? " is-center" : kind === "gap" ? " is-gap" : "");
    if (axis === "x") g.style.left = Math.round(px) + "px";
    else g.style.top = Math.round(px) + "px";
    cols.appendChild(g);
  }

  function collectPeerBoxes(colsEl, st, excludeId, colsW) {
    const peers = [];
    for (const [oid, oc] of Object.entries(st.cards)) {
      if (oid === excludeId || !oc) continue;
      const el = colsEl.querySelector(`:scope > [data-home-card="${CSS.escape(oid)}"]`);
      if (!el || el.hidden || el.getAttribute("data-mod-hidden") === "1") continue;
      peers.push({
        id: oid,
        x: (oc.xPct / 100) * colsW,
        y: oc.y,
        w: (oc.wPct / 100) * colsW,
        h: oc.h
      });
    }
    return peers;
  }

  function hasPeerOverlap(nx, ny, w, h, peers) {
    return peers.some(p =>
      nx < p.x + p.w - 4 && nx + w > p.x + 4 && ny < p.y + p.h - 4 && ny + h > p.y + 4
    );
  }

  function boxesOverlap(a, b, pad = 6) {
    return a.x < b.x + b.w - pad && a.x + a.w > b.x + pad && a.y < b.y + b.h - pad && a.y + a.h > b.y + pad;
  }

  function collectAllVisibleCanvasBoxes(colsEl, st) {
    const zoomScale = getPageZoom(colsEl);
    const colsW = Math.max(400, colsEl.getBoundingClientRect().width / zoomScale);
    const items = [];
    colsEl.querySelectorAll(":scope > [data-home-card]").forEach(el => {
      const id = el.dataset.homeCard;
      if (!id || el.hidden || el.getAttribute("data-mod-hidden") === "1") return;
      if (id === "telemetry" && st.telemetryDock !== "free") return;
      const cfg = st.cards[id];
      if (!cfg) return;
      items.push({
        id,
        el,
        cfg,
        x: (cfg.xPct / 100) * colsW,
        y: Math.max(0, Math.round(cfg.y)),
        w: (cfg.wPct / 100) * colsW,
        h: Math.max(36, Math.round(cfg.h))
      });
    });
    return { colsW, items };
  }

  function hasAnyCanvasOverlap(colsEl, st) {
    const { items } = collectAllVisibleCanvasBoxes(colsEl, st);
    for (let i = 0; i < items.length; i++) {
      for (let j = i + 1; j < items.length; j++) {
        if (boxesOverlap(items[i], items[j], 6)) return true;
      }
    }
    return false;
  }

  /* Automatic Anti-Overlap Collision Resolution: keeps anchorId fixed, slides covered neighbors cleanly below */
  function resolveCanvasOverlaps(colsEl, st, anchorId = "") {
    const { items } = collectAllVisibleCanvasBoxes(colsEl, st);
    if (items.length < 2) return false;
    const GAP = 10;
    const placed = [];
    const anchor = anchorId ? items.find(it => it.id === anchorId) : null;
    if (anchor) placed.push(anchor);
    const rest = items
      .filter(it => !anchor || it.id !== anchor.id)
      .sort((a, b) => a.y - b.y || b.h - a.h || a.x - b.x);

    let moved = false;
    for (const item of rest) {
      let guard = 0;
      const origY = item.y;
      while (guard++ < 48) {
        const blocker = placed.find(p => boxesOverlap(item, p, 4));
        if (!blocker) break;
        item.y = Math.round(blocker.y + blocker.h + GAP);
      }
      if (item.y !== origY) {
        moved = true;
        item.cfg.y = Math.max(0, item.y);
        item.el.style.setProperty("top", `${item.cfg.y}px`, "important");
      }
      placed.push(item);
    }
    if (moved) {
      st.canvasMinH = computeCanvasMinH(colsEl, st);
      colsEl.style.setProperty("min-height", `${st.canvasMinH}px`, "important");
    }
    return moved;
  }

  /* 6-Axis Smart Alignment + Equal-Gap Magnetic Snap */
  function snapCardMove(nx, ny, cardW, cardH, colsW, peers) {
    const GAP = 10;
    const THRESH = 8;
    const xTargets = [
      { v: 0, kind: "edge", label: "贴左" },
      { v: colsW / 2, kind: "center", label: "画布居中" },
      { v: colsW, kind: "edge", label: "贴右" }
    ];
    const yTargets = [{ v: 0, kind: "edge", label: "贴顶" }];
    for (const p of peers) {
      xTargets.push(
        { v: p.x, kind: "edge", label: "左对齐" },
        { v: p.x + p.w / 2, kind: "center", label: "水平居中" },
        { v: p.x + p.w, kind: "edge", label: "右对齐" },
        { v: p.x - GAP, kind: "gap", label: "等距" },
        { v: p.x + p.w + GAP, kind: "gap", label: "等距" }
      );
      yTargets.push(
        { v: p.y, kind: "edge", label: "顶对齐" },
        { v: p.y + p.h / 2, kind: "center", label: "垂直居中" },
        { v: p.y + p.h, kind: "edge", label: "底对齐" },
        { v: p.y - GAP, kind: "gap", label: "等距" },
        { v: p.y + p.h + GAP, kind: "gap", label: "等距" }
      );
    }

    let bestX = null;
    for (const t of xTargets) {
      const checks = [
        { d: Math.abs(nx - t.v), next: t.v },
        { d: Math.abs((nx + cardW / 2) - t.v), next: t.v - cardW / 2 },
        { d: Math.abs((nx + cardW) - t.v), next: t.v - cardW }
      ];
      for (const c of checks) {
        if (c.d <= THRESH && c.next >= -1 && c.next + cardW <= colsW + 1) {
          if (!bestX || c.d < bestX.d) bestX = { ...t, d: c.d, next: clamp(c.next, 0, Math.max(0, colsW - cardW)) };
        }
      }
    }

    let bestY = null;
    for (const t of yTargets) {
      const checks = [
        { d: Math.abs(ny - t.v), next: t.v },
        { d: Math.abs((ny + cardH / 2) - t.v), next: t.v - cardH / 2 },
        { d: Math.abs((ny + cardH) - t.v), next: t.v - cardH }
      ];
      for (const c of checks) {
        if (c.d <= THRESH && c.next >= -1) {
          if (!bestY || c.d < bestY.d) bestY = { ...t, d: c.d, next: Math.max(0, c.next) };
        }
      }
    }

    const guides = [];
    const labels = [];
    if (bestX) { nx = bestX.next; guides.push({ axis: "x", px: bestX.v, kind: bestX.kind }); labels.push(bestX.label); }
    if (bestY) { ny = bestY.next; guides.push({ axis: "y", px: bestY.v, kind: bestY.kind }); labels.push(bestY.label); }
    return { nx, ny, guides, label: labels.join(" · ") };
  }

  /* One-Click Smart Tidy Align */
  function tidyAlignHomeCanvas(colsEl) {
    const cur = readHomeCanvas();
    if (!cur.canvasMode) return false;
    pushHomeUndo();
    const st = ensureFreeCanvas(colsEl, cur);
    const zoomScale = getPageZoom(colsEl);
    const colsW = Math.max(400, colsEl.getBoundingClientRect().width / zoomScale);
    const GAP = 10;
    const GRID = 8;
    const visible = [...colsEl.querySelectorAll(":scope > [data-home-card]")]
      .filter(c => {
        const id = c.dataset.homeCard;
        return id && (id !== "telemetry" || st.telemetryDock === "free") && !c.hidden && c.getAttribute("data-mod-hidden") !== "1";
      })
      .map(c => {
        const id = c.dataset.homeCard;
        const cfg = st.cards[id];
        if (!cfg) return null;
        return { id, cfg, x: (cfg.xPct / 100) * colsW, y: cfg.y, w: (cfg.wPct / 100) * colsW, h: cfg.h };
      })
      .filter(Boolean);
    if (!visible.length) return false;

    for (const item of visible) {
      item.x = Math.round(item.x / GRID) * GRID;
      item.y = Math.round(item.y / GRID) * GRID;
      item.w = Math.max(108, Math.round(item.w / GRID) * GRID);
      item.h = Math.max(38, Math.round(item.h / GRID) * GRID);
      if (item.x <= 12) item.x = 0;
      if (Math.abs(item.x + item.w - colsW) <= 16) item.w = colsW - item.x;
    }

    visible.sort((a, b) => a.y - b.y || a.x - b.x);
    for (let i = 0; i < visible.length; i++) {
      const a = visible[i];
      for (let j = 0; j < i; j++) {
        const b = visible[j];
        if (Math.abs(a.x - b.x) <= 18) a.x = b.x;
        if (Math.abs((a.x + a.w) - (b.x + b.w)) <= 18 && a.x === b.x) a.w = b.w;
        if (Math.abs(a.y - b.y) <= 18) a.y = b.y;
      }
    }

    for (let i = 0; i < visible.length; i++) {
      const a = visible[i];
      for (let j = 0; j < i; j++) {
        const b = visible[j];
        const xOverlap = a.x < b.x + b.w - 4 && a.x + a.w > b.x + 4;
        if (!xOverlap) continue;
        if (a.y < b.y + b.h + GAP && a.y + a.h > b.y) {
          a.y = b.y + b.h + GAP;
        }
      }
      a.x = clamp(a.x, 0, Math.max(0, colsW - a.w));
      a.cfg.xPct = Number(((a.x / colsW) * 100).toFixed(3));
      a.cfg.wPct = Number(((Math.min(a.w, colsW - a.x) / colsW) * 100).toFixed(3));
      a.cfg.y = Math.max(0, Math.round(a.y));
      a.cfg.h = Math.round(a.h);
    }

    st.canvasMinH = computeCanvasMinH(colsEl, st);
    saveHomeCanvas(st);
    applyFreeCanvasLayout(colsEl, st);
    return true;
  }

  function ensureHomeMiniFace(card, id, st) {
    const label = getCardLabelById(id, st);
    const ico = getCardIconById(id, st);
    const statFn = HOME_META[id]?.stat;
    let face = card.querySelector(":scope > .mt-in-mini");
    if (!face) {
      face = document.createElement("button");
      face.type = "button";
      face.className = "mt-in-mini";
      face.title = `${label}（点击展开）`;
      face.innerHTML = `<span class="mt-mini-ico">${ico}</span><span class="mt-mini-copy"><strong>${escHtml(label)}</strong><small class="mt-mini-stat"></small></span>`;
      face.addEventListener("click", (e) => {
        e.stopPropagation();
        if (homeEditing) return;
        const cur = readHomeCanvas();
        if (cur.cardStyles[id]?.density === "mini") {
          cur.cardStyles[id] = { ...cur.cardStyles[id], density: "normal" };
        }
        if (cur.cards[id]) {
          cur.cards[id].mini = false;
          const fallbackH = id === "charge" ? 56 : id.startsWith("w:") ? 64 : 180;
          cur.cards[id].h = Math.max(Number(cur.cards[id].natH || card.dataset.naturalH) || fallbackH, fallbackH);
          const cols = card.closest(".ac-cols");
          const zoomScale = cols ? getPageZoom(cols) : 1;
          const colsW = cols ? Math.max(400, cols.getBoundingClientRect().width / zoomScale) : 1000;
          const curW = ((Number(cur.cards[id].wPct) || 0) / 100) * colsW;
          const minExpandedW = id.startsWith("w:") ? 140 : 220;
          if (curW < minExpandedW) {
            const natW = Math.max(minExpandedW, Number(cur.cards[id].natW || card.dataset.naturalW) || (id.startsWith("w:") ? 240 : colsW * 0.49));
            cur.cards[id].wPct = Number(clamp((natW / colsW) * 100, 14, 100).toFixed(3));
            if (cur.cards[id].xPct + cur.cards[id].wPct > 100) {
              cur.cards[id].xPct = Math.max(0, Number((100 - cur.cards[id].wPct).toFixed(3)));
            }
          }
          cur.cards[id].zoom = 1;
        }
        saveHomeCanvas(cur);
        applyHome();
      });
      card.appendChild(face);
    }
    const lblEl = face.querySelector("strong");
    if (lblEl) lblEl.textContent = label;
    const s = face.querySelector(".mt-mini-stat");
    if (s) s.textContent = statFn ? statFn() : (id.startsWith("g:") ? `${(st?.groups?.find(g => g.id === id)?.items || []).length} 项` : "点击展开");
  }

  /* Double-click any resize edge to restore that single card's natural size cleanly */
  function resetSingleCardSize(card, id, colsEl) {
    const st = readHomeCanvas();
    const cfg = st.cards[id];
    if (!st.canvasMode || !cfg) return;
    pushHomeUndo();
    const zoomScale = getPageZoom(colsEl);
    const colsW = Math.max(400, colsEl.getBoundingClientRect().width / zoomScale);
    const natW = Number(cfg.natW || card.dataset.naturalW) || (id.startsWith("w:") ? 280 : colsW * 0.49);
    const natH = Number(cfg.natH || card.dataset.naturalH) || (id === "charge" ? 56 : id.startsWith("w:") ? 64 : 210);
    cfg.wPct = Number(clamp((natW / colsW) * 100, 12, 100).toFixed(3));
    if (cfg.xPct + cfg.wPct > 100) cfg.xPct = Math.max(0, Number((100 - cfg.wPct).toFixed(3)));
    cfg.h = clampInt(natH, 40, 760);
    cfg.mini = false;
    cfg.zoom = 1;
    if (st.cardStyles[id]?.density === "mini") st.cardStyles[id] = { ...st.cardStyles[id], density: "normal" };
    st.canvasMinH = computeCanvasMinH(colsEl, st);
    saveHomeCanvas(st);
    applyFreeCanvasLayout(colsEl, st);
    showScalePill(card, "已还原单卡大小");
    setTimeout(() => hideScalePill(card), 900);
  }

  /* ================= Per-Card Style Popover (⚙ / Right-Click) ================= */
  function closeCardStylePopover() {
    activeStyleCardId = "";
    document.getElementById("mtCardStylePopover")?.remove();
  }

  function openCardStylePopover(cardId, cardEl, clientX, clientY) {
    closeCardStylePopover();
    activeStyleCardId = cardId;
    const st = readHomeCanvas();
    const sc = st.cardStyles[cardId] || {};
    const look = ["bare", "solid"].includes(sc.look) ? sc.look : "glass";
    const density = ["compact", "mini"].includes(sc.density) ? sc.density : "normal";
    const hideHead = !!sc.hideHead;
    const isTelemetry = cardId === "telemetry";
    const isDetached = cardId.startsWith("w:");
    const isGroup = cardId.startsWith("g:");
    const groupObj = isGroup ? st.groups.find(g => g.id === cardId) : null;
    const cardName = getCardLabelById(cardId, st);

    const pop = document.createElement("div");
    pop.id = "mtCardStylePopover";
    pop.className = "mt-card-style-pop";
    pop.innerHTML =
      `<div class="mt-csp-head"><strong>${escHtml(cardName)}</strong><button type="button" class="mt-csp-x" data-csp-close>×</button></div>` +
      (isGroup ? (
        `<div class="mt-csp-row"><span class="mt-csp-k">组名</span>` +
          `<input type="text" class="mt-csp-inp" id="mtCspGroupName" value="${escHtml(groupObj?.title || "自定义组合")}" maxlength="18" />` +
          `<button type="button" class="pill-btn small" data-csp-rename>改名</button></div>`
      ) : "") +
      (isTelemetry ? (
        `<div class="mt-csp-row"><span class="mt-csp-k">位置</span>` +
          `<div class="mt-csp-seg">` +
            `<button type="button" class="pill-btn small ${st.telemetryDock === "top" ? "active" : ""}" data-csp-tdock="top">顶栏</button>` +
            `<button type="button" class="pill-btn small ${st.telemetryDock === "bottom" ? "active" : ""}" data-csp-tdock="bottom">底栏</button>` +
            `<button type="button" class="pill-btn small ${st.telemetryDock === "free" ? "active" : ""}" data-csp-tdock="free">自由浮动</button>` +
          `</div></div>`
      ) : (
        `<div class="mt-csp-row"><span class="mt-csp-k">形态</span>` +
          `<div class="mt-csp-seg">` +
            `<button type="button" class="pill-btn small ${density === "normal" ? "active" : ""}" data-csp-density="normal">标准</button>` +
            `<button type="button" class="pill-btn small ${density === "compact" ? "active" : ""}" data-csp-density="compact">紧凑</button>` +
            `<button type="button" class="pill-btn small ${density === "mini" ? "active" : ""}" data-csp-density="mini">精简图标</button>` +
          `</div></div>`
      )) +
      (!isTelemetry ? (
        `<div class="mt-csp-row"><span class="mt-csp-k">标题</span>` +
          `<div class="mt-csp-seg">` +
            `<button type="button" class="pill-btn small ${!hideHead ? "active" : ""}" data-csp-head="0">显示标题</button>` +
            `<button type="button" class="pill-btn small ${hideHead ? "active" : ""}" data-csp-head="1">隐藏标题</button>` +
          `</div></div>`
      ) : "") +
      `<div class="mt-csp-row"><span class="mt-csp-k">底纹</span>` +
        `<div class="mt-csp-seg">` +
          `<button type="button" class="pill-btn small ${look === "glass" ? "active" : ""}" data-csp-look="glass">默认玻璃</button>` +
          `<button type="button" class="pill-btn small ${look === "bare" ? "active" : ""}" data-csp-look="bare">轻透无框</button>` +
          `<button type="button" class="pill-btn small ${look === "solid" ? "active" : ""}" data-csp-look="solid">高对比</button>` +
        `</div></div>` +
      `<div class="mt-csp-foot">` +
        (isDetached ? `<button type="button" class="pill-btn small" data-csp-dockback>↩ 装回原卡</button>` : "") +
        (isGroup ? `<button type="button" class="pill-btn small" data-csp-ungroup>解散组合</button>` : "") +
        (st.canvasMode && st.cards[cardId] ? `<button type="button" class="pill-btn small" data-csp-reset-sz>还原单卡大小</button>` : "") +
      `</div>`;

    document.body.appendChild(pop);
    const pr = pop.getBoundingClientRect();
    const anchor = cardEl.getBoundingClientRect();
    const rawX = Number.isFinite(clientX) ? clientX : anchor.right - pr.width;
    const rawY = Number.isFinite(clientY) ? clientY : anchor.top + 26;
    pop.style.left = `${clampInt(rawX, 10, Math.max(10, window.innerWidth - pr.width - 10))}px`;
    pop.style.top = `${clampInt(rawY, 10, Math.max(10, window.innerHeight - pr.height - 10))}px`;

    pop.querySelector("[data-csp-close]")?.addEventListener("click", closeCardStylePopover);
    pop.querySelectorAll("[data-csp-density]").forEach(b => b.addEventListener("click", () => {
      pushHomeUndo();
      const cur = readHomeCanvas();
      const nextD = b.dataset.cspDensity;
      cur.cardStyles[cardId] = { ...(cur.cardStyles[cardId] || {}), density: nextD };
      if (cur.cards[cardId]) cur.cards[cardId].mini = nextD === "mini";
      saveHomeCanvas(cur);
      applyHome();
      openCardStylePopover(cardId, document.querySelector(`[data-home-card="${CSS.escape(cardId)}"]`) || cardEl, rawX, rawY);
    }));
    pop.querySelectorAll("[data-csp-head]").forEach(b => b.addEventListener("click", () => {
      pushHomeUndo();
      const cur = readHomeCanvas();
      cur.cardStyles[cardId] = { ...(cur.cardStyles[cardId] || {}), hideHead: b.dataset.cspHead === "1" };
      saveHomeCanvas(cur);
      applyHome();
      openCardStylePopover(cardId, document.querySelector(`[data-home-card="${CSS.escape(cardId)}"]`) || cardEl, rawX, rawY);
    }));
    pop.querySelectorAll("[data-csp-look]").forEach(b => b.addEventListener("click", () => {
      pushHomeUndo();
      const cur = readHomeCanvas();
      cur.cardStyles[cardId] = { ...(cur.cardStyles[cardId] || {}), look: b.dataset.cspLook };
      saveHomeCanvas(cur);
      applyHome();
      openCardStylePopover(cardId, document.querySelector(`[data-home-card="${CSS.escape(cardId)}"]`) || cardEl, rawX, rawY);
    }));
    pop.querySelectorAll("[data-csp-tdock]").forEach(b => b.addEventListener("click", () => {
      const nextDock = b.dataset.cspTdock;
      pushHomeUndo();
      const cols = document.querySelector("#mainView .ac-home .ac-cols");
      const cur = readHomeCanvas();
      cur.telemetryDock = nextDock;
      if (nextDock === "free" && cols) {
        const st2 = ensureFreeCanvas(cols, cur);
        const slot = findVisibleSlotForCard(cols, st2, 98, 72);
        st2.cards.telemetry = st2.cards.telemetry || { xPct: 0, y: slot.y, wPct: 100, h: 68, natW: 900, natH: 68, zoom: 1, mini: false, z: ++st2.topZ };
        saveHomeCanvas(st2);
      } else {
        delete cur.cards.telemetry;
        saveHomeCanvas(cur);
      }
      closeCardStylePopover();
      if (typeof root.__maxtoolTriggerRender === "function") root.__maxtoolTriggerRender();
      else applyHome();
    }));
    pop.querySelector("[data-csp-rename]")?.addEventListener("click", () => {
      const val = (pop.querySelector("#mtCspGroupName")?.value || "").trim();
      if (!val) return;
      pushHomeUndo();
      const cur = readHomeCanvas();
      const g = cur.groups.find(x => x.id === cardId);
      if (g) g.title = val.slice(0, 18);
      saveHomeCanvas(cur);
      closeCardStylePopover();
      applyHome();
    });
    pop.querySelector("[data-csp-dockback]")?.addEventListener("click", () => {
      dockBackWidget(cardId.slice(2));
      closeCardStylePopover();
    });
    pop.querySelector("[data-csp-ungroup]")?.addEventListener("click", () => {
      dissolveCustomGroup(cardId);
      closeCardStylePopover();
    });
    pop.querySelector("[data-csp-reset-sz]")?.addEventListener("click", () => {
      const cols = document.querySelector("#mainView .ac-home .ac-cols");
      if (cols) resetSingleCardSize(cardEl, cardId, cols);
      closeCardStylePopover();
    });
  }

  /* ================= Detach / Dock-Back / Custom Group Operations ================= */
  function dockBackWidget(widgetId) {
    pushHomeUndo();
    const cur = readHomeCanvas();
    const srcCard = cur.detached[widgetId]?.sourceCard || "";
    delete cur.detached[widgetId];
    delete cur.cards[`w:${widgetId}`];
    delete cur.cardStyles[`w:${widgetId}`];
    cur.groups.forEach(g => { g.items = (g.items || []).filter(x => x !== widgetId); });
    if (srcCard && cur.cards[srcCard]) {
      const natH = Number(cur.cards[srcCard].natH) || 0;
      if (natH > Number(cur.cards[srcCard].h || 0)) cur.cards[srcCard].h = natH;
    }
    saveHomeCanvas(cur);
    if (typeof root.__maxtoolTriggerRender === "function") root.__maxtoolTriggerRender();
    else applyHome();
  }

  function createCustomGroup(colsEl) {
    pushHomeUndo();
    const st = ensureFreeCanvas(colsEl, readHomeCanvas());
    const usedNums = new Set(st.groups.map(g => Number(String(g.id).replace(/^g:/, "")) || 0));
    let n = 1;
    while (usedNums.has(n)) n++;
    const gid = `g:${n}`;
    const zoomScale = getPageZoom(colsEl);
    const mv = colsEl.closest("#mainView");
    const visY = Math.max(12, Math.round(((mv?.scrollTop || 0) + 46) / zoomScale));
    const offset = ((n - 1) % 3) * 24;
    st.groups.push({ id: gid, title: `自定义组合 ${n}`, items: [] });
    st.cards[gid] = {
      xPct: Number(clamp(54 - offset * 0.25, 10, 64).toFixed(3)),
      y: visY + offset,
      wPct: 34,
      h: 116,
      natW: 380,
      natH: 116,
      zoom: 1,
      mini: false,
      z: ++st.topZ
    };
    lastRestoredCardId = gid;
    st.canvasMinH = computeCanvasMinH(colsEl, st);
    saveHomeCanvas(st);
    applyHome();
    updateHomeUndoButton();
  }

  function dissolveCustomGroup(groupId) {
    pushHomeUndo();
    const st = readHomeCanvas();
    const g = st.groups.find(x => x.id === groupId);
    if (g && Array.isArray(g.items)) {
      for (const wid of g.items) {
        if (st.detached[wid]?.host === groupId) delete st.detached[wid];
      }
    }
    st.groups = st.groups.filter(x => x.id !== groupId);
    delete st.cards[groupId];
    delete st.cardStyles[groupId];
    saveHomeCanvas(st);
    if (typeof root.__maxtoolTriggerRender === "function") root.__maxtoolTriggerRender();
    else applyHome();
  }

  function detachWidgetToCanvas(colsEl, spec, dropClientX, dropClientY, origRect) {
    pushHomeUndo();
    const st = ensureFreeCanvas(colsEl, readHomeCanvas());
    const zoomScale = getPageZoom(colsEl);
    const colsRect = colsEl.getBoundingClientRect();
    const colsW = Math.max(400, colsRect.width / zoomScale);
    const estW = clamp(Math.round((origRect?.width || spec.defaultW || 240) / zoomScale) + 28, 128, Math.min(540, colsW));
    const estH = clampInt(Math.round((origRect?.height || 40) / zoomScale) + 34, 48, 220);
    const rawX = ((dropClientX - colsRect.left) / zoomScale) - estW / 2;
    const rawY = ((dropClientY - colsRect.top) / zoomScale) - estH / 2;
    const peers = collectPeerBoxes(colsEl, st, `w:${spec.id}`, colsW);
    const snapped = snapCardMove(clamp(rawX, 0, Math.max(0, colsW - estW)), Math.max(0, rawY), estW, estH, colsW, peers);

    // Remove from any previous custom group
    st.groups.forEach(g => { g.items = (g.items || []).filter(x => x !== spec.id); });
    st.detached[spec.id] = {
      kind: spec.kind,
      label: spec.label,
      sourceCard: spec.sourceCard,
      host: "canvas"
    };
    const cid = `w:${spec.id}`;
    st.cards[cid] = {
      xPct: Number(((snapped.nx / colsW) * 100).toFixed(3)),
      y: Math.round(snapped.ny),
      wPct: Number(((estW / colsW) * 100).toFixed(3)),
      h: estH,
      natW: Math.round(estW),
      natH: estH,
      zoom: 1,
      mini: false,
      z: ++st.topZ
    };
    // Default detached mini widgets to compact titleless or clean slim header? Keep crisp slim header by default (user can hide in ⚙)
    lastRestoredCardId = cid;
    saveHomeCanvas(st);
    if (typeof root.__maxtoolTriggerRender === "function") root.__maxtoolTriggerRender();
    else applyHome();
  }

  function attachWidgetToGroup(groupId, spec) {
    pushHomeUndo();
    const st = readHomeCanvas();
    st.groups.forEach(g => { g.items = (g.items || []).filter(x => x !== spec.id); });
    const target = st.groups.find(g => g.id === groupId);
    if (!target) return;
    target.items.push(spec.id);
    st.detached[spec.id] = {
      kind: spec.kind,
      label: spec.label,
      sourceCard: spec.sourceCard,
      host: groupId
    };
    delete st.cards[`w:${spec.id}`];
    saveHomeCanvas(st);
    if (typeof root.__maxtoolTriggerRender === "function") root.__maxtoolTriggerRender();
    else applyHome();
  }

  /* ================= Attach Home Card Handles, Outer-Corner Pills [↩][⚙][×] & Move ================= */
  function attachHomeInteractions(card, id, colsEl) {
    const st = readHomeCanvas();
    const isTelemetryDocked = id === "telemetry" && st.telemetryDock !== "free";

    if (!isTelemetryDocked && !card.querySelector(":scope > .mt-edge")) {
      for (const d of ["n", "s", "w", "e", "nw", "ne", "sw", "se"]) {
        const h = document.createElement("div");
        h.className = `mt-edge mt-edge-${d}`;
        h.dataset.edge = d;
        h.title = "拖动缩放卡片 · 双击还原单卡默认大小";
        h.addEventListener("pointerdown", (ev) => startEdgeResize(ev, card, id, d, colsEl));
        h.addEventListener("dblclick", (ev) => {
          ev.preventDefault();
          ev.stopPropagation();
          resetSingleCardSize(card, id, colsEl);
        });
        card.appendChild(h);
      }
    }

    card.querySelector(":scope > .mt-card-edit-pills")?.remove();
    card.querySelector(":scope > .mt-edge-hide")?.remove();
    const pills = document.createElement("div");
    pills.className = "mt-card-edit-pills";

    if (id.startsWith("w:")) {
      const dockBtn = document.createElement("button");
      dockBtn.type = "button";
      dockBtn.className = "mt-edge-dockback";
      dockBtn.textContent = "↩";
      dockBtn.title = "一键装回原卡片";
      dockBtn.addEventListener("click", (ev) => {
        ev.stopPropagation();
        dockBackWidget(id.slice(2));
      });
      pills.appendChild(dockBtn);
    }

    const styleBtn = document.createElement("button");
    styleBtn.type = "button";
    styleBtn.className = "mt-edge-style";
    styleBtn.textContent = "⚙";
    styleBtn.title = "单卡样式（隐藏标题 / 无框透明 / 精简形态）";
    styleBtn.addEventListener("click", (ev) => {
      ev.stopPropagation();
      openCardStylePopover(id, card);
    });
    pills.appendChild(styleBtn);

    const hideBtn = document.createElement("button");
    hideBtn.type = "button";
    hideBtn.className = "mt-edge-hide";
    hideBtn.textContent = "×";
    hideBtn.title = id.startsWith("w:")
      ? "隐藏此独立小功能（可在顶部 + 添加 恢复）"
      : id.startsWith("g:")
        ? "解散此组合卡（里面的小功能会自动装回原卡片）"
        : "隐藏此卡片（顶部 + 添加 或 编辑首页 可恢复）";
    hideBtn.addEventListener("click", (ev) => {
      ev.stopPropagation();
      if (id.startsWith("g:")) {
        dissolveCustomGroup(id);
        return;
      }
      if (id.startsWith("w:")) {
        const wid = id.slice(2);
        pushHomeUndo();
        const cur = readHomeCanvas();
        delete cur.detached[wid];
        delete cur.cards[id];
        delete cur.cardStyles[id];
        saveHomeCanvas(cur);
        if (wid.startsWith("meter.")) {
          const mid = wid.slice(6);
          const curPrefs = readHomePrefs();
          const curHidden = Array.isArray(curPrefs.stripHidden) ? [...curPrefs.stripHidden] : [];
          if (!curHidden.includes(mid)) {
            const nextHidden = [...curHidden, mid];
            commitHomePrefs({ ...curPrefs, stripHidden: nextHidden }, true);
          }
        } else {
          saveHiddenSubs([...readHiddenSubs(), wid]);
        }
        if (typeof root.__maxtoolTriggerRender === "function") root.__maxtoolTriggerRender();
        else applyHome();
        return;
      }
      pushHomeUndo();
      const prefs = readHomePrefs();
      const hidden = Array.isArray(prefs.hidden) ? [...prefs.hidden] : [];
      if (!hidden.includes(id)) hidden.push(id);
      commitHomePrefs({ ...prefs, hidden }, true);
      if (typeof root.__maxtoolTriggerRender === "function") root.__maxtoolTriggerRender();
      else applyHome();
    });
    pills.appendChild(hideBtn);
    card.appendChild(pills);

    if (!isTelemetryDocked && !card.dataset.mtCardMoveWired) {
      card.dataset.mtCardMoveWired = "1";
      card.addEventListener("pointerdown", (ev) => {
        if (!homeEditing || (ev.button !== 0 && ev.pointerType === "mouse")) return;
        if (ev.target.closest(".mt-edge, .mt-card-edit-pills, .mt-edge-hide, .mt-edge-style, .mt-edge-dockback, .mt-sub-hide, .mt-sub-dockback, .mt-sub-resize, .mt-tile-hide, .mt-sub-grip")) return;
        const inHead = !!ev.target.closest(".ac-card-head, .hh-card-head, .mt-widget-head");
        if (inHead) {
          // If dragging an explicit detachable sub-item that lives inside a header (like av.refresh or fan.presets), let sub-item drag handle it!
          if (!ev.target.closest("[data-sub-reorder-id]")) {
            startHomeCardMove(ev, card, id, colsEl);
            return;
          }
        }
        // Detached standalone widget cards: dragging anywhere moves the whole widget card cleanly!
        if (id.startsWith("w:")) {
          startHomeCardMove(ev, card, id, colsEl);
          return;
        }
        // Custom group cards: dragging empty body/header moves group; dragging inner item moves that item
        if (id.startsWith("g:")) {
          if (!ev.target.closest(".mt-group-item-wrap")) {
            startHomeCardMove(ev, card, id, colsEl);
          }
          return;
        }
        if (id === "telemetry") {
          if (!ev.target.closest(".ac-strip-cell")) startHomeCardMove(ev, card, id, colsEl);
          return;
        }
        const isSimpleCard = (id === "charge" || id === "peripherals");
        if (isSimpleCard || !ev.target.closest("[data-sub-reorder-id], .mt-qam-tile-editable")) {
          startHomeCardMove(ev, card, id, colsEl);
        }
      });
    }
  }

  /* Flush Edge-to-Edge Free-Canvas Card Move with 6-Axis Magnetic Snap + Detached Widget Drag-Back / Group-Drop + Auto Anti-Overlap */
  function startHomeCardMove(ev, card, id, colsEl) {
    ev.preventDefault();
    ev.stopPropagation();
    const startX = ev.clientX, startY = ev.clientY;
    let promoted = false;
    let st = null, cfg = null, zoomScale = 1, colsW = 800, origXPx = 0, origY = 0, cardW = 300, cardH = 180, peers = [];
    let dropTarget = null;
    const isDetachedCard = id.startsWith("w:");
    const detachedWid = isDetachedCard ? id.slice(2) : "";

    const clearDropHighlights = () => {
      document.querySelectorAll("#mainView .ac-home .is-drop-group-target, #mainView .ac-home .is-drop-dockback-target")
        .forEach(el => el.classList.remove("is-drop-group-target", "is-drop-dockback-target"));
    };

    const resolveDetachedDropTarget = (clientX, clientY) => {
      if (!isDetachedCard || !st) return null;
      const dMeta = st.detached?.[detachedWid];
      const sourceCard = dMeta?.sourceCard || (detachedWid.startsWith("meter.") ? "telemetry" : detachedWid.split(".")[0] || "");
      const spec = {
        id: detachedWid,
        kind: dMeta?.kind || (detachedWid.startsWith("meter.") ? "meter" : "sub"),
        label: dMeta?.label || getCardLabelById(id, st),
        sourceCard
      };
      const homeScope = colsEl.closest(".ac-home") || document;

      // 1. Check Custom Group drop target (highest z-index wins)
      const hitGroup = [...homeScope.querySelectorAll(".mt-custom-group-card")]
        .filter(el => el !== card && !el.hidden && el.getAttribute("data-mod-hidden") !== "1")
        .sort((a, b) => (Number(getComputedStyle(b).zIndex) || 0) - (Number(getComputedStyle(a).zIndex) || 0))
        .find(el => {
          const r = el.getBoundingClientRect();
          return clientX >= r.left - 4 && clientX <= r.right + 4 && clientY >= r.top - 4 && clientY <= r.bottom + 4;
        });
      if (hitGroup && hitGroup.dataset.homeCard) {
        const gTitle = hitGroup.querySelector(".ac-card-head span")?.textContent?.trim() || "自定义组合";
        return { mode: "group", groupId: hitGroup.dataset.homeCard, spec, el: hitGroup, label: `松手放入「${gTitle}」` };
      }

      // 2. Check original parent card dock-back target (including top/bottom docked telemetry strip!)
      if (sourceCard) {
        const srcEl = homeScope.querySelector(`[data-home-card="${CSS.escape(sourceCard)}"]`);
        if (srcEl && srcEl !== card && !srcEl.hidden && srcEl.getAttribute("data-mod-hidden") !== "1") {
          const r = srcEl.getBoundingClientRect();
          const pad = sourceCard === "telemetry" ? 12 : 4;
          if (clientX >= r.left - pad && clientX <= r.right + pad && clientY >= r.top - pad && clientY <= r.bottom + pad) {
            const pLabel = HOME_META[sourceCard]?.label || sourceCard;
            return { mode: "dockback", wid: detachedWid, el: srcEl, label: `松手装回「${pLabel}」` };
          }
        }
      }
      return null;
    };

    const promote = () => {
      promoted = true;
      pushHomeUndo();
      st = ensureFreeCanvas(colsEl, readHomeCanvas());
      cfg = st.cards[id];
      if (!cfg) return false;
      zoomScale = getPageZoom(colsEl);
      colsW = Math.max(400, colsEl.getBoundingClientRect().width / zoomScale);
      origXPx = (cfg.xPct / 100) * colsW;
      origY = cfg.y;
      cardW = (cfg.wPct / 100) * colsW;
      cardH = cfg.h;
      peers = collectPeerBoxes(colsEl, st, id, colsW);
      cfg.z = nextCardZ(st);
      card.style.setProperty("z-index", String(cfg.z), "important");
      card.classList.add("is-free-moving");
      beginDrag();
      return true;
    };

    const onMove = (e) => {
      if (!card.isConnected || !colsEl.isConnected) { onUp(); return; }
      if (!promoted) {
        if (Math.hypot(e.clientX - startX, e.clientY - startY) < 4) return;
        if (!promote()) return;
      }
      clearSnapGuides(colsEl);
      clearDropHighlights();
      let nx = clamp(origXPx + (e.clientX - startX) / zoomScale, 0, Math.max(0, colsW - Math.min(cardW, colsW)));
      let ny = Math.max(0, origY + (e.clientY - startY) / zoomScale);

      const snapped = snapCardMove(nx, ny, cardW, cardH, colsW, peers);
      nx = snapped.nx;
      ny = snapped.ny;
      for (const g of snapped.guides) showSnapGuide(colsEl, g.axis, g.px, g.kind);

      dropTarget = isDetachedCard ? resolveDetachedDropTarget(e.clientX, e.clientY) : null;
      if (dropTarget?.mode === "group") {
        dropTarget.el.classList.add("is-drop-group-target");
        card.classList.remove("is-overlap-warn");
      } else if (dropTarget?.mode === "dockback") {
        dropTarget.el.classList.add("is-drop-dockback-target");
        card.classList.remove("is-overlap-warn");
      } else {
        const colliding = hasPeerOverlap(nx, ny, cardW, cardH, peers);
        card.classList.toggle("is-overlap-warn", colliding);
      }

      cfg.xPct = Number(((nx / colsW) * 100).toFixed(3));
      cfg.y = Math.round(ny);

      card.style.setProperty("left", `${cfg.xPct}%`, "important");
      card.style.setProperty("top", `${cfg.y}px`, "important");
      const nextMinH = computeCanvasMinH(colsEl, st);
      st.canvasMinH = nextMinH;
      colsEl.style.setProperty("min-height", `${nextMinH}px`, "important");
      if (dropTarget) {
        showScalePill(card, dropTarget.label);
      } else {
        const colliding = card.classList.contains("is-overlap-warn");
        showScalePill(card, colliding ? "有重叠 · 松手自动避让" : (snapped.label || `${Math.round(nx)}, ${cfg.y}`));
      }
    };

    const onUp = () => {
      window.removeEventListener("pointermove", onMove);
      window.removeEventListener("pointerup", onUp);
      window.removeEventListener("pointercancel", onUp);
      clearDropHighlights();
      if (!promoted) return;
      endDrag();
      if (!card.isConnected || !colsEl.isConnected) return;
      clearSnapGuides(colsEl);
      card.classList.remove("is-free-moving", "is-overlap-warn");
      hideScalePill(card);
      if (dropTarget?.mode === "dockback") {
        const widToDock = dropTarget.wid;
        dropTarget = null;
        dockBackWidget(widToDock);
        updateHomeUndoButton();
        return;
      }
      if (dropTarget?.mode === "group") {
        const { groupId, spec } = dropTarget;
        dropTarget = null;
        attachWidgetToGroup(groupId, spec);
        updateHomeUndoButton();
        return;
      }
      resolveCanvasOverlaps(colsEl, st, id);
      st.canvasMinH = computeCanvasMinH(colsEl, st);
      colsEl.style.setProperty("min-height", `${st.canvasMinH}px`, "important");
      saveHomeCanvas(st);
      updateHomeUndoButton();
    };
    window.addEventListener("pointermove", onMove);
    window.addEventListener("pointerup", onUp);
    window.addEventListener("pointercancel", onUp);
  }

  /* Single-Card 8-Edge Free Resize (Reflow-First + Overflow-Only Scaling + Snap) */
  function startEdgeResize(ev, card, id, dir, colsEl) {
    if (!homeEditing || (ev.button !== 0 && ev.pointerType === "mouse")) return;
    ev.preventDefault();
    ev.stopPropagation();
    const startX = ev.clientX, startY = ev.clientY;
    let promoted = false;
    let st = null, cfg = null, zoomScale = 1, colsW = 800, origXPx = 0, origWPx = 300, origY = 0, origH = 180, peers = [];

    const hasE = dir.includes("e"), hasW = dir.includes("w");
    const hasS = dir.includes("s"), hasN = dir.includes("n");
    const minW = id.startsWith("w:") ? 104 : 140;
    const minH = (id === "charge" || id === "peripherals" || id.startsWith("w:") || id === "telemetry") ? 38 : 48;

    const promote = () => {
      promoted = true;
      pushHomeUndo();
      st = ensureFreeCanvas(colsEl, readHomeCanvas());
      cfg = st.cards[id];
      if (!cfg) return false;
      zoomScale = getPageZoom(colsEl);
      colsW = Math.max(400, colsEl.getBoundingClientRect().width / zoomScale);
      origXPx = (cfg.xPct / 100) * colsW;
      origWPx = (cfg.wPct / 100) * colsW;
      origY = cfg.y;
      origH = cfg.h;
      peers = collectPeerBoxes(colsEl, st, id, colsW);
      cfg.z = nextCardZ(st);
      card.style.setProperty("z-index", String(cfg.z), "important");
      card.classList.add("is-edge-resizing");
      beginDrag();
      return true;
    };

    const onMove = (e) => {
      if (!card.isConnected || !colsEl.isConnected) { onUp(); return; }
      if (!promoted) {
        if (Math.hypot(e.clientX - startX, e.clientY - startY) < 3) return;
        if (!promote()) return;
      }
      clearSnapGuides(colsEl);
      const dx = (e.clientX - startX) / zoomScale;
      const dy = (e.clientY - startY) / zoomScale;
      let nx = origXPx, nw = origWPx, ny = origY, nh = origH;
      const snapXList = [0, colsW / 2, colsW];
      const snapYList = [0];
      for (const p of peers) {
        snapXList.push(p.x, p.x + p.w, p.x - 10, p.x + p.w + 10);
        snapYList.push(p.y, p.y + p.h, p.y - 10, p.y + p.h + 10);
      }

      if (hasE) {
        let right = clamp(origXPx + origWPx + dx, origXPx + minW, colsW);
        for (const sx of snapXList) {
          if (Math.abs(right - sx) <= 7) { right = sx; showSnapGuide(colsEl, "x", sx, "edge"); break; }
        }
        nw = clamp(right - origXPx, minW, colsW - origXPx);
      } else if (hasW) {
        const right = origXPx + origWPx;
        let left = clamp(origXPx + dx, 0, right - minW);
        for (const sx of snapXList) {
          if (Math.abs(left - sx) <= 7) { left = sx; showSnapGuide(colsEl, "x", sx, "edge"); break; }
        }
        nx = clamp(left, 0, right - minW);
        nw = right - nx;
      }
      if (hasS) {
        let bottom = clampInt(origY + origH + dy, origY + minH, origY + 820);
        for (const sy of snapYList) {
          if (Math.abs(bottom - sy) <= 7) { bottom = Math.round(sy); showSnapGuide(colsEl, "y", sy, "edge"); break; }
        }
        nh = clampInt(bottom - origY, minH, 820);
      } else if (hasN) {
        const bottom = origY + origH;
        let top = clampInt(origY + dy, 0, bottom - minH);
        for (const sy of snapYList) {
          if (Math.abs(top - sy) <= 7) { top = Math.round(sy); showSnapGuide(colsEl, "y", sy, "edge"); break; }
        }
        ny = clampInt(top, 0, bottom - minH);
        nh = bottom - ny;
      }

      const natH = Number(cfg.natH || card.dataset.naturalH) || 120;
      const miniH = (id === "charge" || id === "peripherals" || id.startsWith("w:") || id === "telemetry") ? Math.min(36, Math.round(natH * 0.58)) : Math.min(60, Math.max(42, Math.round(natH * 0.55)));
      const mini = (nh < miniH && nh < natH - 12) || nw < (id.startsWith("w:") ? 104 : 156);
      cfg.xPct = Number(((nx / colsW) * 100).toFixed(3));
      cfg.wPct = Number(((nw / colsW) * 100).toFixed(3));
      cfg.y = Math.max(0, Math.round(ny));
      cfg.h = nh;
      cfg.mini = mini;
      if (!mini && st.cardStyles[id]?.density === "mini") {
        st.cardStyles[id] = { ...st.cardStyles[id], density: "normal" };
      }

      card.style.setProperty("left", `${cfg.xPct}%`, "important");
      card.style.setProperty("top", `${cfg.y}px`, "important");
      card.style.setProperty("width", `${cfg.wPct}%`, "important");
      card.style.setProperty("height", `${cfg.h}px`, "important");
      card.style.setProperty("min-height", `${cfg.h}px`, "important");
      card.style.setProperty("max-height", `${cfg.h}px`, "important");

      const actualZoom = applyCardInnerZoom(card, id, cfg, st);
      if (id === "charge") card.dataset.chargeSlim = nh <= 78 ? "1" : "0";
      if (id === "fan") { try { root.__maxtoolSyncFanPreview?.(); } catch {} }
      cfg.zoom = mini ? 1 : Number(actualZoom.toFixed(3));

      const nextMinH = computeCanvasMinH(colsEl, st);
      st.canvasMinH = nextMinH;
      colsEl.style.setProperty("min-height", `${nextMinH}px`, "important");
      showScalePill(card, mini ? "精简图标（双击边缘还原）" : (actualZoom < 0.99 ? `自适应 ${Math.round(actualZoom * 100)}%` : `${Math.round(nw)} × ${nh}`));
    };

    const onUp = () => {
      window.removeEventListener("pointermove", onMove);
      window.removeEventListener("pointerup", onUp);
      window.removeEventListener("pointercancel", onUp);
      if (!promoted) return;
      endDrag();
      if (!card.isConnected || !colsEl.isConnected) return;
      clearSnapGuides(colsEl);
      card.classList.remove("is-edge-resizing");
      hideScalePill(card);
      resolveCanvasOverlaps(colsEl, st, id);
      st.canvasMinH = computeCanvasMinH(colsEl, st);
      colsEl.style.setProperty("min-height", `${st.canvasMinH}px`, "important");
      saveHomeCanvas(st);
      updateHomeUndoButton();
    };
    window.addEventListener("pointermove", onMove);
    window.addEventListener("pointerup", onUp);
    window.addEventListener("pointercancel", onUp);
  }

  /* ================= Live Floating Ghost Drag for Sub-Items, Tiles & Telemetry Cells ================= */
  function startSiblingDrag(ev, itemEl, getSiblings, onCommit, isHorizontalSwap = false, detachOpts = null) {
    ev.preventDefault();
    ev.stopPropagation();
    let targetEl = null;
    let dropAfter = false;
    let dropMode = "none"; // "sibling" | "group" | "dockback" | "detach"
    let dropGroupId = "";
    let started = false;
    let ghost = null;
    let ghostTag = null;
    let detachPreview = null;
    const sx = ev.clientX, sy = ev.clientY;
    const origRect = itemEl.getBoundingClientRect();
    const grabX = clamp(sx - origRect.left, 10, Math.max(10, origRect.width - 10));
    const grabY = clamp(sy - origRect.top, 8, Math.max(8, origRect.height - 8));
    const colsEl = detachOpts?.colsEl || document.querySelector("#mainView .ac-home .ac-cols");

    const clearMarkers = () => {
      getSiblings().forEach(el => el.classList.remove("mt-drop-before", "mt-drop-after", "mt-drop-swap", "is-drop-row-slot"));
      document.querySelectorAll(".is-drop-group-target, .is-drop-dockback-target, .is-drop-row-slot").forEach(el =>
        el.classList.remove("is-drop-group-target", "is-drop-dockback-target", "is-drop-row-slot")
      );
      if (detachPreview) detachPreview.style.display = "none";
    };

    const createGhost = () => {
      ghost = document.createElement("div");
      ghost.className = "mt-drag-ghost";
      const clone = itemEl.cloneNode(true);
      clone.querySelectorAll(".mt-sub-hide, .mt-tile-hide, .mt-sub-dockback, .mt-sub-grip, .mt-sub-resize").forEach(x => x.remove());
      clone.style.margin = "0";
      clone.style.pointerEvents = "none";
      ghost.style.width = `${clamp(Math.round(origRect.width), 86, 480)}px`;
      ghost.appendChild(clone);
      ghostTag = document.createElement("div");
      ghostTag.className = "mt-drag-ghost-tag";
      ghostTag.textContent = detachOpts ? "拖出卡片可拆成独立小卡" : "拖动换位";
      ghost.appendChild(ghostTag);
      document.body.appendChild(ghost);

      if (detachOpts && colsEl) {
        detachPreview = document.createElement("div");
        detachPreview.className = "mt-detach-drop-preview";
        detachPreview.style.display = "none";
        colsEl.appendChild(detachPreview);
      }
    };

    const onMove = (e) => {
      if (!itemEl.isConnected) { onUp(e, true); return; }
      if (!started) {
        if (Math.hypot(e.clientX - sx, e.clientY - sy) < 5) return;
        started = true;
        beginDrag();
        itemEl.classList.add("mt-sub-dragging");
        createGhost();
      }
      if (ghost) {
        ghost.style.transform = `translate3d(${Math.round(e.clientX - grabX)}px, ${Math.round(e.clientY - grabY)}px, 0)`;
      }
      clearMarkers();
      targetEl = null;
      dropMode = "none";
      dropGroupId = "";

      const hitStack = document.elementsFromPoint(e.clientX, e.clientY);

      // 1. Check Custom Group drop target first (by hitStack OR bounding box so elevated groups always catch drops!)
      if (detachOpts) {
        const hitGroup = hitStack.find(el => el.classList?.contains("mt-custom-group-card")) ||
          [...document.querySelectorAll("#mainView .ac-home .mt-custom-group-card")]
            .filter(el => !el.hidden && el.dataset.homeCard !== detachOpts.currentHost)
            .sort((a, b) => (Number(getComputedStyle(b).zIndex) || 0) - (Number(getComputedStyle(a).zIndex) || 0))
            .find(el => {
              const gr = el.getBoundingClientRect();
              return e.clientX >= gr.left && e.clientX <= gr.right && e.clientY >= gr.top && e.clientY <= gr.bottom;
            });
        if (hitGroup && hitGroup.dataset.homeCard && hitGroup.dataset.homeCard !== detachOpts.currentHost) {
          dropMode = "group";
          dropGroupId = hitGroup.dataset.homeCard;
          hitGroup.classList.add("is-drop-group-target");
          const gTitle = hitGroup.querySelector(".ac-card-head span")?.textContent?.trim() || "自定义组合";
          if (ghostTag) ghostTag.textContent = `松手放入「${gTitle}」`;
          return;
        }
      }

      // 2. If currently inside a custom group and hovered back over its original parent card -> dock back!
      if (detachOpts && detachOpts.currentHost && detachOpts.currentHost.startsWith("g:") && detachOpts.sourceCard) {
        const srcCardEl = document.querySelector(`#mainView .ac-home [data-home-card="${CSS.escape(detachOpts.sourceCard)}"]`);
        if (srcCardEl && !srcCardEl.hidden && hitStack.includes(srcCardEl)) {
          dropMode = "dockback";
          srcCardEl.classList.add("is-drop-dockback-target");
          if (ghostTag) ghostTag.textContent = `松手装回「${HOME_META[detachOpts.sourceCard]?.label || detachOpts.sourceCard}」`;
          return;
        }
      }

      // 3. Check sibling reorder/swap/cross-row pack inside current container
      const sibs = getSiblings().filter(el => el !== itemEl && !el.hidden && el.style.display !== "none" && el.getAttribute("data-empty-row-hidden") !== "1");
      const hit = hitStack.find(el => sibs.includes(el));
      if (hit) {
        targetEl = hit;
        dropMode = "sibling";
        const r = targetEl.getBoundingClientRect();
        if (detachOpts?.crossRowPack && targetEl.dataset?.compactSub === "1") {
          dropAfter = e.clientX > r.left + r.width / 2;
          targetEl.classList.add("mt-drop-swap");
          const sameRow = targetEl.closest("[data-sub-row-key]") === itemEl.closest("[data-sub-row-key]");
          if (ghostTag) ghostTag.textContent = sameRow ? "松手左右互换" : "松手并排插到此处";
        } else if (detachOpts?.crossRowPack && targetEl.dataset?.mtSplitRow === "1") {
          dropAfter = e.clientX > r.left + r.width / 2;
          targetEl.classList.add("is-drop-row-slot");
          if (ghostTag) ghostTag.textContent = "松手并排塞入这一行";
        } else if (isHorizontalSwap) {
          targetEl.classList.add("mt-drop-swap");
          if (ghostTag) ghostTag.textContent = "松手交换位置";
        } else {
          dropAfter = e.clientY > r.top + r.height / 2;
          targetEl.classList.add(dropAfter ? "mt-drop-after" : "mt-drop-before");
          if (ghostTag) ghostTag.textContent = detachOpts?.crossRowPack ? "松手上下换位" : "松手调整顺序";
        }
        return;
      }

      // 4. Dragged outside its source card onto the Home canvas -> DETACH into standalone mini widget!
      if (detachOpts && colsEl) {
        const srcContainer = detachOpts.containerEl;
        const sr = srcContainer ? srcContainer.getBoundingClientRect() : null;
        const outsideSrc = !sr || e.clientX < sr.left - 14 || e.clientX > sr.right + 14 || e.clientY < sr.top - 14 || e.clientY > sr.bottom + 14;
        const homeEl = colsEl.closest(".ac-home");
        const hr = homeEl ? homeEl.getBoundingClientRect() : null;
        const insideHome = !hr || (e.clientX >= hr.left - 10 && e.clientX <= hr.right + 10 && e.clientY >= hr.top - 10 && e.clientY <= hr.bottom + 40);
        if (outsideSrc && insideHome) {
          dropMode = "detach";
          if (ghostTag) ghostTag.textContent = "松手拆成独立小功能卡";
          if (detachPreview) {
            const zoomScale = getPageZoom(colsEl);
            const cr = colsEl.getBoundingClientRect();
            const colsW = Math.max(400, cr.width / zoomScale);
            const pw = clamp(Math.round(origRect.width / zoomScale) + 28, 128, Math.min(540, colsW));
            const ph = clampInt(Math.round(origRect.height / zoomScale) + 34, 48, 220);
            const px = clamp(((e.clientX - cr.left) / zoomScale) - pw / 2, 0, Math.max(0, colsW - pw));
            const py = Math.max(0, ((e.clientY - cr.top) / zoomScale) - ph / 2);
            detachPreview.style.display = "block";
            detachPreview.style.left = `${Math.round(px)}px`;
            detachPreview.style.top = `${Math.round(py)}px`;
            detachPreview.style.width = `${Math.round(pw)}px`;
            detachPreview.style.height = `${Math.round(ph)}px`;
          }
          return;
        }
        if (ghostTag) ghostTag.textContent = "拖出卡片外可拆成独立小卡";
      }
    };

    const onUp = (e, aborted = false) => {
      window.removeEventListener("pointermove", onMove);
      window.removeEventListener("pointerup", onUp);
      window.removeEventListener("pointercancel", onCancel);
      clearMarkers();
      if (ghost) { ghost.remove(); ghost = null; ghostTag = null; }
      if (detachPreview) { detachPreview.remove(); detachPreview = null; }
      itemEl.classList.remove("mt-sub-dragging");
      if (!started) return;
      endDrag();
      if (aborted || !itemEl.isConnected) return;
      if (dropMode === "group" && dropGroupId && detachOpts) {
        attachWidgetToGroup(dropGroupId, detachOpts.spec);
      } else if (dropMode === "dockback" && detachOpts) {
        dockBackWidget(detachOpts.spec.id);
      } else if (dropMode === "detach" && detachOpts && colsEl) {
        detachWidgetToCanvas(colsEl, detachOpts.spec, e.clientX, e.clientY, origRect);
      } else if (dropMode === "sibling" && targetEl && targetEl !== itemEl) {
        onCommit(targetEl, dropAfter);
      }
    };
    const onCancel = (e) => onUp(e, true);
    window.addEventListener("pointermove", onMove);
    window.addEventListener("pointerup", onUp);
    window.addEventListener("pointercancel", onCancel);
  }

  function getDirectHomeSubRows(card) {
    const id = card.dataset.homeCard;
    if (!id || id === "display" || id === "toolbox" || id === "enhance" || id === "quickinput" || id === "charge" || id === "fan" || id === "telemetry" || id.startsWith("w:") || id.startsWith("g:")) return [];
    return [...card.children].filter(el =>
      !el.classList.contains("ac-card-head") &&
      !el.classList.contains("hh-card-head") &&
      !el.classList.contains("mt-edge") &&
      !el.classList.contains("mt-card-edit-pills") &&
      !el.classList.contains("mt-edge-hide") &&
      !el.classList.contains("mt-in-mini") &&
      !el.classList.contains("mt-scale-pill") &&
      el.children.length > 0 &&
      (el.classList.contains("ac-tdp-hero-row") ||
       el.classList.contains("ac-chips") ||
       el.classList.contains("ac-row") ||
       el.classList.contains("ac-slider-row") ||
       el.classList.contains("ac-three-stage") ||
       el.classList.contains("mt-asus-gpu-pwr-box") ||
       el.classList.contains("ac-osd-level-rows"))
    );
  }

  function tagHomeSubRowKeys(card, cardId) {
    const rows = getDirectHomeSubRows(card);
    rows.forEach((row, idx) => {
      if (row.dataset.subRowKey) return;
      if (row.classList.contains("ac-tdp-hero-row")) row.dataset.subRowKey = "hero";
      else if (row.classList.contains("ac-chips")) row.dataset.subRowKey = "chips";
      else if (row.classList.contains("ac-row-linkage")) row.dataset.subRowKey = "linkage";
      else if (row.classList.contains("ac-stage-row")) row.dataset.subRowKey = "stage";
      else if (row.classList.contains("ac-three-stage")) row.dataset.subRowKey = "threestage";
      else if (row.classList.contains("ac-row-freq")) row.dataset.subRowKey = "freq";
      else if (row.classList.contains("ac-row-epp")) row.dataset.subRowKey = "epp";
      else if (row.classList.contains("ac-row-igpu-hybrid")) row.dataset.subRowKey = "igpu";
      else if (row.classList.contains("mt-asus-gpu-pwr-box")) row.dataset.subRowKey = "asus";
      else row.dataset.subRowKey = `${cardId}_r${idx}`;
    });
    return rows;
  }

  function getCardTiles(page, spec) {
    const card = page.querySelector(`[data-home-card="${spec.card}"]`);
    if (!card) return { card: null, grid: null, btns: [] };
    const grid = card.querySelector(spec.gridSel) || [...card.children].find(el => el.querySelectorAll("button").length >= 3);
    if (!grid) return { card, grid: null, btns: [] };
    const btns = [...grid.querySelectorAll(":scope > button")];
    btns.forEach((b, idx) => {
      if (!b.dataset.tileKey) b.dataset.tileKey = b.id || b.dataset.toolbox || `t${idx}`;
    });
    return { card, grid, btns };
  }

  /* Keep detached telemetry meter fill bars painted live on every telemetry update */
  function syncDetachedMeterBars(page) {
    const paintOne = (cell) => {
      const valueEl = cell.querySelector(".ac-strip-v");
      const fill = cell.querySelector(".mtp-meter-fill");
      if (!valueEl || !fill) return;
      const m = String(valueEl.textContent || "").match(/-?\d+(?:[.,]\d+)?/);
      const num = m ? Number(m[0].replace(",", ".")) : null;
      const id = cell.dataset.mtpMeter || "";
      const maxMap = { mtHomeFps: 120, acCpuUse: 100, acGpuUse: 100, acCpuTemp: 100, acSetTdp: 120, acSysPw: 120, acDrawPw: 140, acBatPw: 100, acCpuClk: 5500, acFanRpm: 5000 };
      const max = maxMap[id] || 0;
      if (max <= 0) {
        const t = String(valueEl.textContent || "").trim();
        const on = t && t !== "关" && t !== "关闭" && t !== "--" && t !== "系统自动";
        fill.style.width = on ? "100%" : "0%";
        return;
      }
      const v = (num && num > 0) ? num : 0;
      const pct = v > 0 ? Math.max(6, Math.min(100, (v / max) * 100)) : 0;
      fill.style.width = `${pct.toFixed(1)}%`;
      fill.classList.remove("is-ok", "is-warm", "is-hot", "is-accent");
      if (id === "mtHomeFps") {
        fill.classList.add(v >= 55 ? "is-ok" : v >= 35 ? "is-warm" : v > 0 ? "is-hot" : "is-accent");
      } else if (id === "acCpuTemp") {
        fill.classList.add(v >= 85 ? "is-hot" : v >= 72 ? "is-warm" : "is-ok");
      } else if (id === "acCpuUse" || id === "acGpuUse") {
        fill.classList.add(v >= 85 ? "is-hot" : v >= 60 ? "is-warm" : "is-accent");
      } else {
        fill.classList.add("is-accent");
      }
    };
    const detachedCells = [...page.querySelectorAll(".mt-detached-widget .ac-strip-cell, .mt-custom-group-card .ac-strip-cell")];
    if (detachedMeterObserver) { detachedMeterObserver.disconnect(); detachedMeterObserver = null; }
    if (!detachedCells.length) return;
    detachedCells.forEach(paintOne);
    if (typeof MutationObserver === "function") {
      detachedMeterObserver = new MutationObserver(() => {
        if (!page.isConnected) {
          detachedMeterObserver?.disconnect();
          detachedMeterObserver = null;
          return;
        }
        detachedCells.forEach(paintOne);
      });
      detachedCells.forEach(c => detachedMeterObserver.observe(c, { subtree: true, childList: true, characterData: true }));
    }
  }

  /* Resolve live DOM element for any detachable widget ID */
  function resolveLiveWidgetNode(page, widgetId) {
    const subSpec = HOME_SUB_ITEMS.find(x => x.id === widgetId);
    if (subSpec) {
      let el = null;
      try { el = page.querySelector(subSpec.sel); } catch {}
      if (!el) return null;
      return { el, kind: "sub", label: subSpec.label, ico: subSpec.ico || "🧩", sourceCard: subSpec.card, defaultW: subSpec.defaultW || 260 };
    }
    if (widgetId.startsWith("meter.")) {
      const mid = widgetId.slice(6);
      const cell = page.querySelector(`.ac-strip-cell[data-mtp-meter="${CSS.escape(mid)}"]`) || page.querySelector(`.ac-strip-cell:has(#${CSS.escape(mid)})`);
      if (!cell) return null;
      const kTxt = (cell.querySelector(".ac-strip-k")?.textContent || mid).trim();
      return { el: cell, kind: "meter", label: `监控 · ${kTxt}`, ico: "📈", sourceCard: "telemetry", defaultW: 168 };
    }
    for (const ts of TILE_CARD_SPECS) {
      if (widgetId.startsWith(`${ts.card}.`)) {
        const tk = widgetId.slice(ts.card.length + 1);
        const { btns } = getCardTiles(page, ts);
        const btn = btns.find(b => b.dataset.tileKey === tk);
        if (!btn) return null;
        const cleanLbl = (btn.textContent || "").replace(/×/g, "").trim() || tk;
        return { el: btn, kind: "tile", label: `${ts.label} · ${cleanLbl}`, ico: "🔘", sourceCard: ts.card, defaultW: 170 };
      }
    }
    return null;
  }

  function isWidgetDisabledByModule(wid) {
    if (typeof root.__maxtoolIsModDisabled !== "function" || !wid) return false;
    const isOff = (m) => !!root.__maxtoolIsModDisabled(m);
    if (wid === "power.hybrid") return isOff("cpusch");
    if (wid === "eco.sleep") return isOff("sleep") || isOff("extras");
    if (wid.startsWith("osd.")) return isOff("overlay");
    if (wid.startsWith("quickinput.")) return isOff("gamepad");
    if (wid.startsWith("eco.") || wid.startsWith("enhance.")) return isOff("extras");
    if (wid === "display.btnTouchImeToggle" || wid === "display.btnGamepadImeToggle") return isOff("ime");
    if (wid === "display.btnTaskMgrToggle" || wid === "toolbox.taskmgr") return isOff("taskmgr");
    if (wid === "toolbox.btnHomeCleanMem" || wid === "toolbox.cleanMem") return isOff("envclean");
    return false;
  }

  /* Mount Detached Standalone Mini-Widget Cards & Custom Group Cards into .ac-cols */
  function mountDetachedAndGroups(page, cols, st) {
    const prefs = readHomePrefs();
    const hiddenMeters = new Set(Array.isArray(prefs.stripHidden) ? prefs.stripHidden : []);
    // Clean any stale shells from previous applyHome (elements inside live cards were already re-rendered fresh if r_render ran; if re-applying in-place, move nodes safely)
    const existingShells = [...cols.querySelectorAll(":scope > .mt-detached-widget, :scope > .mt-custom-group-card")];
    const shellNodeCache = new Map();
    existingShells.forEach(sh => {
      sh.querySelectorAll("[data-mt-mounted-wid]").forEach(n => shellNodeCache.set(n.dataset.mtMountedWid, n));
      sh.remove();
    });

    const getWidget = (wid) => {
      const cached = shellNodeCache.get(wid);
      if (cached) {
        const meta = st.detached[wid] || {};
        return { el: cached, kind: meta.kind || "sub", label: meta.label || wid, ico: getCardIconById(`w:${wid}`, st), sourceCard: meta.sourceCard || "" };
      }
      return resolveLiveWidgetNode(page, wid);
    };

    // 1. Mount Custom Group Cards
    for (const grp of st.groups) {
      const card = document.createElement("section");
      card.className = "ac-card mt-custom-group-card";
      card.dataset.homeCard = grp.id;
      const head = document.createElement("div");
      head.className = "ac-card-head";
      head.innerHTML = `<span>${escHtml(grp.title || "自定义组合")}</span>` +
        (homeEditing ? `<small class="mt-group-hint">把任意小功能拖进来</small>` : "");
      card.appendChild(head);

      const body = document.createElement("div");
      body.className = "mt-group-body";
      const validItems = (grp.items || []).filter(wid => st.detached[wid]?.host === grp.id);
      if (!validItems.length) {
        const empty = document.createElement("div");
        empty.className = "mt-group-empty";
        empty.textContent = homeEditing ? "按住任意小功能卡片（如核心调度、锁键盘、帧率）直接拖到这里" : "空组合（进入自由排版可拖入小功能）";
        body.appendChild(empty);
      } else {
        for (const wid of validItems) {
          if (wid.startsWith("meter.") && hiddenMeters.has(wid.slice(6))) continue;
          const resolved = getWidget(wid);
          if (!resolved?.el) continue;
          const wrap = document.createElement("div");
          wrap.className = `mt-group-item-wrap is-kind-${resolved.kind}`;
          wrap.dataset.groupWidgetId = wid;
          resolved.el.dataset.mtMountedWid = wid;
          resolved.el.removeAttribute("data-sub-hidden");
          resolved.el.hidden = false;
          resolved.el.classList.remove("mt-sub-editable", "mt-qam-tile-editable");
          resolved.el.querySelector(":scope > .mt-sub-hide, :scope > .mt-tile-hide, :scope > .mt-sub-resize")?.remove();
          wrap.appendChild(resolved.el);

          const savedSc = Number(readSubOrder().subScales?.[wid]);
          if (Number.isFinite(savedSc) && savedSc >= 0.58 && savedSc <= 1.38 && Math.abs(savedSc - 1) >= 0.015) {
            wrap.dataset.mtSubScale = savedSc.toFixed(3);
            resolved.el.style.zoom = savedSc.toFixed(3);
          } else {
            delete wrap.dataset.mtSubScale;
            resolved.el.style.removeProperty("zoom");
          }

          if (homeEditing) {
            const backBtn = document.createElement("button");
            backBtn.type = "button";
            backBtn.className = "mt-sub-dockback";
            backBtn.textContent = "↩";
            backBtn.title = "装回原卡片";
            backBtn.addEventListener("click", (ev) => { ev.stopPropagation(); dockBackWidget(wid); });
            wrap.appendChild(backBtn);

            const grh = document.createElement("span");
            grh.className = "mt-sub-resize";
            grh.title = "拖动自由缩放此小功能（60%–135%）· 双击还原 100%";
            grh.addEventListener("pointerdown", (ev) => {
              if (!homeEditing || (ev.button !== 0 && ev.pointerType === "mouse")) return;
              ev.preventDefault();
              ev.stopPropagation();
              const sx = ev.clientX, sy = ev.clientY;
              const startScale = clamp(Number(readSubOrder().subScales?.[wid]) || 1, 0.6, 1.35);
              let started = false, curScale = startScale;
              const onMove = (e) => {
                if (!resolved.el.isConnected) { onUp(); return; }
                const delta = (e.clientX - sx) + (e.clientY - sy) * 0.65;
                if (!started && Math.abs(delta) < 3) return;
                if (!started) { started = true; pushHomeUndo(); beginDrag(); wrap.classList.add("is-sub-resizing"); }
                curScale = clamp(startScale + delta / 180, 0.60, 1.35);
                if (Math.abs(curScale - 1) < 0.025) curScale = 1;
                if (curScale === 1) { delete wrap.dataset.mtSubScale; resolved.el.style.removeProperty("zoom"); }
                else { wrap.dataset.mtSubScale = curScale.toFixed(3); resolved.el.style.zoom = curScale.toFixed(3); }
                showScalePill(card, `${Math.round(curScale * 100)}% · 双击角标还原`);
              };
              const onUp = () => {
                window.removeEventListener("pointermove", onMove);
                window.removeEventListener("pointerup", onUp);
                window.removeEventListener("pointercancel", onUp);
                if (!started) return;
                endDrag();
                wrap.classList.remove("is-sub-resizing");
                hideScalePill(card);
                const nextOrd = readSubOrder();
                if (Math.abs(curScale - 1) < 0.015) delete nextOrd.subScales[wid];
                else nextOrd.subScales[wid] = Number(curScale.toFixed(3));
                saveSubOrder(nextOrd);
                updateHomeUndoButton();
              };
              window.addEventListener("pointermove", onMove);
              window.addEventListener("pointerup", onUp);
              window.addEventListener("pointercancel", onUp);
            });
            grh.addEventListener("dblclick", (ev) => {
              ev.preventDefault();
              ev.stopPropagation();
              pushHomeUndo();
              const nextOrd = readSubOrder();
              delete nextOrd.subScales[wid];
              saveSubOrder(nextOrd);
              delete wrap.dataset.mtSubScale;
              resolved.el.style.removeProperty("zoom");
              showScalePill(card, "已还原 100%");
              setTimeout(() => hideScalePill(card), 800);
              updateHomeUndoButton();
            });
            wrap.appendChild(grh);

            wrap.addEventListener("pointerdown", (ev) => {
              if (!homeEditing || (ev.button !== 0 && ev.pointerType === "mouse")) return;
              if (ev.target.closest(".mt-sub-dockback, .mt-sub-resize")) return;
              startSiblingDrag(
                ev,
                wrap,
                () => [...body.querySelectorAll(":scope > .mt-group-item-wrap")],
                (targetWrap, after) => {
                  pushHomeUndo();
                  if (after) targetWrap.after(wrap);
                  else targetWrap.before(wrap);
                  const cur = readHomeCanvas();
                  const g = cur.groups.find(x => x.id === grp.id);
                  if (g) g.items = [...body.querySelectorAll(":scope > .mt-group-item-wrap")].map(x => x.dataset.groupWidgetId);
                  saveHomeCanvas(cur);
                },
                false,
                {
                  colsEl: cols,
                  containerEl: card,
                  currentHost: grp.id,
                  sourceCard: resolved.sourceCard,
                  spec: { id: wid, kind: resolved.kind, label: resolved.label, sourceCard: resolved.sourceCard }
                }
              );
            });
          }
          body.appendChild(wrap);
        }
      }
      card.appendChild(body);
      cols.appendChild(card);
    }

    // 2. Mount Standalone Detached Mini Widget Cards ("脱壳小卡")
    for (const [wid, meta] of Object.entries(st.detached)) {
      if (!meta || meta.host !== "canvas") continue;
      if (wid.startsWith("meter.") && hiddenMeters.has(wid.slice(6))) continue;
      const resolved = getWidget(wid);
      if (!resolved?.el) continue;
      const cid = `w:${wid}`;
      const card = document.createElement("section");
      card.className = `ac-card mt-detached-widget is-kind-${resolved.kind}`;
      card.dataset.homeCard = cid;
      card.dataset.detachedWidget = wid;
      if (resolved.el.getAttribute("data-osd-custom-inactive") === "1") {
        card.setAttribute("data-osd-custom-inactive", "1");
      }
      if (homeEditing) card.title = "拖动可移动；拖回原卡片自动装回，或点右上角 ↩ 一键归位";

      const head = document.createElement("div");
      head.className = "ac-card-head mt-widget-head";
      head.innerHTML = `<span>${escHtml(meta.label || resolved.label)}</span>`;
      card.appendChild(head);

      const body = document.createElement("div");
      body.className = "mt-widget-body";
      resolved.el.dataset.mtMountedWid = wid;
      resolved.el.removeAttribute("data-sub-hidden");
      resolved.el.hidden = false;
      resolved.el.classList.remove("mt-sub-editable", "mt-qam-tile-editable");
      resolved.el.querySelector(":scope > .mt-sub-hide, :scope > .mt-tile-hide, :scope > .mt-sub-resize")?.remove();
      body.appendChild(resolved.el);
      card.appendChild(body);
      cols.appendChild(card);
    }

    syncDetachedMeterBars(page);
  }

  /* ================= Telemetry Strip Free-Layout & In-Place Cell Drag ================= */
  function applyTelemetryStripFreeLayout(page, cols, st) {
    const strip = page.querySelector('[data-home-card="telemetry"]');
    if (!strip) return;
    const prefs = readHomePrefs();
    strip.hidden = (prefs.hidden || []).includes("telemetry");

    // Dock position: top (above cols), bottom (after cols), or free (inside cols)
    if (st.telemetryDock === "bottom") {
      if (strip.previousElementSibling !== cols) cols.after(strip);
      strip.classList.add("is-dock-bottom");
    } else if (st.telemetryDock === "free" && st.canvasMode) {
      strip.classList.remove("is-dock-bottom");
      if (strip.parentElement !== cols) cols.prepend(strip);
    } else {
      strip.classList.remove("is-dock-bottom");
      if (strip.nextElementSibling !== cols) cols.before(strip);
    }

    applyCardVisualStyle(strip, "telemetry", st);

    // Wire in-place horizontal drag reorder + drag-out-to-detach on each visible telemetry cell
    const cells = [...strip.querySelectorAll(":scope > .ac-strip-cell[data-mtp-meter]")];
    const visCount = cells.filter(c => !c.hidden).length;
    if (visCount > 0) {
      strip.style.setProperty("--mtp-strip-cols-std", String(visCount));
      strip.style.setProperty("--mtp-strip-cols-two", String(visCount <= 6 ? visCount : Math.ceil(visCount / 2)));
    }

    cells.forEach(cell => {
      const mid = cell.dataset.mtpMeter;
      const wid = `meter.${mid}`;
      cell.classList.toggle("mt-strip-cell-editable", homeEditing && !cell.hidden);
      if (homeEditing && !cell.hidden && !cell.dataset.mtMeterDragWired) {
        cell.dataset.mtMeterDragWired = "1";
        cell.addEventListener("pointerdown", (ev) => {
          if (!homeEditing || (ev.button !== 0 && ev.pointerType === "mouse")) return;
          const kTxt = (cell.querySelector(".ac-strip-k")?.textContent || mid).trim();
          startSiblingDrag(
            ev,
            cell,
            () => [...strip.querySelectorAll(":scope > .ac-strip-cell[data-mtp-meter]")],
            (targetCell) => {
              pushHomeUndo();
              const p = targetCell.parentElement;
              const ph = document.createElement("span");
              p.insertBefore(ph, targetCell);
              p.insertBefore(targetCell, cell);
              p.insertBefore(cell, ph);
              ph.remove();
              const nextOrder = [...strip.querySelectorAll(":scope > .ac-strip-cell[data-mtp-meter]")].map(c => c.dataset.mtpMeter);
              const curPrefs = readHomePrefs();
              // Preserve any detached meters in stripOrder too
              const tail = (curPrefs.stripOrder || []).filter(x => !nextOrder.includes(x));
              commitHomePrefs({ ...curPrefs, stripOrder: [...nextOrder, ...tail] }, true);
              updateHomeUndoButton();
            },
            true,
            {
              colsEl: cols,
              containerEl: strip,
              currentHost: "telemetry",
              sourceCard: "telemetry",
              spec: { id: wid, kind: "meter", label: `监控 · ${kTxt}`, sourceCard: "telemetry", defaultW: 168 }
            }
          );
        });
      }
    });

    if (homeEditing && !strip.hidden) {
      attachHomeInteractions(strip, "telemetry", cols);
    } else {
      strip.querySelectorAll(":scope > .mt-edge, :scope > .mt-card-edit-pills, :scope > .mt-edge-hide, :scope > .mt-scale-pill").forEach(el => el.remove());
    }
  }

  /* ================= Home Sub-Items, Tiles & Auto Empty-Row Collapse ================= */
  function applyHomeSubItems(page, cols, st) {
    try { localStorage.removeItem(HOME_SUB_POS_KEY); } catch {}
    const hiddenSubs = readHiddenSubs();
    const orderState = readSubOrder();
    const detachedMap = st.detached || {};

    page.querySelectorAll(".mt-sub-grip, .mt-tile-hide, .mt-sub-resize, .mt-all-tiles-hidden-hint").forEach(el => el.remove());

    const applySavedSubScale = (el, subId) => {
      const sc = Number(orderState.subScales?.[subId]);
      if (Number.isFinite(sc) && sc >= 0.58 && sc <= 1.38 && Math.abs(sc - 1) >= 0.015) {
        el.dataset.mtSubScale = sc.toFixed(3);
        el.style.zoom = sc.toFixed(3);
      } else {
        delete el.dataset.mtSubScale;
        el.style.removeProperty("zoom");
      }
    };

    const attachSubResizeHandle = (el, subId, hostCard) => {
      const rh = document.createElement("span");
      rh.className = "mt-sub-resize";
      rh.title = "拖动自由缩放此小功能（60%–135%）· 双击还原 100%";
      rh.addEventListener("pointerdown", (ev) => {
        if (!homeEditing || (ev.button !== 0 && ev.pointerType === "mouse")) return;
        ev.preventDefault();
        ev.stopPropagation();
        const sx = ev.clientX, sy = ev.clientY;
        const startScale = clamp(Number(readSubOrder().subScales?.[subId]) || 1, 0.6, 1.35);
        let started = false;
        let curScale = startScale;
        const onMove = (e) => {
          if (!el.isConnected) { onUp(); return; }
          const delta = (e.clientX - sx) + (e.clientY - sy) * 0.65;
          if (!started && Math.abs(delta) < 3) return;
          if (!started) {
            started = true;
            pushHomeUndo();
            beginDrag();
            el.classList.add("is-sub-resizing");
          }
          curScale = clamp(startScale + delta / 180, 0.60, 1.35);
          if (Math.abs(curScale - 1) < 0.025) curScale = 1;
          if (curScale === 1) {
            delete el.dataset.mtSubScale;
            el.style.removeProperty("zoom");
          } else {
            el.dataset.mtSubScale = curScale.toFixed(3);
            el.style.zoom = curScale.toFixed(3);
          }
          if (hostCard) showScalePill(hostCard, `${Math.round(curScale * 100)}% · 双击角标还原`);
        };
        const onUp = () => {
          window.removeEventListener("pointermove", onMove);
          window.removeEventListener("pointerup", onUp);
          window.removeEventListener("pointercancel", onUp);
          if (!started) return;
          endDrag();
          el.classList.remove("is-sub-resizing");
          if (hostCard) hideScalePill(hostCard);
          const nextOrd = readSubOrder();
          if (Math.abs(curScale - 1) < 0.015) delete nextOrd.subScales[subId];
          else nextOrd.subScales[subId] = Number(curScale.toFixed(3));
          saveSubOrder(nextOrd);
          updateHomeUndoButton();
        };
        window.addEventListener("pointermove", onMove);
        window.addEventListener("pointerup", onUp);
        window.addEventListener("pointercancel", onUp);
      });
      rh.addEventListener("dblclick", (ev) => {
        ev.preventDefault();
        ev.stopPropagation();
        pushHomeUndo();
        const nextOrd = readSubOrder();
        delete nextOrd.subScales[subId];
        saveSubOrder(nextOrd);
        delete el.dataset.mtSubScale;
        el.style.removeProperty("zoom");
        if (hostCard) {
          showScalePill(hostCard, "已还原 100%");
          setTimeout(() => hideScalePill(hostCard), 800);
        }
        updateHomeUndoButton();
      });
      el.appendChild(rh);
    };

    // 1. Replay saved sub-row order & row swaps inside structured Home cards
    page.querySelectorAll("[data-home-card]").forEach(card => {
      const cardId = card.dataset.homeCard;
      if (!cardId || cardId === "telemetry" || cardId.startsWith("w:") || cardId.startsWith("g:")) return;
      const rows = tagHomeSubRowKeys(card, cardId);
      const savedOrder = orderState.rows[cardId];
      if (Array.isArray(savedOrder) && savedOrder.length && rows.length > 1) {
        const map = new Map(rows.map(r => [r.dataset.subRowKey, r]));
        const head = card.querySelector(":scope > .ac-card-head, :scope > .hh-card-head");
        let anchor = head;
        for (const key of savedOrder) {
          const el = map.get(key);
          if (!el) continue;
          if (anchor) anchor.after(el);
          else card.prepend(el);
          anchor = el;
        }
      }

      rows.forEach(row => {
        row.style.removeProperty("transform");
        const rKey = row.dataset.subRowKey;
        row.classList.toggle("mt-row-swapped", !!(rKey && orderState.swaps[rKey]));
        if (homeEditing && row.style.display !== "none" && !row.hidden) {
          row.dataset.subDragZone = "1";
          const grip = document.createElement("span");
          grip.className = "mt-sub-grip";
          grip.textContent = "⋮⋮";
          grip.title = "上下拖动调整整行顺序";
          grip.addEventListener("pointerdown", (ev) => {
            startSiblingDrag(
              ev,
              row,
              () => getDirectHomeSubRows(card),
              (targetRow, after) => {
                pushHomeUndo();
                if (after) targetRow.after(row);
                else targetRow.before(row);
                const nextOrd = readSubOrder();
                nextOrd.rows[cardId] = getDirectHomeSubRows(card).map(r => r.dataset.subRowKey);
                saveSubOrder(nextOrd);
                updateHomeUndoButton();
              }
            );
          });
          row.prepend(grip);
        } else {
          row.removeAttribute("data-sub-drag-zone");
        }
      });
    });

    // 2. Tile Grids ("快捷锁定与工具", "快捷工具箱", "沉浸与加速"): swap + × hide + DRAG OUT TO DETACH / GROUP!
    for (const ts of TILE_CARD_SPECS) {
      const { card: tCard, grid: tGrid, btns: tBtns } = getCardTiles(page, ts);
      if (!tGrid || !tBtns.length) continue;
      const savedTiles = orderState.tiles[ts.card];
      if (Array.isArray(savedTiles) && savedTiles.length) {
        const map = new Map(tBtns.map(b => [b.dataset.tileKey, b]));
        for (const tk of savedTiles) { const el = map.get(tk); if (el) tGrid.appendChild(el); }
      }
      let visibleTiles = 0;
      tBtns.forEach(b => {
        const tileSubId = `${ts.card}.${b.dataset.tileKey}`;
        if (detachedMap[tileSubId]) return; // will be moved into detached widget or group
        const isHid = hiddenSubs.includes(tileSubId);
        const isModHid = b.getAttribute("data-mod-hidden") === "1";
        if (isHid) b.setAttribute("data-sub-hidden", "1");
        else b.removeAttribute("data-sub-hidden");
        b.hidden = isHid;
        applySavedSubScale(b, tileSubId);
        if (!isHid && !isModHid) visibleTiles++;
        b.classList.toggle("mt-qam-tile-editable", homeEditing && !isHid && !isModHid);
        if (homeEditing && !isHid && !isModHid) {
          const cleanLbl = (b.textContent || "").replace(/×/g, "").trim() || b.dataset.tileKey;
          const hb = document.createElement("span");
          hb.className = "mt-sub-hide mt-tile-hide";
          hb.textContent = "×";
          hb.title = `隐藏「${cleanLbl}」`;
          hb.addEventListener("click", (ev) => {
            ev.stopPropagation();
            ev.preventDefault();
            pushHomeUndo();
            saveHiddenSubs([...readHiddenSubs(), tileSubId]);
            applyHome();
          });
          b.appendChild(hb);
          attachSubResizeHandle(b, tileSubId, tCard);
          if (!b.dataset.mtTileDragWired) {
            b.dataset.mtTileDragWired = "1";
            b.addEventListener("pointerdown", (ev) => {
              if (!homeEditing || (ev.button !== 0 && ev.pointerType === "mouse")) return;
              if (ev.target.closest(".mt-tile-hide, .mt-sub-resize")) return;
              startSiblingDrag(
                ev,
                b,
                () => [...tGrid.querySelectorAll(":scope > button")],
                (targetBtn) => {
                  pushHomeUndo();
                  const p = targetBtn.parentElement;
                  const ph = document.createElement("span");
                  p.insertBefore(ph, targetBtn);
                  p.insertBefore(targetBtn, b);
                  p.insertBefore(b, ph);
                  ph.remove();
                  const nextOrd = readSubOrder();
                  nextOrd.tiles[ts.card] = [...tGrid.querySelectorAll(":scope > button")].map(x => x.dataset.tileKey);
                  saveSubOrder(nextOrd);
                  updateHomeUndoButton();
                },
                true,
                {
                  colsEl: cols,
                  containerEl: tCard,
                  currentHost: ts.card,
                  sourceCard: ts.card,
                  spec: { id: tileSubId, kind: "tile", label: `${ts.label} · ${cleanLbl}`, sourceCard: ts.card, defaultW: 168 }
                }
              );
            });
          }
        }
      });
      if (visibleTiles > 0) tGrid.style.setProperty("--mt-tile-vis", String(visibleTiles));
      else tGrid.style.removeProperty("--mt-tile-vis");
      const hasDetachedFromCard = Object.values(detachedMap).some(m => m?.sourceCard === ts.card);
      if (visibleTiles === 0 && tCard && !hasDetachedFromCard && !tBtns.some(b => detachedMap[`${ts.card}.${b.dataset.tileKey}`])) {
        const hint = document.createElement("div");
        hint.className = "mt-all-tiles-hidden-hint";
        hint.textContent = "按钮已全部隐藏，可在「自由排版 → + 添加」中恢复";
        tGrid.after(hint);
      }
    }

    // 3. Individual sub-item cross-row replay + hide/show + live ghost drag (cross-row pack / swap / detach / group!)
    const splitRowsInPower = [...page.querySelectorAll('[data-home-card="power"] :is(.ac-row-linkage, .ac-stage-row, .ac-row-igpu-hybrid)')];
    splitRowsInPower.forEach(r => { r.dataset.mtSplitRow = "1"; });

    // 3a. Replay custom cross-row assignments (itemRow) & left-to-right order inside each split row (rowItems)
    const compactById = new Map();
    for (const item of HOME_SUB_ITEMS) {
      if (!item.splitRow || detachedMap[item.id]) continue;
      let el = null;
      try { el = page.querySelector(item.sel); } catch {}
      if (!el) continue;
      el.dataset.compactSub = "1";
      el.dataset.compactSubId = item.id;
      compactById.set(item.id, { item, el });
    }
    for (const [subId, targetRowKey] of Object.entries(orderState.itemRow || {})) {
      const entry = compactById.get(subId);
      if (!entry || !targetRowKey) continue;
      const cardEl = entry.el.closest("[data-home-card]");
      const destRow = cardEl?.querySelector(`[data-sub-row-key="${CSS.escape(targetRowKey)}"]`);
      if (destRow && destRow.dataset.mtSplitRow === "1" && entry.el.parentElement !== destRow) {
        destRow.appendChild(entry.el);
      }
    }
    for (const row of splitRowsInPower) {
      const rKey = row.dataset.subRowKey;
      const savedIds = rKey && Array.isArray(orderState.rowItems?.[rKey]) ? orderState.rowItems[rKey] : null;
      if (savedIds && savedIds.length) {
        for (const sid of savedIds) {
          const entry = compactById.get(sid);
          if (entry && entry.el.parentElement === row) row.appendChild(entry.el);
        }
      }
    }

    const recordRowCompactOrder = (ord, rowEl) => {
      const rk = rowEl?.dataset?.subRowKey;
      if (!rk) return;
      ord.rowItems[rk] = [...rowEl.querySelectorAll(":scope > [data-compact-sub='1']")]
        .map(x => x.dataset.compactSubId)
        .filter(Boolean);
      delete ord.swaps[rk];
      rowEl.classList.remove("mt-row-swapped");
    };

    for (const item of HOME_SUB_ITEMS) {
      if (detachedMap[item.id]) continue; // mounted externally
      let target = null;
      try { target = page.querySelector(item.sel); } catch {}
      if (!target) continue;
      const cardEl = target.closest("[data-home-card]");
      const isHid = hiddenSubs.includes(item.id);
      const isModHid = target.getAttribute("data-mod-hidden") === "1";
      const isCondInactive = target.getAttribute("data-osd-custom-inactive") === "1";
      if (isHid) target.setAttribute("data-sub-hidden", "1");
      else target.removeAttribute("data-sub-hidden");
      target.style.removeProperty("transform");
      applySavedSubScale(target, item.id);
      const canEditTarget = homeEditing && !isHid && !isModHid && !isCondInactive;
      target.classList.toggle("mt-sub-editable", canEditTarget);
      target.querySelector(":scope > .mt-sub-hide")?.remove();

      if (canEditTarget) {
        target.dataset.subReorderId = item.id;
        attachSubResizeHandle(target, item.id, cardEl);
        if (cardEl && !target.dataset.mtSubRealDragWired) {
          target.dataset.mtSubRealDragWired = "1";
          target.addEventListener("pointerdown", (ev) => {
            if (!homeEditing || (ev.button !== 0 && ev.pointerType === "mouse")) return;
            if (ev.target.closest(".mt-sub-hide, .mt-sub-grip, .mt-sub-resize")) return;
            const detachOpts = {
              colsEl: cols,
              containerEl: cardEl,
              currentHost: item.card,
              sourceCard: item.card,
              crossRowPack: !!item.splitRow,
              spec: { id: item.id, kind: "sub", label: item.label, sourceCard: item.card, defaultW: item.defaultW || 260 }
            };
            if (item.splitRow) {
              const getCandidates = () => {
                const curParentRow = target.closest("[data-sub-row-key]");
                const compactSibs = [...cardEl.querySelectorAll('[data-compact-sub="1"]')].filter(ch =>
                  ch !== target && !ch.hidden && ch.style.display !== "none" && ch.getAttribute("data-sub-hidden") !== "1"
                );
                const directRows = getDirectHomeSubRows(cardEl).filter(r =>
                  r.getAttribute("data-empty-row-hidden") !== "1" && (r.dataset.mtSplitRow === "1" || r !== curParentRow)
                );
                return [...compactSibs, ...directRows];
              };
              startSiblingDrag(
                ev,
                target,
                getCandidates,
                (hitEl, after) => {
                  const curParentRow = target.closest("[data-sub-row-key]");
                  pushHomeUndo();
                  const nextOrd = readSubOrder();
                  if (hitEl.dataset?.compactSub === "1") {
                    const destRow = hitEl.closest("[data-sub-row-key]");
                    if (destRow) {
                      if (after) hitEl.after(target);
                      else hitEl.before(target);
                      nextOrd.itemRow[item.id] = destRow.dataset.subRowKey;
                      recordRowCompactOrder(nextOrd, destRow);
                      if (curParentRow && curParentRow !== destRow) recordRowCompactOrder(nextOrd, curParentRow);
                    }
                  } else if (hitEl.dataset?.mtSplitRow === "1") {
                    if (after) {
                      hitEl.appendChild(target);
                    } else {
                      const grip = hitEl.querySelector(":scope > .mt-sub-grip");
                      if (grip) grip.after(target);
                      else hitEl.prepend(target);
                    }
                    nextOrd.itemRow[item.id] = hitEl.dataset.subRowKey;
                    recordRowCompactOrder(nextOrd, hitEl);
                    if (curParentRow && curParentRow !== hitEl) recordRowCompactOrder(nextOrd, curParentRow);
                  } else if (curParentRow) {
                    const curVisInParent = [...curParentRow.querySelectorAll(':scope > [data-compact-sub="1"]')].filter(ch =>
                      !ch.hidden && ch.style.display !== "none" && ch.getAttribute("data-sub-hidden") !== "1"
                    );
                    const emptySplitRow = curVisInParent.length >= 2
                      ? [...cardEl.querySelectorAll('[data-mt-split-row="1"]')].find(r =>
                          r !== curParentRow && [...r.querySelectorAll(':scope > [data-compact-sub="1"]')].filter(ch =>
                            !ch.hidden && ch.style.display !== "none" && ch.getAttribute("data-sub-hidden") !== "1"
                          ).length === 0
                        )
                      : null;
                    if (emptySplitRow) {
                      emptySplitRow.removeAttribute("data-empty-row-hidden");
                      emptySplitRow.appendChild(target);
                      if (after) hitEl.after(emptySplitRow);
                      else hitEl.before(emptySplitRow);
                      nextOrd.itemRow[item.id] = emptySplitRow.dataset.subRowKey;
                      recordRowCompactOrder(nextOrd, emptySplitRow);
                      recordRowCompactOrder(nextOrd, curParentRow);
                    } else {
                      if (after) hitEl.after(curParentRow);
                      else hitEl.before(curParentRow);
                    }
                    nextOrd.rows[item.card] = getDirectHomeSubRows(cardEl).map(r => r.dataset.subRowKey);
                  }
                  saveSubOrder(nextOrd);
                  applyHome();
                  updateHomeUndoButton();
                },
                false,
                detachOpts
              );
            } else {
              startSiblingDrag(
                ev,
                target,
                () => (item.noRowReorder ? [] : getDirectHomeSubRows(cardEl)),
                (targetRow, after) => {
                  if (item.noRowReorder) return;
                  pushHomeUndo();
                  if (after) targetRow.after(target);
                  else targetRow.before(target);
                  const nextOrd = readSubOrder();
                  nextOrd.rows[item.card] = getDirectHomeSubRows(cardEl).map(r => r.dataset.subRowKey);
                  saveSubOrder(nextOrd);
                  updateHomeUndoButton();
                },
                false,
                detachOpts
              );
            }
          });
        }
        if (!item.noHide) {
          const btn = document.createElement("button");
          btn.type = "button";
          btn.className = "mt-sub-hide";
          btn.textContent = "×";
          btn.title = `隐藏「${item.label}」（可跨行拖到其他空位并排，或拖出卡片拆成独立小卡）`;
          btn.addEventListener("click", (ev) => {
            ev.stopPropagation();
            ev.preventDefault();
            pushHomeUndo();
            saveHiddenSubs([...readHiddenSubs(), item.id]);
            applyHome();
          });
          target.appendChild(btn);
        }
      } else {
        target.removeAttribute("data-sub-reorder-id");
      }
    }

    // 4. Mount detached standalone widgets & custom groups BEFORE auto-hiding empty rows!
    mountDetachedAndGroups(page, cols, st);

    // 5. Dynamic empty-row collapse & clean solo/multi/packed-3 alignment across split rows!
    for (const row of splitRowsInPower) {
      const visSubs = [...row.children].filter(ch =>
        !ch.classList.contains("mt-sub-grip") &&
        !ch.classList.contains("mt-sub-hide") &&
        !ch.classList.contains("ac-stage-sep") &&
        !ch.hidden &&
        ch.style.display !== "none" &&
        ch.getAttribute("data-sub-hidden") !== "1" &&
        ch.getAttribute("data-mod-hidden") !== "1"
      );
      if (visSubs.length === 0) {
        row.setAttribute("data-empty-row-hidden", "1");
        row.querySelector(":scope > .mt-sub-grip")?.remove();
        row.removeAttribute("data-sub-drag-zone");
      } else {
        row.removeAttribute("data-empty-row-hidden");
      }
      row.classList.toggle("mt-split-solo", visSubs.length === 1);
      row.classList.toggle("mt-split-multi", visSubs.length >= 2);
      row.classList.toggle("mt-row-packed-3", visSubs.length >= 3);
      [...row.children].forEach(ch => ch.classList.remove("mt-split-last-vis"));
      if (visSubs.length === 2) visSubs[1].classList.add("mt-split-last-vis");
      const sep = row.querySelector(":scope > .ac-stage-sep");
      if (sep) {
        const isDefaultStagePair = visSubs.length === 2 &&
          visSubs.some(el => el.classList.contains("ac-stage-left")) &&
          visSubs.some(el => el.classList.contains("ac-smart-fps-slot"));
        sep.style.display = isDefaultStagePair ? "" : "none";
      }
    }

    page.querySelectorAll("[data-home-card] .ac-row, [data-home-card] .ac-slider-row").forEach(row => {
      if (row.closest(".mt-detached-widget, .mt-custom-group-card")) return;
      if (row.getAttribute("data-sub-hidden") === "1") {
        row.setAttribute("data-empty-row-hidden", "1");
        row.querySelector(":scope > .mt-sub-grip")?.remove();
        return;
      }
      if (row.matches(".ac-row-linkage, .ac-stage-row, .ac-row-igpu-hybrid")) return;
      const visibleChildren = [...row.children].filter(ch =>
        !ch.classList.contains("mt-sub-grip") &&
        !ch.classList.contains("mt-sub-hide") &&
        !ch.classList.contains("ac-stage-sep") &&
        !ch.hidden &&
        ch.style.display !== "none" &&
        ch.getAttribute("data-sub-hidden") !== "1" &&
        ch.getAttribute("data-mod-hidden") !== "1"
      );
      if (visibleChildren.length === 0) {
        row.setAttribute("data-empty-row-hidden", "1");
        row.querySelector(":scope > .mt-sub-grip")?.remove();
      } else {
        row.removeAttribute("data-empty-row-hidden");
      }
    });
  }

  /* ================= Layout Profiles Menu (方案 ▾): Built-in Presets, Custom Slots, Auto Scene, JSON ================= */
  function applyBuiltinPreset(presetId) {
    const curPrefs = readHomePrefs();
    if (presetId === "standard") {
      applyFullHomeBundle({
        v: 2,
        canvas: { canvasMode: false, canvasMinH: 0, topZ: 12, telemetryDock: "top", cards: {}, detached: {}, groups: [], cardStyles: {} },
        subs: [],
        subOrder: { rows: {}, swaps: {}, tiles: {} },
        prefs: { ...curPrefs, layout: "standard", hidden: [] }
      }, true);
      return;
    }
    if (presetId === "minimal_perf") {
      const cards = {
        power: { xPct: 0, y: 0, wPct: 51, h: 356, natW: 620, natH: 356, zoom: 1, mini: false, z: 12 },
        fan: { xPct: 52, y: 0, wPct: 48, h: 270, natW: 580, natH: 270, zoom: 1, mini: false, z: 13 },
        "g:1": { xPct: 52, y: 282, wPct: 48, h: 114, natW: 580, natH: 114, zoom: 1, mini: false, z: 15 }
      };
      const detached = {
        "display.btnKeyboardLock": { kind: "tile", label: "快捷锁定 · 锁定键盘", sourceCard: "display", host: "g:1" },
        "av.volume": { kind: "sub", label: "影音 · 音量滑条", sourceCard: "av", host: "g:1" }
      };
      const groupItems = ["av.volume", "display.btnKeyboardLock"];
      const cardStyles = {};
      if (!isWidgetDisabledByModule("power.hybrid")) {
        cards["w:power.hybrid"] = { xPct: 0, y: 368, wPct: 26, h: 68, natW: 310, natH: 68, zoom: 1, mini: false, z: 14 };
        detached["power.hybrid"] = { kind: "sub", label: "功耗 · 核心调度", sourceCard: "power", host: "canvas" };
        cardStyles["w:power.hybrid"] = { hideHead: true, look: "glass", density: "normal" };
      }
      if (!isWidgetDisabledByModule("display.btnTaskMgrToggle")) {
        detached["display.btnTaskMgrToggle"] = { kind: "tile", label: "快捷锁定 · 任务管理", sourceCard: "display", host: "g:1" };
        groupItems.push("display.btnTaskMgrToggle");
      }
      applyFullHomeBundle({
        v: 2,
        canvas: {
          canvasMode: true,
          canvasMinH: 600,
          topZ: 16,
          telemetryDock: "top",
          cards,
          detached,
          groups: [
            { id: "g:1", title: "常用快捷组", items: groupItems }
          ],
          cardStyles
        },
        subs: [],
        subOrder: { rows: {}, swaps: {}, tiles: {} },
        prefs: { ...curPrefs, layout: "standard", hidden: ["osd", "quickinput", "charge", "display", "av", "toolbox", "eco", "enhance"] }
      }, true);
      return;
    }
    if (presetId === "handheld_touch") {
      applyFullHomeBundle({
        v: 2,
        canvas: { canvasMode: false, canvasMinH: 0, topZ: 12, telemetryDock: "top", cards: {}, detached: {}, groups: [], cardStyles: {} },
        subs: [],
        subOrder: { rows: {}, swaps: {}, tiles: {} },
        prefs: { ...curPrefs, layout: "compact", hidden: ["toolbox", "eco", "enhance"] }
      }, true);
    }
  }

  function buildProfileMenuHtml() {
    const store = readProfileStore();
    const curScene = detectScreenScene();
    const sceneLabel = curScene === "desktop" ? "大屏 / 外接态" : "掌机 / 便携态";
    const savedHtml = store.profiles.length
      ? store.profiles.map(p =>
          `<div class="mt-prof-item ${store.activeProfileId === p.id ? "is-active" : ""}">` +
            `<button type="button" class="mt-prof-apply" data-prof-apply="${escHtml(p.id)}">📐 ${escHtml(p.name)}</button>` +
            `<button type="button" class="mt-prof-act" data-prof-overwrite="${escHtml(p.id)}" title="用当前排版覆盖此方案">存</button>` +
            `<button type="button" class="mt-prof-act is-del" data-prof-del="${escHtml(p.id)}" title="删除方案">×</button>` +
          `</div>`
        ).join("")
      : `<div class="mt-free-add-empty">暂未保存自定义方案</div>`;

    return `<div class="mt-profile-pop">` +
      `<div class="mt-free-add-sep" style="margin-top:0;border-top:none;">内置一键预设</div>` +
      `<div class="mt-prof-presets">` +
        `<button type="button" class="pill-btn small" data-prof-builtin="standard">标准双栏</button>` +
        `<button type="button" class="pill-btn small" data-prof-builtin="minimal_perf">极简性能</button>` +
        `<button type="button" class="pill-btn small" data-prof-builtin="handheld_touch">掌机单栏</button>` +
      `</div>` +
      `<div class="mt-free-add-sep">我的布局方案</div>` +
      `<div class="mt-prof-save-row">` +
        `<input type="text" id="mtNewProfileName" class="mt-csp-inp" placeholder="输入方案名（如：显卡坞大屏）" maxlength="20" />` +
        `<button type="button" class="pill-btn small active" id="btnSaveNewProfile">保存</button>` +
      `</div>` +
      `<div class="mt-prof-list">${savedHtml}</div>` +
      `<div class="mt-free-add-sep">屏幕自动记忆</div>` +
      `<button type="button" class="mt-free-add-item ${store.autoSceneEnabled ? "is-shown" : ""}" id="btnToggleAutoScene">` +
        `🖥 大屏 / 掌机分套自动记忆<span>${store.autoSceneEnabled ? "已开" : "已关"}</span>` +
      `</button>` +
      `<div class="mt-prof-note">当前识别：${sceneLabel}（切换外接屏/窗口大跨度变化时自动切回对应排版）</div>` +
      `<div class="mt-free-add-sep">分享与备份</div>` +
      `<div class="mt-prof-io">` +
        `<button type="button" class="pill-btn small" id="btnExportLayoutJson">导出 / 复制</button>` +
        `<button type="button" class="pill-btn small" id="btnToggleImportJson">导入配置</button>` +
      `</div>` +
      (homeImportOpen ? (
        `<div class="mt-prof-import-box">` +
          `<textarea id="mtImportJsonText" rows="3" placeholder="粘贴别人分享的布局 JSON，或点击下方选文件..."></textarea>` +
          `<div class="mt-prof-io">` +
            `<input type="file" id="mtImportJsonFile" accept=".json,application/json" style="display:none" />` +
            `<button type="button" class="pill-btn small" id="btnPickImportFile">选 .json 文件</button>` +
            `<button type="button" class="pill-btn small active" id="btnApplyImportJson">立即套用</button>` +
          `</div>` +
        `</div>`
      ) : "") +
    `</div>`;
  }

  function wireProfileMenuEvents(wrap) {
    wrap.querySelectorAll("[data-prof-builtin]").forEach(b => b.addEventListener("click", () => {
      applyBuiltinPreset(b.dataset.profBuiltin);
      homeProfileOpen = false;
      applyHome();
    }));
    wrap.querySelector("#btnSaveNewProfile")?.addEventListener("click", () => {
      const inp = wrap.querySelector("#mtNewProfileName");
      const store = readProfileStore();
      const name = (inp?.value || "").trim() || `方案 ${store.profiles.length + 1}`;
      const id = `p_${Date.now()}`;
      store.profiles.push({ id, name: name.slice(0, 20), updatedAt: new Date().toISOString(), data: captureFullHomeBundle() });
      store.activeProfileId = id;
      saveProfileStore(store);
      applyHome();
    });
    wrap.querySelectorAll("[data-prof-apply]").forEach(b => b.addEventListener("click", () => {
      const store = readProfileStore();
      const p = store.profiles.find(x => x.id === b.dataset.profApply);
      if (!p) return;
      store.activeProfileId = p.id;
      saveProfileStore(store);
      homeProfileOpen = false;
      applyFullHomeBundle(p.data, true);
    }));
    wrap.querySelectorAll("[data-prof-overwrite]").forEach(b => b.addEventListener("click", () => {
      const store = readProfileStore();
      const p = store.profiles.find(x => x.id === b.dataset.profOverwrite);
      if (!p) return;
      p.data = captureFullHomeBundle();
      p.updatedAt = new Date().toISOString();
      store.activeProfileId = p.id;
      saveProfileStore(store);
      b.textContent = "✓";
      setTimeout(() => { if (b.isConnected) b.textContent = "存"; }, 800);
    }));
    wrap.querySelectorAll("[data-prof-del]").forEach(b => b.addEventListener("click", () => {
      const store = readProfileStore();
      store.profiles = store.profiles.filter(x => x.id !== b.dataset.profDel);
      if (store.activeProfileId === b.dataset.profDel) store.activeProfileId = "";
      saveProfileStore(store);
      applyHome();
    }));
    wrap.querySelector("#btnToggleAutoScene")?.addEventListener("click", () => {
      const store = readProfileStore();
      store.autoSceneEnabled = !store.autoSceneEnabled;
      const curScene = detectScreenScene();
      store.lastScene = curScene;
      if (store.autoSceneEnabled) store.sceneSnapshots[curScene] = captureFullHomeBundle();
      saveProfileStore(store);
      applyHome();
    });
    wrap.querySelector("#btnExportLayoutJson")?.addEventListener("click", (ev) => {
      const btn = ev.currentTarget;
      const json = JSON.stringify({ maxtoolLayoutExport: 1, exportedAt: new Date().toISOString(), bundle: captureFullHomeBundle() }, null, 2);
      try { navigator.clipboard?.writeText?.(json); } catch {}
      try {
        const blob = new Blob([json], { type: "application/json;charset=utf-8" });
        const url = URL.createObjectURL(blob);
        const a = document.createElement("a");
        a.href = url;
        a.download = `MaxTool-布局方案-${new Date().toISOString().slice(0, 10).replace(/-/g, "")}.json`;
        document.body.appendChild(a);
        a.click();
        a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
      } catch {}
      btn.textContent = "已导出并复制";
      setTimeout(() => { if (btn.isConnected) btn.textContent = "导出 / 复制"; }, 1400);
    });
    wrap.querySelector("#btnToggleImportJson")?.addEventListener("click", () => {
      homeImportOpen = !homeImportOpen;
      applyHome();
    });
    wrap.querySelector("#btnPickImportFile")?.addEventListener("click", () => {
      wrap.querySelector("#mtImportJsonFile")?.click();
    });
    wrap.querySelector("#mtImportJsonFile")?.addEventListener("change", (ev) => {
      const file = ev.target.files?.[0];
      if (!file) return;
      const reader = new FileReader();
      reader.onload = () => {
        const ta = document.getElementById("mtImportJsonText") || wrap.querySelector("#mtImportJsonText");
        if (ta) ta.value = String(reader.result || "");
      };
      reader.readAsText(file, "utf-8");
    });
    wrap.querySelector("#btnApplyImportJson")?.addEventListener("click", (ev) => {
      const btn = ev.currentTarget;
      const raw = ((document.getElementById("mtImportJsonText") || wrap.querySelector("#mtImportJsonText"))?.value || "").trim();
      try {
        const parsed = JSON.parse(raw);
        const bundle = parsed?.bundle || parsed;
        if (!bundle || typeof bundle !== "object" || (!bundle.canvas && !bundle.prefs)) throw new Error("格式不正确");
        homeProfileOpen = false;
        homeImportOpen = false;
        if (!applyFullHomeBundle(bundle, true)) {
          homeProfileOpen = homeImportOpen = true;
          btn.textContent = "保存失败，请重试";
          return;
        }
      } catch {
        btn.textContent = "JSON 无效";
        setTimeout(() => { if (btn.isConnected) btn.textContent = "立即套用"; }, 1200);
      }
    });
  }

  function updateHomeUndoButton() {
    const btn = document.getElementById("mtHomeUndoBtn");
    if (!btn) return;
    btn.disabled = homeUndoStack.length === 0;
    btn.title = homeUndoStack.length > 0 ? `撤销上一步排版（还可撤回 ${homeUndoStack.length} 步 · Ctrl+Z）` : "暂无可撤销操作";
  }

  function getHiddenSubMenuEntries(page, hiddenSubs) {
    const out = [];
    for (const it of HOME_SUB_ITEMS) {
      if (hiddenSubs.includes(it.id) && !isWidgetDisabledByModule(it.id)) out.push({ id: it.id, label: it.label });
    }
    for (const ts of TILE_CARD_SPECS) {
      const { btns } = getCardTiles(page, ts);
      for (const b of btns) {
        const id = `${ts.card}.${b.dataset.tileKey}`;
        if (hiddenSubs.includes(id)) {
          const cleanLbl = (b.textContent || "").replace(/×/g, "").trim() || b.dataset.tileKey;
          out.push({ id, label: `${ts.label} · ${cleanLbl}` });
        }
      }
    }
    return out;
  }

  function applyHome() {
    if (document.body.classList.contains("mode-qam")) return;
    installGlobalGuards();
    hydrateFromDiskBackupOnce();
    const page = document.querySelector("#mainView .ac-home");
    const cols = page?.querySelector(".ac-cols");
    const header = page?.querySelector(".mt-home-controls-header");
    if (!page || !cols || !header) {
      if (detachedMeterObserver) { detachedMeterObserver.disconnect(); detachedMeterObserver = null; }
      return;
    }

    const prefs = readHomePrefs();
    const hiddenList = Array.isArray(prefs.hidden) ? prefs.hidden : [];
    const hiddenSubs = readHiddenSubs();
    const st = readHomeCanvas();
    const entry = header.querySelector(".mt-home-layout-entry") || header;

    let toggleBtn = header.querySelector("#btnFreeLayoutToggle");
    if (!toggleBtn) {
      toggleBtn = document.createElement("button");
      toggleBtn.type = "button";
      toggleBtn.id = "btnFreeLayoutToggle";
      toggleBtn.className = "pill-btn small mt-free-toggle-btn";
      toggleBtn.addEventListener("click", () => {
        homeEditing = !homeEditing;
        homeAddOpen = false;
        homeProfileOpen = false;
        homeImportOpen = false;
        closeCardStylePopover();
        applyHome();
      });
      entry.prepend(toggleBtn);
    }
    toggleBtn.textContent = homeEditing ? "完成" : "自由排版";
    toggleBtn.classList.toggle("active", homeEditing);
    toggleBtn.title = homeEditing
      ? "完成并恢复所有按钮正常点击（按 Esc 也可退出）"
      : "自由拖移与缩放卡片、拖出独立小功能卡、自定义组合卡、单卡样式与多套方案";

    ["#mtHomeAddWrap", "#mtHomeNewGroupBtn", "#mtHomeProfileWrap", "#mtHomeUndoBtn", "#mtHomeAlignBtn", "#mtHomeResetBtn"].forEach(sel => header.querySelector(sel)?.remove());

    if (homeEditing) {
      const hiddenSubEntries = getHiddenSubMenuEntries(page, hiddenSubs);
      const hiddenCardIds = Object.keys(HOME_META).filter(id => {
        if (!hiddenList.includes(id)) return false;
        const cardNode = page.querySelector(`[data-home-card="${CSS.escape(id)}"]`);
        return cardNode?.getAttribute("data-mod-hidden") !== "1";
      });
      const hiddenMeterIds = (Array.isArray(prefs.stripHidden) ? prefs.stripHidden : []).filter(mid => !st.detached?.[`meter.${mid}`]);
      const detachedEntries = Object.entries(st.detached || {}).filter(([wid]) => !isWidgetDisabledByModule(wid));
      const hiddenCount = hiddenCardIds.length + hiddenSubEntries.length + hiddenMeterIds.length;

      const addWrap = document.createElement("span");
      addWrap.id = "mtHomeAddWrap";
      addWrap.className = "mt-free-add-wrap";
      const subMenuHtml = hiddenSubEntries.length
        ? `<div class="mt-free-add-sep">已隐藏卡片内功能 (${hiddenSubEntries.length})</div>` +
          hiddenSubEntries.map(it => `<button type="button" class="mt-free-add-item" data-h-sub-restore="${escHtml(it.id)}">👁 ${escHtml(it.label)}<span>恢复</span></button>`).join("")
        : "";
      const metersMenuHtml = hiddenMeterIds.length
        ? `<div class="mt-free-add-sep">已隐藏监控指标 (${hiddenMeterIds.length})</div>` +
          hiddenMeterIds.map(mid => {
            const cell = page.querySelector(`.ac-strip-cell[data-mtp-meter="${CSS.escape(mid)}"]`);
            const lbl = (cell?.querySelector(".ac-strip-k")?.textContent || mid).trim();
            return `<button type="button" class="mt-free-add-item" data-h-meter-restore="${escHtml(mid)}">📈 监控 · ${escHtml(lbl)}<span>恢复</span></button>`;
          }).join("")
        : "";
      const cardsMenuHtml = hiddenCardIds.length
        ? `<div class="mt-free-add-sep">已隐藏卡片 (${hiddenCardIds.length})</div>` +
          hiddenCardIds.map(id => `<button type="button" class="mt-free-add-item" data-h-restore="${escHtml(id)}">${HOME_META[id].ico} ${HOME_META[id].label}<span>添加</span></button>`).join("")
        : `<div class="mt-free-add-empty">全部大卡片均已显示中</div>`;
      const detachedMenuHtml = detachedEntries.length
        ? `<div class="mt-free-add-sep">已拆出独立小卡 (${detachedEntries.length})</div>` +
          detachedEntries.map(([wid, m]) => `<button type="button" class="mt-free-add-item" data-h-dockback="${escHtml(wid)}">↩ ${escHtml(m.label || wid)}<span>归位</span></button>`).join("")
        : "";

      addWrap.innerHTML =
        `<button type="button" class="pill-btn small" id="btnHomeAddCard">+ 添加${hiddenCount ? ` (${hiddenCount})` : ""}</button>` +
        (homeAddOpen ? `<div class="mt-free-add-menu">${cardsMenuHtml + subMenuHtml + metersMenuHtml + detachedMenuHtml}</div>` : "");
      toggleBtn.after(addWrap);

      addWrap.querySelector("#btnHomeAddCard")?.addEventListener("click", (e) => {
        e.stopPropagation();
        homeAddOpen = !homeAddOpen;
        homeProfileOpen = false;
        applyHome();
      });
      addWrap.querySelectorAll("[data-h-restore]").forEach(b => {
        b.addEventListener("click", () => {
          const id = b.dataset.hRestore;
          pushHomeUndo();
          const curPrefs = readHomePrefs();
          const nextHidden = (curPrefs.hidden || []).filter(x => x !== id);
          const curCanvas = readHomeCanvas();
          if (curCanvas.canvasMode && curCanvas.cards[id]) {
            delete curCanvas.cards[id];
            saveHomeCanvas(curCanvas);
          }
          lastRestoredCardId = id;
          commitHomePrefs({ ...curPrefs, hidden: nextHidden }, true);
          homeAddOpen = false;
          if (typeof root.__maxtoolTriggerRender === "function") root.__maxtoolTriggerRender();
          else applyHome();
        });
      });
      addWrap.querySelectorAll("[data-h-sub-restore]").forEach(b => {
        b.addEventListener("click", () => {
          const subId = b.dataset.hSubRestore;
          pushHomeUndo();
          saveHiddenSubs(readHiddenSubs().filter(x => x !== subId));
          homeAddOpen = false;
          applyHome();
        });
      });
      addWrap.querySelectorAll("[data-h-meter-restore]").forEach(b => {
        b.addEventListener("click", () => {
          const mid = b.dataset.hMeterRestore;
          pushHomeUndo();
          const curPrefs = readHomePrefs();
          commitHomePrefs({ ...curPrefs, stripHidden: (curPrefs.stripHidden || []).filter(x => x !== mid) }, true);
          homeAddOpen = false;
          if (typeof root.__maxtoolTriggerRender === "function") root.__maxtoolTriggerRender();
          else applyHome();
        });
      });
      addWrap.querySelectorAll("[data-h-dockback]").forEach(b => {
        b.addEventListener("click", () => {
          homeAddOpen = false;
          dockBackWidget(b.dataset.hDockback);
        });
      });

      const newGroupBtn = document.createElement("button");
      newGroupBtn.type = "button";
      newGroupBtn.id = "mtHomeNewGroupBtn";
      newGroupBtn.className = "pill-btn small";
      newGroupBtn.textContent = "+ 组合卡";
      newGroupBtn.title = "新建一张自定义组合卡片，可把任意小功能/按钮/监控指标拖进去拼装";
      newGroupBtn.addEventListener("click", () => createCustomGroup(cols));
      addWrap.after(newGroupBtn);

      const profWrap = document.createElement("span");
      profWrap.id = "mtHomeProfileWrap";
      profWrap.className = "mt-free-add-wrap";
      profWrap.innerHTML =
        `<button type="button" class="pill-btn small ${homeProfileOpen ? "active" : ""}" id="btnHomeProfiles">方案 ▾</button>` +
        (homeProfileOpen ? buildProfileMenuHtml() : "");
      newGroupBtn.after(profWrap);

      profWrap.querySelector("#btnHomeProfiles")?.addEventListener("click", (e) => {
        e.stopPropagation();
        homeProfileOpen = !homeProfileOpen;
        homeAddOpen = false;
        applyHome();
      });
      if (homeProfileOpen) wireProfileMenuEvents(profWrap);

      const undoBtn = document.createElement("button");
      undoBtn.type = "button";
      undoBtn.id = "mtHomeUndoBtn";
      undoBtn.className = "pill-btn small";
      undoBtn.textContent = "撤销";
      undoBtn.disabled = homeUndoStack.length === 0;
      undoBtn.addEventListener("click", undoHome);
      profWrap.after(undoBtn);
      updateHomeUndoButton();

      const alignBtn = document.createElement("button");
      alignBtn.type = "button";
      alignBtn.id = "mtHomeAlignBtn";
      alignBtn.className = "pill-btn small";
      alignBtn.textContent = "对齐";
      alignBtn.title = "一键吸附网格、对齐相近边缘并消除卡片重叠";
      alignBtn.addEventListener("click", () => {
        const did = tidyAlignHomeCanvas(cols);
        alignBtn.textContent = did ? "已对齐" : "已整齐";
        updateHomeUndoButton();
        setTimeout(() => { if (alignBtn.isConnected) alignBtn.textContent = "对齐"; }, 900);
      });
      undoBtn.after(alignBtn);

      const resetBtn = document.createElement("button");
      resetBtn.type = "button";
      resetBtn.id = "mtHomeResetBtn";
      resetBtn.className = "pill-btn small";
      resetBtn.textContent = "重置";
      resetBtn.title = "恢复默认双栏排版、装回所有拆出小卡并还原隐藏功能（支持撤销）";
      resetBtn.addEventListener("click", () => {
        pushHomeUndo();
        localStorage.removeItem(HOME_KEY);
        localStorage.removeItem(HOME_SUBS_KEY);
        localStorage.removeItem(HOME_SUB_ORDER_KEY);
        localStorage.removeItem(HOME_SUB_POS_KEY);
        const curPrefs = readHomePrefs();
        let restoredPrefs = root.MaxToolHomeLayout?.change
          ? root.MaxToolHomeLayout.change({ ...curPrefs, panel: "layout" }, "restore")
          : { ...curPrefs, layout: "standard", hidden: [], columns: undefined };
        if (root.MaxToolHomeLayout?.change) {
          restoredPrefs = root.MaxToolHomeLayout.change({ ...restoredPrefs, panel: "telemetry" }, "restore");
        }
        commitHomePrefs({ ...restoredPrefs, layout: "standard", hidden: [], stripHidden: [] }, false);
        scheduleDiskBackup();
        homeAddOpen = false;
        homeProfileOpen = false;
        closeCardStylePopover();
        if (typeof root.__maxtoolTriggerRender === "function") root.__maxtoolTriggerRender();
        else applyHome();
      });
      alignBtn.after(resetBtn);
    }

    page.classList.toggle("is-inplace-editing", homeEditing);
    applyHomeSubItems(page, cols, st);
    applyTelemetryStripFreeLayout(page, cols, st);
    applyFreeCanvasLayout(cols, st);

    cols.querySelectorAll("[data-home-card]").forEach(card => {
      const id = card.dataset.homeCard;
      if (!id || id === "telemetry") return;
      if (homeEditing && !card.hidden && card.getAttribute("data-mod-hidden") !== "1") {
        attachHomeInteractions(card, id, cols);
      } else {
        card.querySelectorAll(":scope > .mt-edge, :scope > .mt-card-edit-pills, :scope > .mt-edge-hide, :scope > .mt-scale-pill").forEach(el => el.remove());
      }
    });
    try { root.__maxtoolApplyDisabledModulesUi?.(); } catch {}
  }

  /* ================= QAM Sidebar Scoped Editor (Floating Drag + Per-Card Style + Full Restore + Live RPC) ================= */
  function getActiveQamTab() {
    return document.querySelector("#qamRail .qam-rail-btn.active")?.dataset?.qamTab || "handheld";
  }
  function readQamAll() {
    const r = load(QAM_KEY, {});
    return r.tabs && typeof r.tabs === "object" ? r : { tabs: {} };
  }
  function readQamTab(tabId) {
    const all = readQamAll();
    const r = all.tabs[tabId] || {};
    return {
      order: Array.isArray(r.order) ? r.order : [],
      items: r.items && typeof r.items === "object" ? { ...r.items } : {},
      extras: Array.isArray(r.extras) ? [...r.extras] : [],
      subOrder: r.subOrder && typeof r.subOrder === "object" ? { ...r.subOrder } : {},
      tileOrder: r.tileOrder && typeof r.tileOrder === "object" ? { ...r.tileOrder } : {},
      hiddenSubs: Array.isArray(r.hiddenSubs) ? [...r.hiddenSubs] : [],
      subLabels: r.subLabels && typeof r.subLabels === "object" ? { ...r.subLabels } : {}
    };
  }
  function saveQamTab(tabId, data) {
    const all = readQamAll();
    all.tabs[tabId] = data;
    save(QAM_KEY, all);
    scheduleDiskBackup();
  }

  function getQamCardLabel(sec, id) {
    const titleSpan = sec.querySelector(":scope > .qam-section-title span")?.textContent?.trim();
    if (titleSpan) return titleSpan;
    return QAM_CARD_META[id]?.label || "功能卡片";
  }

  function getQamSubLabel(block, fallbackId) {
    const raw = (block.querySelector(".qam-row-label, .ac-k, label, strong, span")?.textContent || block.textContent || "").replace(/×/g, "").trim();
    return raw ? raw.slice(0, 14) : fallbackId;
  }

  function closeQamStylePopover() {
    activeQamStyleCardId = "";
    document.getElementById("mtQamStylePopover")?.remove();
  }

  function openQamStylePopover(cardId, sec, clientX, clientY) {
    closeQamStylePopover();
    activeQamStyleCardId = cardId;
    const tabId = getActiveQamTab();
    const cur = readQamTab(tabId);
    const cfg = cur.items[cardId] || {};
    const look = ["bare", "solid"].includes(cfg.look) ? cfg.look : "glass";
    const hideHead = !!cfg.hideHead;

    const pop = document.createElement("div");
    pop.id = "mtQamStylePopover";
    pop.className = "mt-card-style-pop";
    pop.innerHTML =
      `<div class="mt-csp-head"><strong>${escHtml(getQamCardLabel(sec, cardId))}</strong><button type="button" class="mt-csp-x" data-qcsp-close>×</button></div>` +
      `<div class="mt-csp-row"><span class="mt-csp-k">标题</span><div class="mt-csp-seg">` +
        `<button type="button" class="pill-btn small ${!hideHead ? "active" : ""}" data-qcsp-head="0">显示</button>` +
        `<button type="button" class="pill-btn small ${hideHead ? "active" : ""}" data-qcsp-head="1">隐藏</button>` +
      `</div></div>` +
      `<div class="mt-csp-row"><span class="mt-csp-k">底纹</span><div class="mt-csp-seg">` +
        `<button type="button" class="pill-btn small ${look === "glass" ? "active" : ""}" data-qcsp-look="glass">默认</button>` +
        `<button type="button" class="pill-btn small ${look === "bare" ? "active" : ""}" data-qcsp-look="bare">无框</button>` +
        `<button type="button" class="pill-btn small ${look === "solid" ? "active" : ""}" data-qcsp-look="solid">高对比</button>` +
      `</div></div>`;
    document.body.appendChild(pop);
    const pr = pop.getBoundingClientRect();
    const ar = sec.getBoundingClientRect();
    const x = Number.isFinite(clientX) ? clientX : ar.right - pr.width;
    const y = Number.isFinite(clientY) ? clientY : ar.top + 28;
    pop.style.left = `${clampInt(x, 6, Math.max(6, window.innerWidth - pr.width - 6))}px`;
    pop.style.top = `${clampInt(y, 6, Math.max(6, window.innerHeight - pr.height - 6))}px`;

    pop.querySelector("[data-qcsp-close]")?.addEventListener("click", closeQamStylePopover);
    pop.querySelectorAll("[data-qcsp-head]").forEach(b => b.addEventListener("click", () => {
      pushQamUndo(tabId);
      const next = readQamTab(tabId);
      next.items[cardId] = { ...(next.items[cardId] || {}), hideHead: b.dataset.qcspHead === "1" };
      saveQamTab(tabId, next);
      applyQam();
      openQamStylePopover(cardId, sec, x, y);
    }));
    pop.querySelectorAll("[data-qcsp-look]").forEach(b => b.addEventListener("click", () => {
      pushQamUndo(tabId);
      const next = readQamTab(tabId);
      next.items[cardId] = { ...(next.items[cardId] || {}), look: b.dataset.qcspLook };
      saveQamTab(tabId, next);
      applyQam();
      openQamStylePopover(cardId, sec, x, y);
    }));
  }

  function ensureQamMiniFace(sec, id, tabId) {
    const label = getQamCardLabel(sec, id);
    const m = QAM_CARD_META[id] || { ico: "◫", stat: () => "" };
    let face = sec.querySelector(":scope > .mt-qam-mini-face");
    if (!face) {
      face = document.createElement("button");
      face.type = "button";
      face.className = "mt-qam-mini-face";
      face.addEventListener("click", (ev) => {
        ev.stopPropagation();
        if (qamEditing) return;
        const cur = readQamTab(tabId);
        cur.items[id] = { ...(cur.items[id] || {}), size: "normal", height: 0 };
        saveQamTab(tabId, cur);
        applyQam();
      });
      sec.appendChild(face);
    }
    face.title = `${label}（点击展开）`;
    face.innerHTML = `<span class="mt-qam-mini-ico">${m.ico || "◫"}</span><span class="mt-qam-mini-lbl">${escHtml(label)}</span><small class="mt-qam-mini-stat">${m.stat ? m.stat() : ""}</small>`;
  }

  function applyQamCardHeightFit(sec, cfg, sz) {
    const blocks = getQamSubBlocks(sec);
    blocks.forEach(el => el.style.removeProperty("zoom"));
    sec.dataset.mtCardLook = ["bare", "solid"].includes(cfg.look) ? cfg.look : "glass";
    sec.dataset.mtCardHideHead = cfg.hideHead ? "1" : "0";
    if (cfg.height > 0 && sz !== "mini") {
      sec.style.height = cfg.height + "px";
      sec.style.flex = "0 0 auto";
      sec.style.overflow = "hidden";
      const availH = Math.max(40, sec.clientHeight - 4);
      const scrollH = sec.scrollHeight;
      if (scrollH > availH + 3) {
        const z = clamp((availH / scrollH) * 0.96, 0.62, 1);
        blocks.forEach(el => { el.style.zoom = z.toFixed(3); });
      }
    } else {
      sec.style.removeProperty("height");
      sec.style.removeProperty("overflow");
      if (sz === "mini") sec.style.flex = "0 0 auto";
      else sec.style.removeProperty("flex");
    }
  }

  function buildQamExtraCard(id) {
    const sec = document.createElement("div");
    sec.className = "qam-section compact-pad qam-extra-card";
    sec.dataset.qamCardId = id;
    const qa = root.__maxtoolQuickAct;
    const st = qa?.getState?.() || {};
    if (id === "extra_locks") {
      sec.innerHTML =
        `<div class="qam-section-title"><span>快捷锁定与任务</span></div>` +
        `<div class="qam-fill-grid-3">` +
          `<button type="button" class="toolbox-tile qam-action-tile ${st.keyboardLocked ? "active" : ""}" data-extra-act="kb"><span>🔒</span><span>${st.keyboardLocked ? "解锁键盘" : "锁键盘"}</span></button>` +
          `<button type="button" class="toolbox-tile qam-action-tile ${st.touchscreenLocked ? "active" : ""}" data-extra-act="touch"><span>✋</span><span>${st.touchscreenLocked ? "解锁触屏" : "锁触屏"}</span></button>` +
          `<button type="button" class="toolbox-tile qam-action-tile" data-extra-act="taskmgr"><span>📊</span><span>任务管理</span></button>` +
        `</div>`;
      sec.querySelector('[data-extra-act="kb"]')?.addEventListener("click", () => {
        if (root.__maxtoolQuickAct?.toggleKeyboardLock) root.__maxtoolQuickAct.toggleKeyboardLock();
        else document.getElementById("btnQamKeyboardLock")?.click();
      });
      sec.querySelector('[data-extra-act="touch"]')?.addEventListener("click", () => {
        if (root.__maxtoolQuickAct?.toggleTouchscreenLock) root.__maxtoolQuickAct.toggleTouchscreenLock();
        else document.getElementById("btnQamTouchscreenLock")?.click();
      });
      sec.querySelector('[data-extra-act="taskmgr"]')?.addEventListener("click", () => {
        if (root.__maxtoolQuickAct?.openTaskManager) root.__maxtoolQuickAct.openTaskManager();
        else try { window.chrome?.webview?.postMessage({ type: "rpc", method: "openTaskManager", params: { toggleIfOpen: true } }); } catch {}
      });
    } else if (id === "extra_scenes") {
      sec.innerHTML =
        `<div class="qam-section-title"><span>快速性能切档</span></div>` +
        `<div class="qam-fill-grid-3" style="grid-template-columns:repeat(4,minmax(0,1fr));">` +
          [15, 35, 60, 80].map(w => `<button type="button" class="toolbox-tile qam-action-tile ${st.watts === w ? "active" : ""}" data-extra-tdp="${w}"><span>${w}W</span></button>`).join("") +
        `</div>`;
      sec.querySelectorAll("[data-extra-tdp]").forEach(btn => {
        btn.addEventListener("click", () => {
          const w = Number(btn.dataset.extraTdp);
          if (root.__maxtoolQuickAct?.setTdp) root.__maxtoolQuickAct.setTdp(w);
          else document.querySelector(`[data-tdp-watt="${w}"]`)?.click();
        });
      });
    }
    return sec;
  }

  function startQamCardFloatDrag(ev, sec, body) {
    ev.preventDefault();
    ev.stopPropagation();
    const curTab = getActiveQamTab();
    pushQamUndo(curTab);
    beginDrag();
    const scrollBox = body.closest("#mainView") || body;
    const qz = parseFloat(body.style.zoom) || 1;
    const rect = sec.getBoundingClientRect();
    const grabOffsetY = ev.clientY - rect.top;

    const ph = document.createElement("div");
    ph.className = "mt-qam-placeholder";
    ph.style.height = Math.round(rect.height / qz) + "px";
    sec.after(ph);

    sec.classList.add("mt-qam-floating-card");
    sec.style.setProperty("position", "fixed", "important");
    sec.style.setProperty("left", Math.round(rect.left / qz) + "px", "important");
    sec.style.setProperty("top", Math.round(rect.top / qz) + "px", "important");
    sec.style.setProperty("width", Math.round(rect.width / qz) + "px", "important");
    sec.style.setProperty("z-index", "9999", "important");
    sec.style.setProperty("pointer-events", "none", "important");

    let scrollRaf = 0;
    let lastClientY = ev.clientY;

    const repositionPlaceholder = (cy) => {
      const siblings = [...body.querySelectorAll(":scope > .qam-section")].filter(el => el !== sec && !el.hidden);
      let placed = false;
      for (const sib of siblings) {
        const sr = sib.getBoundingClientRect();
        if (cy < sr.top + sr.height / 2) {
          if (ph.nextElementSibling !== sib) sib.before(ph);
          placed = true;
          break;
        }
      }
      if (!placed && siblings.length) {
        const last = siblings[siblings.length - 1];
        if (last.nextElementSibling !== ph) last.after(ph);
      }
    };

    const autoScrollLoop = () => {
      scrollRaf = 0;
      const sr = scrollBox.getBoundingClientRect();
      let delta = 0;
      if (lastClientY < sr.top + 48) delta = -10;
      else if (lastClientY > sr.bottom - 48) delta = 10;
      if (delta !== 0) {
        scrollBox.scrollTop += delta;
        repositionPlaceholder(lastClientY);
        scrollRaf = requestAnimationFrame(autoScrollLoop);
      }
    };

    const onMove = (e) => {
      if (!sec.isConnected || !body.isConnected) { onUp(); return; }
      lastClientY = e.clientY;
      sec.style.setProperty("top", Math.round((e.clientY - grabOffsetY) / qz) + "px", "important");
      repositionPlaceholder(e.clientY);
      if (!scrollRaf) {
        const sr = scrollBox.getBoundingClientRect();
        if (e.clientY < sr.top + 48 || e.clientY > sr.bottom - 48) {
          scrollRaf = requestAnimationFrame(autoScrollLoop);
        }
      }
    };

    const onUp = () => {
      window.removeEventListener("pointermove", onMove);
      window.removeEventListener("pointerup", onUp);
      window.removeEventListener("pointercancel", onUp);
      endDrag();
      if (scrollRaf) { cancelAnimationFrame(scrollRaf); scrollRaf = 0; }
      sec.classList.remove("mt-qam-floating-card");
      ["position", "left", "top", "width", "z-index", "pointer-events"].forEach(p => sec.style.removeProperty(p));
      if (ph.isConnected) ph.replaceWith(sec);
      if (!body.isConnected) return;
      const cur = readQamTab(curTab);
      cur.order = [...body.querySelectorAll(":scope > .qam-section")].map(s => s.dataset.qamCardId);
      saveQamTab(curTab, cur);
    };

    window.addEventListener("pointermove", onMove);
    window.addEventListener("pointerup", onUp);
    window.addEventListener("pointercancel", onUp);
  }

  function getQamSubBlocks(sec) {
    return [...sec.children].filter(el =>
      !el.classList.contains("mt-qam-card-ctrl") &&
      !el.classList.contains("mt-qam-mini-face") &&
      !el.classList.contains("mt-qam-edge-s") &&
      !el.classList.contains("mt-scale-pill") &&
      !el.classList.contains("qam-section-title")
    );
  }

  function applyQamSubDragAndOrder(sec, cardId, tabId, st) {
    const blocks = getQamSubBlocks(sec);
    blocks.forEach((b, idx) => { if (!b.dataset.qamSubKey) b.dataset.qamSubKey = `${cardId}_s${idx}`; });

    const saved = st.subOrder[cardId];
    if (Array.isArray(saved) && saved.length && blocks.length > 1) {
      const map = new Map(blocks.map(b => [b.dataset.qamSubKey, b]));
      for (const k of saved) { const el = map.get(k); if (el) sec.appendChild(el); }
      const mf = sec.querySelector(":scope > .mt-qam-mini-face"); if (mf) sec.appendChild(mf);
      const ed = sec.querySelector(":scope > .mt-qam-edge-s"); if (ed) sec.appendChild(ed);
    }

    blocks.forEach(b => {
      const subId = b.dataset.qamSubKey;
      const isHid = st.hiddenSubs.includes(subId);
      if (isHid) b.setAttribute("data-sub-hidden", "1");
      else b.removeAttribute("data-sub-hidden");
      b.classList.toggle("mt-qam-sub-editable", qamEditing && !isHid);
      b.querySelector(":scope > .mt-sub-hide")?.remove();
      if (qamEditing && !isHid) {
        const subLbl = getQamSubLabel(b, subId);
        const hb = document.createElement("button");
        hb.type = "button";
        hb.className = "mt-sub-hide";
        hb.textContent = "×";
        hb.title = `隐藏「${subLbl}」（可在顶部 + 添加 随时恢复）`;
        hb.addEventListener("click", (ev) => {
          ev.stopPropagation();
          ev.preventDefault();
          pushQamUndo(tabId);
          const cur = readQamTab(tabId);
          if (!cur.hiddenSubs.includes(subId)) cur.hiddenSubs.push(subId);
          cur.subLabels[subId] = `${getQamCardLabel(sec, cardId)} · ${subLbl}`;
          saveQamTab(tabId, cur);
          applyQam();
        });
        b.appendChild(hb);

        if (!b.dataset.mtQamSubWired) {
          b.dataset.mtQamSubWired = "1";
          b.addEventListener("pointerdown", (ev) => {
            if (!qamEditing || ev.target.closest(".mt-sub-hide, .mt-qam-tile-editable")) return;
            startSiblingDrag(
              ev,
              b,
              () => getQamSubBlocks(sec),
              (targetBlock, after) => {
                pushQamUndo(tabId);
                if (after) targetBlock.after(b);
                else targetBlock.before(b);
                const cur = readQamTab(tabId);
                cur.subOrder[cardId] = getQamSubBlocks(sec).map(x => x.dataset.qamSubKey);
                saveQamTab(tabId, cur);
              }
            );
          });
        }
      }
    });

    sec.querySelectorAll(".qam-fill-grid-2, .qam-fill-grid-3, .qam-quick-grid").forEach((grid, gIdx) => {
      const gridKey = `${cardId}_g${gIdx}`;
      const tiles = [...grid.querySelectorAll(":scope > button")];
      tiles.forEach((t, idx) => { if (!t.dataset.qTileKey) t.dataset.qTileKey = t.id || t.dataset.toolbox || `qt${idx}`; });
      const savedT = st.tileOrder[gridKey];
      if (Array.isArray(savedT) && savedT.length) {
        const map = new Map(tiles.map(t => [t.dataset.qTileKey, t]));
        for (const k of savedT) { const el = map.get(k); if (el) grid.appendChild(el); }
      }
      tiles.forEach(t => {
        t.classList.toggle("mt-qam-tile-editable", qamEditing);
        if (qamEditing && !t.dataset.mtQTileWired) {
          t.dataset.mtQTileWired = "1";
          t.addEventListener("pointerdown", (ev) => {
            if (!qamEditing || (ev.button !== 0 && ev.pointerType === "mouse")) return;
            startSiblingDrag(
              ev,
              t,
              () => [...grid.querySelectorAll(":scope > button")],
              (targetTile) => {
                pushQamUndo(tabId);
                const p = targetTile.parentElement;
                const ph = document.createElement("span");
                p.insertBefore(ph, targetTile);
                p.insertBefore(targetTile, t);
                p.insertBefore(t, ph);
                ph.remove();
                const cur = readQamTab(tabId);
                cur.tileOrder[gridKey] = [...grid.querySelectorAll(":scope > button")].map(x => x.dataset.qTileKey);
                saveQamTab(tabId, cur);
              },
              true
            );
          });
        }
      });
    });
  }

  function ensureQamDelegatedClick() {
    if (root.__mtQamEditDelegated) return;
    const mv = document.getElementById("mainView");
    if (!mv) return;
    root.__mtQamEditDelegated = true;
    mv.addEventListener("click", (ev) => {
      const btn = ev.target?.closest?.(".mt-qam-card-ctrl [data-qact]");
      if (!btn) return;
      ev.stopPropagation();
      const sec = btn.closest(".qam-section");
      const body = mv.querySelector(".qam-body");
      if (!sec || !body) return;
      const id = sec.dataset.qamCardId;
      if (!id) return;
      const act = btn.dataset.qact;
      if (act === "style") {
        openQamStylePopover(id, sec);
        return;
      }
      const curTab = getActiveQamTab();
      pushQamUndo(curTab);
      const cur = readQamTab(curTab);
      const curIds = [...body.querySelectorAll(":scope > .qam-section")].map(s => s.dataset.qamCardId);
      const i = curIds.indexOf(id);
      if (act === "up" && i > 0) {
        cur.order = curIds;
        [cur.order[i - 1], cur.order[i]] = [cur.order[i], cur.order[i - 1]];
      } else if (act === "down" && i >= 0 && i < curIds.length - 1) {
        cur.order = curIds;
        [cur.order[i + 1], cur.order[i]] = [cur.order[i], cur.order[i + 1]];
      } else if (act === "size") {
        const prev = cur.items[id]?.size || "normal";
        const next = prev === "normal" ? "compact" : prev === "compact" ? "mini" : "normal";
        cur.items[id] = { ...(cur.items[id] || {}), size: next, height: 0 };
      } else if (act === "hide") {
        if (id.startsWith("extra_")) {
          cur.extras = cur.extras.filter(x => x !== id);
          sec.remove();
        } else {
          cur.items[id] = { ...(cur.items[id] || {}), hidden: !cur.items[id]?.hidden };
        }
      }
      saveQamTab(curTab, cur);
      applyQam();
    });
  }

  function applyQam() {
    if (!document.body.classList.contains("mode-qam")) return;
    installGlobalGuards();
    ensureQamDelegatedClick();
    const body = document.querySelector("#mainView .qam-body");
    if (!body) return;

    const footBtn = document.getElementById("btnQamFreeEdit");
    if (footBtn && !footBtn.dataset.mtWired) {
      footBtn.dataset.mtWired = "1";
      footBtn.addEventListener("click", () => {
        qamEditing = !qamEditing;
        qamAddOpen = false;
        closeQamStylePopover();
        applyQam();
        window.dispatchEvent(new Event("resize"));
      });
    }
    if (footBtn) {
      footBtn.textContent = qamEditing ? "完成" : "排版";
      footBtn.classList.toggle("active", qamEditing);
    }

    body.classList.toggle("is-qam-editing", qamEditing);
    const tabId = getActiveQamTab();
    const st = readQamTab(tabId);

    for (const exId of st.extras) {
      body.querySelector(`[data-qam-card-id="${exId}"]`)?.remove();
      body.appendChild(buildQamExtraCard(exId));
    }

    const sections = [...body.querySelectorAll(":scope > .qam-section")];
    sections.forEach((sec, idx) => {
      if (!sec.dataset.qamCardId) sec.dataset.qamCardId = `sec${idx}`;
    });

    if (st.order.length) {
      const map = new Map(sections.map(s => [s.dataset.qamCardId, s]));
      for (const id of st.order) { const el = map.get(id); if (el) body.appendChild(el); }
    }

    const sizeLbl = { normal: "标准", compact: "紧凑", mini: "精简" };
    const hiddenCards = [];
    body.querySelectorAll(":scope > .qam-section").forEach(sec => {
      const id = sec.dataset.qamCardId;
      const cfg = st.items[id] || { size: "normal", hidden: false };
      const sz = sizeLbl[cfg.size] ? cfg.size : "normal";
      if (cfg.hidden) hiddenCards.push({ id, label: getQamCardLabel(sec, id) });
      sec.hidden = !!cfg.hidden && !qamEditing;
      sec.classList.toggle("is-qam-hidden-edit", !!cfg.hidden && qamEditing);
      sec.dataset.qamSize = sz;
      ensureQamMiniFace(sec, id, tabId);
      applyQamSubDragAndOrder(sec, id, tabId, st);
      applyQamCardHeightFit(sec, cfg, sz);

      if (qamEditing) {
        let ctrl = sec.querySelector(":scope > .mt-qam-card-ctrl");
        if (!ctrl) {
          ctrl = document.createElement("div");
          ctrl.className = "mt-qam-card-ctrl";
          sec.prepend(ctrl);
        }
        const szCls = sz === "compact" ? " is-compact" : sz === "mini" ? " is-mini" : "";
        ctrl.innerHTML =
          `<span class="mt-qam-ctrl-drag" title="按住上下拖动整张卡片"><span class="mt-sub-grip">⋮⋮</span><span class="mt-qam-ctrl-name">${escHtml(getQamCardLabel(sec, id))}</span></span>` +
          `<button type="button" class="mt-free-btn" data-qact="up" title="上移">↑</button>` +
          `<button type="button" class="mt-free-btn" data-qact="down" title="下移">↓</button>` +
          `<button type="button" class="mt-free-btn is-lbl${szCls}" data-qact="size" title="切换 标准 / 紧凑 / 精简">${sizeLbl[sz]}</button>` +
          `<button type="button" class="mt-free-btn" data-qact="style" title="单卡样式（隐藏标题 / 无框）">⚙</button>` +
          `<button type="button" class="mt-free-btn is-hide" data-qact="hide" title="${cfg.hidden ? "恢复显示" : "隐藏此卡片"}">${cfg.hidden ? "↺" : "×"}</button>`;

        ctrl.querySelector(".mt-qam-ctrl-drag")?.addEventListener("pointerdown", (ev) => {
          startQamCardFloatDrag(ev, sec, body);
        });

        let bEdge = sec.querySelector(":scope > .mt-qam-edge-s");
        if (!bEdge) {
          bEdge = document.createElement("div");
          bEdge.className = "mt-qam-edge-s";
          bEdge.title = "上下拖动调整卡片高度 · 双击还原自动高度";
          bEdge.addEventListener("dblclick", (ev) => {
            ev.preventDefault();
            ev.stopPropagation();
            const curTab = getActiveQamTab();
            pushQamUndo(curTab);
            const cur = readQamTab(curTab);
            cur.items[id] = { ...(cur.items[id] || {}), height: 0, size: "normal" };
            saveQamTab(curTab, cur);
            applyQam();
          });
          bEdge.addEventListener("pointerdown", (ev) => {
            ev.preventDefault();
            ev.stopPropagation();
            const curTab = getActiveQamTab();
            pushQamUndo(curTab);
            beginDrag();
            const qz = parseFloat(body.style.zoom) || 1;
            const startY = ev.clientY, startH = sec.getBoundingClientRect().height / qz;
            const cur = readQamTab(curTab);
            const onMove = (e) => {
              if (!sec.isConnected) { onUp(); return; }
              const nextH = clampInt(startH + (e.clientY - startY) / qz, 46, 520);
              const nextSz = nextH <= 56 ? "mini" : "normal";
              cur.items[id] = { ...(cur.items[id] || {}), height: nextSz === "mini" ? 0 : nextH, size: nextSz };
              sec.dataset.qamSize = nextSz;
              applyQamCardHeightFit(sec, cur.items[id], nextSz);
              showScalePill(sec, nextSz === "mini" ? "精简图标" : `高度 ${nextH}px`);
            };
            const onUp = () => {
              window.removeEventListener("pointermove", onMove);
              window.removeEventListener("pointerup", onUp);
              window.removeEventListener("pointercancel", onUp);
              endDrag();
              if (!sec.isConnected) return;
              hideScalePill(sec);
              saveQamTab(curTab, cur);
              applyQam();
            };
            window.addEventListener("pointermove", onMove);
            window.addEventListener("pointerup", onUp);
            window.addEventListener("pointercancel", onUp);
          });
          sec.appendChild(bEdge);
        }
      } else {
        sec.querySelector(":scope > .mt-qam-card-ctrl")?.remove();
        sec.querySelector(":scope > .mt-qam-edge-s")?.remove();
        hideScalePill(sec);
      }
    });

    const allBars = [...body.querySelectorAll(".mt-qam-edit-bar, .mt-free-toolbar.is-qam")];
    if (qamEditing) {
      let qBar = allBars.shift() || null;
      allBars.forEach(el => el.remove());
      if (!qBar) {
        qBar = document.createElement("div");
        qBar.className = "mt-free-toolbar is-qam mt-qam-edit-bar";
        body.prepend(qBar);
      }
      const hiddenSubCount = st.hiddenSubs.length;
      const restoreTotal = hiddenCards.length + hiddenSubCount;
      const hiddenCardHtml = hiddenCards.length
        ? `<div class="mt-free-add-sep">已隐藏卡片 (${hiddenCards.length})</div>` +
          hiddenCards.map(c => `<button type="button" class="mt-free-add-item" data-qam-restore-card="${escHtml(c.id)}">👁 ${escHtml(c.label)}<span>恢复</span></button>`).join("")
        : "";
      const hiddenSubHtml = hiddenSubCount
        ? `<div class="mt-free-add-sep">已隐藏小项 (${hiddenSubCount})</div>` +
          st.hiddenSubs.map(sid => `<button type="button" class="mt-free-add-item" data-qam-restore-sub="${escHtml(sid)}">👁 ${escHtml(st.subLabels[sid] || sid)}<span>恢复</span></button>`).join("")
        : "";
      const extraHtml =
        `<div class="mt-free-add-sep">扩展快捷卡片</div>` +
        QAM_EXTRA_CARDS.map(c => {
          const added = st.extras.includes(c.id);
          return `<button type="button" class="mt-free-add-item ${added ? "is-shown" : ""}" data-qam-add="${c.id}">${c.ico} ${c.label}<span>${added ? "已添加" : "添加"}</span></button>`;
        }).join("");

      qBar.innerHTML =
        `<div class="mt-free-add-wrap">` +
          `<button type="button" class="pill-btn small" id="btnQamAddCard">+ 添加${restoreTotal ? ` (${restoreTotal})` : ""}</button>` +
          (qamAddOpen ? `<div class="mt-free-add-menu">${hiddenCardHtml + hiddenSubHtml + extraHtml}</div>` : "") +
        `</div>` +
        `<button type="button" class="pill-btn small" id="btnQamFreeUndo" ${qamUndoStack.length === 0 ? "disabled" : ""}>撤销</button>` +
        `<button type="button" class="pill-btn small" id="btnQamFreeReset">重置</button>`;

      qBar.querySelector("#btnQamAddCard")?.addEventListener("click", (e) => {
        e.stopPropagation();
        qamAddOpen = !qamAddOpen;
        applyQam();
      });
      qBar.querySelectorAll("[data-qam-restore-card]").forEach(b => {
        b.addEventListener("click", () => {
          const curTab = getActiveQamTab();
          pushQamUndo(curTab);
          const cur = readQamTab(curTab);
          const cid = b.dataset.qamRestoreCard;
          cur.items[cid] = { ...(cur.items[cid] || {}), hidden: false };
          saveQamTab(curTab, cur);
          qamAddOpen = false;
          applyQam();
        });
      });
      qBar.querySelectorAll("[data-qam-restore-sub]").forEach(b => {
        b.addEventListener("click", () => {
          const curTab = getActiveQamTab();
          pushQamUndo(curTab);
          const cur = readQamTab(curTab);
          const sid = b.dataset.qamRestoreSub;
          cur.hiddenSubs = cur.hiddenSubs.filter(x => x !== sid);
          saveQamTab(curTab, cur);
          qamAddOpen = false;
          applyQam();
        });
      });
      qBar.querySelectorAll("[data-qam-add]").forEach(b => {
        b.addEventListener("click", () => {
          const curTab = getActiveQamTab();
          pushQamUndo(curTab);
          const cur = readQamTab(curTab);
          if (!cur.extras.includes(b.dataset.qamAdd)) cur.extras.push(b.dataset.qamAdd);
          saveQamTab(curTab, cur);
          qamAddOpen = false;
          applyQam();
        });
      });
      qBar.querySelector("#btnQamFreeUndo")?.addEventListener("click", undoQam);
      qBar.querySelector("#btnQamFreeReset")?.addEventListener("click", () => {
        const curTab = getActiveQamTab();
        pushQamUndo(curTab);
        const all = readQamAll();
        delete all.tabs[curTab];
        save(QAM_KEY, all);
        scheduleDiskBackup();
        qamAddOpen = false;
        closeQamStylePopover();
        body.querySelectorAll(".qam-extra-card").forEach(el => el.remove());
        if (typeof root.__maxtoolTriggerRender === "function") root.__maxtoolTriggerRender();
      });
    } else {
      allBars.forEach(el => el.remove());
    }
    try { root.__maxtoolScheduleQamFit?.(); } catch {}
  }

  function apply() {
    hydrateFromDiskBackupOnce();
    try { applyHome(); } catch {}
    try { applyQam(); } catch {}
  }

  root.MaxToolFreeLayout = Object.freeze({
    apply,
    applyHome,
    applyQam,
    isDragging,
    detachWidgetToCanvas,
    dockBackWidget,
    createCustomGroup,
    applyBuiltinPreset,
    captureFullHomeBundle,
    applyFullHomeBundle,
    scheduleDiskBackup,
    prepareVerifiedLayout,
    flushVerifiedLayoutBackup,
    hydrateFromDiskBackupOnce
  });
})(typeof window === "object" ? window : globalThis);
