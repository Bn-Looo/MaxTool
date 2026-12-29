// MaxTool 5-step onboarding wizard (original presentation only).
// Step 1: Device type (handheld / laptop / desktop)
// Step 2: Playstyle preset (lite / gaming / pro) -> smart defaults for 14 optional modules
// Step 3: Habits & peripherals (gamepad, eGPU, auto-start minimized, peripheral battery card)
// Step 4: Appearance & layout density (live preview theme, UI style, home density)
// Step 5: Summary overview + collapsible manual 14-module fine-tuner
(function (root) {
  "use strict";

  const STEPS = [
    { id: 1, label: "设备", en: "Device" },
    { id: 2, label: "玩法", en: "Profile" },
    { id: 3, label: "习惯", en: "Habits" },
    { id: 4, label: "颜值", en: "Look" },
    { id: 5, label: "确认", en: "Finish" }
  ];

  const DEVICE_TYPES = [
    {
      id: "handheld",
      title: "掌机",
      titleEn: "Handheld",
      ico: '<svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><rect x="2" y="6" width="20" height="12" rx="5"/><rect x="7.5" y="8.5" width="9" height="7" rx="1.2"/><path d="M5 12h1.6M5.8 11.2v1.6"/><circle cx="18.6" cy="11.2" r="0.7" fill="currentColor"/><circle cx="19.6" cy="12.6" r="0.7" fill="currentColor"/></svg>',
      desc: "保留功耗、风扇、亮度、悬浮窗、电池保护与手柄轮盘，贴合掌机触控与手柄操作。",
      descEn: "Keeps power, fans, brightness, HUD, battery care and wheel for handheld play."
    },
    {
      id: "laptop",
      title: "笔记本",
      titleEn: "Laptop",
      ico: '<svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><rect x="4" y="5" width="16" height="11" rx="1.8"/><path d="M2 19h20"/></svg>',
      desc: "保留插拔电功耗、风扇、电池保护与省电待机，默认收起掌机手柄轮盘项。",
      descEn: "Focuses on AC/DC power, fans, battery care and sleep guard; hides handheld wheel by default."
    },
    {
      id: "desktop",
      title: "台式电脑",
      titleEn: "Desktop",
      ico: '<svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="4" width="18" height="12" rx="2"/><path d="M8 20h8M12 16v4"/></svg>',
      desc: "自动隐藏电池保护、省电待机等移动项，突出性能调度、风扇与悬浮窗监控。",
      descEn: "Hides battery and mobile sleep options, highlighting performance, fans and HUD monitoring."
    }
  ];

  const SCENES = [
    {
      id: "lite",
      title: "轻量清爽",
      titleEn: "Lightweight",
      tag: "最省内存",
      tagEn: "Lowest RAM",
      desc: "只保留功耗、风扇、亮度、悬浮窗与基础工具；停用输入法、任务管理器、AI 接口与进阶调校，界面最干净。",
      descEn: "Keeps core power, fans, brightness and HUD; disables heavy extras for minimal memory use."
    },
    {
      id: "gaming",
      title: "游戏主力",
      titleEn: "Gaming",
      tag: "推荐",
      tagEn: "Recommended",
      desc: "保留超分插帧、悬浮窗、手柄轮盘、任务管理器与常用工具，自动收起软件商店与 AI 接口等杂项。",
      descEn: "Keeps upscaling, frame gen, HUD, gamepad tools and Task Manager; hides niche extras."
    },
    {
      id: "pro",
      title: "全能极客",
      titleEn: "Power User",
      tag: "全量开放",
      tagEn: "Full Suite",
      desc: "保留全部专业功能：CPU 降压与软关核、Windows 高级工具、睡眠守护与开放 AI 接口一应俱全。",
      descEn: "Enables all advanced features including undervolt, core parking, Windows tweaks and AI API."
    }
  ];

  const THEME_CHOICES = [
    { id: "aurora", label: "极光蓝紫", en: "Aurora", tone: "dark", swatch: "linear-gradient(135deg,#22d3ee,#7c3aed)" },
    { id: "crimson-forge", label: "落日熔金", en: "Sunset Gold", tone: "dark", swatch: "linear-gradient(135deg,#9333ea,#f59e0b)" },
    { id: "emerald-tactical", label: "森境极光", en: "Forest", tone: "dark", swatch: "linear-gradient(135deg,#10b981,#2563eb)" },
    { id: "nebula-violet", label: "赛博霓虹", en: "Cyber Neon", tone: "dark", swatch: "linear-gradient(135deg,#ec4899,#6366f1)" },
    { id: "frost", label: "冰川晴紫", en: "Glacier Light", tone: "light", swatch: "linear-gradient(135deg,#bae6fd,#c4b5fd)" },
    { id: "liquid-light", label: "薄荷海盐", en: "Mint Light", tone: "light", swatch: "linear-gradient(135deg,#a7f3d0,#93c5fd)" }
  ];

  const STYLE_CHOICES = [
    { id: "default", label: "经典圆角", en: "Classic" },
    { id: "capsule", label: "流光胶囊", en: "Capsule" },
    { id: "cyber", label: "机甲锐角", en: "Cyber" },
    { id: "glass", label: "柔光极简", en: "Soft Glass" },
    { id: "bevel", label: "浮雕立体", en: "Bevel" },
    { id: "minimal", label: "扁平轻盈", en: "Minimal" }
  ];

  const DENSITY_CHOICES = [
    { id: "standard", label: "标准双栏", en: "Standard", desc: "单排监控 + 左右平衡双栏" },
    { id: "compact", label: "精简单列", en: "Compact", desc: "居中单列，适合小屏窄窗" },
    { id: "deep", label: "深度监控", en: "Detailed", desc: "双排大号监控 + 双栏控制" }
  ];

  const HANDHELD_REGEX = /\b(GPD|WIN\s*(?:MAX|MINI|3|4|5)|G161|G163|G162|ROG\s*ALLY|RC71|RC72|AYANEO|LEGION\s*GO|ONEXPLAYER|ONEXFLY|STEAM\s*DECK|CLAW)\b/i;

  function detectDefaults(snapshot, optionalModules) {
    const sys = snapshot?.systemControl || {};
    const hp = snapshot?.hardwareProfile || {};
    const hwSvc = sys.hardwareService || {};
    const asus = snapshot?.asusControl || {};
    const settings = snapshot?.settings || {};
    const modelText = [
      hp.displayModel,
      hp.dmiBoard,
      hp.dmiManufacturer,
      hp.dmiProduct,
      hp.boardName,
      hwSvc.ecProfileId,
      hwSvc.boardName,
      sys.dmiProductName,
      sys.dmiManufacturer,
      snapshot?.deviceName
    ].filter(Boolean).join(" ");

    let deviceType = "laptop";
    if (HANDHELD_REGEX.test(modelText) || sys.gpdXboxKeyboardAvailable === true) {
      deviceType = "handheld";
    } else if (sys.batteryPresenceKnown === true && sys.hasBattery === false) {
      deviceType = "desktop";
    } else if (sys.powerRuntimeMode === "no_battery") {
      deviceType = "desktop";
    }

    // 当前宿主契约：实体手柄数量与外接显卡连接态；内置 N 卡的存在/温度不是接坞证据。
    const controllerCount = snapshot?.connectedControllers;
    const hasGamepad = deviceType === "handheld" ||
      (Number.isInteger(controllerCount) && controllerCount > 0) ||
      (controllerCount == null && snapshot?.gamepadStatus?.connected === true);
    const hasEgpu = snapshot?.egpuReadiness?.connection === "attached";
    const isAsus = !!asus.supported;
    const allIds = Array.isArray(optionalModules) ? optionalModules.map(m => m.id) : [];

    return {
      deviceType,
      scene: "gaming",
      useGamepad: hasGamepad,
      useEgpu: hasEgpu,
      autoStartMinimized: settings.launchAtWindowsStartup !== false,
      showPeripherals: true,
      uiTheme: String(settings.uiTheme || "aurora"),
      uiStyle: String(settings.uiStyle || "default"),
      density: "standard",
      isAsus,
      allIds
    };
  }

  function computeEnabledModules(state, optionalModules) {
    const allIds = (optionalModules || []).map(m => m.id);
    const scene = state.scene || "gaming";
    let enabled;

    if (scene === "lite") {
      enabled = new Set(["overlay", "battery", "envclean"]);
      if (state.useGamepad) enabled.add("gamepad");
      if (state.useEgpu) enabled.add("egpu");
    } else if (scene === "pro") {
      enabled = new Set(allIds);
    } else {
      // gaming (recommended)
      enabled = new Set(allIds);
      enabled.delete("apps");
      enabled.delete("aiapi");
      enabled.delete("winopt");
      if (state.deviceType !== "handheld") enabled.delete("ime");
    }

    if (state.deviceType === "desktop") {
      enabled.delete("battery");
      enabled.delete("sleep");
    }
    if (!state.useGamepad) {
      enabled.delete("gamepad");
    } else if (scene !== "lite") {
      enabled.add("gamepad");
    }
    if (!state.useEgpu) {
      enabled.delete("egpu");
    } else {
      enabled.add("egpu");
    }
    if (state.deviceType === "desktop" && !state.useGamepad) {
      enabled.delete("ime");
    }
    // Only keep IDs present in optionalModules
    return new Set(allIds.filter(id => enabled.has(id)));
  }

  function esc(str) {
    return String(str ?? "")
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function renderStepBar(step) {
    return `<nav class="mt-onb-stepper" aria-label="引导步骤">
      ${STEPS.map((s, idx) => {
        const cls = s.id === step ? "is-cur" : (s.id < step ? "is-done" : "");
        return `${idx > 0 ? '<span class="mt-onb-step-line" aria-hidden="true"></span>' : ""}
        <button type="button" class="mt-onb-step-pill ${cls}" data-onb-step="${s.id}" data-focusable="true">
          <span class="mt-onb-step-num">${s.id < step ? "✓" : s.id}</span>
          <span data-i18n-en="${s.en}">${s.label}</span>
        </button>`;
      }).join("")}
    </nav>`;
  }

  function bilingual(zh, en) {
    return `data-i18n-en="${esc(en)}">${esc(zh)}`;
  }

  // 每次完成只推进收到明确成功回执的步骤；已确认的同一目标重试不再重复执行。
  // 页面仍允许用户修改未完成方案，修改目标会使对应步骤重新生效。
  async function applySetup(state, optionalModules, presetPrefs, deps) {
    const done = state._confirmed || (state._confirmed = {});
    const disabled = optionalModules.map(m => m.id).filter(id => !state.enabledModules.has(id));
    const modulesKey = JSON.stringify([...disabled].sort());
    const matchesModules = settings => Array.isArray(settings?.disabledModules) &&
      JSON.stringify([...settings.disabledModules].sort()) === modulesKey;
    const apply = (stage, fn) => {
      state._stage = stage;
      return fn();
    };
    const receipt = (res, condition = true) => {
      if (res?.settings) deps.acceptSettings(res.settings);
      if (res?.ok !== true || !condition) throw new Error(res?.message || res?.error || "SETUP_NOT_CONFIRMED");
      return res;
    };
    if (done.modules !== modulesKey || !matchesModules(deps.getSettings())) {
      await apply("modules", async () => {
        const modRes = await deps.rpc("setDisabledModules", { disabledModules: disabled });
        receipt(modRes, matchesModules(modRes?.settings));
        done.modules = modulesKey;
      });
    }
    const setAppearance = async (key, method, field, payload) => {
      const desired = state[key];
      if (done[key] === desired && deps.getSettings()?.[key] === desired) return;
      if (done[key] === undefined && deps.getSettings()?.[key] === desired && desired === (key === "uiTheme" ? state.origTheme : state.origStyle)) return;
      await apply(key, async () => {
        const res = await deps.rpc(method, payload);
        receipt(res, res?.[field] === desired);
        deps.acceptPreference(key, res[field]);
        done[key] = desired;
      });
    };
    await setAppearance("uiTheme", "setUiTheme", "theme", { theme: state.uiTheme });
    await setAppearance("uiStyle", "setUiStyle", "style", { style: state.uiStyle });
    const startup = !!state.autoStartMinimized;
    if (done.startup !== startup || deps.getSettings()?.launchAtWindowsStartup !== startup || deps.getStartupProof()?.verified !== true) {
      // Even if preference write previously succeeded, a failed registration needs verified retry.
      if (done.startup !== undefined || startup !== state.origAutoStart ||
          deps.getSettings()?.launchAtWindowsStartup !== startup || deps.getStartupProof()?.verified !== true) {
        await apply("startup", async () => {
          const patch = { launchAtWindowsStartup: startup, retryStartupRegistration: true };
          if (!startup) patch.disableOwnedLegacyStartup = true;
          const res = await deps.rpc("saveSettings", patch);
          if (res?.startup) deps.acceptStartup(res.startup);
          receipt(res, res?.preferenceSaved === true &&
            res?.settings?.launchAtWindowsStartup === startup && res?.startup?.verified === true);
          done.startup = startup;
        });
      }
    }
    const layoutKey = JSON.stringify(presetPrefs);
    await apply("layout", async () => {
      if (done.layout !== layoutKey || !deps.layoutMatches(presetPrefs)) {
        await deps.prepareLayout();
        if (!deps.commitLayout(presetPrefs)) throw new Error("HOME_LAYOUT_STORAGE_FAILED");
        done.layout = layoutKey;
      }
      // Disk fallback must not be left stale after clearing a custom layout.
      if (!await deps.saveLayoutBackup()) throw new Error("HOME_LAYOUT_BACKUP_FAILED");
    });
    await apply("complete", async () => {
      const res = await deps.rpc("completeOnboarding", { completed: true, deviceType: state.deviceType });
      receipt(res, res?.settings?.onboardingCompleted === true && res?.settings?.onboardingDeviceType === state.deviceType);
    });
  }

  const FAILURE_LABELS = {
    modules: ["功能模块设置未确认", "Module settings were not confirmed"],
    uiTheme: ["主题未保存", "Theme was not saved"],
    uiStyle: ["界面风格未保存", "UI style was not saved"],
    startup: ["Windows 开机启动项尚未确认", "Windows startup registration was not verified"],
    layout: ["首页排版未完整保存", "Home layout was not fully saved"],
    complete: ["完成标记未确认", "Completion was not confirmed"]
  };

  function renderDialog(state, optionalModules) {
    const step = state.step || 1;
    const mods = Array.isArray(optionalModules) ? optionalModules : [];
    const enabledSet = state.enabledModules instanceof Set ? state.enabledModules : computeEnabledModules(state, mods);

    let bodyHtml = "";
    if (step === 1) {
      bodyHtml = `
        <p class="mt-onb-lead" data-i18n-en="Choose your device type to set up the best starting layout.">先选一下你的设备类型，我们会按设备形态帮你把首页卡片底子配好。</p>
        <div class="mt-onb-device-grid" role="radiogroup" aria-label="选择设备类型">
          ${DEVICE_TYPES.map(d => {
            const active = state.deviceType === d.id;
            const autoTag = state.autoDeviceType === d.id ? `<span class="mt-onb-auto-tag" data-i18n-en="Detected">已检测</span>` : "";
            return `<button type="button" class="mt-onb-card${active ? " active" : ""}" data-onb-device="${d.id}" role="radio" aria-checked="${active}" data-focusable="true">
              <div class="mt-onb-card-top">
                <span class="mt-onb-ico">${d.ico}</span>
                <div class="mt-onb-card-head">
                  <strong data-i18n-en="${d.titleEn}">${d.title}</strong>
                  ${autoTag}
                </div>
                <span class="mt-onb-radio" aria-hidden="true">${active ? "✓" : ""}</span>
              </div>
              <span class="mt-onb-card-desc" data-i18n-en="${d.descEn}">${d.desc}</span>
            </button>`;
          }).join("")}
        </div>
      `;
    } else if (step === 2) {
      bodyHtml = `
        <p class="mt-onb-lead" data-i18n-en="Pick how you usually use this PC. Unused modules will be hidden and disabled to save RAM.">选一种最贴近你的使用方式，系统会自动帮你决定要保留哪些模块、隐藏哪些不常用的。</p>
        <div class="mt-onb-scene-grid" role="radiogroup" aria-label="选择使用玩法">
          ${SCENES.map(sc => {
            const active = (state.scene || "gaming") === sc.id;
            return `<button type="button" class="mt-onb-card mt-onb-scene-card${active ? " active" : ""}" data-onb-scene="${sc.id}" role="radio" aria-checked="${active}" data-focusable="true">
              <div class="mt-onb-card-top">
                <div class="mt-onb-card-head">
                  <strong data-i18n-en="${sc.titleEn}">${sc.title}</strong>
                  <span class="mt-onb-auto-tag" data-i18n-en="${sc.tagEn}">${sc.tag}</span>
                </div>
                <span class="mt-onb-radio" aria-hidden="true">${active ? "✓" : ""}</span>
              </div>
              <span class="mt-onb-card-desc" data-i18n-en="${sc.descEn}">${sc.desc}</span>
            </button>`;
          }).join("")}
        </div>
      `;
    } else if (step === 3) {
      const renderToggleRow = (title, titleEn, desc, descEn, attr, isOn, yesTxt, noTxt) => `
        <div class="mt-onb-q-row">
          <div class="mt-onb-q-copy">
            <strong data-i18n-en="${titleEn}">${title}</strong>
            <span data-i18n-en="${descEn}">${desc}</span>
          </div>
          <div class="mt-onb-q-btns">
            <button type="button" class="mt-onb-seg${isOn ? " active" : ""}" ${attr}="1" data-focusable="true" data-i18n-en="Yes">${yesTxt}</button>
            <button type="button" class="mt-onb-seg${!isOn ? " active" : ""}" ${attr}="0" data-focusable="true" data-i18n-en="No">${noTxt}</button>
          </div>
        </div>`;
      bodyHtml = `
        <p class="mt-onb-lead" data-i18n-en="Answer 4 quick questions to configure peripherals and startup habits.">顺手答 4 个日常小问题，把外设入口和开机习惯开局一次配好。</p>
        <div class="mt-onb-q-list">
          ${renderToggleRow(
            "平时会用手柄吗？", "Do you use a gamepad?",
            "选「不用」将自动隐藏快捷轮盘、虚拟手柄、按键映射与 Joy-Con 合并。", "Hides wheel, virtual pad, keymap and Joy-Con merge when disabled.",
            "data-onb-gamepad", !!state.useGamepad, "会用", "不用"
          )}
          ${renderToggleRow(
            "平时会接外接显卡（显卡坞）吗？", "Do you use an external GPU (eGPU)?",
            "选「会用」会在首页亮出显卡坞与独显卡片；不用则自动隐藏不占空间。", "Shows eGPU & dGPU card on Home when enabled.",
            "data-onb-egpu", !!state.useEgpu, "会用", "不用"
          )}
          ${renderToggleRow(
            "需要开机自动启动并最小化到托盘吗？", "Launch at startup minimized to tray?",
            "开启后开机静默在后台守护功耗和风扇，不弹窗打扰桌面。", "Starts quietly in the system tray to guard TDP and fan curves.",
            "data-onb-autostart", state.autoStartMinimized !== false, "开启", "关闭"
          )}
          ${renderToggleRow(
            "在首页显示「外设电量」卡片吗？", "Show Peripheral Battery card on Home?",
            "自动读取蓝牙键鼠、耳机与 Xbox/Joy-Con 手柄电量（不支持 2.4G 私有接收器）。", "Displays Bluetooth peripherals and Xbox/Joy-Con battery levels.",
            "data-onb-peri", state.showPeripherals !== false, "显示", "隐藏"
          )}
        </div>
      `;
    } else if (step === 4) {
      const curTheme = state.uiTheme || "aurora";
      const curStyle = state.uiStyle || "default";
      const curDensity = state.density || "standard";
      bodyHtml = `
        <p class="mt-onb-lead" data-i18n-en="Pick a theme, button style and home density — clicking previews live immediately.">挑一套顺眼的皮肤和首页密度，点一下背景会立刻实时预览（跳过会自动还原）。</p>
        <div class="mt-onb-look-sec">
          <div class="mt-onb-look-label" data-i18n-en="Theme color">主题配色</div>
          <div class="mt-onb-theme-grid">
            ${THEME_CHOICES.map(t => {
              const active = curTheme === t.id;
              return `<button type="button" class="mt-onb-theme-chip${active ? " active" : ""}" data-onb-theme="${t.id}" data-focusable="true">
                <span class="mt-onb-swatch" style="background:${t.swatch};"></span>
                <span data-i18n-en="${t.en}">${t.label}</span>
              </button>`;
            }).join("")}
          </div>
        </div>
        <div class="mt-onb-look-sec">
          <div class="mt-onb-look-label" data-i18n-en="UI style">界面风格</div>
          <div class="mt-onb-style-grid">
            ${STYLE_CHOICES.map(st => {
              const active = curStyle === st.id;
              return `<button type="button" class="mt-onb-seg${active ? " active" : ""}" data-onb-style="${st.id}" data-focusable="true" data-i18n-en="${st.en}">${st.label}</button>`;
            }).join("")}
          </div>
        </div>
        <div class="mt-onb-look-sec">
          <div class="mt-onb-look-label" data-i18n-en="Home density">首页排版密度</div>
          <div class="mt-onb-density-grid">
            ${DENSITY_CHOICES.map(dn => {
              const active = curDensity === dn.id;
              return `<button type="button" class="mt-onb-card mt-onb-density-card${active ? " active" : ""}" data-onb-density="${dn.id}" data-focusable="true">
                <strong data-i18n-en="${dn.en}">${dn.label}</strong>
                <span ${bilingual(dn.desc, dn.id === "compact" ? "Centered single column, for small screens" : dn.id === "deep" ? "Two rows of larger monitors and two control columns" : "One monitor row and balanced columns")}</span>
              </button>`;
            }).join("")}
          </div>
        </div>
      `;
    } else {
      const devMeta = DEVICE_TYPES.find(d => d.id === state.deviceType) || DEVICE_TYPES[0];
      const sceneMeta = SCENES.find(s => s.id === state.scene) || SCENES[1];
      const themeMeta = THEME_CHOICES.find(t => t.id === state.uiTheme) ||
        ({ "crimson-shadow": { label: "赤焰黑金", en: "Crimson Shadow" }, "oat-honey": { label: "日落桃粉", en: "Sunset Peach" } })[state.uiTheme] ||
        { label: "当前主题", en: "Current theme" };
      const styleMeta = STYLE_CHOICES.find(s => s.id === state.uiStyle) || STYLE_CHOICES[0];
      const densityMeta = DENSITY_CHOICES.find(d => d.id === state.density) || DENSITY_CHOICES[0];
      const enabledCount = mods.filter(m => enabledSet.has(m.id)).length;
      const disabledCount = mods.length - enabledCount;
      const advOpen = !!state.advancedOpen;

      bodyHtml = `
        <p class="mt-onb-lead" data-i18n-en="Here is your personalized setup. Apply now or expand below to fine-tune individual modules.">你的专属方案已生成！确认没问题直接点右下角完成，老手也可展开底部微调具体模块。</p>
        <div class="mt-onb-summary-grid">
          <div class="mt-onb-sum-box">
            <small data-i18n-en="Device & profile">设备与玩法</small>
            <strong ${bilingual(`${devMeta.title} · ${sceneMeta.title}`, `${devMeta.titleEn} · ${sceneMeta.titleEn}`)}</strong>
          </div>
          <div class="mt-onb-sum-box">
            <small data-i18n-en="Peripherals & startup">外设与启动</small>
            <strong ${bilingual(`${state.useGamepad ? "用手柄" : "不用手柄"} · ${state.useEgpu ? "用显卡坞" : "无显卡坞"} · ${state.autoStartMinimized !== false ? "开机自启" : "手动启动"}`, `${state.useGamepad ? "Gamepad" : "No gamepad"} · ${state.useEgpu ? "eGPU" : "No eGPU"} · ${state.autoStartMinimized !== false ? "Auto-start" : "Manual start"}`)}</strong>
          </div>
          <div class="mt-onb-sum-box">
            <small data-i18n-en="Appearance & layout">外观与密度</small>
            <strong ${bilingual(`${themeMeta.label} · ${styleMeta.label} · ${densityMeta.label}`, `${themeMeta.en} · ${styleMeta.en} · ${densityMeta.en}`)}</strong>
          </div>
          <div class="mt-onb-sum-box">
            <small data-i18n-en="Module optimization">模块精简</small>
            <strong ${bilingual(`保留 ${enabledCount} 项 · 隐藏停用 ${disabledCount} 项`, `Keep ${enabledCount} · Disable ${disabledCount}`)}</strong>
          </div>
        </div>

        <button type="button" class="mt-onb-adv-toggle" data-onb-toggle-adv="1" aria-expanded="${advOpen}" data-focusable="true">
          <span ${bilingual(advOpen ? `收起 ${mods.length} 项模块手动微调 ▴` : `展开手动微调这 ${mods.length} 个功能模块（可选） ▾`, advOpen ? `Hide ${mods.length} module choices ▴` : `Customize ${mods.length} modules (optional) ▾`)}</span>
          <small data-i18n-en="Restore any module in System Settings → Modules">随时可在「系统设置 → 模块管理」找回</small>
        </button>

        ${advOpen ? `
        <div class="mt-onb-mod-grid">
          ${mods.map(m => {
            const on = enabledSet.has(m.id);
            return `<button type="button" class="mt-onb-mod-item${on ? " active" : ""}" data-onb-mod="${esc(m.id)}" aria-pressed="${on}" data-focusable="true">
              <span class="mt-onb-check" aria-hidden="true">${on ? "✓" : ""}</span>
              <span class="mt-onb-mod-text">
                <strong>${esc(m.title)}</strong>
                <small>${esc(m.mem || "")}</small>
              </span>
            </button>`;
          }).join("")}
        </div>` : ""}
      `;
    }

    const disabledCount = mods.filter(m => !enabledSet.has(m.id)).length;
    const failure = FAILURE_LABELS[state._failedStage] || FAILURE_LABELS.complete;
    const failureNotice = state._failedStage ? `<p class="mt-onb-save-notice" role="alert"><strong ${bilingual(...failure)}</strong><br><span data-i18n-en="Confirmed changes are kept. Retry to finish the remaining steps; no complete status is claimed.">已确认的修改会保留，重试将补齐剩余步骤，不会把失败当成完成。</span></p>` : "";
    const statusNotice = state._saving ? '<p class="mt-onb-save-notice" role="status" data-i18n-en="Saving and waiting for confirmation. Please wait.">正在保存并等待确认，请稍候。</p>' : failureNotice;
    const dialogHtml = `<div class="ac-modal-mask mt-onboarding-mask" data-dialog-key="mt-onboarding">
      <div class="ac-modal-backdrop" data-onb-skip="1"></div>
      <section class="ac-modal-box mt-onb-modal" role="dialog" aria-modal="true" aria-label="新手引导">
        <header class="ac-modal-head mt-onb-head">
          <div class="mt-onb-head-title">
            <h3 data-i18n-en="Quick Setup Guide">新手引导</h3>
            ${renderStepBar(step)}
          </div>
          <button type="button" class="ac-modal-x" data-onb-skip="1" data-focusable="true" aria-label="关闭">×</button>
        </header>
        <div class="ac-modal-body mt-onb-body">${statusNotice}${bodyHtml}</div>
        <footer class="ac-modal-foot mt-onb-foot">
          <button type="button" class="pill-btn small" data-onb-skip="1" data-focusable="true" ${bilingual(state._applyStarted ? "以后继续" : "跳过", state._applyStarted ? "Finish later" : "Skip")}</button>
          <div class="mt-onb-foot-right">
            ${step === 5 ? `<span class="mt-onb-summary">将隐藏并停用 ${disabledCount} 项</span>` : ""}
            ${step > 1 ? `<button type="button" class="pill-btn small" data-onb-prev="1" data-focusable="true" data-i18n-en="Back">上一步</button>` : ""}
            ${step < 5
              ? `<button type="button" class="pill-btn small active" data-onb-next="1" data-focusable="true" data-i18n-en="Next">下一步</button>`
              : `<button type="button" class="pill-btn small active" data-onb-finish="1" data-focusable="true"${state._saving ? " disabled" : ""} data-i18n-en="Finish & Apply">完成，进入 MaxTool</button>`
            }
          </div>
        </footer>
      </section>
    </div>`;
    return state._saving ? dialogHtml.replace(/<button\b([^>]*?)>/g, (whole, attrs) =>
      /(?:^|\s)disabled(?:\s|=|$)/.test(attrs) ? whole : `<button disabled${attrs}>`) : dialogHtml;
  }

  root.MaxToolOnboarding = Object.freeze({
    STEPS,
    DEVICE_TYPES,
    SCENES,
    THEME_CHOICES,
    STYLE_CHOICES,
    DENSITY_CHOICES,
    detectDefaults,
    computeEnabledModules,
    applySetup,
    renderDialog
  });
})(typeof window === "object" ? window : globalThis);
