/* MaxTool 0.63 · NS Joy-Con 蓝牙合并、高还原原创矢量图、场景分流与全按键映射 */
(function () {
  "use strict";

  let bindingTab = "desktop"; // "desktop" | "game"
  let capturingKey = ""; // physical key currently awaiting keydown
  let runningAppsCache = [];

  const PHYSICAL_KEYS = [
    { key: "UP", label: "左手 · 十字上", side: "left" },
    { key: "DOWN", label: "左手 · 十字下", side: "left" },
    { key: "LEFT", label: "左手 · 十字左", side: "left" },
    { key: "RIGHT", label: "左手 · 十字右", side: "left" },
    { key: "MINUS", label: "左手 · − 减号", side: "left" },
    { key: "LSTICK", label: "左手 · 摇杆按下", side: "left" },
    { key: "L", label: "左手 · L 肩键", side: "left" },
    { key: "ZL", label: "左手 · ZL 扳机", side: "left" },
    { key: "CAPTURE", label: "左手 · 截图键", side: "left" },
    { key: "B", label: "右手 · 下 / B", side: "right" },
    { key: "A", label: "右手 · 右 / A", side: "right" },
    { key: "Y", label: "右手 · 左 / Y", side: "right" },
    { key: "X", label: "右手 · 上 / X", side: "right" },
    { key: "PLUS", label: "右手 · + 加号", side: "right" },
    { key: "HOME", label: "右手 · Home", side: "right" },
    { key: "RSTICK", label: "右手 · 摇杆按下", side: "right" },
    { key: "R", label: "右手 · R 肩键", side: "right" },
    { key: "ZR", label: "右手 · ZR 扳机", side: "right" }
  ];

  const DESKTOP_OPTIONS = [
    { value: "none", label: "无" },
    { value: "mouse_left", label: "鼠标左键" },
    { value: "mouse_right", label: "鼠标右键" },
    { value: "mouse_middle", label: "鼠标中键" },
    { value: "wheel_up", label: "向上滚动" },
    { value: "wheel_down", label: "向下滚动" },
    { value: "screenshot", label: "全屏截图并保存" },
    { value: "combo:alt_tab", label: "切换窗口 (Alt+Tab)" },
    { value: "combo:win_d", label: "显示桌面 (Win+D)" },
    { value: "vk:0x0D", label: "键盘 Enter" },
    { value: "vk:0x1B", label: "键盘 Esc" },
    { value: "vk:0x20", label: "键盘 Space" },
    { value: "vk:0x08", label: "键盘 Backspace" },
    { value: "vk:0x09", label: "键盘 Tab" },
    { value: "vk:0x26", label: "方向键 ↑" },
    { value: "vk:0x28", label: "方向键 ↓" },
    { value: "vk:0x25", label: "方向键 ←" },
    { value: "vk:0x27", label: "方向键 →" }
  ];

  const GAME_OPTIONS = [
    { value: "none", label: "无" },
    { value: "gp:UP", label: "手柄 Up" },
    { value: "gp:DOWN", label: "手柄 Down" },
    { value: "gp:LEFT", label: "手柄 Left" },
    { value: "gp:RIGHT", label: "手柄 Right" },
    { value: "gp:BACK", label: "手柄 Back" },
    { value: "gp:START", label: "手柄 Start" },
    { value: "gp:GUIDE", label: "手柄 Guide" },
    { value: "gp:L3", label: "手柄 LeftThumb (L3)" },
    { value: "gp:R3", label: "手柄 RightThumb (R3)" },
    { value: "gp:LB", label: "手柄 LeftShoulder (LB)" },
    { value: "gp:RB", label: "手柄 RightShoulder (RB)" },
    { value: "gp:LT", label: "手柄 LeftTrigger (LT)" },
    { value: "gp:RT", label: "手柄 RightTrigger (RT)" },
    { value: "gp:A", label: "手柄 A" },
    { value: "gp:B", label: "手柄 B" },
    { value: "gp:X", label: "手柄 X" },
    { value: "gp:Y", label: "手柄 Y" },
    { value: "screenshot", label: "全屏截图并保存" }
  ];

  const DEFAULT_DESKTOP = {
    UP: "wheel_up", DOWN: "wheel_down", LEFT: "none", RIGHT: "none",
    MINUS: "none", LSTICK: "none", L: "mouse_right", ZL: "mouse_right", CAPTURE: "screenshot",
    B: "mouse_left", A: "mouse_right", Y: "none", X: "none",
    PLUS: "none", HOME: "none", RSTICK: "none", R: "mouse_left", ZR: "mouse_left"
  };

  const DEFAULT_GAME = {
    UP: "gp:UP", DOWN: "gp:DOWN", LEFT: "gp:LEFT", RIGHT: "gp:RIGHT",
    MINUS: "gp:BACK", LSTICK: "gp:L3", L: "gp:LB", ZL: "gp:LT", CAPTURE: "screenshot",
    B: "gp:A", A: "gp:B", Y: "gp:X", X: "gp:Y",
    PLUS: "gp:START", HOME: "gp:GUIDE", RSTICK: "gp:R3", R: "gp:RB", ZR: "gp:RT"
  };

  function esc(v) {
    return String(v == null ? "" : v)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function formatCustomVkLabel(val) {
    const m = /^vk:0x([0-9a-f]{1,2})$/i.exec(String(val || ""));
    if (!m) return val;
    const vk = parseInt(m[1], 16);
    if (vk >= 0x41 && vk <= 0x5A) return `键盘 ${String.fromCharCode(vk)}`;
    if (vk >= 0x30 && vk <= 0x39) return `键盘 ${String.fromCharCode(vk)}`;
    if (vk >= 0x70 && vk <= 0x87) return `键盘 F${vk - 0x6F}`;
    return `键盘 VK 0x${vk.toString(16).toUpperCase().padStart(2, "0")}`;
  }

  function renderDualJoyConSvg(status) {
    const pairs = Array.isArray(status?.pairs) ? status.pairs : [];
    const activePair = pairs[0] || null;
    const leftConn = activePair ? activePair.leftConnected === true : false;
    const rightConn = activePair ? activePair.rightConnected === true : false;
    const leftBat = activePair && activePair.leftBatteryPercent >= 0 ? `${activePair.leftBatteryPercent}%` : "--";
    const rightBat = activePair && activePair.rightBatteryPercent >= 0 ? `${activePair.rightBatteryPercent}%` : "--";
    const live = status?.liveButtons || {};
    const pressed = new Set(Array.isArray(live.pressed) ? live.pressed : []);
    const btnFill = (name, fallback) => (pressed.has(name) ? "#fff3a6" : fallback);
    const btnStroke = (name, fallback) => (pressed.has(name) ? "#ffffff" : fallback);
    const lxShift = Math.max(-7, Math.min(7, (Number(live.leftStickX) || 0) * 7));
    const lyShift = Math.max(-7, Math.min(7, -(Number(live.leftStickY) || 0) * 7));
    const rxShift = Math.max(-7, Math.min(7, (Number(live.rightStickX) || 0) * 7));
    const ryShift = Math.max(-7, Math.min(7, -(Number(live.rightStickY) || 0) * 7));
    const leftOpacity = leftConn ? "1" : "0.72";
    const rightOpacity = rightConn ? "1" : "0.72";
    const route = status?.activeRoute || "idle";
    const routeLabel = route === "gamepad" ? "虚拟手柄输出" : route === "desktop_mouse" ? "桌面摇杆鼠标" : "等待蓝牙连接";

    return `
      <svg class="jc-svg" viewBox="0 0 460 258" role="img" aria-label="Nintendo Switch Joy-Con 合并手柄预览图">
        <defs>
          <linearGradient id="jcLeftShell" x1="0" y1="0" x2="1" y2="1">
            <stop offset="0%" stop-color="#19c8f2"/>
            <stop offset="55%" stop-color="#00ace0"/>
            <stop offset="100%" stop-color="#007ab8"/>
          </linearGradient>
          <linearGradient id="jcRightShell" x1="0" y1="0" x2="1" y2="1">
            <stop offset="0%" stop-color="#ff6561"/>
            <stop offset="55%" stop-color="#f2443f"/>
            <stop offset="100%" stop-color="#c42725"/>
          </linearGradient>
          <linearGradient id="jcRailMetal" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0%" stop-color="#353d47"/>
            <stop offset="50%" stop-color="#1c2229"/>
            <stop offset="100%" stop-color="#2b333c"/>
          </linearGradient>
          <radialGradient id="jcStickCap" cx="38%" cy="34%" r="68%">
            <stop offset="0%" stop-color="#535c68"/>
            <stop offset="65%" stop-color="#232830"/>
            <stop offset="100%" stop-color="#111419"/>
          </radialGradient>
          <radialGradient id="jcBtnFace" cx="38%" cy="30%" r="72%">
            <stop offset="0%" stop-color="#434b56"/>
            <stop offset="100%" stop-color="#191d24"/>
          </radialGradient>
          <filter id="jcSoftShadow" x="-15%" y="-15%" width="130%" height="130%">
            <feDropShadow dx="0" dy="6" stdDeviation="6" flood-color="#000" flood-opacity="0.38"/>
          </filter>
        </defs>

        <!-- 左 Joy-Con (L) — 外侧大圆角、内侧直边滑轨 -->
        <g opacity="${leftOpacity}" filter="url(#jcSoftShadow)">
          <!-- L / ZL 顶部弧形肩键 -->
          <path d="M52,42 C54,23 72,14 96,14 L132,14 C135,14 137,16 137,19 L137,28 L52,28 Z" fill="${btnFill("L", "#1d232b")}" stroke="rgba(255,255,255,0.22)" stroke-width="1"/>
          <path d="M58,28 C61,15 76,9 96,9 L118,9 L118,17 L58,22 Z" fill="${btnFill("ZL", "#151a20")}" opacity="0.9"/>
          <!-- 右侧滑轨底条与 SL/SR 凸起 -->
          <rect x="136" y="34" width="12" height="190" rx="3" fill="url(#jcRailMetal)"/>
          <rect x="147" y="64" width="3" height="26" rx="1.5" fill="#4f5966"/>
          <rect x="147" y="166" width="3" height="26" rx="1.5" fill="#4f5966"/>
          <!-- 4 颗玩家指示灯 -->
          <circle cx="142" cy="108" r="2.1" fill="${leftConn ? "#52f7b8" : "#2e3a46"}"/>
          <circle cx="142" cy="120" r="2.1" fill="#2e3a46"/>
          <circle cx="142" cy="132" r="2.1" fill="#2e3a46"/>
          <circle cx="142" cy="144" r="2.1" fill="#2e3a46"/>
          <!-- 蓝壳主体：左上/左下大圆角，右侧直边 -->
          <path d="M136,24 L92,24 C61,24 44,44 44,74 L44,184 C44,214 61,234 92,234 L136,234 Z" fill="url(#jcLeftShell)" stroke="rgba(255,255,255,0.34)" stroke-width="1.6"/>
          <!-- 顶部微弱高光 -->
          <path d="M132,27 L92,27 C66,27 50,44 49,70" fill="none" stroke="rgba(255,255,255,0.32)" stroke-width="2" stroke-linecap="round"/>

          <!-- − 减号键 -->
          <rect x="108" y="42" width="17" height="5.5" rx="2.75" fill="${btnFill("MINUS", "#1e232a")}" stroke="${btnStroke("MINUS", "rgba(255,255,255,0.2)")}" stroke-width="0.9"/>

          <!-- 左摇杆（随实时输入位移） -->
          <circle cx="91" cy="84" r="22" fill="rgba(0,0,0,0.28)"/>
          <circle cx="${91 + lxShift}" cy="${84 + lyShift}" r="18.5" fill="url(#jcStickCap)" stroke="${btnStroke("LSTICK", "rgba(255,255,255,0.26)")}" stroke-width="1.4"/>
          <circle cx="${91 + lxShift}" cy="${84 + lyShift}" r="11.5" fill="none" stroke="rgba(255,255,255,0.16)" stroke-width="1.2"/>
          <circle cx="${91 + lxShift}" cy="${84 + lyShift}" r="5" fill="${pressed.has("LSTICK") ? "#fff3a6" : "rgba(0,0,0,0.26)"}"/>

          <!-- 四枚独立圆形方向键 -->
          <circle cx="91" cy="130" r="9.2" fill="${btnFill("UP", "url(#jcBtnFace)")}" stroke="${btnStroke("UP", "rgba(255,255,255,0.2)")}" stroke-width="1"/>
          <polygon points="91,125 87.5,132 94.5,132" fill="${pressed.has("UP") ? "#1b2430" : "rgba(255,255,255,0.52)"}"/>

          <circle cx="91" cy="164" r="9.2" fill="${btnFill("DOWN", "url(#jcBtnFace)")}" stroke="${btnStroke("DOWN", "rgba(255,255,255,0.2)")}" stroke-width="1"/>
          <polygon points="91,169 87.5,162 94.5,162" fill="${pressed.has("DOWN") ? "#1b2430" : "rgba(255,255,255,0.52)"}"/>

          <circle cx="74" cy="147" r="9.2" fill="${btnFill("LEFT", "url(#jcBtnFace)")}" stroke="${btnStroke("LEFT", "rgba(255,255,255,0.2)")}" stroke-width="1"/>
          <polygon points="69,147 76,143.5 76,150.5" fill="${pressed.has("LEFT") ? "#1b2430" : "rgba(255,255,255,0.52)"}"/>

          <circle cx="108" cy="147" r="9.2" fill="${btnFill("RIGHT", "url(#jcBtnFace)")}" stroke="${btnStroke("RIGHT", "rgba(255,255,255,0.2)")}" stroke-width="1"/>
          <polygon points="113,147 106,143.5 106,150.5" fill="${pressed.has("RIGHT") ? "#1b2430" : "rgba(255,255,255,0.52)"}"/>

          <!-- 方形截图键 (Capture) -->
          <rect x="103" y="184" width="16" height="16" rx="3.2" fill="${btnFill("CAPTURE", "#1f252d")}" stroke="${btnStroke("CAPTURE", "rgba(255,255,255,0.22)")}" stroke-width="1"/>
          <circle cx="111" cy="192" r="4.2" fill="none" stroke="${pressed.has("CAPTURE") ? "#1b2430" : "rgba(255,255,255,0.45)"}" stroke-width="1.3"/>

          <!-- 底部电量小字 -->
          <text x="90" y="223" text-anchor="middle" fill="#eaf8ff" font-size="11" font-weight="700">L · ${esc(leftBat)}</text>
        </g>

        <!-- 中央合体握把桥 -->
        <g>
          <rect x="170" y="42" width="120" height="174" rx="20" fill="rgba(13,24,36,0.72)" stroke="${leftConn || rightConn ? "#42e3b0" : "rgba(255,255,255,0.22)"}" stroke-width="1.6"/>
          <text x="230" y="76" text-anchor="middle" fill="#e6f3fc" font-size="12.5" font-weight="750">MaxTool 合并桥接</text>
          <rect x="188" y="90" width="84" height="22" rx="11" fill="${leftConn || rightConn ? "rgba(66,227,176,0.18)" : "rgba(255,255,255,0.08)"}"/>
          <text x="230" y="105" text-anchor="middle" fill="${leftConn || rightConn ? "#6ef5c8" : "#adc4d6"}" font-size="10.8" font-weight="650">${esc(routeLabel)}</text>
          <line x1="188" y1="128" x2="272" y2="128" stroke="rgba(255,255,255,0.14)" stroke-width="1"/>
          <text x="230" y="150" text-anchor="middle" fill="#c9deee" font-size="11">协议 · ${(status?.outputProfile || "xbox").toUpperCase()}</text>
          <text x="230" y="170" text-anchor="middle" fill="#9ab7cc" font-size="10.2">HidHide · ${status?.hidHideCloaked ? "已隐身" : "待触发"}</text>
          <text x="230" y="192" text-anchor="middle" fill="#7c9db5" font-size="9.8">L/R 实时按键高亮</text>
        </g>

        <!-- 右 Joy-Con (R) — 左侧直边滑轨、外侧大圆角 -->
        <g opacity="${rightOpacity}" filter="url(#jcSoftShadow)">
          <!-- R / ZR 顶部弧形肩键 -->
          <path d="M408,42 C406,23 388,14 364,14 L328,14 C325,14 323,16 323,19 L323,28 L408,28 Z" fill="${btnFill("R", "#1d232b")}" stroke="rgba(255,255,255,0.22)" stroke-width="1"/>
          <path d="M402,28 C399,15 384,9 364,9 L342,9 L342,17 L402,22 Z" fill="${btnFill("ZR", "#151a20")}" opacity="0.9"/>
          <!-- 左侧滑轨底条与 SL/SR 凸起 -->
          <rect x="312" y="34" width="12" height="190" rx="3" fill="url(#jcRailMetal)"/>
          <rect x="310" y="64" width="3" height="26" rx="1.5" fill="#4f5966"/>
          <rect x="310" y="166" width="3" height="26" rx="1.5" fill="#4f5966"/>
          <!-- 4 颗玩家指示灯 -->
          <circle cx="318" cy="108" r="2.1" fill="${rightConn ? "#52f7b8" : "#2e3a46"}"/>
          <circle cx="318" cy="120" r="2.1" fill="#2e3a46"/>
          <circle cx="318" cy="132" r="2.1" fill="#2e3a46"/>
          <circle cx="318" cy="144" r="2.1" fill="#2e3a46"/>
          <!-- 红壳主体：左侧直边，右上/右下大圆角 -->
          <path d="M324,24 L368,24 C399,24 416,44 416,74 L416,184 C416,214 399,234 368,234 L324,234 Z" fill="url(#jcRightShell)" stroke="rgba(255,255,255,0.34)" stroke-width="1.6"/>
          <!-- 顶部微弱高光 -->
          <path d="M328,27 L368,27 C394,27 410,44 411,70" fill="none" stroke="rgba(255,255,255,0.32)" stroke-width="2" stroke-linecap="round"/>

          <!-- + 加号键 -->
          <path d="M336,44.5 h16 M344,36.5 v16" stroke="${btnFill("PLUS", "#1e232a")}" stroke-width="5.2" stroke-linecap="round"/>

          <!-- X / Y / A / B 刻字按键 -->
          <circle cx="369" cy="68" r="9.4" fill="${btnFill("X", "url(#jcBtnFace)")}" stroke="${btnStroke("X", "rgba(255,255,255,0.2)")}" stroke-width="1"/>
          <text x="369" y="71.6" text-anchor="middle" fill="${pressed.has("X") ? "#1b2430" : "rgba(255,255,255,0.78)"}" font-size="9.2" font-weight="700">X</text>

          <circle cx="369" cy="102" r="9.4" fill="${btnFill("B", "url(#jcBtnFace)")}" stroke="${btnStroke("B", "rgba(255,255,255,0.2)")}" stroke-width="1"/>
          <text x="369" y="105.6" text-anchor="middle" fill="${pressed.has("B") ? "#1b2430" : "rgba(255,255,255,0.78)"}" font-size="9.2" font-weight="700">B</text>

          <circle cx="352" cy="85" r="9.4" fill="${btnFill("Y", "url(#jcBtnFace)")}" stroke="${btnStroke("Y", "rgba(255,255,255,0.2)")}" stroke-width="1"/>
          <text x="352" y="88.6" text-anchor="middle" fill="${pressed.has("Y") ? "#1b2430" : "rgba(255,255,255,0.78)"}" font-size="9.2" font-weight="700">Y</text>

          <circle cx="386" cy="85" r="9.4" fill="${btnFill("A", "url(#jcBtnFace)")}" stroke="${btnStroke("A", "rgba(255,255,255,0.2)")}" stroke-width="1"/>
          <text x="386" y="88.6" text-anchor="middle" fill="${pressed.has("A") ? "#1b2430" : "rgba(255,255,255,0.78)"}" font-size="9.2" font-weight="700">A</text>

          <!-- 右摇杆（随实时输入位移） -->
          <circle cx="369" cy="147" r="22" fill="rgba(0,0,0,0.28)"/>
          <circle cx="${369 + rxShift}" cy="${147 + ryShift}" r="18.5" fill="url(#jcStickCap)" stroke="${btnStroke("RSTICK", "rgba(255,255,255,0.26)")}" stroke-width="1.4"/>
          <circle cx="${369 + rxShift}" cy="${147 + ryShift}" r="11.5" fill="none" stroke="rgba(255,255,255,0.16)" stroke-width="1.2"/>
          <circle cx="${369 + rxShift}" cy="${147 + ryShift}" r="5" fill="${pressed.has("RSTICK") ? "#fff3a6" : "rgba(0,0,0,0.26)"}"/>

          <!-- 圆形 Home 键（金属外圈 + 小屋图标） -->
          <circle cx="347" cy="192" r="9.5" fill="#2c333d" stroke="rgba(255,255,255,0.45)" stroke-width="1.4"/>
          <circle cx="347" cy="192" r="6.8" fill="${btnFill("HOME", "#171c22")}"/>
          <path d="M343.5,192.2 L347,189 L350.5,192.2 M344.6,192.2 v3 h4.8 v-3" fill="none" stroke="${pressed.has("HOME") ? "#1b2430" : "rgba(255,255,255,0.62)"}" stroke-width="1.15" stroke-linejoin="round"/>

          <!-- 底部电量小字 -->
          <text x="370" y="223" text-anchor="middle" fill="#fff0ef" font-size="11" font-weight="700">R · ${esc(rightBat)}</text>
        </g>
      </svg>`;
  }

  function renderBindingCard(settings, st) {
    const isGame = bindingTab === "game";
    const options = isGame ? GAME_OPTIONS : DESKTOP_OPTIONS;
    const defaults = isGame ? DEFAULT_GAME : DEFAULT_DESKTOP;
    const rawMap = isGame
      ? (st?.gameBindings && Object.keys(st.gameBindings).length ? st.gameBindings : settings?.joyConGameBindings)
      : (st?.desktopBindings && Object.keys(st.desktopBindings).length ? st.desktopBindings : settings?.joyConDesktopBindings);
    const activeMap = { ...defaults, ...(rawMap || {}) };

    const rowsHtml = PHYSICAL_KEYS.map(item => {
      const curVal = activeMap[item.key] || "none";
      const hasPreset = options.some(o => o.value.toLowerCase() === String(curVal).toLowerCase());
      const isCap = capturingKey === item.key;
      return `
        <div class="jc-bind-row">
          <span class="jc-bind-key is-${item.side}">${esc(item.label)}</span>
          <select class="jc-bind-select" data-jc-bind-select="${item.key}" data-focusable="true">
            ${options.map(o => `<option value="${esc(o.value)}" ${o.value.toLowerCase() === String(curVal).toLowerCase() ? "selected" : ""}>${esc(o.label)}</option>`).join("")}
            ${!hasPreset && curVal ? `<option value="${esc(curVal)}" selected>${esc(formatCustomVkLabel(curVal))}</option>` : ""}
          </select>
          <button type="button" class="pill-btn small${isCap ? " active" : ""}" data-jc-capture-key="${item.key}" data-focusable="true">${isCap ? "请按键…" : "选择键盘"}</button>
        </div>`;
    }).join("");

    return `
      <section class="hh-card jc-bind-card">
        <div class="hh-card-head">
          <div class="mt-inline-actions" style="gap:8px;flex-wrap:wrap;">
            <span class="hh-card-title">按键自定义映射</span>
            <span class="hh-card-badge">${isGame ? "游戏模式 · 18 键" : "桌面模式 · 18 键"}</span>
          </div>
          <div class="mt-inline-actions" style="gap:8px;flex-wrap:wrap;">
            <div class="seg-group compact">
              <button type="button" class="seg-btn${!isGame ? " active" : ""}" data-jc-bind-tab="desktop" data-focusable="true">桌面映射</button>
              <button type="button" class="seg-btn${isGame ? " active" : ""}" data-jc-bind-tab="game" data-focusable="true">游戏映射</button>
            </div>
            <button type="button" class="pill-btn small" data-jc-bind-reset="${isGame ? "game" : "desktop"}" data-focusable="true">${isGame ? "恢复游戏默认映射" : "应用桌面效率布局"}</button>
          </div>
        </div>
        <div class="jc-bind-grid">${rowsHtml}</div>
      </section>`;
  }

  function render(settings, jcStatus, renderSwitch) {
    const st = jcStatus || {};
    const enabled = settings?.joyConMergeEnabled === true || st.enabled === true;
    const outputProfile = (settings?.joyConOutputProfile || st.outputProfile || "xbox").toLowerCase() === "ds4" ? "ds4" : "xbox";
    const swapAbxy = settings?.joyConSwapAbxy === true;
    const rawGyro = settings?.joyConRawGyro !== false;
    const rumble = settings?.joyConRumbleEnabled !== false;
    const autoHidHide = settings?.joyConAutoHidHide !== false;
    const routing = settings?.joyConRoutingMode || st.routingMode || "auto_desktop_mouse";
    const sens = Math.max(30, Math.min(250, Number(settings?.joyConMouseSensitivity) || 100));
    const dz = Math.max(5, Math.min(40, Number(settings?.joyConMouseDeadzone) || 17));
    const scrollMs = Math.max(40, Math.min(300, Number(settings?.joyConMouseScrollMs) || 110));
    const devices = Array.isArray(st.devices) ? st.devices : [];
    const pairs = Array.isArray(st.pairs) ? st.pairs : [];
    const appRules = Array.isArray(st.appRules) ? st.appRules : (Array.isArray(settings?.joyConAppRules) ? settings.joyConAppRules : []);
    const leftDevices = devices.filter(d => d.side === "left");
    const rightDevices = devices.filter(d => d.side === "right");
    const canCombine = leftDevices.length > 0 && rightDevices.length > 0;

    return `
      <div class="gi-split-grid jc-grid">
        <section class="hh-card gi-stage-card">
          <div class="hh-card-head">
            <div class="mt-inline-actions" style="gap:8px;flex-wrap:wrap;">
              <span class="hh-card-title">NS Joy-Con 合并手柄</span>
              <span class="hh-card-badge ${enabled && st.connectedCount > 0 ? "live" : (st.errorText ? "warn" : "")}">${esc(st.errorText ? st.errorText : (enabled ? (st.connectedCount > 0 ? `已连接 ${st.connectedCount} 支` : "等待蓝牙 Joy-Con") : "未开启"))}</span>
            </div>
            <button type="button" class="pill-btn small" data-jc-scan="1" data-focusable="true">扫描手柄</button>
          </div>

          <div class="jc-stage-box">
            ${renderDualJoyConSvg(st)}
          </div>

          <div class="jc-live-bar">
            <span class="jc-live-chip is-left">${leftDevices.length > 0 ? `左 L · 已配 ${leftDevices.length} 支` : "左 L · 未连接"}</span>
            <span class="jc-live-chip is-right">${rightDevices.length > 0 ? `右 R · 已配 ${rightDevices.length} 支` : "右 R · 未连接"}</span>
            <span class="jc-live-chip">${outputProfile === "ds4" ? "PS4 (DS4)" : "Xbox 360"}</span>
          </div>

          <div class="jc-tool-row">
            <button type="button" class="pill-btn small" data-jc-test-rumble="both" data-focusable="true">测试双侧震动</button>
            <button type="button" class="pill-btn small" data-jc-calibrate="left" data-focusable="true">左摇杆归中</button>
            <button type="button" class="pill-btn small" data-jc-calibrate="right" data-focusable="true">右摇杆归中</button>
          </div>

          <div class="jc-rules-box">
            <div class="jc-rules-head">
              <span class="cw-row-title">按程序路由规则（${appRules.length} 条）</span>
              <span class="cw-row-sub">可浏览、从运行列表选取或手输程序名</span>
            </div>
            <div class="jc-rules-toolbar">
              <button type="button" class="pill-btn small" data-jc-browse-exe="1" data-focusable="true">浏览程序</button>
              <select class="jc-running-select" id="jcRunningAppSelect" data-focusable="true" aria-label="从运行中程序列表选取">
                <option value="">运行中 ▾</option>
                ${runningAppsCache.map(app => `<option value="${esc(app)}">${esc(app)}</option>`).join("")}
              </select>
              <input type="text" class="jc-exe-input" id="jcRuleExeInput" placeholder="如：chrome.exe" maxlength="64" data-focusable="true">
              <select class="jc-route-select" id="jcRuleRouteSelect" data-focusable="true">
                <option value="mouse">桌面鼠</option>
                <option value="gamepad">手柄</option>
              </select>
              <button type="button" class="pill-btn small active" data-jc-add-rule="1" data-focusable="true">添加</button>
            </div>
            <div class="jc-rules-list">
              ${appRules.length > 0
                ? appRules.map((r, i) => `
                  <div class="jc-rule-row">
                    <span class="jc-rule-exe">${esc(r.exeName)}</span>
                    <button type="button" class="pill-btn small ${r.route === "gamepad" ? "active" : ""}" data-jc-toggle-rule="${i}" title="点击切换 手柄 / 桌面鼠" data-focusable="true">${r.route === "gamepad" ? "手柄" : "桌面鼠"}</button>
                    <button type="button" class="jc-rule-del" data-jc-del-rule="${i}" aria-label="删除规则" data-focusable="true">×</button>
                  </div>`).join("")
                : `<div class="jc-rules-empty">暂未添加指定规则（当前全部跟随右侧「场景自动分流」）</div>`}
            </div>
          </div>

          <div class="jc-note">
            纯原生 Windows 蓝牙直连读取，先在系统蓝牙配对左右 Joy-Con，再点「扫描手柄」即可合并为单只虚拟手柄。
          </div>
        </section>

        <section class="hh-card gi-ctrl-card">
          <div class="hh-card-head">
            <span class="hh-card-title">合并设置与场景分流</span>
            <div class="mt-inline-actions" style="gap:6px;">
              <span class="hh-card-badge ${st.viGEmInstalled ? "live" : "warn"}">${st.viGEmInstalled ? "ViGEmBus 就绪" : "缺 ViGEmBus"}</span>
              <span class="hh-card-badge ${st.hidHideInstalled ? (st.hidHideCloaked ? "live" : "") : ""}">${st.hidHideInstalled ? (st.hidHideCloaked ? "HidHide 已隐身" : "HidHide 就绪") : "无 HidHide"}</span>
            </div>
          </div>

          <div class="cw-row">
            <div class="cw-row-copy">
              <span class="cw-row-title">启用 NS Joy-Con 合并手柄</span>
              <span class="cw-row-sub">默认关闭；开启后自动接管已配对的左右手柄</span>
            </div>
            ${renderSwitch("swJcMergeEnabled", enabled, "启用 NS Joy-Con 合并手柄")}
          </div>

          <div class="cw-row">
            <div class="cw-row-copy">
              <span class="cw-row-title">设备与配对（已扫到 ${devices.length} 支）</span>
              <span class="cw-row-sub">${pairs.length > 0 ? `已建立 ${pairs.length} 组配对` : "未配对；可左右合并或单支横握"}</span>
            </div>
            <div class="mt-inline-actions" style="gap:6px;flex-wrap:wrap;">
              ${canCombine ? `<button type="button" class="pill-btn small active" data-jc-pair-combined="1" data-focusable="true">合并左右手柄</button>` : ""}
              ${leftDevices.length > 0 ? `<button type="button" class="pill-btn small" data-jc-pair-single="left" data-focusable="true">左单支横握</button>` : ""}
              ${rightDevices.length > 0 ? `<button type="button" class="pill-btn small" data-jc-pair-single="right" data-focusable="true">右单支横握</button>` : ""}
              ${pairs.map(p => `<button type="button" class="pill-btn small" data-jc-unpair="${esc(p.pairId)}" data-focusable="true">解除合并 ${esc(p.mode === "combined" ? "L+R" : p.mode)}</button>`).join("")}
            </div>
          </div>

          <div class="cw-row">
            <div class="cw-row-copy">
              <span class="cw-row-title">虚拟输出协议</span>
              <span class="cw-row-sub">Xbox 360 兼容最好；PS4 (DS4) 支持 6 轴体感直通</span>
            </div>
            <div class="seg-group compact">
              <button type="button" class="seg-btn${outputProfile === "xbox" ? " active" : ""}" data-jc-profile="xbox" data-focusable="true">Xbox 360</button>
              <button type="button" class="seg-btn${outputProfile === "ds4" ? " active" : ""}" data-jc-profile="ds4" data-focusable="true">PS4 (DS4)</button>
            </div>
          </div>

          <div class="cw-row">
            <div class="cw-row-copy">
              <span class="cw-row-title">按键与附加功能</span>
              <span class="cw-row-sub">AB/XY 反转、体感直通、HD 震动回传与自动防双输入</span>
            </div>
            <div class="mt-inline-actions" style="gap:6px;flex-wrap:wrap;">
              <button type="button" class="pill-btn small ${swapAbxy ? "active" : ""}" data-jc-flag="swapAbxy" data-focusable="true">AB/XY 互换</button>
              <button type="button" class="pill-btn small ${rawGyro ? "active" : ""}" data-jc-flag="rawGyro" data-focusable="true">6 轴体感</button>
              <button type="button" class="pill-btn small ${rumble ? "active" : ""}" data-jc-flag="rumbleEnabled" data-focusable="true">HD 震动</button>
              <button type="button" class="pill-btn small ${autoHidHide ? "active" : ""}" data-jc-flag="autoHidHide" data-focusable="true">HidHide 隐身</button>
            </div>
          </div>

          <div class="cw-row">
            <div class="cw-row-copy">
              <span class="cw-row-title">场景自动分流</span>
              <span class="cw-row-sub">优先级：程序规则 › 「自动」（进游戏切手柄，回桌面切左摇杆鼠标 + 右摇杆滚轮）</span>
            </div>
            <div class="seg-group compact">
              <button type="button" class="seg-btn${routing === "gamepad_only" ? " active" : ""}" data-jc-route="gamepad_only" data-focusable="true">仅手柄</button>
              <button type="button" class="seg-btn${routing === "auto_desktop_mouse" ? " active" : ""}" data-jc-route="auto_desktop_mouse" data-focusable="true">自动</button>
              <button type="button" class="seg-btn${routing === "desktop_mouse_only" ? " active" : ""}" data-jc-route="desktop_mouse_only" data-focusable="true">仅桌面鼠</button>
            </div>
          </div>

          <div class="cw-row jc-sliders-row">
            <label class="jc-slider-item">
              <span>鼠标灵敏度 <b id="jcSensVal">${sens}%</b></span>
              <input type="range" min="30" max="250" step="5" value="${sens}" data-jc-slider="mouseSensitivity" data-focusable="true">
            </label>
            <label class="jc-slider-item">
              <span>死区 <b id="jcDzVal">${dz}%</b></span>
              <input type="range" min="5" max="40" step="1" value="${dz}" data-jc-slider="mouseDeadzone" data-focusable="true">
            </label>
            <label class="jc-slider-item">
              <span>滚轮间隔 <b id="jcScrollVal">${scrollMs}ms</b></span>
              <input type="range" min="40" max="300" step="10" value="${scrollMs}" data-jc-slider="mouseScrollMs" data-focusable="true">
            </label>
          </div>
        </section>
      </div>
      ${renderBindingCard(settings, st)}`;
  }

  window.MaxToolJoyConMerge = {
    render,
    getBindingTab: () => bindingTab,
    setBindingTab: (t) => { bindingTab = t === "game" ? "game" : "desktop"; capturingKey = ""; },
    getCapturingKey: () => capturingKey,
    setCapturingKey: (k) => { capturingKey = k || ""; },
    setRunningApps: (apps) => { runningAppsCache = Array.isArray(apps) ? apps : []; },
    getRunningApps: () => runningAppsCache
  };
})();