// Original MaxTool presentation only: no hardware, settings RPC, or timers.
// v2: unified top telemetry strip editor (icons + numbered order + equal grid) and customizable 2-column/1-column card ordering across compact/standard/deep layouts.
(function (root) {
  "use strict";
  const KEY_V1 = "maxTool.homePresentation.v1";
  const KEY_V2 = "maxTool.homePresentation.v2";
  const MIN_VISIBLE_METERS = 4;

  const layouts = [
    ["compact", "精简", "Compact", "居中单列按你设定的 ①→⑥ 顺序排列，风扇曲线保持舒展比例，适合窄窗与竖屏。", "Centered single column ordered by your custom sequence."],
    ["standard", "标准", "Standard", "顶部单排等宽监控带 + 下方左右平衡双栏，可自由调整每栏卡片顺序或左右换栏。", "Single-row equal-width telemetry strip above balanced two-column controls."],
    ["deep", "深度", "Detailed", "顶部监控展开为双排大号等宽读数卡 + 下方双栏控制，风扇曲线锁定舒适高度不压扁。", "Two-row expanded equal-width telemetry tiles above balanced two-column controls."]
  ];

  const DEFAULT_COLUMNS = [
    ["power", "osd", "av", "toolbox", "egpu", "quickapps", "asusrog"],
    ["fan", "peripherals", "quickinput", "charge", "display", "eco", "enhance", "framegen", "cpupower"]
  ];

  const OPTIONAL_DEFAULT_HIDDEN = ["egpu", "framegen", "quickapps", "cpupower", "asusrog"];

  const DEVICE_PRESETS = Object.freeze({
    handheld: {
      id: "handheld",
      zh: "掌机",
      en: "Handheld",
      desc: "保留功耗、风扇、亮度、悬浮窗、电池保护与手柄轮盘。",
      layout: "standard",
      columns: [
        ["power", "osd", "av", "toolbox", "egpu", "quickapps", "asusrog"],
        ["fan", "peripherals", "quickinput", "charge", "display", "eco", "enhance", "framegen", "cpupower"]
      ],
      hidden: ["egpu", "framegen", "quickapps", "cpupower", "asusrog"],
      stripHidden: []
    },
    laptop: {
      id: "laptop",
      zh: "笔记本",
      en: "Laptop",
      desc: "保留插拔电功耗、风扇、电池保护与省电待机，默认收起手柄轮盘。",
      layout: "standard",
      columns: [
        ["power", "osd", "av", "toolbox", "asusrog", "egpu", "quickapps"],
        ["fan", "peripherals", "charge", "eco", "display", "quickinput", "enhance", "framegen", "cpupower"]
      ],
      hidden: ["quickinput", "enhance", "egpu", "framegen", "quickapps", "cpupower", "asusrog"],
      stripHidden: []
    },
    desktop: {
      id: "desktop",
      zh: "台式电脑",
      en: "Desktop",
      desc: "隐藏电池保护、省电待机等移动项，突出性能调度、风扇与悬浮窗。",
      layout: "standard",
      columns: [
        ["power", "osd", "av", "toolbox", "framegen", "egpu", "quickapps"],
        ["fan", "peripherals", "cpupower", "display", "charge", "eco", "quickinput", "enhance", "asusrog"]
      ],
      hidden: ["charge", "eco", "quickinput", "display", "enhance", "egpu", "quickapps", "asusrog"],
      stripHidden: ["acBatPw"]
    }
  });

  function buildDevicePresetPrefs(presetId, options) {
    const p = DEVICE_PRESETS[presetId] || DEVICE_PRESETS.handheld;
    const opts = options || {};
    const hiddenSet = new Set(p.hidden);
    if (opts.isAsus === true) hiddenSet.delete("asusrog");
    if (opts.useGamepad === true) hiddenSet.delete("quickinput");
    if (opts.useGamepad === false) hiddenSet.add("quickinput");
    if (opts.useEgpu === true) hiddenSet.delete("egpu");
    if (opts.useEgpu === false) hiddenSet.add("egpu");
    return {
      v: 2,
      layout: p.layout,
      columns: p.columns.map(c => [...c]),
      hidden: cleanHidden([...hiddenSet]),
      stripOrder: [...DEFAULT_STRIP_ORDER],
      stripHidden: [...p.stripHidden],
      devicePreset: p.id
    };
  }

  const BODY_CARD_IDS = ["power", "charge", "display", "fan", "peripherals", "osd", "quickinput", "av", "toolbox", "eco", "enhance", "egpu", "framegen", "quickapps", "cpupower", "asusrog"];

  const cards = [
    ["power", "功耗与性能", "Power & performance", "bolt"],
    ["charge", "电池保护", "Charge protection", "battery"],
    ["display", "快捷锁定与工具", "Locks & quick tools", "screen"],
    ["fan", "风扇与散热", "Cooling & fans", "fan"],
    ["peripherals", "外设电量", "Peripheral battery", "battery"],
    ["osd", "监控悬浮窗", "Monitoring overlay", "hud"],
    ["quickinput", "快捷轮盘与手柄", "Wheel & virtual pad", "pad"],
    ["av", "影音与显示", "Audio & display", "av"],
    ["toolbox", "快捷工具箱", "Quick toolbox", "tool"],
    ["eco", "省电与待机", "Eco & sleep guard", "eco"],
    ["enhance", "沉浸与加速", "Haptics & boost", "spark"],
    ["egpu", "显卡坞与独显", "eGPU & dGPU", "gpu"],
    ["framegen", "内置插帧与游戏", "Frame gen & game", "fps"],
    ["quickapps", "自定义快捷程序", "Custom quick apps", "grid"],
    ["cpupower", "软关核与 CPU 降压", "Core parking & UV", "cpu"],
    ["asusrog", "华硕 ROG 专属", "ASUS ROG exclusive", "boost"],
    ["telemetry", "顶部实时监控", "Top live telemetry", "pulse"]
  ];

  const METERS = [
    ["mtHomeFps", 120, "fps", "perf", "帧率", "FPS", "fps", "画面"],
    ["acCpuUse", 100, "load", "perf", "CPU占用", "CPU usage", "cpu", "处理器"],
    ["acGpuUse", 100, "load", "perf", "GPU占用", "GPU usage", "gpu", "显卡"],
    ["acCpuTemp", 100, "temp", "perf", "CPU温度", "CPU temp", "temp", "散热"],
    ["acSetTdp", 120, "power", "power", "设定上限", "TDP limit", "limit", "供电"],
    ["acSysPw", 120, "power", "power", "实时功耗", "Live Power", "bolt", "供电"],
    ["acDrawPw", 140, "power", "power", "整机功耗", "System draw", "plug", "供电"],
    ["acBatPw", 100, "power", "power", "电池功率", "Battery W", "battery", "供电"],
    ["acCpuClk", 5500, "clock", "thermal", "CPU频率", "CPU clock", "wave", "处理器"],
    ["acCpuBoost", 0, "state", "thermal", "睿频", "CPU boost", "boost", "处理器"],
    ["acFanMode", 0, "state", "thermal", "风扇方案", "Fan mode", "curve", "散热"],
    ["acFanRpm", 5000, "fan", "thermal", "风扇转速", "Fan RPM", "fan", "散热"]
  ];

  const DEFAULT_STRIP_ORDER = METERS.map(m => m[0]);

  const ICONS = {
    bolt: '<svg viewBox="0 0 16 16" width="12" height="12" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><polygon points="9 1.5 3 9 8 9 7 14.5 13 7 8 7 9 1.5"/></svg>',
    battery: '<svg viewBox="0 0 16 16" width="12" height="12" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="1.5" y="4.5" width="11.5" height="7" rx="1.6"/><path d="M14.5 6.8v2.4M4.5 8h5"/></svg>',
    screen: '<svg viewBox="0 0 16 16" width="12" height="12" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="2" y="2.5" width="12" height="8.5" rx="1.5"/><path d="M5.5 13.5h5M8 11v2.5"/></svg>',
    fan: '<svg viewBox="0 0 16 16" width="12" height="12" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><circle cx="8" cy="8" r="1.7"/><path d="M8 6.3c0-2.5 1.7-4.3 3.3-3.5 1.1.6.7 2.5-1.6 3.7M9.7 8c2.5 0 4.3 1.7 3.5 3.3-.6 1.1-2.5.7-3.7-1.6M8 9.7c0 2.5-1.7 4.3-3.3 3.5-1.1-.6-.7-2.5 1.6-3.7M6.3 8c-2.5 0-4.3-1.7-3.5-3.3.6-1.1 2.5-.7 3.7 1.6"/></svg>',
    hud: '<svg viewBox="0 0 16 16" width="12" height="12" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="1.8" y="3" width="12.4" height="10" rx="1.8"/><path d="M4.5 6.2h7M4.5 9.6h4.5"/></svg>',
    pad: '<svg viewBox="0 0 16 16" width="12" height="12" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="1.8" y="4.2" width="12.4" height="7.6" rx="3"/><path d="M4.6 8h2.4M5.8 6.8v2.4"/><circle cx="10.4" cy="7.3" r="0.7" fill="currentColor"/><circle cx="11.8" cy="8.7" r="0.7" fill="currentColor"/></svg>',
    pulse: '<svg viewBox="0 0 16 16" width="12" height="12" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><polyline points="1.5 8.5 4.5 8.5 6.3 3.5 9.2 12.5 11.2 8.5 14.5 8.5"/></svg>',
    fps: '<svg viewBox="0 0 16 16" width="11" height="11" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="1.8" y="3" width="12.4" height="10" rx="1.8"/><polygon points="6.6 5.8 10.6 8 6.6 10.2 6.6 5.8"/></svg>',
    cpu: '<svg viewBox="0 0 16 16" width="11" height="11" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="4" y="4" width="8" height="8" rx="1.4"/><path d="M6.2 1.8v2.2M9.8 1.8v2.2M6.2 12v2.2M9.8 12v2.2M1.8 6.2H4M1.8 9.8H4M12 6.2h2.2M12 9.8h2.2"/></svg>',
    gpu: '<svg viewBox="0 0 16 16" width="11" height="11" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="2" y="4" width="12" height="8" rx="1.5"/><circle cx="6" cy="8" r="1.8"/><path d="M10 6.5h2M10 9.5h2"/></svg>',
    temp: '<svg viewBox="0 0 16 16" width="11" height="11" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M9.5 9.2V3.6a1.5 1.5 0 0 0-3 0v5.6a2.8 2.8 0 1 0 3 0Z"/></svg>',
    limit: '<svg viewBox="0 0 16 16" width="11" height="11" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M3 3.2h10M8 5.5v7.3M5.3 8.2 8 5.5l2.7 2.7"/></svg>',
    plug: '<svg viewBox="0 0 16 16" width="11" height="11" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M5.5 2.2v3.3M10.5 2.2v3.3M3.8 5.5h8.4v2.3a4.2 4.2 0 0 1-8.4 0V5.5ZM8 12v2.2"/></svg>',
    wave: '<svg viewBox="0 0 16 16" width="11" height="11" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M1.8 8c1.5-3.5 3-3.5 4.5 0s3 3.5 4.5 0 2.2-2.2 3.4 0"/></svg>',
    boost: '<svg viewBox="0 0 16 16" width="11" height="11" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M8 2.2 12.5 7H9.6v6.8H6.4V7H3.5L8 2.2Z"/></svg>',
    curve: '<svg viewBox="0 0 16 16" width="11" height="11" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M2.2 12.8c3.6 0 4.6-2.4 6.3-5.2 1.2-2 2.6-3.8 5.3-4.2"/><circle cx="8.5" cy="7.6" r="1.4"/></svg>',
    grid: '<svg viewBox="0 0 16 16" width="12" height="12" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="2" y="2" width="5" height="5" rx="1.2"/><rect x="9" y="2" width="5" height="5" rx="1.2"/><rect x="2" y="9" width="5" height="5" rx="1.2"/><rect x="9" y="9" width="5" height="5" rx="1.2"/></svg>',
    av: '<svg viewBox="0 0 16 16" width="12" height="12" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M2.5 6.2h2.4l3.1-2.7v9l-3.1-2.7H2.5z"/><path d="M10.7 5.7a3.2 3.2 0 0 1 0 4.6M12.6 3.9a5.8 5.8 0 0 1 0 8.2"/></svg>',
    tool: '<svg viewBox="0 0 16 16" width="12" height="12" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M9.8 2.8a3.2 3.2 0 0 0-3.9 4.2l-3.3 3.3a1.2 1.2 0 0 0 1.7 1.7l3.3-3.3a3.2 3.2 0 0 0 4.2-3.9L10.1 6.5 9 5.4z"/></svg>',
    eco: '<svg viewBox="0 0 16 16" width="12" height="12" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M13 3C7.5 3 3.5 6.5 3.5 12c0 .6.1 1 .1 1s.4.1 1 .1C10 13.1 13 9 13 3Z"/><path d="M4.5 11.5 9.5 6.5"/></svg>',
    spark: '<svg viewBox="0 0 16 16" width="12" height="12" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M8 1.8 9.6 6.4 14.2 8 9.6 9.6 8 14.2 6.4 9.6 1.8 8 6.4 6.4Z"/></svg>'
  };

  let stripObserver = null;
  const legacyMode = value => value === "cockpit" ? "deep" : "standard";

  function cleanHidden(value) {
    return cards.map(c => c[0]).filter(id => Array.isArray(value) && value.includes(id));
  }

  function cleanColumns(rawCols) {
    const seen = new Set();
    const out = [[], []];
    if (Array.isArray(rawCols) && rawCols.length === 2) {
      for (let colIdx = 0; colIdx < 2; colIdx++) {
        const list = Array.isArray(rawCols[colIdx]) ? rawCols[colIdx] : [];
        for (const id of list) {
          if (BODY_CARD_IDS.includes(id) && !seen.has(id)) {
            seen.add(id);
            out[colIdx].push(id);
          }
        }
      }
    }
    for (let colIdx = 0; colIdx < 2; colIdx++) {
      for (const defId of DEFAULT_COLUMNS[colIdx]) {
        if (!seen.has(defId)) {
          seen.add(defId);
          out[colIdx].push(defId);
        }
      }
    }
    return out;
  }

  function cleanStripOrder(rawOrder) {
    const seen = new Set();
    const out = [];
    if (Array.isArray(rawOrder)) {
      for (const id of rawOrder) {
        if (DEFAULT_STRIP_ORDER.includes(id) && !seen.has(id)) {
          seen.add(id);
          out.push(id);
        }
      }
    }
    for (const id of DEFAULT_STRIP_ORDER) {
      if (!seen.has(id)) {
        seen.add(id);
        out.push(id);
      }
    }
    return out;
  }

  function cleanStripHidden(rawHidden, order) {
    const list = Array.isArray(rawHidden) ? DEFAULT_STRIP_ORDER.filter(id => rawHidden.includes(id)) : [];
    const maxHide = Math.max(0, DEFAULT_STRIP_ORDER.length - MIN_VISIBLE_METERS);
    if (list.length <= maxHide) return list;
    const ordered = cleanStripOrder(order);
    return list.filter(id => ordered.indexOf(id) >= MIN_VISIBLE_METERS).slice(0, maxHide);
  }

  function defaultPrefs(legacy) {
    const mode = legacyMode(legacy);
    return {
      layout: mode,
      hidden: [...OPTIONAL_DEFAULT_HIDDEN],
      columns: DEFAULT_COLUMNS.map(col => [...col]),
      stripOrder: [...DEFAULT_STRIP_ORDER],
      stripHidden: [],
      knownOptionalCards: [...OPTIONAL_DEFAULT_HIDDEN],
      legacy: mode,
      panel: "layout"
    };
  }

  function read(storage, legacy) {
    const fallback = defaultPrefs(legacy);
    try {
      const s = storage();
      const rawV2 = JSON.parse(s.getItem(KEY_V2));
      if (rawV2 && rawV2.v === 2 && layouts.some(([id]) => rawV2.layout === id)) {
        const stripOrder = cleanStripOrder(rawV2.stripOrder);
        const knownOpt = Array.isArray(rawV2.knownOptionalCards) ? rawV2.knownOptionalCards : [];
        const newOptHidden = OPTIONAL_DEFAULT_HIDDEN.filter(id => !knownOpt.includes(id));
        const mergedHidden = cleanHidden([...(Array.isArray(rawV2.hidden) ? rawV2.hidden : []), ...newOptHidden]);
        return {
          ...fallback,
          layout: rawV2.layout,
          hidden: mergedHidden,
          columns: cleanColumns(rawV2.columns),
          stripOrder,
          stripHidden: cleanStripHidden(rawV2.stripHidden, stripOrder),
          knownOptionalCards: [...OPTIONAL_DEFAULT_HIDDEN]
        };
      }
      const rawV1 = JSON.parse(s.getItem(KEY_V1));
      if (rawV1 && rawV1.v === 1 && layouts.some(([id]) => rawV1.layout === id)) {
        return {
          ...fallback,
          layout: rawV1.legacy === fallback.legacy ? rawV1.layout : fallback.layout,
          hidden: cleanHidden([...(Array.isArray(rawV1.hidden) ? rawV1.hidden : []), ...OPTIONAL_DEFAULT_HIDDEN])
        };
      }
      return fallback;
    } catch {
      return fallback;
    }
  }

  function commit(storage, draft, legacy, opts) {
    if (!draft || !layouts.some(([id]) => draft.layout === id)) return false;
    try {
      const stripOrder = cleanStripOrder(draft.stripOrder);
      const payload = {
        v: 2,
        layout: draft.layout,
        hidden: cleanHidden(draft.hidden),
        columns: cleanColumns(draft.columns),
        stripOrder,
        stripHidden: cleanStripHidden(draft.stripHidden, stripOrder),
        knownOptionalCards: [...OPTIONAL_DEFAULT_HIDDEN],
        legacy: legacyMode(legacy)
      };
      const store = storage();
      const encoded = JSON.stringify(payload);
      if (opts?.requireVerifiedStorage) {
        const clearKeys = opts.preserveFreeCanvas ? [] : ["maxTool.homeFreeCanvas.v1", ...(opts.clearSubState ? ["maxTool.homeHiddenSubItems.v1", "maxTool.homeSubOrder.v1"] : [])];
        const keys = [KEY_V2, ...clearKeys];
        const before = new Map(keys.map(key => [key, store.getItem(key)]));
        try {
          store.setItem(KEY_V2, encoded);
          if (store.getItem(KEY_V2) !== encoded) throw new Error("layout write readback mismatch");
          for (const key of clearKeys) store.removeItem(key);
          if (store.getItem(KEY_V2) !== encoded || clearKeys.some(key => store.getItem(key) !== null)) {
            throw new Error("layout readback mismatch");
          }
        } catch {
          // Only restore keys that changed. A permanently unavailable storage cannot be
          // guaranteed rollback; caller keeps the wizard incomplete and reports failure.
          for (const [key, value] of before) {
            try {
              if (store.getItem(key) !== value) {
                if (value === null) store.removeItem(key); else store.setItem(key, value);
              }
            } catch {}
          }
          return false;
        }
        // Wizard will explicitly request and check the disk fallback before completing.
        return true;
      }
      store.setItem(KEY_V2, encoded);
      if (!opts?.preserveFreeCanvas) {
        try { store.removeItem("maxTool.homeFreeCanvas.v1"); } catch {}
        if (opts?.clearSubState) {
          try { store.removeItem("maxTool.homeHiddenSubItems.v1"); } catch {}
          try { store.removeItem("maxTool.homeSubOrder.v1"); } catch {}
        }
      }
      root.MaxToolFreeLayout?.scheduleDiskBackup?.();
      return true;
    } catch {
      return false;
    }
  }

  function moveCard(draft, spec) {
    const [cardId, dir] = String(spec || "").split(":");
    if (!BODY_CARD_IDS.includes(cardId)) return draft;
    const cols = cleanColumns(draft.columns);
    if (draft.layout === "compact" && (dir === "up" || dir === "down")) {
      const flat = [...cols[0], ...cols[1]];
      const idx = flat.indexOf(cardId);
      const target = dir === "up" ? idx - 1 : idx + 1;
      if (idx < 0 || target < 0 || target >= flat.length) return draft;
      [flat[idx], flat[target]] = [flat[target], flat[idx]];
      const splitAt = Math.min(flat.length, Math.max(1, cols[0].length));
      return { ...draft, columns: [flat.slice(0, splitAt), flat.slice(splitAt)] };
    }
    const colIdx = cols[0].includes(cardId) ? 0 : 1;
    const list = [...cols[colIdx]];
    const pos = list.indexOf(cardId);
    if (pos < 0) return draft;
    if (dir === "swap") {
      const otherIdx = colIdx === 0 ? 1 : 0;
      const nextCols = [[...cols[0]], [...cols[1]]];
      nextCols[colIdx] = list.filter(id => id !== cardId);
      nextCols[otherIdx] = [...nextCols[otherIdx], cardId];
      return { ...draft, columns: nextCols };
    }
    const nextPos = dir === "up" ? pos - 1 : dir === "down" ? pos + 1 : pos;
    if (nextPos < 0 || nextPos >= list.length || nextPos === pos) return draft;
    [list[pos], list[nextPos]] = [list[nextPos], list[pos]];
    const nextCols = colIdx === 0 ? [list, [...cols[1]]] : [[...cols[0]], list];
    return { ...draft, columns: nextCols };
  }

  function moveStripMetric(draft, spec) {
    const [id, stepStr] = String(spec || "").split(":");
    const step = Number(stepStr);
    if (!DEFAULT_STRIP_ORDER.includes(id) || !step) return draft;
    const order = cleanStripOrder(draft.stripOrder);
    const idx = order.indexOf(id);
    const nextIdx = idx + (step < 0 ? -1 : 1);
    if (idx < 0 || nextIdx < 0 || nextIdx >= order.length) return draft;
    [order[idx], order[nextIdx]] = [order[nextIdx], order[idx]];
    return { ...draft, stripOrder: order };
  }

  function toggleStripMetric(draft, id) {
    if (!DEFAULT_STRIP_ORDER.includes(id)) return draft;
    const order = cleanStripOrder(draft.stripOrder);
    const hidden = cleanStripHidden(draft.stripHidden, order);
    if (hidden.includes(id)) {
      return { ...draft, stripHidden: hidden.filter(x => x !== id) };
    }
    const visibleCount = order.length - hidden.length;
    if (visibleCount <= MIN_VISIBLE_METERS) return draft;
    return { ...draft, stripHidden: [...hidden, id] };
  }

  function change(draft, action, value) {
    if (!draft) return draft;
    if (action === "panel" && (value === "layout" || value === "telemetry")) {
      return { ...draft, panel: value };
    }
    if (action === "layout" && layouts.some(([id]) => id === value)) {
      return { ...draft, layout: value };
    }
    if (action === "device-preset" && DEVICE_PRESETS[value]) {
      const next = buildDevicePresetPrefs(value, {
        isAsus: typeof root.__maxtoolIsAsus === "function" ? !!root.__maxtoolIsAsus() : false
      });
      return { ...draft, ...next, panel: draft.panel || "layout", _devicePresetApplied: value };
    }
    if (action === "card" && cards.some(([id]) => id === value)) {
      const hidden = cleanHidden(draft.hidden);
      return {
        ...draft,
        hidden: hidden.includes(value) ? hidden.filter(id => id !== value) : cleanHidden([...hidden, value])
      };
    }
    if (action === "card-move") return moveCard(draft, value);
    if (action === "strip-move") return moveStripMetric(draft, value);
    if (action === "strip-toggle") return toggleStripMetric(draft, value);
    if (action === "restore") {
      if (draft.panel === "telemetry") {
        return { ...draft, stripOrder: [...DEFAULT_STRIP_ORDER], stripHidden: [] };
      }
      return {
        ...draft,
        layout: legacyMode(draft.legacy === "deep" ? "cockpit" : ""),
        hidden: [...OPTIONAL_DEFAULT_HIDDEN],
        columns: DEFAULT_COLUMNS.map(c => [...c])
      };
    }
    return draft;
  }

  function entry(prefs, withNote) {
    const mode = layouts.find(([id]) => id === prefs.layout);
    const visMeters = DEFAULT_STRIP_ORDER.length - cleanStripHidden(prefs.stripHidden, prefs.stripOrder).length;
    return `<div class="mt-home-layout-entry">
      <button type="button" id="${withNote ? "btnEditHomeTelemetry" : "btnEditHomeTelemetryQuick"}" class="btn btn-sm mt-home-entry-btn" data-home-telemetry-open data-focusable="true" title="自定义顶部监控指标显示与排列顺序">${ICONS.pulse}<span data-i18n-en="Edit monitor">编辑监控</span><small class="mt-entry-count">${visMeters}</small></button>
      <button type="button" id="${withNote ? "btnEditHomeLayout" : "btnEditHomeLayoutQuick"}" class="btn btn-sm mt-home-entry-btn" data-home-layout-open data-focusable="true" data-i18n-en="${withNote ? "Home layout" : "Edit home"}">${ICONS.grid}<span>${withNote ? "首页布局" : "编辑首页"}</span></button>
      ${withNote && mode ? `<span data-i18n-en="${mode[2]}">${mode[1]}</span>` : ""}
    </div>`;
  }

  function renderTelemetryPanel(draft) {
    const order = cleanStripOrder(draft.stripOrder);
    const hidden = cleanStripHidden(draft.stripHidden, order);
    const visibleIds = order.filter(id => !hidden.includes(id));
    const atMin = visibleIds.length <= MIN_VISIBLE_METERS;

    const previewHtml = visibleIds.map((id, vIdx) => {
      const spec = METERS.find(m => m[0] === id);
      if (!spec) return "";
      return `<div class="mt-strip-prev-cell">
        <span class="mt-order-num">${vIdx + 1}</span>
        <span class="mt-strip-prev-ico">${ICONS[spec[6]] || ICONS.pulse}</span>
        <span class="mt-strip-prev-name">${spec[4]}</span>
      </div>`;
    }).join("");

    const itemsHtml = order.map((id, idx) => {
      const spec = METERS.find(m => m[0] === id);
      if (!spec) return "";
      const isHidden = hidden.includes(id);
      const visRank = isHidden ? 0 : visibleIds.indexOf(id) + 1;
      const lockHide = !isHidden && atMin;
      return `<div class="mt-telemetry-edit-card${isHidden ? " is-hidden" : ""}">
        <div class="mt-telem-card-left">
          <span class="mt-order-badge${isHidden ? " is-off" : ""}">${isHidden ? "—" : visRank}</span>
          <span class="mt-telem-ico">${ICONS[spec[6]] || ICONS.pulse}</span>
          <div class="mt-telem-meta">
            <strong>${spec[4]}</strong>
            <small>${spec[7]}</small>
          </div>
        </div>
        <div class="mt-telem-card-actions">
          <button type="button" class="mt-mini-icon-btn" data-home-strip-move="${id}:-1" data-focusable="true" ${idx === 0 ? "disabled" : ""} title="向前移">◀</button>
          <button type="button" class="mt-mini-icon-btn" data-home-strip-move="${id}:1" data-focusable="true" ${idx === order.length - 1 ? "disabled" : ""} title="向后移">▶</button>
          <button type="button" class="pill-btn small ${isHidden ? "" : "active"}" data-home-strip-toggle="${id}" data-focusable="true" ${lockHide ? 'disabled title="至少保留 4 项监控读数"' : ""}>${isHidden ? "隐藏" : "显示"}</button>
        </div>
      </div>`;
    }).join("");

    return `
      <div class="mt-telem-editor-note">已启用 <b>${visibleIds.length} / ${order.length}</b> 项监控，所有格子在首页按等宽网格自动均分对齐（至少保留 ${MIN_VISIBLE_METERS} 项）。</div>
      <div class="mt-strip-preview-grid" style="--prev-cols:${Math.min(visibleIds.length, 6)};" aria-label="当前监控顺序预览">${previewHtml}</div>
      <div class="mt-telemetry-edit-grid" role="group" aria-label="监控项顺序与开关">${itemsHtml}</div>
    `;
  }

  const CARD_TO_MODULE = Object.freeze({
    quickinput: "gamepad",
    osd: "overlay",
    eco: "extras",
    enhance: "extras",
    charge: "battery",
    egpu: "egpu",
    framegen: "gamecenter",
    cpupower: "cpusch"
  });

  function isCardDisabledByModule(id) {
    try {
      const modId = CARD_TO_MODULE[id];
      if (modId && typeof root.__maxtoolIsModDisabled === "function") {
        return !!root.__maxtoolIsModDisabled(modId);
      }
      const el = typeof document !== "undefined" ? document.querySelector(`[data-home-card="${id}"]`) : null;
      return el?.getAttribute("data-mod-hidden") === "1";
    } catch { return false; }
  }

  function renderCardOrderRow(id, rank, canUp, canDown, isCompact, hiddenList, colIdx) {
    const spec = cards.find(c => c[0] === id);
    if (!spec) return "";
    const isModOff = isCardDisabledByModule(id);
    const isHidden = isModOff || hiddenList.includes(id);
    const swapTitle = colIdx === 0 ? "移到右栏" : "移到左栏";
    const swapText = colIdx === 0 ? "移右 ▸" : "◂ 移左";
    return `<div class="mt-card-order-row${isHidden ? " is-hidden" : ""}${isModOff ? " is-mod-disabled" : ""}">
      <div class="mt-card-order-left">
        <span class="mt-order-badge${isHidden ? " is-off" : ""}">${isHidden ? "—" : rank}</span>
        <span class="mt-telem-ico">${ICONS[spec[3]] || ICONS.grid}</span>
        <strong data-i18n-en="${spec[2]}">${spec[1]}</strong>
        ${isModOff ? '<small class="mt-mod-off-tag">模块已停用</small>' : ""}
      </div>
      <div class="mt-card-order-actions">
        <button type="button" class="mt-mini-icon-btn" data-home-card-move="${id}:up" data-focusable="true" ${canUp && !isModOff ? "" : "disabled"} title="上移">▲</button>
        <button type="button" class="mt-mini-icon-btn" data-home-card-move="${id}:down" data-focusable="true" ${canDown && !isModOff ? "" : "disabled"} title="下移">▼</button>
        ${!isCompact ? `<button type="button" class="mt-mini-swap-btn" data-home-card-move="${id}:swap" data-focusable="true" ${isModOff ? "disabled" : ""} title="${swapTitle}">${swapText}</button>` : ""}
        <button type="button" class="pill-btn small ${isHidden ? "" : "active"}" role="switch" aria-checked="${!isHidden}" data-home-layout-card="${id}" data-focusable="true" ${isModOff ? 'disabled title="已在「系统设置 → 模块管理」中停用"' : ""}>${isModOff ? "已停用" : (isHidden ? "隐藏" : "显示")}</button>
      </div>
    </div>`;
  }

  function renderLayoutPanel(draft, mode) {
    const cols = cleanColumns(draft.columns);
    const hidden = cleanHidden(draft.hidden);
    const telemHidden = hidden.includes("telemetry");
    const visMeters = DEFAULT_STRIP_ORDER.length - cleanStripHidden(draft.stripHidden, draft.stripOrder).length;
    const isCompact = draft.layout === "compact";

    let boardHtml;
    if (isCompact) {
      const flat = [...cols[0], ...cols[1]];
      let visCounter = 0;
      boardHtml = `<div class="mt-card-order-single">
        <div class="mt-col-caption">单列顺序（从上到下 ① → ⑩）</div>
        ${flat.map((id, idx) => {
          const rank = hidden.includes(id) ? 0 : ++visCounter;
          return renderCardOrderRow(id, rank, idx > 0, idx < flat.length - 1, true, hidden, 0);
        }).join("")}
      </div>`;
    } else {
      boardHtml = `<div class="mt-card-order-columns">
        ${cols.map((list, colIdx) => {
          let visCounter = 0;
          return `<div class="mt-card-order-col">
            <div class="mt-col-caption">${colIdx === 0 ? "左栏模块（从上到下）" : "右栏模块（从上到下）"}</div>
            ${list.length ? list.map((id, idx) => {
              const rank = hidden.includes(id) ? 0 : ++visCounter;
              return renderCardOrderRow(id, rank, idx > 0, idx < list.length - 1, false, hidden, colIdx);
            }).join("") : '<div class="mt-col-empty">此栏暂无卡片，可从另一栏点「移左/移右」放入</div>'}
          </div>`;
        }).join("")}
      </div>`;
    }

    return `
      <div class="mt-home-device-presets" role="group" aria-label="设备场景预设">
        <span class="mt-home-preset-label" data-i18n-en="Device preset">设备预设</span>
        <div class="mt-home-layout-options mt-home-preset-btns">
          ${Object.values(DEVICE_PRESETS).map(p => `<button type="button" class="pill-btn small${draft.devicePreset === p.id ? " active" : ""}" data-home-device-preset="${p.id}" data-focusable="true" aria-pressed="${draft.devicePreset === p.id}" title="${p.desc}" data-i18n-en="${p.en}">${p.zh}</button>`).join("")}
        </div>
      </div>
      <div class="mt-home-layout-options" role="group" aria-label="首页排版">
        ${layouts.map(([id, zh, en]) => `<button type="button" class="pill-btn${draft.layout === id ? " active" : ""}" data-home-layout-option="${id}" data-focusable="true" aria-pressed="${draft.layout === id}" data-i18n-en="${en}">${zh}</button>`).join("")}
      </div>
      <p class="mt-home-mode-desc" data-i18n-en="${mode[4]}">${mode[3]}</p>

      <div class="mt-telemetry-band-row${telemHidden ? " is-hidden" : ""}">
        <div class="mt-card-order-left">
          <span class="mt-order-badge${telemHidden ? " is-off" : ""}">顶</span>
          <span class="mt-telem-ico">${ICONS.pulse}</span>
          <strong>顶部实时监控带（已启用 ${visMeters}/12 项）</strong>
        </div>
        <div class="mt-card-order-actions">
          <button type="button" class="pill-btn small" data-home-panel="telemetry" data-focusable="true">自定义监控顺序 ▸</button>
          <button type="button" class="pill-btn small ${telemHidden ? "" : "active"}" role="switch" aria-checked="${!telemHidden}" data-home-layout-card="telemetry" data-focusable="true">${telemHidden ? "隐藏" : "显示"}</button>
        </div>
      </div>

      ${boardHtml}
      <p class="mt-home-hide-note" data-i18n-en="Hiding a card does not turn off its controls or change any device settings.">隐藏或调序只影响首页排版，不关闭后台功能，且风扇曲线自动保底舒适高度不压扁。</p>
    `;
  }

  function dialog(draft, failed) {
    const mode = layouts.find(([id]) => id === draft.layout) || layouts[1];
    const isTelem = draft.panel === "telemetry";
    return `<div class="ac-modal-mask mt-home-editor" data-dialog-key="mt-home-layout">
      <div class="ac-modal-backdrop" data-home-layout-cancel></div>
      <section class="ac-modal-box mt-home-editor-panel ${isTelem ? "is-telemetry-editor" : "is-layout-editor"}" role="dialog" aria-modal="true" aria-labelledby="mtHomeEditorTitle">
        <header class="ac-modal-head">
          <div class="mt-editor-head-tabs">
            <strong id="mtHomeEditorTitle" style="margin-right:8px;">${isTelem ? "编辑顶部监控" : "编辑首页布局"}</strong>
            <div class="seg-group compact">
              <button type="button" class="seg-btn ${!isTelem ? "active" : ""}" data-home-panel="layout" data-focusable="true">${ICONS.grid}<span>模块与排版</span></button>
              <button type="button" class="seg-btn ${isTelem ? "active" : ""}" data-home-panel="telemetry" data-focusable="true">${ICONS.pulse}<span>顶部监控项</span></button>
            </div>
          </div>
          <button type="button" class="ac-modal-x" data-home-layout-cancel aria-label="关闭" data-focusable="true">×</button>
        </header>
        <div class="mt-home-editor-body">
          ${isTelem ? renderTelemetryPanel(draft) : renderLayoutPanel(draft, mode)}
          ${failed ? '<p role="alert" class="mt-home-editor-error">未能保存设置，当前界面未改变。</p>' : ""}
        </div>
        <footer class="ac-modal-foot">
          <button type="button" class="btn btn-sm" data-home-layout-restore data-focusable="true">${isTelem ? "恢复默认 12 项" : "恢复默认排版"}</button>
          <button type="button" class="btn btn-sm" data-home-layout-cancel data-focusable="true" data-i18n-en="Cancel">取消</button>
          <button type="button" class="btn btn-primary btn-sm" data-home-layout-save data-focusable="true">${isTelem ? "保存监控" : "保存布局"}</button>
        </footer>
      </section>
    </div>`;
  }

  function numberFrom(text) {
    const m = String(text || "").match(/-?\d+(?:[.,]\d+)?/);
    if (!m) return null;
    const value = Number(m[0].replace(",", "."));
    return Number.isFinite(value) ? value : null;
  }

  function paintMeter(cell) {
    const id = cell.dataset.mtpMeter;
    const spec = METERS.find(r => r[0] === id);
    const valueEl = cell.querySelector(".ac-strip-v");
    const fill = cell.querySelector(".mtp-meter-fill");
    if (!spec || !valueEl || !fill) return;
    const [, max, kind] = spec;
    if (max <= 0) {
      const txt = String(valueEl.textContent || "").trim();
      const active = txt && txt !== "关" && txt !== "关闭" && txt !== "--" && txt !== "系统自动";
      const nextW = active ? "100%" : "0%";
      const nextCls = "mtp-meter-fill" + (active ? " is-accent" : "");
      if (fill.style.width !== nextW) fill.style.width = nextW;
      if (fill.className !== nextCls) fill.className = nextCls;
      return;
    }
    let value = numberFrom(valueEl.textContent);
    if (value === null || value <= 0) value = 0;
    const pct = Math.max(0, Math.min(100, (value / max) * 100));
    const nextW = (value > 0 ? Math.max(6, pct) : 0).toFixed(1) + "%";
    if (fill.style.width !== nextW) fill.style.width = nextW;
    let tone = "is-accent";
    if (kind === "temp") tone = value >= 85 ? "is-hot" : value >= 70 ? "is-warm" : "is-ok";
    else if (kind === "fps") tone = value > 1 ? "is-ok" : "";
    else if (kind === "fan") tone = value >= 3600 ? "is-warm" : "is-ok";
    else if (kind === "power") tone = pct >= 80 ? "is-warm" : "is-accent";
    const nextCls = "mtp-meter-fill" + (tone ? " " + tone : "");
    if (fill.className !== nextCls) fill.className = nextCls;
  }

  function paintAll(strip) {
    strip.querySelectorAll(".ac-strip-cell[data-mtp-meter]").forEach(paintMeter);
  }

  function decorateStrip(strip, prefs) {
    if (!strip) return;
    const order = cleanStripOrder(prefs?.stripOrder);
    const hidden = cleanStripHidden(prefs?.stripHidden, order);
    const cellMap = new Map();

    for (const [id, , , group, , , iconKey] of METERS) {
      const cell = strip.querySelector(`.ac-strip-cell:has(#${id})`);
      if (!cell) continue;
      cellMap.set(id, cell);
      if (!cell.dataset.mtpMeter) {
        cell.dataset.mtpMeter = id;
        cell.dataset.mtpGroup = group;
        const labelEl = cell.querySelector(".ac-strip-k");
        if (labelEl && !labelEl.querySelector(".mtp-k-ico")) {
          const icoWrap = strip.ownerDocument.createElement("span");
          icoWrap.className = "mtp-k-ico";
          icoWrap.setAttribute("aria-hidden", "true");
          icoWrap.innerHTML = ICONS[iconKey] || ICONS.pulse;
          labelEl.prepend(icoWrap);
        }
        const bar = strip.ownerDocument.createElement("div");
        bar.className = "mtp-meter";
        bar.setAttribute("aria-hidden", "true");
        bar.innerHTML = '<span class="mtp-meter-fill"></span>';
        cell.appendChild(bar);
      }
      cell.classList.remove("mtp-key", "mtp-primary");
    }

    let visibleCount = 0;
    for (const id of order) {
      const cell = cellMap.get(id);
      if (!cell) continue;
      const isHide = hidden.includes(id);
      cell.hidden = isHide;
      if (!isHide) visibleCount++;
      strip.appendChild(cell);
    }

    const safeCount = Math.max(1, visibleCount);
    const twoRowCols = safeCount <= 6 ? safeCount : Math.ceil(safeCount / 2);
    strip.style.setProperty("--mtp-strip-cols-std", String(safeCount));
    strip.style.setProperty("--mtp-strip-cols-two", String(twoRowCols));

    if (stripObserver) stripObserver.disconnect();
    if (typeof MutationObserver === "function") {
      stripObserver = new MutationObserver(() => {
        if (!strip.isConnected) {
          stripObserver?.disconnect();
          stripObserver = null;
          return;
        }
        paintAll(strip);
      });
      stripObserver.observe(strip, { subtree: true, childList: true, characterData: true });
    }
    paintAll(strip);
  }

  function mount(rootView, rawPrefs) {
    const prefs = rawPrefs || defaultPrefs("");
    const page = rootView.querySelector(".ac-home"), cols = page?.querySelector(".ac-cols");
    if (!cols || cols.dataset.homeLayout) return;
    const children = [...cols.children];
    const legacy = children.find(el => el.classList.contains("ac-col3"));
    const nodes = {
      power: children.find(el => el.matches("section.ac-card:not(.ac-osd-card)")),
      fan: legacy?.querySelector(":scope > .ac-fan-card"),
      telemetry: page.querySelector(".ac-strip"),
      osd: children.find(el => el.classList.contains("ac-osd-card")),
      display: legacy?.querySelector(":scope > .ac-card-slim"),
      quickinput: legacy?.querySelector(":scope > .ac-quickinput-card"),
      av: legacy?.querySelector(":scope > .ac-av-card"),
      toolbox: legacy?.querySelector(":scope > .ac-toolbox-card"),
      eco: legacy?.querySelector(":scope > .ac-eco-card"),
      enhance: legacy?.querySelector(":scope > .ac-enhance-card"),
      peripherals: legacy?.querySelector(":scope > .ac-peripherals-card"),
      egpu: legacy?.querySelector(":scope > .ac-egpu-card"),
      framegen: legacy?.querySelector(":scope > .ac-framegen-card"),
      quickapps: legacy?.querySelector(":scope > .ac-quickapps-card"),
      cpupower: legacy?.querySelector(":scope > .ac-cpupower-card"),
      asusrog: legacy?.querySelector(":scope > .ac-asusrog-card"),
      charge: rootView.querySelector(":scope > .mt-quick-charge")
    };
    if (!nodes.power || !nodes.fan || !nodes.telemetry || !nodes.osd || !nodes.display) return;
    cols.dataset.homeLayout = page.dataset.homeLayout = prefs.layout;
    const create = (className, label) => {
      const el = page.ownerDocument.createElement("section");
      el.className = className;
      el.setAttribute("aria-label", label);
      return el;
    };
    const left = create("ac-col ac-col-left mt-home-performance", "左栏控制模块");
    const right = create("ac-col ac-col-right mt-home-readouts", "右栏控制模块");
    const add = (el, ids) => {
      for (const id of ids) {
        if (!nodes[id]) continue;
        nodes[id].dataset.homeCard = id;
        nodes[id].hidden = prefs.hidden.includes(id);
        el.append(nodes[id]);
      }
      el.hidden = ![...el.children].some(child => !child.hidden);
    };

    if (nodes.telemetry) {
      nodes.telemetry.dataset.homeCard = "telemetry";
      nodes.telemetry.classList.add("mt-home-telemetry-band");
      nodes.telemetry.hidden = prefs.hidden.includes("telemetry");
      decorateStrip(nodes.telemetry, prefs);
      cols.before(nodes.telemetry);
    }

    const activeCols = cleanColumns(prefs.columns);
    add(left, activeCols[0]);
    add(right, activeCols[1]);
    cols.prepend(left, right);
    if (legacy) {
      for (const el of [...legacy.children]) cols.append(el);
      legacy.remove();
    }
    const entryBar = page.ownerDocument.createElement("div");
    entryBar.className = "mt-home-controls-header";
    entryBar.innerHTML = `<strong data-i18n-en="Quick controls">快捷总控</strong>${entry(prefs, false)}`;
    (nodes.telemetry || cols).before(entryBar);
  }

  function chargeBlock(snapshot) {
    const sys = snapshot?.systemControl;
    if (sys?.batteryPresenceKnown !== true || typeof sys.hasBattery !== "boolean") return "电池状态未确认，暂不能调整充电上限";
    if (!sys.hasBattery || sys.powerRuntimeMode === "no_battery") return "未检测到可调整的电池";
    if (snapshot?.chargeLimit?.supported !== true) return snapshot?.chargeLimit?.supported === false ? "当前设备不支持充电上限" : "充电上限接口未确认";
    return "";
  }

  root.MaxToolHomeLayout = Object.freeze({ read, commit, change, entry, dialog, mount, chargeBlock, DEVICE_PRESETS, buildDevicePresetPrefs });
})(typeof window === "object" ? window : globalThis);
