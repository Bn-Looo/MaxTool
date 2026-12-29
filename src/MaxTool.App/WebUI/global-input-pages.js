/* MaxTool original: Global Radial Wheel, Global Virtual Gamepad (Steam Deck style), and Live Input Diagnostics tabs. */
(() => {
  "use strict";

  const WHEEL_ACTIONS = [
    { id: "qam", label: "呼出快捷侧栏", short: "快捷侧栏", glyph: "☰" },
    { id: "console", label: "打开 / 隐藏主界面", short: "主界面", glyph: "◈" },
    { id: "big_picture", label: "进入 MaxTool 大屏游戏库", short: "大屏游戏", glyph: "▣" },
    { id: "steam_big", label: "唤起 Steam 官方大屏模式", short: "Steam大屏", glyph: "⬡" },
    { id: "osd", label: "循环切换监控悬浮窗", short: "切换监控", glyph: "▤" },
    { id: "monitor", label: "快速开关监控悬浮窗", short: "开关监控", glyph: "◉" },
    { id: "screenshot", label: "游戏内一键截图", short: "一键截图", glyph: "◎" },
    { id: "tdp_up", label: "提高功耗上限 (+W)", short: "功耗 +", glyph: "▲" },
    { id: "tdp_down", label: "降低功耗上限 (−W)", short: "功耗 −", glyph: "▼" },
    { id: "insert", label: "向游戏发 Insert 超分菜单", short: "超分菜单", glyph: "⌘" },
    { id: "rsr", label: "切换 AMD RSR 超分", short: "RSR 超分", glyph: "❖" },
    { id: "memory_clean", label: "执行一次内存清理", short: "清理内存", glyph: "✦" },
    { id: "touchpad", label: "开关全局屏幕虚拟手柄", short: "虚拟手柄", glyph: "⊞" },
    { id: "mouse_mode", label: "切换手柄桌面鼠标模式", short: "手柄鼠标", glyph: "➤" },
    { id: "", label: "不分配", short: "未分配", glyph: "·" }
  ];

  const DEFAULT_SLOTS = ["qam", "console", "osd", "screenshot", "tdp_up", "tdp_down", "insert", "memory_clean"];
  const DIR_LABELS_8 = ["上", "右上", "右", "右下", "下", "左下", "左", "左上"];
  const DIR_LABELS_4 = ["上", "右", "下", "左"];
  const DIAG_BUTTONS = ["A", "B", "X", "Y", "LB", "RB", "BACK", "START", "L3", "R3", "UP", "DOWN", "LEFT", "RIGHT", "GUIDE"];
  const DIAG_BTN_DISPLAY = { UP: "↑", DOWN: "↓", LEFT: "←", RIGHT: "→", GUIDE: "菜单" };

  const esc = s => String(s ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));

  function actionInfo(id) {
    return WHEEL_ACTIONS.find(a => a.id === id) || WHEEL_ACTIONS[WHEEL_ACTIONS.length - 1];
  }

  function normalizeSlots(raw, count) {
    const src = Array.isArray(raw) && raw.length ? raw : DEFAULT_SLOTS;
    const out = [];
    for (let i = 0; i < count; i++) {
      const val = typeof src[i] === "string" ? src[i] : (DEFAULT_SLOTS[i] || "");
      out.push(WHEEL_ACTIONS.some(a => a.id === val) ? val : "");
    }
    return out;
  }

  function sectorPath(cx, cy, rIn, rOut, startDeg, endDeg) {
    const a1 = startDeg * Math.PI / 180;
    const a2 = endDeg * Math.PI / 180;
    const large = (endDeg - startDeg) > 180 ? 1 : 0;
    const x1 = cx + rOut * Math.cos(a1), y1 = cy + rOut * Math.sin(a1);
    const x2 = cx + rOut * Math.cos(a2), y2 = cy + rOut * Math.sin(a2);
    const x3 = cx + rIn * Math.cos(a2), y3 = cy + rIn * Math.sin(a2);
    const x4 = cx + rIn * Math.cos(a1), y4 = cy + rIn * Math.sin(a1);
    return `M ${x1.toFixed(2)} ${y1.toFixed(2)} A ${rOut} ${rOut} 0 ${large} 1 ${x2.toFixed(2)} ${y2.toFixed(2)} L ${x3.toFixed(2)} ${y3.toFixed(2)} A ${rIn} ${rIn} 0 ${large} 0 ${x4.toFixed(2)} ${y4.toFixed(2)} Z`;
  }

  function arcPath(cx, cy, r, startDeg, endDeg) {
    const a1 = startDeg * Math.PI / 180;
    const a2 = endDeg * Math.PI / 180;
    const large = (endDeg - startDeg) > 180 ? 1 : 0;
    const x1 = cx + r * Math.cos(a1), y1 = cy + r * Math.sin(a1);
    const x2 = cx + r * Math.cos(a2), y2 = cy + r * Math.sin(a2);
    return `M ${x1.toFixed(2)} ${y1.toFixed(2)} A ${r} ${r} 0 ${large} 1 ${x2.toFixed(2)} ${y2.toFixed(2)}`;
  }

  function buildWheelSvg(slots, count, activeIndex) {
    const cx = 180, cy = 180, rIn = 58, rOut = 160, rLbl = 111, rKey = 76;
    const step = 360 / count;
    const gap = count === 4 ? 3 : 2.2;
    const slices = slots.map((actId, i) => {
      const mid = -90 + i * step;
      const s = mid - step / 2 + gap / 2;
      const e = mid + step / 2 - gap / 2;
      const rad = mid * Math.PI / 180;
      const lx = cx + Math.cos(rad) * rLbl;
      const ly = cy + Math.sin(rad) * rLbl;
      const kx = cx + Math.cos(rad) * rKey;
      const ky = cy + Math.sin(rad) * rKey;
      const info = actionInfo(actId);
      const isHot = i === activeIndex;
      return `<g class="gi-wheel-slice${isHot ? " is-hot" : ""}" data-wheel-preview-slice="${i}" role="button" tabindex="0" aria-label="${esc(info.label)}">
        <path class="gi-wheel-wedge" d="${sectorPath(cx, cy, rIn + 4, rOut, s, e)}" />
        <path class="gi-wheel-rim" d="${arcPath(cx, cy, rOut, s + 2, e - 2)}" />
        <circle class="gi-wheel-keybadge" cx="${kx.toFixed(1)}" cy="${ky.toFixed(1)}" r="8.5" />
        <text class="gi-wheel-keynum" x="${kx.toFixed(1)}" y="${ky.toFixed(1)}" text-anchor="middle" dominant-baseline="central">${i + 1}</text>
        <text class="gi-wheel-glyph" x="${lx.toFixed(1)}" y="${(ly - 5).toFixed(1)}" text-anchor="middle" dominant-baseline="central">${esc(info.glyph)}</text>
        <text class="gi-wheel-label" x="${lx.toFixed(1)}" y="${(ly + 14).toFixed(1)}" text-anchor="middle" dominant-baseline="central">${esc(info.short)}</text>
      </g>`;
    }).join("");
    const activeInfo = activeIndex >= 0 && activeIndex < slots.length ? actionInfo(slots[activeIndex]) : null;
    return `<svg class="gi-wheel-svg" viewBox="0 0 360 360" role="img" aria-label="全局圆形快捷轮盘预览">
      <circle class="gi-wheel-outer" cx="${cx}" cy="${cy}" r="${rOut + 8}" />
      ${slices}
      <circle class="gi-wheel-hub" cx="${cx}" cy="${cy}" r="${rIn}" />
      <circle class="gi-wheel-hub-ring" cx="${cx}" cy="${cy}" r="${rIn - 6}" />
      <text class="gi-wheel-hub-title" x="${cx}" y="${cy - 8}" text-anchor="middle" dominant-baseline="central">${esc(activeInfo ? activeInfo.short : "快捷轮盘")}</text>
      <text class="gi-wheel-hub-sub" x="${cx}" y="${cy + 10}" text-anchor="middle" dominant-baseline="central">${esc(activeInfo ? activeInfo.label.slice(0, 10) : "悬停或点击预览")}</text>
      <text class="gi-wheel-hub-drag" x="${cx}" y="${cy + 27}" text-anchor="middle" dominant-baseline="central">✥ 长按拖动移位</text>
    </svg>`;
  }

  function formatWheelHotkeyCaps(hk) {
    if (window.MaxToolKeymapStudio?.keyboardCapHtml && hk?.virtualKey) {
      return window.MaxToolKeymapStudio.keyboardCapHtml(hk);
    }
    const txt = String(hk?.displayText || (hk?.virtualKey ? "" : "")).trim();
    if (!txt) {
      if (hk && hk.virtualKey === 0) return '<span class="ks-empty">未绑定</span>';
      return ["Ctrl", "Alt", "W"].map(k => `<kbd class="ks-cap">${k}</kbd>`).join('<span class="ks-plus">+</span>');
    }
    return txt.split(/\s*\+\s*/).filter(Boolean).map(k => `<kbd class="ks-cap">${esc(k)}</kbd>`).join('<span class="ks-plus">+</span>');
  }

  let previewSliceIdx = 0;
  let diagEnabled = false;
  let diagUserPaused = false;
  let diagTimer = 0;
  let diagDriftEnd = 0;
  let diagDriftPeak = null;
  let diagLive = null, diagOwner = null, diagEpoch = 0, diagInflight = false;
  let driftSource = "", driftSampleTick = -1, driftSamples = 0, driftStartTick = -1, driftLastAt = 0, driftLabel = "";
  let wheelResetSeq = 0;
  const freshDiag = d => d?.ok === true && d.connected === true &&
    Number.isSafeInteger(d.sampleAgeMs) && d.sampleAgeMs >= 0 && d.sampleAgeMs <= 350 &&
    Number.isSafeInteger(d.sampleTick) && d.sampleTick >= 0 &&
    [d.lx, d.ly, d.rx, d.ry].every(v => typeof v === "number" && Number.isFinite(v) && Math.abs(v) <= 1);
  function singleDiagSource(d) {
    return freshDiag(d) && d.connectedCount === 1 && [1,2,4,8].includes(d.slotMask) &&
      Number.isSafeInteger(d.connectionEpoch) ? d.slotMask + ":" + d.connectionEpoch : "";
  }
  let vpadStageView = "auto";
  let touchDrawerManualOpen = false;

  function renderWheelPage(settings, recordingTarget, renderSwitch, actualHotkey) {
    const enabled = settings?.globalWheelEnabled === true;
    const count = Number(settings?.globalWheelSliceCount) === 4 ? 4 : 8;
    const slots = normalizeSlots(settings?.globalWheelSlots, count);
    if (previewSliceIdx >= count) previewSliceIdx = 0;
    const comboBtns = Array.isArray(settings?.wheelGamepadCombo?.buttons) && settings.wheelGamepadCombo.buttons.length >= 2
      ? settings.wheelGamepadCombo.buttons
      : ["LB", "RB"];
    const wheelHk = settings?.wheelHotkey || { modifiers: 3, virtualKey: 0x57, displayText: "Ctrl + Alt + W", enabled: true };
    const posX = Number.isFinite(Number(settings?.globalWheelPosXPermille)) ? Number(settings.globalWheelPosXPermille) : 500;
    const posY = Number.isFinite(Number(settings?.globalWheelPosYPermille)) ? Number(settings.globalWheelPosYPermille) : 500;
    const isCenterPos = Math.abs(posX - 500) <= 8 && Math.abs(posY - 500) <= 8;
    const posText = isCenterPos ? "屏幕居中 (50% , 50%)" : `自定义位置 (${Math.round(posX / 10)}% , ${Math.round(posY / 10)}%)`;
    const dirLabels = count === 4 ? DIR_LABELS_4 : DIR_LABELS_8;
    const isRecording = recordingTarget === "wheel";

    return `
      <div class="gi-split-grid">
        <section class="hh-card gi-stage-card">
          <div class="hh-card-head">
            <span class="hh-card-title">圆形快捷轮盘预览</span>
            <div class="mt-inline-actions">
              <span class="hh-card-badge ${enabled ? "live" : ""}">${enabled ? `全局待命 · 手柄/键盘双通` : "当前关闭"}</span>
              <button type="button" id="btnPreviewGlobalWheel" class="btn btn-sm btn-primary" data-focusable="true">真机试呼轮盘</button>
            </div>
          </div>
          <div class="gi-wheel-stage">
            ${buildWheelSvg(slots, count, previewSliceIdx)}
          </div>
          <div class="gi-stage-foot">
            <span>手柄长按 <strong>${esc(comboBtns.join(" + "))}</strong> 或按键盘热键即可呼出；支持<strong>键盘 1–${count} 数字键 / 方向键 / WASD / 鼠标点击</strong>选择，呼出后<strong>长按轮盘中心</strong>（或按住 <strong>R3</strong> 拨摇杆）可自由拖动屏幕位置。</span>
          </div>
        </section>

        <section class="hh-card gi-config-card">
          <div class="hh-card-head">
            <span class="hh-card-title">全局快捷轮盘设置</span>
            <span class="hh-card-badge">${count} 方向 · 手柄 + 键鼠通用</span>
          </div>

          <div class="cw-group">
            <div class="cw-row">
              <div class="cw-row-copy">
                <span class="cw-row-title">启用全局快捷轮盘</span>
                <span class="cw-row-sub">默认关闭；开启后无需打开主界面、无需选游戏，后台随时呼出</span>
              </div>
              ${renderSwitch("swGlobalWheelEnabled", enabled, "启用全局快捷轮盘")}
            </div>

            <div class="cw-row">
              <div class="cw-row-copy">
                <span class="cw-row-title">手柄呼出组合键</span>
                <span class="cw-row-sub">长按呼出，拨动摇杆松开即执行（按住 R3 拨摇杆移位置）</span>
              </div>
              <div class="mt-inline-actions">
                <span class="ks-caps">${comboBtns.map(b => `<kbd class="ks-cap ks-shoulder">${esc(b)}</kbd>`).join('<span class="ks-plus">+</span>')}</span>
                <button type="button" id="btnRecordWheelCombo" class="btn btn-sm ${isRecording ? "btn-primary" : ""}" data-focusable="true">${isRecording ? "请按手柄组合…" : "录制组合"}</button>
                <button type="button" id="btnResetWheelCombo" class="btn btn-sm" data-focusable="true">默认</button>
              </div>
            </div>

            <div class="cw-row">
              <div class="cw-row-copy">
                <span class="cw-row-title">键盘呼出快捷键</span>
                <span class="cw-row-sub">呼出后可用数字键 1–${count}、方向键、WASD、Enter 或鼠标点击操作</span>
              </div>
              <div class="mt-inline-actions">
                <span class="ks-caps">${actualHotkey?.ok && actualHotkey.effective ? formatWheelHotkeyCaps({ displayText: actualHotkey.effective }) : formatWheelHotkeyCaps(wheelHk)}${actualHotkey?.ok === true ? (actualHotkey.isFallback ? " · 回退键" : "") : " · 未注册"}</span>
                <button type="button" class="btn btn-sm" data-hotkey-learn="wheel" data-focusable="true">录制热键</button>
                <button type="button" id="btnResetWheelHotkey" class="btn btn-sm" data-focusable="true">默认</button>
              </div>
            </div>

            <div class="cw-row">
              <div class="cw-row-copy">
                <span class="cw-row-title">轮盘屏幕位置</span>
                <span class="cw-row-sub">${esc(posText)} · 呼出后长按轮盘中心 >0.25 秒可随意拖放</span>
              </div>
              <div class="mt-inline-actions">
                <button type="button" id="btnResetWheelPos" class="btn btn-sm" data-focusable="true" ${isCenterPos ? "disabled" : ""}>重置居中</button>
                <div class="seg-group compact">
                  <button type="button" class="seg-btn${count === 4 ? " active" : ""}" data-wheel-slices="4" data-focusable="true">4 方向</button>
                  <button type="button" class="seg-btn${count === 8 ? " active" : ""}" data-wheel-slices="8" data-focusable="true">8 方向</button>
                </div>
              </div>
            </div>
          </div>

          <div class="gi-slots-head">
            <span>各方向绑定动作</span>
            <button type="button" id="btnResetWheelSlots" class="btn btn-sm" data-focusable="true">恢复默认动作</button>
          </div>
          <div class="gi-slots-grid">
            ${slots.map((actId, i) => `
              <label class="gi-slot-item${i === previewSliceIdx ? " is-selected" : ""}" data-wheel-slot-wrap="${i}">
                <span class="gi-slot-dir">${i + 1}·${esc(dirLabels[i])}</span>
                <select data-wheel-slot="${i}" data-focusable="true" aria-label="${esc(dirLabels[i])}方向动作">
                  ${WHEEL_ACTIONS.map(a => `<option value="${esc(a.id)}"${a.id === actId ? " selected" : ""}>${esc(a.label)}</option>`).join("")}
                </select>
              </label>
            `).join("")}
          </div>
        </section>
      </div>
    `;
  }

  function buildVirtualDeckSvg(opts) {
    const {
      enabled, layout, leftModeTxt, rightModeTxt,
      haptics, strengthTxt, gyroMode, gyroTxt, widthPct, opacityPct
    } = opts;
    const isFull = layout === "full";
    const gyroOn = gyroMode !== "off";
    const panelAlpha = Math.max(0.35, Math.min(0.95, opacityPct / 100)).toFixed(2);
    const wingW = Math.round(98 + (widthPct - 14) * 2.2);
    const lx = 34, rx = 606 - wingW;
    return `
      <svg class="gi-deck-svg" viewBox="0 0 640 318" role="img" aria-label="Steam Deck 风格全局屏幕虚拟手柄可视化蓝图">
        <defs>
          <linearGradient id="gi-deck-shell" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0" stop-color="#193452" stop-opacity="0.92"/>
            <stop offset="1" stop-color="#0b1829" stop-opacity="0.98"/>
          </linearGradient>
          <linearGradient id="gi-deck-wing" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0" stop-color="#163b60" stop-opacity="${panelAlpha}"/>
            <stop offset="1" stop-color="#0c2239" stop-opacity="${panelAlpha}"/>
          </linearGradient>
          <pattern id="gi-pad-grid" width="10" height="10" patternUnits="userSpaceOnUse">
            <path d="M 10 0 L 0 0 0 10" fill="none" stroke="#6ec8ff" stroke-opacity="0.16" stroke-width="0.7"/>
          </pattern>
        </defs>

        <!-- Outer Handheld Deck Blueprint Contour -->
        <rect x="18" y="18" width="604" height="282" rx="44" fill="url(#gi-deck-shell)" stroke="#4ea8de" stroke-opacity="0.52" stroke-width="1.6"/>
        <rect x="24" y="24" width="592" height="270" rx="39" fill="none" stroke="#9be2ff" stroke-opacity="0.14" stroke-width="1"/>
        <!-- Top Shoulder Triggers Contour -->
        <path d="M 64 18 Q 92 7 148 11 L 160 18 Z" fill="#1d4468" stroke="#7fd2ff" stroke-opacity="0.6" stroke-width="1.2"/>
        <path d="M 576 18 Q 548 7 492 11 L 480 18 Z" fill="#1d4468" stroke="#7fd2ff" stroke-opacity="0.6" stroke-width="1.2"/>

        <!-- Center Widescreen Game Viewport -->
        <rect x="166" y="34" width="308" height="250" rx="12" fill="#07111e" stroke="#3c739e" stroke-opacity="0.55" stroke-width="1.3"/>
        <line x1="166" y1="70" x2="474" y2="70" stroke="#4ea8de" stroke-opacity="0.15" stroke-dasharray="4 4"/>
        <line x1="320" y1="34" x2="320" y2="284" stroke="#4ea8de" stroke-opacity="0.08" stroke-dasharray="4 4"/>

        <!-- Left Virtual Controller Wing -->
        <g>
          <rect x="${lx}" y="30" width="${wingW}" height="258" rx="20" fill="url(#gi-deck-wing)" stroke="${enabled ? "#5ad4ff" : "#4979a1"}" stroke-width="1.5"/>
          ${isFull ? `
            <!-- LT / LB -->
            <rect x="${lx + 8}" y="39" width="${Math.floor((wingW - 22) / 2)}" height="22" rx="7" fill="#193d60" stroke="#79ceff" stroke-opacity="0.55"/>
            <text x="${lx + 8 + Math.floor((wingW - 22) / 4)}" y="50" fill="#eaf7ff" font-size="10.5" font-weight="750" text-anchor="middle" dominant-baseline="central">LT</text>
            <rect x="${lx + 14 + Math.floor((wingW - 22) / 2)}" y="39" width="${Math.floor((wingW - 22) / 2)}" height="22" rx="7" fill="#193d60" stroke="#79ceff" stroke-opacity="0.55"/>
            <text x="${lx + 14 + Math.floor((wingW - 22) * 0.75)}" y="50" fill="#eaf7ff" font-size="10.5" font-weight="750" text-anchor="middle" dominant-baseline="central">LB</text>

            <!-- Sculpted Cross D-Pad + Left Analog Stick -->
            <g transform="translate(${lx + Math.round(wingW * 0.30)}, 98)">
              <path d="M-7 -21 H7 V-7 H21 V7 H7 V21 H-7 V7 H-21 V-7 H-7 Z" fill="#183b5c" stroke="#85d5ff" stroke-width="1.2" stroke-linejoin="round"/>
              <path d="M0 -16 l-3 4 h6 Z M0 16 l-3 -4 h6 Z M-16 0 l4 -3 v6 Z M16 0 l-4 -3 v6 Z" fill="#bfeaff"/>
            </g>
            <g transform="translate(${lx + Math.round(wingW * 0.73)}, 98)">
              <circle cx="0" cy="0" r="19" fill="#0d2036" stroke="#6ec6f7" stroke-width="1.2"/>
              <circle cx="0" cy="0" r="13" fill="#1b4368" stroke="#a6e4ff" stroke-width="1"/>
              <circle cx="0" cy="0" r="4.5" fill="#7ce0ff" opacity="0.75"/>
            </g>

            <!-- Left Square Trackpad -->
            <rect x="${lx + 10}" y="132" width="${wingW - 20}" height="112" rx="12" fill="url(#gi-pad-grid)" stroke="#5fd4ff" stroke-width="1.35"/>
            <rect x="${lx + 10}" y="132" width="${wingW - 20}" height="112" rx="12" fill="#133658" fill-opacity="0.45"/>
            <line x1="${lx + wingW / 2}" y1="144" x2="${lx + wingW / 2}" y2="232" stroke="#7dd6ff" stroke-opacity="0.24"/>
            <line x1="${lx + 20}" y1="188" x2="${lx + wingW - 20}" y2="188" stroke="#7dd6ff" stroke-opacity="0.24"/>
            <text x="${lx + wingW / 2}" y="181" fill="#eaf8ff" font-size="11.5" font-weight="700" text-anchor="middle" dominant-baseline="central">左触控板</text>
            <text x="${lx + wingW / 2}" y="198" fill="#84d9ff" font-size="10" font-weight="600" text-anchor="middle" dominant-baseline="central">${esc(leftModeTxt)}</text>

            <!-- Select / L3 -->
            <rect x="${lx + 10}" y="253" width="${Math.floor((wingW - 26) / 2)}" height="22" rx="11" fill="#15324f" stroke="#6dbef0" stroke-opacity="0.5"/>
            <text x="${lx + 10 + Math.floor((wingW - 26) / 4)}" y="264" fill="#d9f0ff" font-size="9.5" font-weight="700" text-anchor="middle" dominant-baseline="central">选择</text>
            <rect x="${lx + 16 + Math.floor((wingW - 26) / 2)}" y="253" width="${Math.floor((wingW - 26) / 2)}" height="22" rx="11" fill="#15324f" stroke="#6dbef0" stroke-opacity="0.5"/>
            <text x="${lx + 16 + Math.floor((wingW - 26) * 0.75)}" y="264" fill="#d9f0ff" font-size="9.5" font-weight="700" text-anchor="middle" dominant-baseline="central">L3</text>
          ` : `
            <!-- Touchpads-Only Tall Left Pad -->
            <rect x="${lx + 10}" y="46" width="${wingW - 20}" height="226" rx="14" fill="url(#gi-pad-grid)" stroke="#5fd4ff" stroke-width="1.4"/>
            <rect x="${lx + 10}" y="46" width="${wingW - 20}" height="226" rx="14" fill="#133658" fill-opacity="0.45"/>
            <text x="${lx + wingW / 2}" y="150" fill="#eaf8ff" font-size="12" font-weight="700" text-anchor="middle" dominant-baseline="central">左触控板</text>
            <text x="${lx + wingW / 2}" y="170" fill="#84d9ff" font-size="10.5" font-weight="600" text-anchor="middle" dominant-baseline="central">${esc(leftModeTxt)}</text>
          `}
        </g>

        <!-- Right Virtual Controller Wing -->
        <g>
          <rect x="${rx}" y="30" width="${wingW}" height="258" rx="20" fill="url(#gi-deck-wing)" stroke="${enabled ? "#5ad4ff" : "#4979a1"}" stroke-width="1.5"/>
          ${isFull ? `
            <!-- RB / RT -->
            <rect x="${rx + 8}" y="39" width="${Math.floor((wingW - 22) / 2)}" height="22" rx="7" fill="#193d60" stroke="#79ceff" stroke-opacity="0.55"/>
            <text x="${rx + 8 + Math.floor((wingW - 22) / 4)}" y="50" fill="#eaf7ff" font-size="10.5" font-weight="750" text-anchor="middle" dominant-baseline="central">RB</text>
            <rect x="${rx + 14 + Math.floor((wingW - 22) / 2)}" y="39" width="${Math.floor((wingW - 22) / 2)}" height="22" rx="7" fill="#193d60" stroke="#79ceff" stroke-opacity="0.55"/>
            <text x="${rx + 14 + Math.floor((wingW - 22) * 0.75)}" y="50" fill="#eaf7ff" font-size="10.5" font-weight="750" text-anchor="middle" dominant-baseline="central">RT</text>

            <!-- Right Analog Stick + ABXY Diamond -->
            <g transform="translate(${rx + Math.round(wingW * 0.27)}, 98)">
              <circle cx="0" cy="0" r="19" fill="#0d2036" stroke="#6ec6f7" stroke-width="1.2"/>
              <circle cx="0" cy="0" r="13" fill="#1b4368" stroke="#a6e4ff" stroke-width="1"/>
              <circle cx="0" cy="0" r="4.5" fill="#7ce0ff" opacity="0.75"/>
            </g>
            <g transform="translate(${rx + Math.round(wingW * 0.71)}, 98)">
              <circle cx="0" cy="-15" r="8.5" fill="#1b3958" stroke="#f6d668" stroke-width="1.2"/>
              <text x="0" y="-15" fill="#ffe484" font-size="9.5" font-weight="750" text-anchor="middle" dominant-baseline="central">Y</text>
              <circle cx="-15" cy="0" r="8.5" fill="#1b3958" stroke="#7ac8ff" stroke-width="1.2"/>
              <text x="-15" y="0" fill="#9ed8ff" font-size="9.5" font-weight="750" text-anchor="middle" dominant-baseline="central">X</text>
              <circle cx="15" cy="0" r="8.5" fill="#1b3958" stroke="#ff8a82" stroke-width="1.2"/>
              <text x="15" y="0" fill="#ffa8a1" font-size="9.5" font-weight="750" text-anchor="middle" dominant-baseline="central">B</text>
              <circle cx="0" cy="15" r="8.5" fill="#1b3958" stroke="#82ea9e" stroke-width="1.2"/>
              <text x="0" y="15" fill="#9df4b3" font-size="9.5" font-weight="750" text-anchor="middle" dominant-baseline="central">A</text>
            </g>

            <!-- Right Square Trackpad with Haptic/Gyro Ripple -->
            <rect x="${rx + 10}" y="132" width="${wingW - 20}" height="112" rx="12" fill="url(#gi-pad-grid)" stroke="${gyroOn ? "#55f0c4" : "#5fd4ff"}" stroke-width="1.45"/>
            <rect x="${rx + 10}" y="132" width="${wingW - 20}" height="112" rx="12" fill="#133658" fill-opacity="0.45"/>
            <circle cx="${rx + wingW / 2}" cy="188" r="32" fill="none" stroke="${gyroOn ? "#55f0c4" : "#7ad4ff"}" stroke-opacity="0.26" stroke-dasharray="3 3"/>
            <circle cx="${rx + wingW / 2}" cy="188" r="20" fill="none" stroke="${haptics ? "#7ae0ff" : "#5c8bb0"}" stroke-opacity="0.24"/>
            <text x="${rx + wingW / 2}" y="179" fill="#eaf8ff" font-size="11.5" font-weight="700" text-anchor="middle" dominant-baseline="central">右触控板</text>
            <text x="${rx + wingW / 2}" y="196" fill="#84d9ff" font-size="10" font-weight="600" text-anchor="middle" dominant-baseline="central">${esc(rightModeTxt)}</text>
            ${gyroOn ? `<text x="${rx + wingW / 2}" y="214" fill="#6ef5cc" font-size="9" font-weight="700" text-anchor="middle" dominant-baseline="central">⟲ 体感联动</text>` : ""}

            <!-- R3 / Start -->
            <rect x="${rx + 10}" y="253" width="${Math.floor((wingW - 26) / 2)}" height="22" rx="11" fill="#15324f" stroke="#6dbef0" stroke-opacity="0.5"/>
            <text x="${rx + 10 + Math.floor((wingW - 26) / 4)}" y="264" fill="#d9f0ff" font-size="9.5" font-weight="700" text-anchor="middle" dominant-baseline="central">R3</text>
            <rect x="${rx + 16 + Math.floor((wingW - 26) / 2)}" y="253" width="${Math.floor((wingW - 26) / 2)}" height="22" rx="11" fill="#15324f" stroke="#6dbef0" stroke-opacity="0.5"/>
            <text x="${rx + 16 + Math.floor((wingW - 26) * 0.75)}" y="264" fill="#d9f0ff" font-size="9.5" font-weight="700" text-anchor="middle" dominant-baseline="central">开始</text>
          ` : `
            <!-- Touchpads-Only Tall Right Pad -->
            <rect x="${rx + 10}" y="46" width="${wingW - 20}" height="226" rx="14" fill="url(#gi-pad-grid)" stroke="${gyroOn ? "#55f0c4" : "#5fd4ff"}" stroke-width="1.45"/>
            <rect x="${rx + 10}" y="46" width="${wingW - 20}" height="226" rx="14" fill="#133658" fill-opacity="0.45"/>
            <circle cx="${rx + wingW / 2}" cy="159" r="34" fill="none" stroke="${gyroOn ? "#55f0c4" : "#7ad4ff"}" stroke-opacity="0.28" stroke-dasharray="3 3"/>
            <text x="${rx + wingW / 2}" y="148" fill="#eaf8ff" font-size="12" font-weight="700" text-anchor="middle" dominant-baseline="central">右触控板</text>
            <text x="${rx + wingW / 2}" y="167" fill="#84d9ff" font-size="10.5" font-weight="600" text-anchor="middle" dominant-baseline="central">${esc(rightModeTxt)}</text>
            ${gyroOn ? `<text x="${rx + wingW / 2}" y="187" fill="#6ef5cc" font-size="9.5" font-weight="700" text-anchor="middle" dominant-baseline="central">⟲ 体感联动</text>` : ""}
          `}
        </g>

        <!-- Center Screen Telemetry & Capability Callouts -->
        <text x="320" y="53" fill="#82c9f4" font-size="10.5" font-weight="700" text-anchor="middle" dominant-baseline="central">STEAM DECK 双翼控制蓝图 · 零抢焦点透传</text>
        <text x="320" y="128" fill="#eef8ff" font-size="14" font-weight="750" text-anchor="middle" dominant-baseline="central">${isFull ? "完整虚拟手柄 + 双触控板" : "极简双触控板模式"}</text>
        <text x="320" y="149" fill="#90b4d4" font-size="11" text-anchor="middle" dominant-baseline="central">单侧宽度 ${widthPct}% · 面板不透明度 ${opacityPct}%</text>

        <g transform="translate(320, 192)">
          <rect x="-126" y="-15" width="120" height="28" rx="14" fill="${haptics ? "rgba(24,116,172,0.38)" : "rgba(20,35,54,0.65)"}" stroke="${haptics ? "#62d4ff" : "#3a5875"}"/>
          <text x="-66" y="-1" fill="${haptics ? "#d9f6ff" : "#89a5bf"}" font-size="10.5" font-weight="700" text-anchor="middle" dominant-baseline="central">(((●))) 震动：${esc(haptics ? strengthTxt : "关闭")}</text>
          <rect x="6" y="-15" width="122" height="28" rx="14" fill="${gyroOn ? "rgba(20,128,98,0.38)" : "rgba(20,35,54,0.65)"}" stroke="${gyroOn ? "#4de6b8" : "#3a5875"}"/>
          <text x="67" y="-1" fill="${gyroOn ? "#d4fff0" : "#89a5bf"}" font-size="10.5" font-weight="700" text-anchor="middle" dominant-baseline="central">⟲ 体感：${esc(gyroTxt)}</text>
        </g>
        <text x="320" y="256" fill="#7196b8" font-size="10" text-anchor="middle" dominant-baseline="central">游戏画面中央无遮挡 · 支持触屏多指并发按下</text>
      </svg>
    `;
  }

  function buildProtocolControllerSvg(opts) {
    const {
      enabled,
      profile,
      swapAbxy,
      rawGyro,
      touchpadComboTxt,
      rumble,
      connected,
      slotLabel,
      hidHideCloaked,
      hidHideInstalled
    } = opts;

    const isSteamDeck = profile === "steamdeck";
    const isPs4 = profile === "ps4";
    const isNs = profile === "ns";
    const isNativeOff = !enabled;
    const accent = isNativeOff
      ? "#64748b"
      : isSteamDeck
        ? "#22d3ee"
        : isPs4
          ? "#38bdf8"
          : isNs
            ? "#ff7b72"
            : "#34d399";
    const accentSoft = isNativeOff
      ? "rgba(100,116,139,0.16)"
      : isSteamDeck
        ? "rgba(34,211,238,0.18)"
        : isPs4
          ? "rgba(56,189,248,0.18)"
          : isNs
            ? "rgba(255,123,114,0.18)"
            : "rgba(52,211,153,0.18)";
    const targetTitle = isNativeOff
      ? "原装实体手柄直连（当前未开启协议转换）"
      : isSteamDeck
        ? "真·SteamDeck 复合手柄 (VID 28DE · PID 1205)"
        : isPs4
          ? "索尼 PS4 手柄 (DualShock 4 · 054C:05C4)"
          : isNs
            ? "任天堂 NS 键位手柄 (A↔B · X↔Y 反转)"
            : `标准 Xbox 360 虚拟手柄${slotLabel ? ` (${slotLabel})` : ""}`;

    const effPs4 = !isNativeOff && isPs4;
    const effNs = !isNativeOff && isNs;
    const effDeck = !isNativeOff && isSteamDeck;
    const effSwap = !isNativeOff && swapAbxy;

    const shL2 = effPs4 ? "L2" : effNs ? "ZL" : effDeck ? "L2" : "LT";
    const shL1 = effPs4 ? "L1" : effNs ? "L" : effDeck ? "L1" : "LB";
    const shR1 = effPs4 ? "R1" : effNs ? "R" : effDeck ? "R1" : "RB";
    const shR2 = effPs4 ? "R2" : effNs ? "ZR" : effDeck ? "R2" : "RT";

    const topLbl = effPs4 ? "△" : (effSwap ? "X" : "Y");
    const rightLbl = effPs4 ? "○" : (effSwap ? "A" : "B");
    const botLbl = effPs4 ? "×" : (effSwap ? "B" : "A");
    const leftLbl = effPs4 ? "□" : (effSwap ? "Y" : "X");

    const topColor = effPs4 ? "#4ade80" : (effSwap ? "#7dd3fc" : "#facc15");
    const rightColor = effPs4 ? "#fb7185" : (effSwap ? "#ff7b72" : "#f87171");
    const botColor = effPs4 ? "#60a5fa" : (effSwap ? "#6ee7b7" : "#4ade80");
    const leftColor = effPs4 ? "#e879f9" : (effSwap ? "#fde047" : "#60a5fa");

    const topSub = effSwap ? "原X" : "原Y";
    const rightSub = effSwap ? "原A" : "原B";
    const botSub = effSwap ? "原B" : "原A";
    const leftSub = effSwap ? "原Y" : "原X";

    const gyroPillOn = !isNativeOff && (isPs4 || isSteamDeck) && rawGyro;
    const gyroPillTxt = isNativeOff
      ? "原装未接管"
      : (isPs4 || isSteamDeck)
        ? (rawGyro ? "1:1 原生直通 Steam" : "直通已关")
        : "由体感页按需接管";
    const pipeRightLabel = isNativeOff
      ? "原装直连 (未转换)"
      : isSteamDeck
        ? "SteamDeck (28DE:1205)"
        : isPs4
          ? "虚拟 PS4 (○×△□)"
          : isNs
            ? "虚拟 NS (AB·XY互换)"
            : "虚拟 Xbox 360";
    const pipeMidLabel = isNativeOff
      ? "零转换 · 零后台占用"
      : hidHideCloaked
        ? "防双输入已生效 (HidHide)"
        : isSteamDeck
          ? "HIDMaestro + USB/IP"
          : (hidHideInstalled ? "防双输入已就绪 (HidHide)" : "ViGEmBus 协议转换");

    return `
      <svg class="gi-deck-svg" viewBox="0 0 640 306" role="img" aria-label="手柄协议转换实时预览">
        <defs>
          <linearGradient id="gi-proto-bg" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0%" stop-color="#0a1829"/>
            <stop offset="100%" stop-color="#050c17"/>
          </linearGradient>
          <linearGradient id="gi-proto-shell" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0%" stop-color="#193350"/>
            <stop offset="100%" stop-color="#0d1d31"/>
          </linearGradient>
        </defs>

        <rect x="8" y="8" width="624" height="290" rx="18" fill="url(#gi-proto-bg)" stroke="#294c6e" stroke-width="1.3"/>

        <!-- Top Protocol Pipeline Banner -->
        <g>
          <rect x="26" y="20" width="166" height="28" rx="9" fill="#10253d" stroke="#3c6b96" stroke-width="1.1"/>
          <text x="109" y="34" fill="#d6ecff" font-size="11" font-weight="700" text-anchor="middle" dominant-baseline="central">机身实体手柄 (XInput)</text>

          <line x1="198" y1="34" x2="246" y2="34" stroke="${enabled ? accent : "#4c6e8e"}" stroke-width="1.6" stroke-dasharray="${enabled ? "none" : "4 3"}"/>
          <polygon points="246,34 239,30 239,38" fill="${enabled ? accent : "#4c6e8e"}"/>

          <rect x="252" y="20" width="136" height="28" rx="9" fill="${hidHideCloaked ? "rgba(16,112,84,0.38)" : "#102236"}" stroke="${hidHideCloaked ? "#34d399" : "#385b7d"}" stroke-width="1.1"/>
          <text x="320" y="34" fill="${hidHideCloaked ? "#bbf7d0" : "#9dc0df"}" font-size="10.2" font-weight="700" text-anchor="middle" dominant-baseline="central">${pipeMidLabel}</text>

          <line x1="394" y1="34" x2="442" y2="34" stroke="${enabled ? accent : "#4c6e8e"}" stroke-width="1.6" stroke-dasharray="${enabled ? "none" : "4 3"}"/>
          <polygon points="442,34 435,30 435,38" fill="${enabled ? accent : "#4c6e8e"}"/>

          <rect x="448" y="20" width="166" height="28" rx="9" fill="${enabled ? accentSoft : "#102236"}" stroke="${enabled ? accent : "#3c6184"}" stroke-width="1.3"/>
          <text x="531" y="34" fill="#f0f9ff" font-size="10.8" font-weight="750" text-anchor="middle" dominant-baseline="central">${pipeRightLabel}</text>
        </g>

        <!-- Shoulder Triggers -->
        <g>
          <rect x="158" y="60" width="52" height="20" rx="6" fill="#163352" stroke="${accent}" stroke-opacity="0.55"/>
          <text x="184" y="70" fill="#e4f4ff" font-size="10.5" font-weight="750" text-anchor="middle" dominant-baseline="central">${shL2}</text>
          <rect x="216" y="64" width="48" height="18" rx="6" fill="#152e4a" stroke="#5ea8dc" stroke-opacity="0.45"/>
          <text x="240" y="73" fill="#cde8ff" font-size="10" font-weight="700" text-anchor="middle" dominant-baseline="central">${shL1}</text>

          <rect x="376" y="64" width="48" height="18" rx="6" fill="#152e4a" stroke="#5ea8dc" stroke-opacity="0.45"/>
          <text x="400" y="73" fill="#cde8ff" font-size="10" font-weight="700" text-anchor="middle" dominant-baseline="central">${shR1}</text>
          <rect x="430" y="60" width="52" height="20" rx="6" fill="#163352" stroke="${accent}" stroke-opacity="0.55"/>
          <text x="456" y="70" fill="#e4f4ff" font-size="10.5" font-weight="750" text-anchor="middle" dominant-baseline="central">${shR2}</text>
        </g>

        <!-- Sculpted Controller Chassis (Symmetric X=320) -->
        <path d="M 192 80 H 448 C 482 80 502 104 506 142 L 512 206 C 514 232 495 248 474 246 C 456 244 444 226 430 208 H 210 C 196 226 184 244 166 246 C 145 248 126 232 128 206 L 134 142 C 138 104 158 80 192 80 Z"
              fill="url(#gi-proto-shell)" stroke="${enabled ? accent : "#436d93"}" stroke-width="1.8"/>

        ${isSteamDeck && !isNativeOff ? `
          <rect x="260" y="88" width="120" height="40" rx="8" fill="#0b1829" stroke="#22d3ee" stroke-width="1.3"/>
          <text x="320" y="102" fill="#e6fcff" font-size="10.5" font-weight="750" text-anchor="middle" dominant-baseline="central">SteamDeck 复合协议</text>
          <text x="320" y="118" fill="#67e8f9" font-size="9.2" font-weight="650" text-anchor="middle" dominant-baseline="central">28DE:1205 · 原生六轴/背键</text>

          <g transform="translate(196, 126)">
            <circle cx="0" cy="0" r="19" fill="#0a1829" stroke="#22d3ee" stroke-opacity="0.85" stroke-width="1.3"/>
            <circle cx="0" cy="0" r="12.5" fill="#173757" stroke="#a6e1ff" stroke-width="1"/>
            <text x="0" y="0" fill="#d9f2ff" font-size="9" font-weight="700" text-anchor="middle" dominant-baseline="central">LS</text>
          </g>
          <rect x="234" y="148" width="44" height="44" rx="8" fill="#0b1829" stroke="#38bdf8" stroke-width="1.25"/>
          <text x="256" y="170" fill="#9ce6ff" font-size="9" font-weight="700" text-anchor="middle" dominant-baseline="central">左板</text>
          <rect x="362" y="148" width="44" height="44" rx="8" fill="#0b1829" stroke="#38bdf8" stroke-width="1.25"/>
          <text x="384" y="170" fill="#9ce6ff" font-size="9" font-weight="700" text-anchor="middle" dominant-baseline="central">右板</text>
          <rect x="288" y="150" width="64" height="17" rx="8.5" fill="#10253e" stroke="#22d3ee" stroke-opacity="0.6"/>
          <text x="320" y="159" fill="#cffafe" font-size="8.6" font-weight="700" text-anchor="middle" dominant-baseline="central">STEAM · ···</text>
          <rect x="288" y="173" width="64" height="17" rx="8.5" fill="#10253e" stroke="#38bdf8" stroke-opacity="0.55"/>
          <text x="320" y="182" fill="#bae6fd" font-size="8.5" font-weight="700" text-anchor="middle" dominant-baseline="central">L4 / R4 背键</text>
        ` : isPs4 && !isNativeOff ? `
          <rect x="278" y="81" width="84" height="4" rx="2" fill="#38bdf8"/>
          <rect x="256" y="90" width="128" height="52" rx="8" fill="#0b1829" stroke="#53c0f8" stroke-width="1.3"/>
          <text x="320" y="109" fill="#eaf7ff" font-size="11" font-weight="750" text-anchor="middle" dominant-baseline="central">PS4 触摸板按键</text>
          <text x="320" y="127" fill="#7dd3fc" font-size="9.8" font-weight="650" text-anchor="middle" dominant-baseline="central">${esc(touchpadComboTxt)}</text>

          <rect x="232" y="95" width="16" height="24" rx="5" fill="#173554" stroke="#68a8d8" stroke-opacity="0.55"/>
          <rect x="392" y="95" width="16" height="24" rx="5" fill="#173554" stroke="#68a8d8" stroke-opacity="0.55"/>

          <g transform="translate(196, 134)">
            <path d="M-7 -22 H7 V-7 H22 V7 H7 V22 H-7 V7 H-22 V-7 H-7 Z" fill="#142e4a" stroke="#76c4f5" stroke-width="1.2" stroke-linejoin="round"/>
            <circle cx="0" cy="0" r="4" fill="#0b1b2e"/>
          </g>

          <g transform="translate(264, 180)">
            <circle cx="0" cy="0" r="21" fill="#0a1829" stroke="#64b8ec" stroke-width="1.3"/>
            <circle cx="0" cy="0" r="14" fill="#173757" stroke="#9cd9ff" stroke-width="1"/>
            <text x="0" y="0" fill="#cbeaff" font-size="9.5" font-weight="700" text-anchor="middle" dominant-baseline="central">L3</text>
          </g>
          <circle cx="320" cy="176" r="11" fill="#10253e" stroke="#60a5fa" stroke-width="1.2"/>
          <text x="320" y="176" fill="#dbeafe" font-size="8.8" font-weight="750" text-anchor="middle" dominant-baseline="central">PS</text>
          <g transform="translate(376, 180)">
            <circle cx="0" cy="0" r="21" fill="#0a1829" stroke="#64b8ec" stroke-width="1.3"/>
            <circle cx="0" cy="0" r="14" fill="#173757" stroke="#9cd9ff" stroke-width="1"/>
            <text x="0" y="0" fill="#cbeaff" font-size="9.5" font-weight="700" text-anchor="middle" dominant-baseline="central">R3</text>
          </g>
        ` : `
          <rect x="260" y="92" width="120" height="38" rx="8" fill="#0c1b2e" stroke="${accent}" stroke-opacity="0.5"/>
          <text x="320" y="105" fill="#eef8ff" font-size="10.5" font-weight="750" text-anchor="middle" dominant-baseline="central">${isNativeOff ? "原装实体手柄直连" : (swapAbxy ? "A ⇄ B · X ⇄ Y 已互换" : "标准 Xbox 键位直通")}</text>
          <text x="320" y="120" fill="#8ec5ea" font-size="9.2" font-weight="600" text-anchor="middle" dominant-baseline="central">${isNativeOff ? "点击右侧身份即可切换" : (isNs ? "对齐任天堂确认/取消布局" : (slotLabel || "XInput 标准协议"))}</text>

          <g transform="translate(196, 128)">
            <circle cx="0" cy="0" r="21" fill="#0a1829" stroke="${accent}" stroke-opacity="0.8" stroke-width="1.3"/>
            <circle cx="0" cy="0" r="14" fill="#173757" stroke="#a6e1ff" stroke-width="1"/>
            <text x="0" y="0" fill="#d9f2ff" font-size="9.5" font-weight="700" text-anchor="middle" dominant-baseline="central">LS</text>
          </g>
          <g transform="translate(256, 178)">
            <path d="M-6 -18 H6 V-6 H18 V6 H6 V18 H-6 V6 H-18 V-6 H-6 Z" fill="#142e4a" stroke="#76c4f5" stroke-width="1.15" stroke-linejoin="round"/>
          </g>
          <g transform="translate(384, 178)">
            <circle cx="0" cy="0" r="21" fill="#0a1829" stroke="${accent}" stroke-opacity="0.8" stroke-width="1.3"/>
            <circle cx="0" cy="0" r="14" fill="#173757" stroke="#a6e1ff" stroke-width="1"/>
            <text x="0" y="0" fill="#d9f2ff" font-size="9.5" font-weight="700" text-anchor="middle" dominant-baseline="central">RS</text>
          </g>
        `}

        <!-- Right Face Button Diamond -->
        <g transform="translate(444, 130)">
          <circle cx="0" cy="-25" r="11.5" fill="#11263f" stroke="${topColor}" stroke-width="1.5"/>
          <text x="0" y="-25" fill="${topColor}" font-size="11.5" font-weight="800" text-anchor="middle" dominant-baseline="central">${topLbl}</text>

          <circle cx="25" cy="0" r="11.5" fill="#11263f" stroke="${rightColor}" stroke-width="1.5"/>
          <text x="25" y="0" fill="${rightColor}" font-size="11.5" font-weight="800" text-anchor="middle" dominant-baseline="central">${rightLbl}</text>

          <circle cx="0" cy="25" r="11.5" fill="#11263f" stroke="${botColor}" stroke-width="1.5"/>
          <text x="0" y="25" fill="${botColor}" font-size="12" font-weight="800" text-anchor="middle" dominant-baseline="central">${botLbl}</text>

          <circle cx="-25" cy="0" r="11.5" fill="#11263f" stroke="${leftColor}" stroke-width="1.5"/>
          <text x="-25" y="0" fill="${leftColor}" font-size="11.5" font-weight="800" text-anchor="middle" dominant-baseline="central">${leftLbl}</text>

          <circle cx="0" cy="0" r="3" fill="#23486e"/>
          ${(effPs4 || effSwap) ? `
            <text x="0" y="45" fill="#9bc2e2" font-size="8.8" font-weight="700" text-anchor="middle" dominant-baseline="central">${effSwap ? "AB·XY 已反转" : "索尼 ○×△□ 键位"}</text>
          ` : ""}
        </g>

        <!-- Key Mapping Legend -->
        <g transform="translate(560, 145)">
          <rect x="-46" y="-44" width="94" height="88" rx="10" fill="rgba(12,27,46,0.86)" stroke="#2b5278"/>
          <text x="1" y="-28" fill="#8cc4ec" font-size="9.5" font-weight="700" text-anchor="middle" dominant-baseline="central">实体 → 虚拟</text>
          <text x="1" y="-11" fill="#e6f4ff" font-size="9.8" font-weight="700" text-anchor="middle" dominant-baseline="central">${topSub} → ${topLbl}</text>
          <text x="1" y="5" fill="#e6f4ff" font-size="9.8" font-weight="700" text-anchor="middle" dominant-baseline="central">${rightSub} → ${rightLbl}</text>
          <text x="1" y="21" fill="#e6f4ff" font-size="9.8" font-weight="700" text-anchor="middle" dominant-baseline="central">${botSub} → ${botLbl}</text>
          <text x="1" y="36" fill="#9ed8ff" font-size="9.2" font-weight="650" text-anchor="middle" dominant-baseline="central">${leftSub} → ${leftLbl}</text>
        </g>

        <!-- Connection Telemetry -->
        <g transform="translate(78, 145)">
          <rect x="-52" y="-44" width="102" height="88" rx="10" fill="rgba(12,27,46,0.86)" stroke="#2b5278"/>
          <text x="-1" y="-27" fill="#8cc4ec" font-size="9.5" font-weight="700" text-anchor="middle" dominant-baseline="central">连接状态</text>
          <text x="-1" y="-8" fill="${connected ? "#6ee7b7" : (enabled ? "#fcd34d" : "#94b2ce")}" font-size="10.5" font-weight="750" text-anchor="middle" dominant-baseline="central">${connected ? "● 已挂载在线" : (enabled ? "● 等待驱动" : "○ 当前关闭")}</text>
          <text x="-1" y="12" fill="#d8ecff" font-size="9.5" font-weight="650" text-anchor="middle" dominant-baseline="central">屏幕遮挡：0%</text>
          <text x="-1" y="30" fill="#9bc2e2" font-size="9" font-weight="600" text-anchor="middle" dominant-baseline="central">退出自动恢复</text>
        </g>

        <text x="320" y="232" fill="#bfe4ff" font-size="11" font-weight="700" text-anchor="middle" dominant-baseline="central">${esc(targetTitle)}</text>
        <g transform="translate(320, 268)">
          <rect x="-276" y="-13" width="178" height="26" rx="13" fill="${gyroPillOn ? "rgba(16,118,92,0.38)" : "rgba(18,34,54,0.75)"}" stroke="${gyroPillOn ? "#34d399" : "#355677"}"/>
          <text x="-187" y="0" fill="${gyroPillOn ? "#d1fae5" : "#9ab8d4"}" font-size="10" font-weight="700" text-anchor="middle" dominant-baseline="central">⟲ 陀螺仪：${esc(gyroPillTxt)}</text>

          <rect x="-89" y="-13" width="178" height="26" rx="13" fill="${rumble ? "rgba(24,112,168,0.38)" : "rgba(18,34,54,0.75)"}" stroke="${rumble ? "#56ccf2" : "#355677"}"/>
          <text x="0" y="0" fill="${rumble ? "#e0f7ff" : "#9ab8d4"}" font-size="10" font-weight="700" text-anchor="middle" dominant-baseline="central">(((●))) 震动：${rumble ? "游戏震动回传实体马达" : "震动回传关闭"}</text>

          <rect x="98" y="-13" width="178" height="26" rx="13" fill="${hidHideCloaked ? "rgba(16,118,92,0.38)" : "rgba(18,34,54,0.75)"}" stroke="${hidHideCloaked ? "#34d399" : "#355677"}"/>
          <text x="187" y="0" fill="${hidHideCloaked ? "#d1fae5" : "#9ab8d4"}" font-size="10" font-weight="700" text-anchor="middle" dominant-baseline="central">⛨ 防双输入：${hidHideCloaked ? "原手柄已隐身隔离" : "按需自动隐藏"}</text>
        </g>
      </svg>
    `;
  }

  function renderVpadPage(settings, gyroStatus, renderSwitch, vcStatus) {
    const vcEnabled = settings?.virtualControllerEnabled === true;
    const rawProfile = String(settings?.virtualControllerProfile || "ps4").toLowerCase();
    const profile = rawProfile === "steamdeck" || rawProfile === "deck" ? "steamdeck" : rawProfile === "ns" ? "ns" : rawProfile === "xbox" ? "xbox" : "ps4";
    const swapAbxySetting = settings?.virtualControllerSwapAbxy === true;
    const swapAbxyEffective = profile === "ns" || swapAbxySetting;
    const rawGyro = settings?.virtualControllerRawGyro === true;
    const backKeysToDs4Touchpad = settings?.virtualControllerBackKeysToDs4Touchpad === true;
    const tpCombo = ["back_start", "ls_rs", "guide", "off"].includes(settings?.virtualControllerTouchpadCombo)
      ? settings.virtualControllerTouchpadCombo
      : "back_start";
    const rumble = settings?.virtualControllerRumblePassthrough === true;
    const autoHidHide = settings?.virtualControllerAutoHidHide === true;

    const gyroCfg = settings?.gyro || {};
    const dsuMode = String(gyroCfg.mode || gyroStatus?.effectiveMode || "off").toLowerCase();
    const dsuEnabled = dsuMode === "dsu" || dsuMode === "both" || gyroStatus?.dsuEnabled === true;
    const dsuPort = Number(gyroCfg.dsuPort || gyroStatus?.dsuPort || 26760) || 26760;

    const vigemInstalled = (vcStatus?.viGEmInstalled ?? gyroStatus?.viGEmInstalled) === true;
    const sdComp = vcStatus?.steamDeckComponent || {};
    const sdInstalled = sdComp.installed === true;
    const sdDriverReady = sdComp.driverReady === true;
    const sdBusy = sdComp.busy === true;
    const sdProgress = Number(sdComp.progress || 0);
    const sdOpText = String(sdComp.operationText || "");
    const sdErr = String(sdComp.lastError || "");
    const hidInfo = vcStatus?.hidHide || {};
    const hidHideInstalled = (hidInfo.installed ?? gyroStatus?.hidHideInstalled) === true;
    const hidHideCloaked = hidInfo.cloakActive === true;
    const vcConnected = vcStatus?.settled === true && vcStatus?.profile === profile && vcStatus.connected === true && !vcStatus.errorText;
    const vcSlot = vcStatus?.assignedSlot != null ? `P${Number(vcStatus.assignedSlot) + 1}` : "";
    const vcErr = vcStatus?.settled === true ? String(vcStatus?.errorText || "").trim() : "";
    const imuReady = gyroStatus?.sensorAvailable !== false;

    const tpComboTxt = tpCombo === "back_start"
      ? "选择+开始 触发"
      : tpCombo === "ls_rs"
        ? "L3+R3 触发"
        : tpCombo === "guide"
          ? "菜单键触发"
          : "已关闭模拟";

    const touchEnabled = settings?.globalTouchpadEnabled === true;
    const layout = settings?.globalVirtualGamepadLayout === "touchpads" ? "touchpads" : "full";
    const leftMode = ["dpad", "lstick", "scroll", "ds4_pad"].includes(settings?.globalTouchpadLeftMode) ? settings.globalTouchpadLeftMode : "dpad";
    const rightMode = ["rstick", "mouse", "ds4_pad"].includes(settings?.globalTouchpadRightMode) ? settings.globalTouchpadRightMode : "rstick";
    const haptics = settings?.globalVpadHapticsEnabled === true;
    const strength = ["light", "standard", "strong"].includes(settings?.globalVpadHapticsStrength) ? settings.globalVpadHapticsStrength : "standard";
    const gyroMode = ["off", "touch_rpad", "hold_lt", "always"].includes(settings?.globalVpadGyroMode) ? settings.globalVpadGyroMode : "off";
    const widthPct = Math.max(14, Math.min(28, Number(settings?.globalTouchpadWidthPercent) || 18));
    const opacityPct = Math.max(20, Math.min(85, Number(settings?.globalTouchpadOpacityPercent) || 52));

    const leftModeTxt = leftMode === "dpad" ? "十字键" : leftMode === "lstick" ? "左摇杆" : leftMode === "ds4_pad" ? "PS4左触控" : "上下滚轮";
    const rightModeTxt = rightMode === "rstick" ? "右摇杆 · R3" : rightMode === "ds4_pad" ? "PS4右触控" : "鼠标 · 左键";
    const strengthTxt = strength === "light" ? "轻快" : strength === "strong" ? "强劲" : "标准";
    const gyroTxt = gyroMode === "touch_rpad" ? "触右板激活" : gyroMode === "hold_lt" ? "按住 LT" : gyroMode === "always" ? "常驻开启" : "已关闭";

    const showTouchBlueprint = false;
    const stageBadgeText = vcEnabled
      ? (vcConnected
        ? (profile === "steamdeck" ? "SteamDeck 在线 (28DE:1205)" : profile === "ps4" ? "PS4 手柄在线 · 零屏幕遮挡" : profile === "ns" ? `NS 键位在线${vcSlot ? " · " + vcSlot : ""}` : `Xbox 在线${vcSlot ? " · " + vcSlot : ""}`)
        : (vcErr || (profile === "steamdeck" ? "等待外置 Steam Deck 宿主连接" : "等待 ViGEmBus 连接")))
      : (vcStatus?.settled === false ? "关闭设置已保存，正在核对" : "已关闭虚拟输出");

    const hidSubText = hidInfo.statusText
      ? hidInfo.statusText
      : (hidHideInstalled
        ? "隐藏实体手柄用于避免双输入；实际状态以驱动回读为准"
        : "推荐安装：把实体 Xbox 转成 PS4/NS 时隐藏原手柄，防止游戏同时收到两份按键信号");

    return `
      <div class="gi-split-grid">
        <section class="hh-card gi-stage-card">
          <div class="hh-card-head">
            <div class="mt-inline-actions" style="gap:8px;flex-wrap:wrap;">
              <span class="hh-card-title">手柄协议转换实时预览</span>
              <span class="hh-card-badge ${(vcEnabled && vcConnected) ? "live" : (vcErr ? "warn" : "")}">${esc(stageBadgeText)}</span>
            </div>
          </div>

          <div class="gi-vpad-blueprint-wrap">
            ${showTouchBlueprint
              ? buildVirtualDeckSvg({ enabled: touchEnabled, layout, leftModeTxt, rightModeTxt, haptics, strengthTxt, gyroMode, gyroTxt, widthPct, opacityPct })
              : buildProtocolControllerSvg({
                  enabled: vcEnabled,
                  profile,
                  swapAbxy: swapAbxyEffective,
                  rawGyro,
                  touchpadComboTxt: tpComboTxt,
                  rumble,
                  connected: vcConnected,
                  slotLabel: vcSlot,
                  hidHideCloaked,
                  hidHideInstalled
                })}
          </div>

          <div class="gi-stage-foot">
            ${showTouchBlueprint
              ? `<span>平板/纯触屏辅助模式：在屏幕左右边缘悬浮触控按钮，点面板顶角 <strong>« / »</strong> 可随时<strong>收起为边缘小浮标</strong>不挡点击，点 <strong>×</strong> 或按 <strong>Esc</strong> 关闭。</span>`
              : `<span><strong>零屏幕遮挡</strong>：后台把机身实体手柄转换成 <strong>SteamDeck (28DE:1205)</strong>、<strong>PS4 手柄（○×△□ + 原生陀螺仪）</strong> 或 <strong>NS 键位（AB/XY 反转）</strong>；本页、快捷总控与侧栏三处状态完全同步。</span>`}
          </div>
        </section>

        <section class="hh-card gi-config-card">
          <div class="hh-card-head">
            <span class="hh-card-title">后台手柄协议转换</span>
            <div class="mt-inline-actions" style="gap:6px;flex-wrap:wrap;">
              <span class="hh-card-badge ${sdDriverReady ? "live" : ""}">${sdDriverReady ? "SteamDeck 就绪" : "未装 SteamDeck"}</span>
              <span class="hh-card-badge ${vigemInstalled ? "live" : "warn"}">${vigemInstalled ? "ViGEmBus 就绪" : "缺 ViGEmBus"}</span>
              <span class="hh-card-badge ${hidHideCloaked ? "live" : (hidHideInstalled ? "" : "warn")}">${hidHideCloaked ? "原手柄已隐身" : (hidHideInstalled ? "HidHide 就绪" : "未装 HidHide")}</span>
            </div>
          </div>

          <div class="cw-group">
            <div class="cw-row">
              <div class="cw-row-copy">
                <span class="cw-row-title">启用后台协议转换</span>
                <span class="cw-row-sub">默认关闭（原装直连）；开启后不弹任何屏幕按钮，后台直接转换实体手柄协议</span>
              </div>
              ${renderSwitch("swVirtualControllerEnabled", vcEnabled, "启用后台协议转换")}
            </div>

            <div class="cw-row">
              <div class="cw-row-copy">
                <span class="cw-row-title">虚拟手柄模式（三端同步）</span>
                <span class="cw-row-sub">${!vcEnabled
                  ? "当前为原装实体手柄直连；点右侧任一虚拟身份即自动开启并同步到总控与侧栏"
                  : profile === "steamdeck"
                    ? "真·SteamDeck 复合身份 (28DE:1205)：Steam 原生识别双触控板、4 背键与六轴陀螺仪"
                    : profile === "ps4"
                      ? "游戏识别为索尼 PS4 手柄（自动显示 ○×△□），支持 Steam 原生陀螺仪"
                      : profile === "ns"
                        ? "专为 Switch 移植版与模拟器反转 A↔B、X↔Y，彻底解决确认/取消反键"
                        : "输出标准 Xbox 360 控制器信号，支持多手柄合并与可选键位反转"}</span>
              </div>
              <div class="seg-group compact">
                <button type="button" class="seg-btn${!vcEnabled ? " active" : ""}" data-vc-profile="off" data-focusable="true">原装</button>
                <button type="button" class="seg-btn${vcEnabled && profile === "steamdeck" ? " active" : ""}" data-vc-profile="steamdeck" data-focusable="true">SteamDeck</button>
                <button type="button" class="seg-btn${vcEnabled && profile === "ps4" ? " active" : ""}" data-vc-profile="ps4" data-focusable="true">PS4</button>
                <button type="button" class="seg-btn${vcEnabled && profile === "ns" ? " active" : ""}" data-vc-profile="ns" data-focusable="true">NS键位</button>
                <button type="button" class="seg-btn${vcEnabled && profile === "xbox" ? " active" : ""}" data-vc-profile="xbox" data-focusable="true">Xbox</button>
              </div>
            </div>

            ${profile === "steamdeck" || profile === "ps4" ? `
              <div class="cw-row">
                <div class="cw-row-copy">
                  <span class="cw-row-title">原生六轴陀螺仪 1:1 直通</span>
              <span class="cw-row-sub">${!vcEnabled || !rawGyro ? "开启协议转换和六轴后，可将体感传给虚拟手柄" :
                gyroStatus?.sensorAvailable === true ? "已开启直通选项，游戏可通过虚拟手柄读取体感" :
                gyroStatus?.sensorAvailable === false ? "未检测到机身体感传感器" : "等待体感传感器状态"}</span>
                </div>
                ${renderSwitch("swVcRawGyro", rawGyro, "原生六轴陀螺仪直通")}
              </div>

              ${profile === "ps4" ? `
              <div class="cw-row">
                <div class="cw-row-copy">
                  <span class="cw-row-title">PS4 触摸板按下模拟</span>
                  <span class="cw-row-sub">按实体组合键触发 PS 触摸板按下（如《博德之门 3》《法环》开地图）</span>
                </div>
                <div class="seg-group compact">
                  <button type="button" class="seg-btn${tpCombo === "back_start" ? " active" : ""}" data-vc-tpcombo="back_start" data-focusable="true">选择+开始</button>
                  <button type="button" class="seg-btn${tpCombo === "ls_rs" ? " active" : ""}" data-vc-tpcombo="ls_rs" data-focusable="true">L3+R3</button>
                  <button type="button" class="seg-btn${tpCombo === "guide" ? " active" : ""}" data-vc-tpcombo="guide" data-focusable="true">菜单键</button>
                  <button type="button" class="seg-btn${tpCombo === "off" ? " active" : ""}" data-vc-tpcombo="off" data-focusable="true">关</button>
                </div>
              </div>
              ` : ""}

              <div class="cw-row">
                <div class="cw-row-copy">
                  <span class="cw-row-title">${profile === "steamdeck" ? "背键 L4/R4 映射 Steam Deck 原生背键" : "背键 L4/R4 映射 PS4 左右触摸板按下"}</span>
                  <span class="cw-row-sub">${profile === "steamdeck"
                    ? "适配 GPD Win 5 / Max 3：将背键 F14(L4) / F15(R4) 直送 Steam Deck 原生 L4/R4 背键槽位，可在 Steam 官方界面自由绑定"
                    : "适配 GPD Win 5 / Max 3：将背键 F14(L4) / F15(R4) 转为 PS4 左/右触摸板点击，在 Steam 官方设置里可分别绑定动作"}</span>
                </div>
                ${renderSwitch("swVcBackKeysToDs4Touchpad", backKeysToDs4Touchpad, "背键映射")}
              </div>
            ` : ""}

            <div class="cw-row">
              <div class="cw-row-copy">
                <span class="cw-row-title">任天堂键位反转（A↔B · X↔Y）</span>
                <span class="cw-row-sub">${profile === "ns" ? "NS 键位模式已默认开启 A↔B 与 X↔Y 互换" : "可在当前手柄身份上额外叠加 A↔B、X↔Y 互换"}</span>
              </div>
              ${profile === "ns"
                ? `<span class="hh-card-badge live">已自动互换</span>`
                : renderSwitch("swVcSwapAbxy", swapAbxySetting, "反转 AB 与 XY 键位")}
            </div>

            <div class="cw-row">
              <div class="cw-row-copy">
                <span class="cw-row-title">游戏震动回传 / 模拟器 DSU 体感</span>
                <span class="cw-row-sub">虚拟手柄收到震动实时驱动机身马达；DSU 供 Yuzu / Ryujinx 模拟器直连体感 (${dsuPort})</span>
              </div>
              <div class="mt-inline-actions" style="gap:10px;flex-wrap:wrap;">
                <span class="gi-inline-sw-pair"><span>震动</span>${renderSwitch("swVcRumble", rumble, "游戏震动回传")}</span>
                <span class="gi-inline-sw-pair"><span>DSU</span>${renderSwitch("swVcDsuLink", dsuEnabled, "模拟器 DSU 体感服务")}</span>
              </div>
            </div>
          </div>

          <div class="gi-driver-box gi-driver-stack">
            <div class="gi-driver-line">
              <div class="gi-driver-copy">
                <strong>防双输入自动隐藏原手柄 (HidHide)</strong>
                <span>${esc(hidSubText)}</span>
              </div>
              <div class="mt-inline-actions" style="gap:6px;flex-shrink:0;">
                ${renderSwitch("swVcAutoHidHide", autoHidHide, "开启虚拟手柄时自动隐藏原手柄")}
                ${!hidHideInstalled
                  ? '<button type="button" id="btnVcInstallHidHide" class="btn btn-sm btn-primary" data-focusable="true">安装 HidHide</button>'
                  : '<button type="button" id="btnVcOpenHidHide" class="btn btn-sm" data-focusable="true">配置工具</button>'}
              </div>
            </div>
            <div class="gi-driver-line is-sub">
              <div class="gi-driver-copy">
                <strong>Steam Deck 外置驱动组件（HIDMaestro · MIT + usbip-win2 · GPL-2.0 隔离）</strong>
                <span>${esc(sdBusy ? `${sdOpText || "处理中…"} (${sdProgress}%)` : (sdErr || (sdDriverReady ? `已就绪 (${sdComp.version || "v2.4.2"}) · 独立进程运行，未编入主程序，可随时一键彻底卸载` : sdInstalled ? "组件已下载但驱动尚未注册，点右侧继续安装" : "默认不安装、不写本地证书；仅您确认后才在线下载至独立目录，安装后可让 Steam 认出真·Steam Deck")))}</span>
              </div>
              <div class="mt-inline-actions" style="gap:6px;flex-shrink:0;">
                ${!sdDriverReady ? `<button type="button" id="btnVcInstallSteamDeck" class="btn btn-sm btn-primary" data-focusable="true" ${sdBusy ? "disabled" : ""}>${sdBusy ? "安装中…" : "下载并安装"}</button>` : ""}
                ${(sdInstalled || sdDriverReady) ? `<button type="button" id="btnVcUninstallSteamDeck" class="btn btn-sm" data-focusable="true" ${sdBusy ? "disabled" : ""}>彻底卸载</button>` : ""}
              </div>
            </div>
            <div class="gi-driver-line is-sub">
              <div class="gi-driver-copy">
                <strong>ViGEmBus 虚拟手柄驱动</strong>
                <span>${esc(vcErr || (vigemInstalled ? "官方签名驱动已安装 · 自动隔离虚拟槽位不误触快捷键" : "未安装驱动：点击右侧一键下载安装官方 v1.22.0 驱动"))}</span>
              </div>
              <div class="mt-inline-actions" style="gap:6px;flex-shrink:0;">
                ${!vigemInstalled ? '<button type="button" id="btnVpadInstallVigem" class="btn btn-sm btn-primary" data-focusable="true">安装 ViGEmBus</button>' : ""}
                <button type="button" id="btnVpadRefreshVigem" class="btn btn-sm" data-focusable="true">刷新驱动</button>
              </div>
            </div>
          </div>

          <div class="jc-note" style="margin-top:8px;">
            提示：「屏幕触控辅助」与「NS Joy-Con 合并手柄」已移至上方相邻的 <b>「虚拟手柄」</b> 页面，此处专注机身实体手柄协议转换。
          </div>
        </section>
      </div>
    `;
  }

  function renderDiagPage(gyroStatus, renderSwitch) {
    diagEnabled = !diagUserPaused && !(typeof document !== "undefined" && document.hidden);
    const vigemInstalled = gyroStatus?.viGEmInstalled === true;
    const hidHideInstalled = gyroStatus?.hidHideInstalled === true;
    const padSvg = window.MaxToolKeymapStudio?.getPadSvg?.() || "";
    return `
      <div class="gi-diag-page">
        <section class="hh-card gi-diag-hero-card">
          <div class="hh-card-head gi-diag-head">
            <div class="gi-diag-head-left">
              <span class="hh-card-title">实时手柄输入检测</span>
              <span id="diagLiveBadge" class="hh-card-badge ${diagEnabled ? "live" : ""}">${diagEnabled ? "实时检测中 · 按下任意键查看高亮" : "已暂停检测"}</span>
            </div>
            <div class="mt-inline-actions gi-diag-head-right">
              <button type="button" id="btnDiagDrift" class="btn btn-sm" data-focusable="true" ${diagEnabled ? "" : "disabled"}>1 秒回中漂移检测</button>
              <span id="diagDriftOut" class="cw-row-sub gi-diag-drift-txt">${diagEnabled ? "松开双摇杆后点击检测" : "开启后检测"}</span>
              ${renderSwitch("swLiveInputDiag", diagEnabled, "开启实时输入检测")}
            </div>
          </div>

          <div class="gi-diag-hero-grid">
            <div class="gi-diag-side">
              <div class="gi-stick-card gi-diag-stick-compact">
                <span class="gi-stick-title">左摇杆 (LS)</span>
                <div class="gi-radar"><i class="gi-radar-dot" id="diagLsDot"></i></div>
                <strong id="diagLsVal">—</strong>
              </div>
              <div class="gi-trigger-card gi-diag-trig-compact">
                <div class="gi-trig-row"><span>LT</span><div class="gi-trig-bar"><i id="diagLtFill"></i></div><strong id="diagLtVal">—</strong></div>
              </div>
            </div>

            <div class="gi-diag-center">
              <div class="gi-diag-svg-wrap" id="diagPadSvgWrap">${padSvg}</div>
              <div class="gi-btn-matrix gi-diag-matrix-compact" id="diagBtnMatrix">
                ${DIAG_BUTTONS.map(b => `<span class="gi-btn-pill" data-diag-btn="${b}">${esc(DIAG_BTN_DISPLAY[b] || b)}</span>`).join("")}
              </div>
            </div>

            <div class="gi-diag-side">
              <div class="gi-stick-card gi-diag-stick-compact">
                <span class="gi-stick-title">右摇杆 (RS)</span>
                <div class="gi-radar"><i class="gi-radar-dot" id="diagRsDot"></i></div>
                <strong id="diagRsVal">—</strong>
              </div>
              <div class="gi-trigger-card gi-diag-trig-compact">
                <div class="gi-trig-row"><span>RT</span><div class="gi-trig-bar"><i id="diagRtFill"></i></div><strong id="diagRtVal">—</strong></div>
              </div>
            </div>
          </div>

          <div class="gi-stage-foot gi-diag-foot">
            <span id="diagConnSummary">按下手柄按键、拨动摇杆或轻扣扳机，上方控制器将同步高亮；悬停下方键位标签可预览位置（离开本页自动停止采样，零后台占用）。</span>
          </div>
        </section>

        <div class="gi-diag-opts-grid">
          <div class="hh-card gi-diag-opt-card">
            <div class="gi-diag-opt-copy">
              <span class="cw-row-title">独立输入检测窗</span>
              <span class="cw-row-sub">暂停快捷键 15 秒 · 只读查双路冲突</span>
            </div>
            <button type="button" class="btn btn-sm btn-primary" data-safe-input-health data-focusable="true">打开独立检测窗</button>
          </div>
          <div class="hh-card gi-diag-opt-card">
            <div class="gi-diag-opt-copy">
              <span class="cw-row-title">ViGEmBus 虚拟驱动</span>
              <span class="cw-row-sub">${vigemInstalled ? "支持虚拟手柄与体感摇杆" : "前往「虚拟手柄」一键安装"}</span>
            </div>
            <span class="hh-card-badge ${vigemInstalled ? "live" : ""}">${vigemInstalled ? "已安装" : "未安装"}</span>
          </div>
          <div class="hh-card gi-diag-opt-card">
            <div class="gi-diag-opt-copy">
              <span class="cw-row-title">防双输入驱动 (HidHide)</span>
              <span class="cw-row-sub">双控制器冲突时按需隐藏原手柄</span>
            </div>
            <span class="hh-card-badge ${hidHideInstalled ? "live" : ""}">${hidHideInstalled ? "已检测" : "未安装"}</span>
          </div>
          <div class="hh-card gi-diag-opt-card">
            <div class="gi-diag-opt-copy">
              <span class="cw-row-title">体感陀螺仪零漂校准</span>
              <span class="cw-row-sub">画面慢漂或光标偏移时校准</span>
            </div>
            <button type="button" class="btn btn-sm" data-input-calibration data-focusable="true">前往体感校准</button>
          </div>
        </div>
      </div>
    `;
  }

  function stopDiagPolling() {
    if (diagTimer) {
      clearTimeout(diagTimer);
      clearInterval(diagTimer);
      diagTimer = 0;
    }
    diagEnabled = false;
    diagEpoch++;
    diagInflight = false;
    diagOwner = null;
    diagLive = null;
    diagDriftEnd = 0;
    driftLabel = "";
  }
  let diagHiddenOwner = null;
  if (typeof document !== "undefined") document.addEventListener?.("visibilitychange", () => {
    if (document.hidden && diagOwner) {
      const owner = diagOwner;
      diagHiddenOwner = !diagUserPaused ? owner : null;
      stopDiagPolling();
      owner.api.rerender();
    } else if (!document.hidden && diagHiddenOwner && !diagUserPaused) {
      const owner = diagHiddenOwner;
      diagHiddenOwner = null;
      if (owner.root && owner.root.isConnected && owner.root.querySelector("#swLiveInputDiag")) {
        diagEnabled = true;
        owner.api.rerender();
      }
    }
  });

  function paintDiagLive(root, data) {
    if (!root || !data) return;
    const valid = freshDiag(data);
    const badge = root.querySelector("#diagLiveBadge");
    if (badge) {
      badge.textContent = valid ? `已连接 ${data.connectedCount || 1} 只手柄` : "等待有效手柄采样…";
      badge.classList.toggle("live", valid);
    }
    const pressed = new Set(valid && Array.isArray(data.buttons) ? data.buttons : []);
    if (pressed.has("MODE")) pressed.add("GUIDE");
    root.querySelectorAll("[data-diag-btn]").forEach(el => {
      el.classList.toggle("is-pressed", pressed.has(el.dataset.diagBtn));
    });
    const lx = Number(data.lx) || 0, ly = Number(data.ly) || 0;
    const rx = Number(data.rx) || 0, ry = Number(data.ry) || 0;
    const lsDot = root.querySelector("#diagLsDot"), rsDot = root.querySelector("#diagRsDot");
    if (lsDot) lsDot.hidden = !valid;
    if (rsDot) rsDot.hidden = !valid;
    if (lsDot) { lsDot.style.left = `${50 + lx * 42}%`; lsDot.style.top = `${50 - ly * 42}%`; }
    if (rsDot) { rsDot.style.left = `${50 + rx * 42}%`; rsDot.style.top = `${50 - ry * 42}%`; }
    const lsVal = root.querySelector("#diagLsVal"), rsVal = root.querySelector("#diagRsVal");
    if (lsVal) lsVal.textContent = valid ? `${lx.toFixed(2)} , ${ly.toFixed(2)}` : "—";
    if (rsVal) rsVal.textContent = valid ? `${rx.toFixed(2)} , ${ry.toFixed(2)}` : "—";

    const level = v => valid && Number.isFinite(v) ? Math.round(Math.max(0, Math.min(1, v)) * 100) : 0;
    const ltPct = level(data.lt), rtPct = level(data.rt);
    const ltFill = root.querySelector("#diagLtFill"), rtFill = root.querySelector("#diagRtFill");
    if (ltFill) ltFill.style.width = `${ltPct}%`;
    if (rtFill) rtFill.style.width = `${rtPct}%`;
    const ltVal = root.querySelector("#diagLtVal"), rtVal = root.querySelector("#diagRtVal");
    if (ltVal) ltVal.textContent = valid && Number.isFinite(data.lt) ? `${ltPct}%` : "—";
    if (rtVal) rtVal.textContent = valid && Number.isFinite(data.rt) ? `${rtPct}%` : "—";

    const svgWrap = root.querySelector("#diagPadSvgWrap");
    if (svgWrap) {
      const activePads = new Set();
      if (valid) {
        for (const b of pressed) {
          if (b === "UP") activePads.add("DPAD_UP");
          else if (b === "DOWN") activePads.add("DPAD_DOWN");
          else if (b === "LEFT") activePads.add("DPAD_LEFT");
          else if (b === "RIGHT") activePads.add("DPAD_RIGHT");
          else activePads.add(b);
        }
        if ((Number(data.lt) || 0) > 0.12) activePads.add("LT");
        if ((Number(data.rt) || 0) > 0.12) activePads.add("RT");
        if (ly > 0.35) activePads.add("LS_UP");
        if (ly < -0.35) activePads.add("LS_DOWN");
        if (lx < -0.35) activePads.add("LS_LEFT");
        if (lx > 0.35) activePads.add("LS_RIGHT");
        if (ry > 0.35) activePads.add("RS_UP");
        if (ry < -0.35) activePads.add("RS_DOWN");
        if (rx < -0.35) activePads.add("RS_LEFT");
        if (rx > 0.35) activePads.add("RS_RIGHT");
      }
      svgWrap.querySelectorAll("[data-pad]").forEach(el => {
        el.classList.toggle("is-pressed", activePads.has(el.getAttribute("data-pad")));
      });
      const lsKnob = svgWrap.querySelector('g[data-pad="L3"]');
      const rsKnob = svgWrap.querySelector('g[data-pad="R3"]');
      if (lsKnob) lsKnob.style.transform = valid ? `translate(${(lx * 11).toFixed(1)}px, ${(-ly * 11).toFixed(1)}px)` : "";
      if (rsKnob) rsKnob.style.transform = valid ? `translate(${(rx * 11).toFixed(1)}px, ${(-ry * 11).toFixed(1)}px)` : "";
      const ltG = svgWrap.querySelector('g[data-pad="LT"]');
      const rtG = svgWrap.querySelector('g[data-pad="RT"]');
      if (ltG) ltG.style.setProperty("--trig-level", valid ? String(Math.max(0, Math.min(1, Number(data.lt) || 0))) : "0");
      if (rtG) rtG.style.setProperty("--trig-level", valid ? String(Math.max(0, Math.min(1, Number(data.rt) || 0))) : "0");
    }

    const summary = root.querySelector("#diagConnSummary");
    if (summary) {
      summary.textContent = valid
        ? `当前实时通道：${data.connectedCount} 只实体手柄${data.virtualGamepadConnected ? ` · 虚拟手柄槽位 #${(data.virtualGamepadSlot ?? 0) + 1}（已自动隔离防误触）` : ""}`
        : (data.connected === false ? "未检测到实体 XInput 手柄，请确认手柄已通电并在手柄模式。" : "本次采样无效或过期，请等待新的读数。");
    }

    const key = singleDiagSource(data), now = performance.now();
    const out = root.querySelector("#diagDriftOut");
    if (diagDriftEnd > 0) {
      if (!key || key !== driftSource || now - driftLastAt > 350) {
        diagDriftEnd = 0;
        driftLabel = "未完成：设备变更、断开或采样中断，请重测";
      } else if (data.sampleTick !== driftSampleTick) {
        driftSampleTick = data.sampleTick;
        driftLastAt = now;
        driftSamples++;
        diagDriftPeak = Math.max(diagDriftPeak, Math.hypot(lx, ly), Math.hypot(rx, ry));
        if (now >= diagDriftEnd) {
          diagDriftEnd = 0;
          driftLabel = driftSamples >= 3 && data.sampleTick - driftStartTick >= 850
            ? `峰值 ${diagDriftPeak.toFixed(3)} · ${diagDriftPeak > 0.12 ? "偏高，建议调大摇杆死区" : "回中良好（≤ 0.12）"}`
            : "未完成：独立样本不足，请重测";
        } else driftLabel = `检测中，请勿碰摇杆… 当前峰值 ${diagDriftPeak.toFixed(3)}`;
      }
    } else if (driftSource && key !== driftSource) {
      driftLabel = "未检测：请连接单只手柄后重测";
    }
    if (out && driftLabel) out.textContent = driftLabel;
  }

  function bind(root, api) {
    if (!root) { stopDiagPolling(); return; }

    // 1. Wheel page events
    const swWheel = root.querySelector("#swGlobalWheelEnabled");
    if (swWheel) {
      swWheel.addEventListener("click", async () => {
        let targetNext = false;
        const res = await api.save(settings => {
          targetNext = !(settings?.globalWheelEnabled === true);
          return { globalWheelEnabled: targetNext };
        });
        if (!res?.ok) return;
        const confirmed = typeof res.settings?.globalWheelEnabled === "boolean" ? res.settings.globalWheelEnabled : targetNext;
        api.toast(confirmed ? "已开启全局快捷轮盘（后台随时按组合键呼出）" : "已关闭全局快捷轮盘", confirmed ? "success" : "info");
      });
    }
    root.querySelector("#btnPreviewGlobalWheel")?.addEventListener("click", async () => {
      try {
        await api.rpc("previewGlobalWheel", {});
      } catch (e) {
        api.toast(e?.message || "无法弹出轮盘预览", "warn");
      }
    });
    root.querySelector("#btnRecordWheelCombo")?.addEventListener("click", () => api.recordCombo("wheel"));
    root.querySelector("#btnResetWheelCombo")?.addEventListener("click", async () => {
      if (!(await api.save({ wheelGamepadCombo: { enabled: true, buttons: ["LB", "RB"] } }))?.ok) return;
      api.toast("已恢复默认轮盘组合键：LB + RB", "info");
    });
    root.querySelector("#btnResetWheelHotkey")?.addEventListener("click", async () => {
      const seq = ++wheelResetSeq;
      try {
        const res = await api.rpc("setHotkeyBinding", { slot: "wheel", modifiers: 3, virtualKey: 0x57, displayText: "Ctrl + Alt + W", enabled: true });
        if (seq !== wheelResetSeq) return;
        if (res?.ok !== true) api.toast(res?.message || "恢复热键未确认", "warn");
        else if (res.registered === true && res.effective) api.toast((res.fallback ? "默认键被占用，实际热键：" : "已注册轮盘热键：") + res.effective, "info");
        else api.toast("已保存默认绑定，当前未注册轮盘热键", "warn");
      } catch (e) {
        if (seq === wheelResetSeq) api.toast(e?.message || "恢复热键失败", "warn");
      }
    });
    root.querySelector("#btnResetWheelPos")?.addEventListener("click", async () => {
      if (!(await api.save({ globalWheelPosXPermille: 500, globalWheelPosYPermille: 500 }))?.ok) return;
      api.toast("已将轮盘恢复至屏幕正中央", "info");
    });
    root.querySelector("#btnResetWheelSlots")?.addEventListener("click", async () => {
      if (!(await api.save({ globalWheelSlots: [...DEFAULT_SLOTS] }))?.ok) return;
      api.toast("已恢复默认轮盘动作配置", "info");
    });
    root.querySelectorAll("[data-wheel-slices]").forEach(btn => {
      btn.addEventListener("click", async () => {
        const nextCount = Number(btn.dataset.wheelSlices) === 4 ? 4 : 8;
        previewSliceIdx = 0;
        if (!(await api.save({ globalWheelSliceCount: nextCount }))?.ok) return;
      });
    });
    root.querySelectorAll("[data-wheel-slot]").forEach(sel => {
      sel.addEventListener("change", async () => {
        const idx = Number(sel.dataset.wheelSlot);
        const action = sel.value;
        previewSliceIdx = idx;
        await api.save(settings => {
          const slots = normalizeSlots(settings.globalWheelSlots, 8);
          slots[idx] = action;
          return { globalWheelSlots: slots };
        });
      });
    });
    root.querySelectorAll("[data-wheel-preview-slice]").forEach(g => {
      const pick = () => {
        previewSliceIdx = Number(g.dataset.wheelPreviewSlice);
        root.querySelectorAll("[data-wheel-preview-slice]").forEach(n => n.classList.toggle("is-hot", Number(n.dataset.wheelPreviewSlice) === previewSliceIdx));
        root.querySelectorAll("[data-wheel-slot-wrap]").forEach(n => n.classList.toggle("is-selected", Number(n.dataset.wheelSlotWrap) === previewSliceIdx));
        const curSlots = normalizeSlots(api.settings()?.globalWheelSlots, Number(api.settings()?.globalWheelSliceCount) === 4 ? 4 : 8);
        const info = actionInfo(curSlots[previewSliceIdx]);
        const t1 = root.querySelector(".gi-wheel-hub-title"), t2 = root.querySelector(".gi-wheel-hub-sub");
        if (t1) t1.textContent = info.short;
        if (t2) t2.textContent = info.label.slice(0, 10);
      };
      const activate = () => {
        pick();
        root.querySelector(`[data-wheel-slot="${previewSliceIdx}"]`)?.focus({ preventScroll:true });
      };
      g.addEventListener("mouseenter", pick);
      g.addEventListener("click", activate);
      g.addEventListener("keydown", (ev) => {
        if (ev.key === "Enter" || ev.key === " " || ev.key === "Spacebar") {
          ev.preventDefault();
          activate();
        }
      });
    });

    // 2. Virtual Gamepad page events
    root.querySelectorAll("[data-vpad-stage]").forEach(btn => {
      btn.addEventListener("click", () => {
        vpadStageView = btn.dataset.vpadStage === "touch" ? "touch" : "protocol";
        api.rerender();
      });
    });

    let vcSwitching = false;
    const swVc = root.querySelector("#swVirtualControllerEnabled");
    if (swVc) {
      swVc.addEventListener("click", async () => {
        if (vcSwitching) return;
        const curSettings = api.settings() || {};
        const next = !(curSettings.virtualControllerEnabled === true);
        const prof = String(curSettings.virtualControllerProfile || "ps4").toLowerCase();
        if (next && (prof === "steamdeck" || prof === "deck") && root.querySelector("#btnVcInstallSteamDeck")) {
          api.toast("尚未安装 SteamDeck 外置驱动组件，请先点击下方「下载并安装」", "info");
          return;
        }
        vcSwitching = true;
        try {
          vpadStageView = "protocol";
          await api.commitVcMode(next ? (prof === "deck" ? "steamdeck" : prof) : "off");
        } finally {
          vcSwitching = false;
        }
      });
    }
    root.querySelectorAll("[data-vc-profile]").forEach(btn => {
      btn.addEventListener("click", async () => {
        if (vcSwitching) return;
        const nextProf = btn.dataset.vcProfile || "off";
        const curSettings = api.settings() || {};
        const curEnabled = curSettings.virtualControllerEnabled === true;
        const rawCurProf = String(curSettings.virtualControllerProfile || "ps4").toLowerCase();
        const curProf = curEnabled ? (rawCurProf === "deck" ? "steamdeck" : rawCurProf) : "off";
        if (nextProf === curProf) return;
        if (nextProf === "steamdeck" && root.querySelector("#btnVcInstallSteamDeck")) {
          api.toast("尚未安装 SteamDeck 外置驱动组件，请先点击下方「下载并安装」", "info");
          return;
        }
        vcSwitching = true;
        try {
          vpadStageView = "protocol";
          await api.commitVcMode(nextProf);
        } finally {
          vcSwitching = false;
        }
      });
    });
    root.querySelector("#btnVcInstallSteamDeck")?.addEventListener("click", async ev => {
      const ok = window.confirm(
        "即将从官方渠道在线下载并安装「Steam Deck 虚拟手柄外置组件」：\n\n" +
        "• HIDMaestro v2.4.2（MIT 开源协议）\n" +
        "• usbip-win2 复合 USB 传输驱动（GPL-2.0，仅外部独立安装，不编入 MaxTool 主程序）\n\n" +
        "注意：安装时会在本机受信任根写入本地自签证书（无需关闭安全启动）；少数严苛网游反作弊可能对自签驱动敏感，您可随时点「彻底卸载」清除驱动与证书。\n\n" +
        "是否同意并开始下载安装？"
      );
      if (!ok) return;
      const btn = ev.currentTarget;
      btn.disabled = true;
      api.toast("正在下载并校验 Steam Deck 外置组件（HIDMaestro v2.4.2）…", "info");
      try {
        const res = await api.rpc("installSteamDeckComponent", {});
        api.toast(res?.message || (res?.ok ? "安装完成" : "安装失败"), res?.ok ? "success" : "warn");
        api.rerender();
      } catch (e) {
        api.toast(e?.message || "安装 Steam Deck 组件失败", "warn");
      } finally {
        if (btn.isConnected) btn.disabled = false;
      }
    });
    root.querySelector("#btnVcUninstallSteamDeck")?.addEventListener("click", async ev => {
      const ok = window.confirm("确定彻底卸载 Steam Deck 虚拟手柄驱动、本地自签证书与外部组件文件吗？");
      if (!ok) return;
      const btn = ev.currentTarget;
      btn.disabled = true;
      api.toast("正在卸载 Steam Deck 驱动与清理本地证书…", "info");
      try {
        const res = await api.rpc("uninstallSteamDeckComponent", {});
        api.toast(res?.message || (res?.ok ? "已彻底卸载" : "卸载失败"), res?.ok ? "success" : "warn");
        api.rerender();
      } catch (e) {
        api.toast(e?.message || "卸载失败", "warn");
      } finally {
        if (btn.isConnected) btn.disabled = false;
      }
    });
    root.querySelector("#swVcRawGyro")?.addEventListener("click", async () => {
      const next = api.settings()?.virtualControllerRawGyro === false;
      if (!(await api.save({ virtualControllerRawGyro: next }))?.ok) return;
      const profNow = String(api.settings()?.virtualControllerProfile || "ps4").toLowerCase();
      const isDeckNow = profNow === "steamdeck" || profNow === "deck";
      api.toast(next ? `已开启 ${isDeckNow ? "SteamDeck" : "PS4"} 原生六轴陀螺仪 1:1 直通（Steam 可直接识别）` : `已关闭 ${isDeckNow ? "SteamDeck" : "PS4"} 陀螺仪直通`, "info");
    });
    root.querySelectorAll("[data-vc-tpcombo]").forEach(btn => {
      btn.addEventListener("click", () => api.save({ virtualControllerTouchpadCombo: btn.dataset.vcTpcombo || "back_start" }));
    });
    root.querySelector("#swVcSwapAbxy")?.addEventListener("click", async () => {
      const next = !(api.settings()?.virtualControllerSwapAbxy === true);
      if (!(await api.save({ virtualControllerSwapAbxy: next }))?.ok) return;
      api.toast(next ? "已开启 A↔B、X↔Y 任天堂键位反转" : "已恢复标准 ABXY 键位", "info");
    });
    root.querySelector("#swVcRumble")?.addEventListener("click", async () => {
      const next = api.settings()?.virtualControllerRumblePassthrough === false;
      if (!(await api.save({ virtualControllerRumblePassthrough: next }))?.ok) return;
      api.toast(next ? "已开启游戏震动回传实体马达" : "已关闭游戏震动回传", "info");
    });
    root.querySelector("#swVcDsuLink")?.addEventListener("click", async () => {
      const gyroCfg = api.settings()?.gyro || {};
      const mode = String(gyroCfg.mode || "off").toLowerCase();
      const curDsu = mode === "dsu" || mode === "both";
      const curMouse = mode === "mouse" || mode === "both";
      const nextDsu = !curDsu;
      const nextMode = curMouse && nextDsu ? "both" : curMouse ? "mouse" : nextDsu ? "dsu" : "off";
      try {
        const res = await api.rpc("updateGyroSettings", { dsuEnabled: nextDsu, mode: nextMode });
        if (res?.gyro && api.settings()) api.settings().gyro = res.gyro;
        api.rerender();
        api.toast(nextDsu ? "已开启模拟器 DSU 六轴体感广播" : "已关闭模拟器 DSU 体感广播", nextDsu ? "success" : "info");
      } catch (e) {
        api.toast(e?.message || "切换 DSU 失败", "warn");
      }
    });
    root.querySelector("#swVcAutoHidHide")?.addEventListener("click", async () => {
      const next = api.settings()?.virtualControllerAutoHidHide === false;
      if (!(await api.save({ virtualControllerAutoHidHide: next }))?.ok) return;
      api.toast(next ? "已启用 HidHide 自动隐藏原手柄防双输入" : "已关闭自动隐藏，原装手柄保持公开可见", "info");
    });
    root.querySelector("#swVcBackKeysToDs4Touchpad")?.addEventListener("click", async () => {
      const next = !(api.settings()?.virtualControllerBackKeysToDs4Touchpad === true);
      if (!(await api.save({ virtualControllerBackKeysToDs4Touchpad: next }))?.ok) return;
      const profBack = String(api.settings()?.virtualControllerProfile || "ps4").toLowerCase();
      const isDeckBack = profBack === "steamdeck" || profBack === "deck";
      api.toast(next ? (isDeckBack ? "已启用背键 L4/R4 映射 SteamDeck 原生背键" : "已启用背键 L4/R4 映射 PS4 左右触摸板按下（需 PS4 模式生效）") : (isDeckBack ? "已关闭背键映射 SteamDeck 原生背键" : "已关闭背键映射 PS4 触摸板"), "info");
    });
    root.querySelector("#btnVcInstallHidHide")?.addEventListener("click", async ev => {
      const btn = ev.currentTarget;
      btn.disabled = true;
      api.toast("正在获取官方 HidHide 防双输入驱动安装包…", "info");
      try {
        const res = await api.rpc("installHidHide", {});
        api.toast(res?.message || "已打开 HidHide 安装程序", res?.ok ? "success" : "info");
      } catch (e) {
        api.toast(e?.message || "打开 HidHide 安装失败", "warn");
      } finally {
        if (btn.isConnected) btn.disabled = false;
      }
    });
    root.querySelector("#btnVcOpenHidHide")?.addEventListener("click", async () => {
      try {
        const res = await api.rpc("openHidHideClient", {});
        api.toast(res?.message || "已打开 HidHide 配置工具", "info");
      } catch (e) {
        api.toast(e?.message || "无法打开 HidHide", "warn");
      }
    });

    const touchDrawer = root.querySelector("#giTouchOverlayDrawer");
    if (touchDrawer) {
      touchDrawer.addEventListener("toggle", () => {
        touchDrawerManualOpen = touchDrawer.open;
      });
    }

    const swVpad = root.querySelector("#swGlobalTouchpadEnabled");
    if (swVpad) {
      swVpad.addEventListener("click", async () => {
        let targetNext = false;
        const res = await api.save(settings => {
          targetNext = !(settings?.globalTouchpadEnabled === true);
          if (targetNext) {
            touchDrawerManualOpen = true;
            vpadStageView = "touch";
          }
          return { globalTouchpadEnabled: targetNext };
        });
        if (!res?.ok) return;
        const confirmed = typeof res.settings?.globalTouchpadEnabled === "boolean" ? res.settings.globalTouchpadEnabled : targetNext;
        api.toast(confirmed ? "已开启屏幕触控辅助（点面板顶角 «/» 可收起为边缘浮标）" : "已关闭屏幕触控辅助", confirmed ? "success" : "info");
      });
    }
    root.querySelectorAll("[data-vpad-layout]").forEach(btn => {
      btn.addEventListener("click", () => api.save({ globalVirtualGamepadLayout: btn.dataset.vpadLayout }));
    });
    root.querySelectorAll("[data-vpad-left]").forEach(btn => {
      btn.addEventListener("click", () => api.save({ globalTouchpadLeftMode: btn.dataset.vpadLeft }));
    });
    root.querySelectorAll("[data-vpad-right]").forEach(btn => {
      btn.addEventListener("click", () => api.save({ globalTouchpadRightMode: btn.dataset.vpadRight }));
    });
    root.querySelector("#swVpadHaptics")?.addEventListener("click", async () => {
      let targetNext = false;
      const res = await api.save(settings => {
        targetNext = settings?.globalVpadHapticsEnabled === false;
        return { globalVpadHapticsEnabled: targetNext };
      });
      if (!res?.ok) return;
      const confirmed = typeof res.settings?.globalVpadHapticsEnabled === "boolean" ? res.settings.globalVpadHapticsEnabled : targetNext;
      api.toast(confirmed ? "已开启虚拟触觉微震" : "已关闭虚拟触觉微震", "info");
    });
    root.querySelectorAll("[data-vpad-haptic]").forEach(btn => {
      btn.addEventListener("click", () => api.save({ globalVpadHapticsStrength: btn.dataset.vpadHaptic, globalVpadHapticsEnabled: true }));
    });
    root.querySelectorAll("[data-vpad-gyro]").forEach(btn => {
      btn.addEventListener("click", () => api.save({ globalVpadGyroMode: btn.dataset.vpadGyro }));
    });
    root.querySelectorAll("[data-vpad-preset]").forEach(btn => {
      btn.addEventListener("click", async () => {
        const presetId = btn.dataset.vpadPreset;
        const preset = touchPresets[presetId];
        if (!preset) return;
        const shortEl = btn.querySelector(".mt-short");
        const longEl = btn.querySelector(".mt-long");
        const useShort = !!(shortEl && window.getComputedStyle && getComputedStyle(shortEl).display !== "none");
        const visibleLabel = ((useShort ? shortEl?.textContent : longEl?.textContent) || touchPresetLabels[presetId] || "").trim();
        const res = await api.save(preset);
        if (!res?.ok) return;
        if (Object.entries(preset).every(([k,v]) => res.settings?.[k] === v))
          api.toast("已应用预设：" + visibleLabel, "info");
        else api.toast("预设未完整生效，请核对当前设置", "warn");
      });
    });
    const rngW = root.querySelector("#rngVpadWidth"), valW = root.querySelector("#valVpadWidth");
    if (rngW) {
      rngW.addEventListener("input", () => { if (valW) valW.textContent = `${rngW.value}%`; });
      rngW.addEventListener("change", () => api.save({ globalTouchpadWidthPercent: Number(rngW.value) }));
    }
    const rngO = root.querySelector("#rngVpadOpacity"), valO = root.querySelector("#valVpadOpacity");
    if (rngO) {
      rngO.addEventListener("input", () => { if (valO) valO.textContent = `${rngO.value}%`; });
      rngO.addEventListener("change", () => api.save({ globalTouchpadOpacityPercent: Number(rngO.value) }));
    }
    root.querySelector("#btnVpadInstallVigem")?.addEventListener("click", async ev => {
      const btn = ev.currentTarget;
      btn.disabled = true;
      try {
        const res = await api.rpc("installViGEmBus", {});
        api.toast(res?.message || "已启动 ViGEmBus 安装向导", res?.ok ? "success" : "warn");
      } catch (e) {
        api.toast(e?.message || "下载安装失败", "error");
      } finally {
        if (btn.isConnected) btn.disabled = false;
      }
    });
    root.querySelector("#btnVpadRefreshVigem")?.addEventListener("click", async () => {
      try {
        const res = await api.rpc("refreshViGEmStatus", {});
        api.toast(res?.message || "已刷新虚拟驱动状态", "info");
      } catch (e) {
        api.toast(e?.message || "刷新失败", "warn");
      }
    });

    // 3. Input Diagnostics page events & clean polling lifecycle
    const swDiag = root.querySelector("#swLiveInputDiag");
    if (swDiag) {
      const svgWrapHover = root.querySelector("#diagPadSvgWrap");
      const mapHoverPad = b => b === "UP" ? "DPAD_UP" : b === "DOWN" ? "DPAD_DOWN" : b === "LEFT" ? "DPAD_LEFT" : b === "RIGHT" ? "DPAD_RIGHT" : b;
      root.querySelectorAll("#diagBtnMatrix [data-diag-btn]").forEach(pill => {
        const padKey = mapHoverPad(pill.dataset.diagBtn);
        const on = () => svgWrapHover?.querySelector(`[data-pad="${padKey}"]`)?.classList.add("is-hover-preview");
        const off = () => svgWrapHover?.querySelector(`[data-pad="${padKey}"]`)?.classList.remove("is-hover-preview");
        pill.addEventListener("mouseenter", on);
        pill.addEventListener("mouseleave", off);
        pill.addEventListener("focus", on);
        pill.addEventListener("blur", off);
      });
      swDiag.addEventListener("click", () => {
        diagUserPaused = !diagUserPaused;
        diagEnabled = !diagUserPaused;
        if (!diagEnabled) { diagHiddenOwner = null; stopDiagPolling(); }
        api.rerender();
      });
      root.querySelector("#btnDiagDrift")?.addEventListener("click", () => {
        if (!diagEnabled) return;
        const key = singleDiagSource(diagLive), now = performance.now();
        driftSource = key;
        if (!key || !diagOwner || now - diagOwner.received > 350) {
          diagDriftEnd = 0;
          driftLabel = "未检测：请连接单只手柄并等待有效采样";
        } else {
          diagDriftPeak = Math.max(Math.hypot(diagLive.lx, diagLive.ly), Math.hypot(diagLive.rx, diagLive.ry));
          driftStartTick = driftSampleTick = diagLive.sampleTick;
          driftSamples = 1; driftLastAt = now;
          diagDriftEnd = now + 1000;
          driftLabel = "检测中，请勿碰摇杆…";
        }
        const out = root.querySelector("#diagDriftOut");
        if (out) out.textContent = driftLabel;
      });
      if (diagEnabled) {
        if (!diagOwner) diagOwner = { root, api, received: -Infinity };
        diagOwner.root = root; diagOwner.api = api;
        const epoch = diagEpoch;
        const current = () => diagEnabled && epoch === diagEpoch && diagOwner && !document.hidden &&
          diagOwner.root.querySelector("#diagBtnMatrix");
        const tick = async () => {
          if (epoch !== diagEpoch) return;
          diagTimer = 0;
          if (!current()) {
            if (typeof document !== "undefined" && document.hidden && !diagUserPaused && diagOwner) {
              diagHiddenOwner = diagOwner;
            }
            stopDiagPolling();
            return;
          }
          if (diagInflight) return;
          diagInflight = true;
          let result;
          const sentAt = performance.now();
          try { result = await diagOwner.api.rpc("getLiveGamepadState", {}); } catch {}
          // Backend age is at serialization; a delayed UI/IPC reply must not become a new sample.
          if (result?.ok === true && performance.now() - sentAt > 350) result = { ok: false };
          if (epoch !== diagEpoch) return;
          diagInflight = false;
          if (!current()) {
            if (typeof document !== "undefined" && document.hidden && !diagUserPaused && diagOwner) {
              diagHiddenOwner = diagOwner;
            }
            stopDiagPolling();
            return;
          }
          diagLive = result?.ok === true ? result : { ok: false };
          diagOwner.received = performance.now();
          paintDiagLive(diagOwner.root, diagLive);
          diagTimer = setTimeout(tick, 65);
        };
        if (!diagTimer && !diagInflight) void tick();
        else if (diagLive && performance.now() - diagOwner.received <= 350) paintDiagLive(root, diagLive);
      }
    } else {
      diagUserPaused = false;
      diagEnabled = false;
      diagHiddenOwner = null;
      stopDiagPolling();
    }
  }

  let virtualHubTab = "joycon";

  const touchPresets = {
    full: {globalVirtualGamepadLayout:"full",globalTouchpadLeftMode:"dpad",globalTouchpadRightMode:"rstick",globalVpadGyroMode:"off"},
    dualpad: {globalVirtualGamepadLayout:"touchpads",globalTouchpadLeftMode:"scroll",globalTouchpadRightMode:"mouse",globalVpadGyroMode:"off"},
    ps4pad: {globalVirtualGamepadLayout:"touchpads",globalTouchpadLeftMode:"ds4_pad",globalTouchpadRightMode:"ds4_pad",globalVpadGyroMode:"touch_rpad"}
  };
  const touchPresetLabels = {
    full: "通用全功能",
    dualpad: "极简双触控+鼠标",
    ps4pad: "PS4 双触控板"
  };
  function renderVirtualHubPage(settings, gyroStatus, renderSwitch, vcStatus, jcStatus) {
    const isTouch = virtualHubTab === "touch";
    const touchEnabled = settings?.globalTouchpadEnabled === true;
    const layout = settings?.globalVirtualGamepadLayout === "touchpads" ? "touchpads" : "full";
    const leftMode = ["dpad", "lstick", "scroll", "ds4_pad"].includes(settings?.globalTouchpadLeftMode) ? settings.globalTouchpadLeftMode : "dpad";
    const rightMode = ["rstick", "mouse", "ds4_pad"].includes(settings?.globalTouchpadRightMode) ? settings.globalTouchpadRightMode : "rstick";
    const haptics = settings?.globalVpadHapticsEnabled === true;
    const strength = ["light", "standard", "strong"].includes(settings?.globalVpadHapticsStrength) ? settings.globalVpadHapticsStrength : "standard";
    const gyroMode = ["off", "touch_rpad", "hold_lt", "always"].includes(settings?.globalVpadGyroMode) ? settings.globalVpadGyroMode : "off";
    const widthPct = Math.max(14, Math.min(28, Number(settings?.globalTouchpadWidthPercent) || 18));
    const opacityPct = Math.max(20, Math.min(85, Number(settings?.globalTouchpadOpacityPercent) || 52));
    const jcHtml = window.MaxToolJoyConMerge
      ? window.MaxToolJoyConMerge.render(settings, jcStatus || {}, renderSwitch)
      : `<div class="hh-card" style="padding:16px;">NS Joy-Con 合体模块未加载</div>`;

    const selectedModes = {globalVirtualGamepadLayout:layout,globalTouchpadLeftMode:leftMode,globalTouchpadRightMode:rightMode,globalVpadGyroMode:gyroMode};
    const activePreset = Object.keys(touchPresets).find(key =>
      Object.entries(touchPresets[key]).every(([k,v]) => selectedModes[k] === v)) || "";

    const touchHtml = `
      <div class="gi-split-grid gi-touch-grid">
        <section class="hh-card gi-stage-card gi-touch-stage-card">
          <div class="hh-card-head">
            <span class="hh-card-title">屏幕触控辅助蓝图</span>
            <span class="hh-card-badge ${touchEnabled ? "live" : ""}">${touchEnabled ? "已开启 · 顶角 «/» 可收起小浮标" : "默认关闭 · 不遮挡游戏画面"}</span>
          </div>
          <div class="gi-vpad-blueprint-wrap gi-touch-svg-wrap">
            ${buildVirtualDeckSvg({
              enabled: touchEnabled,
              layout,
              leftModeTxt: leftMode === "dpad" ? "十字键" : leftMode === "lstick" ? "左摇杆" : leftMode === "ds4_pad" ? "PS4左触控" : "上下滚轮",
              rightModeTxt: rightMode === "rstick" ? "右摇杆 · R3" : rightMode === "ds4_pad" ? "PS4右触控" : "鼠标 · 左键",
              haptics,
              strengthTxt: strength === "light" ? "轻快" : strength === "strong" ? "强劲" : "标准",
              gyroMode,
              gyroTxt: gyroMode === "touch_rpad" ? "触右板激活" : gyroMode === "hold_lt" ? "按住 LT" : gyroMode === "always" ? "常驻开启" : "已关闭",
              widthPct,
              opacityPct
            })}
          </div>
          <div class="gi-touch-footer">
            <div class="gi-touch-presets" role="group" aria-label="快速预设" data-i18n-aria-en="Quick presets">
              <span class="cw-row-sub" data-i18n-en="${activePreset ? "Quick presets" : "Custom"}">${activePreset ? "快速预设" : "自定义"}</span>
              <button type="button" class="pill-btn small${activePreset === "full" ? " active" : ""}" data-vpad-preset="full" data-focusable="true"><span class="mt-long" data-i18n-en="Full controls">通用全功能</span><span class="mt-short" data-i18n-en="General">通用</span></button>
              <button type="button" class="pill-btn small${activePreset === "dualpad" ? " active" : ""}" data-vpad-preset="dualpad" data-focusable="true"><span class="mt-long" data-i18n-en="Dual pads + mouse">极简双触控+鼠标</span><span class="mt-short" data-i18n-en="Dual pads">双触控</span></button>
              <button type="button" class="pill-btn small${activePreset === "ps4pad" ? " active" : ""}" data-vpad-preset="ps4pad" data-focusable="true"><span class="mt-long" data-i18n-en="PS4 dual touchpad">PS4 双触控板</span><span class="mt-short" data-i18n-en="PS4 pads">PS4 触控</span></button>
            </div>
          </div>
        </section>
        <section class="hh-card gi-ctrl-card gi-touch-ctrl-card">
          <div class="hh-card-head">
            <span class="hh-card-title">屏幕触控辅助（触屏电脑 / 平板通用）</span>
            ${renderSwitch("swGlobalTouchpadEnabled", touchEnabled, "启用屏幕触控辅助")}
          </div>
          <div class="cw-group">
            <div class="cw-row">
              <div class="cw-row-copy">
                <span class="cw-row-title">屏幕显示形态</span>
                <span class="cw-row-sub">完整模式含肩键、十字键、ABXY、双摇杆与双触控板</span>
              </div>
              <div class="seg-group compact">
                <button type="button" class="seg-btn${layout === "full" ? " active" : ""}" data-vpad-layout="full" data-focusable="true">完整触控手柄</button>
                <button type="button" class="seg-btn${layout === "touchpads" ? " active" : ""}" data-vpad-layout="touchpads" data-focusable="true">仅双触控板</button>
              </div>
            </div>
            <div class="cw-row">
              <div class="cw-row-copy">
                <span class="cw-row-title">左触控板映射</span>
                <span class="cw-row-sub">默认十字键，可切摇杆、滚轮或 PS4 左触控</span>
              </div>
              <div class="seg-group compact" aria-label="左触控板逻辑">
                <button type="button" class="seg-btn${leftMode === "dpad" ? " active" : ""}" data-vpad-left="dpad" data-focusable="true">十字键</button>
                <button type="button" class="seg-btn${leftMode === "lstick" ? " active" : ""}" data-vpad-left="lstick" data-focusable="true">左摇杆</button>
                <button type="button" class="seg-btn${leftMode === "scroll" ? " active" : ""}" data-vpad-left="scroll" data-focusable="true">上下滚轮</button>
                <button type="button" class="seg-btn${leftMode === "ds4_pad" ? " active" : ""}" data-vpad-left="ds4_pad" data-focusable="true">PS4左触控</button>
              </div>
            </div>
            <div class="cw-row">
              <div class="cw-row-copy">
                <span class="cw-row-title">右触控板映射</span>
                <span class="cw-row-sub">默认右摇杆（轻点触发 R3），可切鼠标或 PS4 右触控</span>
              </div>
              <div class="seg-group compact" aria-label="右触控板逻辑">
                <button type="button" class="seg-btn${rightMode === "rstick" ? " active" : ""}" data-vpad-right="rstick" data-focusable="true">右摇杆+R3</button>
                <button type="button" class="seg-btn${rightMode === "mouse" ? " active" : ""}" data-vpad-right="mouse" data-focusable="true">鼠标</button>
                <button type="button" class="seg-btn${rightMode === "ds4_pad" ? " active" : ""}" data-vpad-right="ds4_pad" data-focusable="true">PS4右触控</button>
              </div>
            </div>
            <div class="cw-row">
              <div class="cw-row-copy">
                <span class="cw-row-title">触控脉冲微震</span>
                <span class="cw-row-sub">滑动触控板触发微震刻度，反馈更跟手</span>
              </div>
              <div class="mt-inline-actions" style="gap:8px;flex-wrap:wrap;justify-content:flex-end;">
                <div class="seg-group compact">
                  <button type="button" class="seg-btn${strength === "light" ? " active" : ""}" data-vpad-haptic="light" data-focusable="true" ${haptics ? "" : "disabled"}>轻快</button>
                  <button type="button" class="seg-btn${strength === "standard" ? " active" : ""}" data-vpad-haptic="standard" data-focusable="true" ${haptics ? "" : "disabled"}>标准</button>
                  <button type="button" class="seg-btn${strength === "strong" ? " active" : ""}" data-vpad-haptic="strong" data-focusable="true" ${haptics ? "" : "disabled"}>强劲</button>
                </div>
                ${renderSwitch("swVpadHaptics", haptics, "启用虚拟触觉震动")}
              </div>
            </div>
            <div class="cw-row">
              <div class="cw-row-copy">
                <span class="cw-row-title">触控板体感联动</span>
                <span class="cw-row-sub">触摸右板或按住 LT 时激活陀螺仪微瞄</span>
              </div>
              <div class="seg-group compact">
                <button type="button" class="seg-btn${gyroMode === "off" ? " active" : ""}" data-vpad-gyro="off" data-focusable="true">关闭</button>
                <button type="button" class="seg-btn${gyroMode === "touch_rpad" ? " active" : ""}" data-vpad-gyro="touch_rpad" data-focusable="true">触右板</button>
                <button type="button" class="seg-btn${gyroMode === "hold_lt" ? " active" : ""}" data-vpad-gyro="hold_lt" data-focusable="true">按LT</button>
                <button type="button" class="seg-btn${gyroMode === "always" ? " active" : ""}" data-vpad-gyro="always" data-focusable="true">常驻</button>
              </div>
            </div>
            <div class="cw-row gi-slider-row">
              <span class="cw-row-title">面板宽度</span>
              <div class="gi-single-slider">
                <input id="rngVpadWidth" type="range" class="hh-range" min="14" max="28" step="1" value="${widthPct}" data-focusable="true" aria-label="虚拟手柄宽度" />
                <strong id="valVpadWidth" class="gi-slider-val">${widthPct}%</strong>
              </div>
            </div>
            <div class="cw-row gi-slider-row">
              <span class="cw-row-title">面板不透明度</span>
              <div class="gi-single-slider">
                <input id="rngVpadOpacity" type="range" class="hh-range" min="20" max="85" step="1" value="${opacityPct}" data-focusable="true" aria-label="虚拟手柄不透明度" />
                <strong id="valVpadOpacity" class="gi-slider-val">${opacityPct}%</strong>
              </div>
            </div>
          </div>
        </section>
      </div>
      <div class="gi-touch-bottom-grid">
        <div class="hh-card gi-touch-tip-card">
          <strong class="cw-row-title">边缘收起不遮挡</strong>
          <span class="cw-row-sub">点击悬浮面板顶角 « / » 可随时收起为侧边小浮标，不挡游戏视野。</span>
        </div>
        <div class="hh-card gi-touch-tip-card">
          <strong class="cw-row-title">零抢焦点多指透传</strong>
          <span class="cw-row-sub">触屏按键直接透传底层游戏，不弹出系统任务栏，支持多指并发按下。</span>
        </div>
        <div class="hh-card gi-touch-tip-card">
          <strong class="cw-row-title">随时快捷开关退出</strong>
          <span class="cw-row-sub">点面板右上角 ×、按键盘 Esc，或在「快捷侧栏」中一键关闭。</span>
        </div>
      </div>`;

    return `
      <div class="jc-hub-wrap">
        <div class="jc-hub-bar">
          <div class="seg-group compact" role="group" aria-label="虚拟手柄子模式">
            <button type="button" class="seg-btn${!isTouch ? " active" : ""}" data-vhub-tab="joycon" data-focusable="true">NS Joy-Con 合体</button>
            <button type="button" class="seg-btn${isTouch ? " active" : ""}" data-vhub-tab="touch" data-focusable="true">屏幕触控辅助</button>
          </div>
        </div>
        ${isTouch ? touchHtml : jcHtml}
      </div>`;
  }

  window.MaxToolGlobalInput = {
    WHEEL_ACTIONS,
    renderWheelPage,
    renderVpadPage,
    renderVirtualHubPage,
    renderDiagPage,
    setVirtualHubTab: (t) => { virtualHubTab = t === "touch" ? "touch" : "joycon"; },
    bind,
    stopDiagPolling
  };
})();
