// Windows preferences inside the existing MaxTool system and help panels.
// Only the host knows native operations. The catalogue supplies display metadata,
// not commands, paths, registry keys, links or values to trust for a write.
(() => {
  "use strict";
  const presetIds = new Set([
    "current",
    "rec-handheld-balanced",
    "rec-gaming-extreme",
    "rec-battery-saver",
    "rec-clean-minimal",
    "windows-default",
    "system-default",
    "recommended",
    "legacy-compatible"
  ]);
  const filters = [["all","全部"],["native","原生调整"],["undo","可还原"],["link","系统入口"],["unavailable","当前不可用"],["on","已开启"],["off","已关闭"]];
  const chips = {
    power:"电", explorer:"窗", contextmenu:"栏", timelang:"键", notifications:"音",
    gaming:"游", theme:"色", privacy:"私", updates:"更", sound:"声", taskbar:"栏", startmenu:"启", maintenance:"护", presets:"配"
  };
  const validKey = value => typeof value === "string" && /^[a-z][a-z0-9.-]{0,80}$/.test(value);
  const validCount = value => Number.isSafeInteger(value) && value >= 0;
  const label = value => typeof value === "string" && value.trim().length > 0;
  const views = new Map();
  let catalog = null, active = null, running = null;
  let sharedStates = null, sharedLegacy = "", sharedPresets = [], sharedPresetsLoaded = false, sharedDirty = true;

  const SCOPE_META = {
    sleep: {
      title: "Windows 睡眠与电源细项",
      placeholder: "搜索睡眠与电源细项…",
      ids: new Set([
        "native.power.active-plan", "native.settings.power-sleep", "native.settings.battery-use",
        "native.settings.power-buttons", "native.settings.advanced-power", "native.settings.battery-saver",
        "machine.power.hibernation",
        "power.display-idle.plugged", "power.display-idle.battery",
        "power.sleep-idle.plugged", "power.sleep-idle.battery",
        "power.hibernate-idle.plugged", "power.hibernate-idle.battery",
        "power.hybrid-sleep.plugged", "power.hybrid-sleep.battery",
        "power.wake-timers.plugged", "power.wake-timers.battery",
        "power.media-sharing-sleep.plugged", "power.media-sharing-sleep.battery",
        "power.low-battery-warning.plugged", "power.low-battery-warning.battery",
        "power.low-battery-action.plugged", "power.low-battery-action.battery",
        "power.critical-battery-notification.plugged", "power.critical-battery-notification.battery",
        "power.critical-battery-action.plugged", "power.critical-battery-action.battery"
      ])
    },
    cpu: {
      title: "Windows 处理器与调度优化",
      placeholder: "搜索处理器与调度优化…",
      ids: new Set([
        "native.power.active-plan", "power.power-throttling",
        "power.perf-rise.plugged", "power.perf-rise.battery",
        "power.perf-fall.plugged", "power.perf-fall.battery",
        "power.system-cooling.plugged", "power.system-cooling.battery",
        "machine.cpu.foreground-quantum", "machine.mmcss.responsiveness",
        "machine.mmcss.games-priority", "machine.mmcss.games-category",
        "machine.mmcss.games-gpu-legacy"
      ])
    },
    gaming: {
      title: "Windows 游戏与显卡系统优化",
      placeholder: "搜索游戏与显卡优化…",
      ids: new Set([
        "native.settings.game-mode", "native.settings.capture", "native.settings.graphics",
        "native.settings.game-bar", "native.settings.graphics-defaults",
        "gaming.directx-flip-model", "gaming.fullscreen-optimizations",
        "gaming.disable-mpo", "gaming.hardware-overlays", "gaming.mpo-min-fps",
        "gaming.auto-color-management", "gaming.nvidia-legacy-sharpening",
        "gaming.gamebar-onboarding", "gaming.network-throttling",
        "gaming.nagle-algorithm", "gaming.services-pipe-timeout",
        "gaming.prefetch", "gaming.svchost-split-threshold", "gaming.webview2-search",
        "power.amd-gpu-power-slider.plugged", "power.amd-gpu-power-slider.battery",
        "power.ati-powerplay.plugged", "power.ati-powerplay.battery",
        "power.intel-gpu-power-plan.plugged", "power.intel-gpu-power-plan.battery",
        "power.switchable-gpu-preference.plugged", "power.switchable-gpu-preference.battery"
      ])
    },
    input: {
      title: "Windows 键鼠输入优化",
      placeholder: "搜索键鼠与输入优化…",
      ids: new Set([
        "wheel.vertical", "wheel.horizontal", "native.input.mouse-hover-default-ms",
        "mouse.pointer-speed", "mouse.acceleration", "mouse.ctrl-locate",
        "mouse.hide-typing", "mouse.shadow",
        "keys.repeat-delay", "keys.repeat-speed", "keys.cues",
        "keys.sticky-shortcut", "keys.filter-shortcut", "keys.toggle-shortcut", "keys.mouse-shortcut",
        "devices.numlock-at-startup",
        "native.settings.mouse", "native.settings.keyboard",
        "native.settings.access-mouse", "native.settings.typing",
        "native.settings.copilot-key", "native.settings.narrator"
      ])
    },
    appearance: {
      title: "Windows 桌面与个性化",
      placeholder: "搜索桌面与个性化…",
      ids: new Set([
        "native.settings.theme", "native.settings.colors", "native.settings.desktop-background",
        "native.settings.lock-screen", "native.settings.lighting", "native.settings.contrast",
        "desktop.wallpaper-fit", "desktop.slideshow-interval", "desktop.slideshow-shuffle",
        "desktop.legacy-visual-effects-mode", "desktop.wallpaper-import-quality",
        "desktop.lock-screen-extra-content", "desktop.icon-label-shadow",
        "desktop.icon.this-pc", "desktop.icon.recycle-bin", "desktop.icon.users-files",
        "desktop.icon.control-panel", "desktop.icon.network", "desktop.dwm-composition",
        "window.drag-content", "window.transition-min-restore", "native.ui.client-area-animation",
        "window.drop-shadow", "window.font-smoothing", "window.snap",
        "explorer.maximized-default", "explorer.translucent-selection"
      ])
    }
  };

  function inScope(scope, id) {
    return scope === "power" ? id === "power" : scope === "advanced" ? id !== "power" : true;
  }
  function isTopicScope(scope) {
    return Object.hasOwn(SCOPE_META, scope);
  }
  function inScopeItem(scope, item) {
    return isTopicScope(scope) ? SCOPE_META[scope].ids.has(item.id) : inScope(scope, item.category);
  }
  function validateCatalog(json) {
    const groups = json?.meta?.categories, items = json?.items;
    if (json?.meta?.format !== "MaxTool.WindowsPreferences/1" || !Array.isArray(groups) || !Array.isArray(items) ||
        !groups.length || !items.length || groups.some(g => !validKey(g?.id) || !label(g.title) || g.id === "presets") ||
        new Set(groups.map(g => g.id)).size !== groups.length || items.some(i =>
          !validKey(i?.id) || !label(i.name) || !groups.some(g => g.id === i.category) ||
          !["link","toggle","select","dynamic"].includes(i.control)) ||
        new Set(items.map(i => i.id)).size !== items.length)
      throw new Error("Windows 设置目录不完整，请核对程序版本。");
    return {groups, items, byId:new Map(items.map(i => [i.id,i]))};
  }
  function validatedStates(data) {
    if (data?.ok !== true || !data.states || Object.keys(data.states).length !== catalog.items.length)
      throw new Error(data?.error || "当前状态与设置目录不一致，请刷新。");
    for (const item of catalog.items) {
      const value = data.states[item.id];
      if (!value || !Number.isInteger(value.current) || !Array.isArray(value.options) ||
          value.options.some(option => !label(option?.label)) || value.current < -1 || value.current >= value.options.length ||
          ((value.canApply || value.canRevert) && (!label(value.observation) || item.control === "link")))
        throw new Error("此版本不能安全识别当前选项，请先核对设置目录。");
    }
    return data.states;
  }
  function release(page, token) {
    if (token) void page.api.rpc("dismissOptimizePreview", {token}).catch(() => {});
  }
  function cancel(page) {
    if (!page) return;
    page.epoch++;
    release(page, page.review?.token);
    page.review = null;
    page.pairId = null;
  }
  function leave() {
    cancel(active);
    active = null;
  }
  function interactive(page) {
    return page === active && !document.hidden && document.hasFocus();
  }
  function abandon() {
    const page = active;
    if (!page || (!page.review && !page.pairId && running?.kind !== "preview")) return;
    cancel(page);
    page.api.render();
  }
  window.addEventListener("blur", abandon);
  window.addEventListener("pagehide", leave);
  document.addEventListener("visibilitychange", () => { if (document.hidden) abandon(); });

  // Serialize reads, previews and writes with the single native controller. A
  // new page waits for any outstanding task, but never inherits its result.
  async function perform(page, kind, action) {
    if (active !== page || running) return;
    const ticket = running = {page,kind,epoch:page.epoch};
    try {
      await action(ticket);
    } catch (error) {
      if (active === page && ticket.epoch === page.epoch)
        page.notice = error?.message || "未能核实操作结果，请刷新。";
    } finally {
      running = null;
      if (active) active.api.render();
    }
  }
  function reload(page, force = false) {
    if (active !== page || running) return;
    cancel(page);
    page.loaded = true;
    page.error = page.notice = "";
    const needPresets = page.scope === "all";
    if (!force && !sharedDirty && sharedStates && (!needPresets || sharedPresetsLoaded)) {
      page.states = sharedStates;
      page.legacy = sharedLegacy;
      page.presets = needPresets ? sharedPresets : [];
      return;
    }
    page.states = null;
    page.presets = [];
    void perform(page, "read", async () => {
      try {
        if (!catalog) {
          const response = await fetch("optimize-catalog.json?v=20261223v059", {cache:"no-cache"});
          if (!response.ok) throw new Error("无法读取 Windows 设置目录。");
          catalog = validateCatalog(await response.json());
        }
        if (page !== active) return;
        const reuseStates = !force && !sharedDirty && sharedStates;
        if (reuseStates) {
          page.states = sharedStates;
          page.legacy = sharedLegacy;
        } else {
          const snapshot = await page.api.rpc("getOptimizeStates", {});
          const nextStates = validatedStates(snapshot);
          sharedStates = nextStates;
          sharedLegacy = snapshot.legacyNotice || "";
          sharedDirty = false;
          page.states = sharedStates;
          page.legacy = sharedLegacy;
        }
        if (page !== active || !needPresets) return;
        const list = await page.api.rpc("getOptimizePresets", {});
        if (list?.ok !== true || !Array.isArray(list.presets) ||
            list.presets.some(p => !presetIds.has(p?.id) || !label(p.name) || !validCount(p.count)))
          throw new Error(list?.error || "未能核实配置列表。");
        sharedPresets = list.presets;
        sharedPresetsLoaded = true;
        page.presets = sharedPresets;
      } catch (error) {
        page.error = error?.message || "暂时无法核对当前设置。";
      }
    });
  }
  function pairedSetting(page, id) {
    const state = page.states?.[id], peerId = state?.partner, peer = page.states?.[peerId];
    const details = catalog?.byId.get(id), other = catalog?.byId.get(peerId);
    if (!validKey(peerId) || !id.endsWith(".plugged") || peerId !== id.slice(0,-".plugged".length) + ".battery" ||
        !state || !peer || details?.category !== "power" ||
        other?.category !== "power" || details.control === "link" || other.control === "link") return null;
    return {peerId,state,peer};
  }
  function pairedChoice(info,index) {
    if (!info || !validCount(index)) return false;
    const {state,peer} = info;
    if (state.unsupported || peer.unsupported || state.canApply !== true || peer.canApply !== true ||
        !label(state.observation) || !label(peer.observation)) return false;
    const desired = state.options[index]?.label;
    if (!label(desired)) return false;
    const matches = peer.options.flatMap((c,i) => c.label === desired ? [i] : []);
    if (matches.length !== 1) return false;
    const primarySame = state.current === index, peerSame = peer.current === matches[0];
    return !(primarySame && peerSame);
  }
  function validPreview(plan, target) {
    if (plan?.ok !== true || !label(plan.token) || plan.id !== target.id || !label(plan.name)) return false;
    if (target.kind === "item") {
      if (plan.index !== target.index || plan.restore !== target.restore) return false;
      if (!target.pair) return plan.paired !== true && label(plan.from) && label(plan.to);
      const rows = plan.items;
      return plan.paired === true && Array.isArray(rows) && rows.length === 2 &&
        rows.some(row => row?.id === target.id) && rows.some(row => row?.id === target.peerId) &&
        rows.every(row => row && typeof row.same === "boolean" && label(row.name) && label(row.from) && label(row.to)) &&
        rows.some(row => !row.same);
    }
    if (![plan.total,plan.change,plan.same,plan.skip].every(validCount) ||
        plan.total !== plan.change + plan.same + plan.skip || !Array.isArray(plan.items) ||
        !Array.isArray(plan.skipped) || plan.skip !== plan.skipped.length || !plan.skipped.every(label) ||
        !plan.items.every(row => catalog.byId.has(row?.id) && catalog.byId.get(row.id).control !== "link" &&
          label(row.name) && label(row.from) && label(row.to) &&
          (!Object.hasOwn(row,"same") || typeof row.same === "boolean"))) return false;
    // A scoped, already matching AC or battery row can still appear in a
    // paired preset's preview. It is evidence, not a write or duplicate.
    const shownSame = plan.items.filter(row => row.same === true).length;
    return shownSame <= plan.same && plan.items.length - shownSame === plan.change &&
      new Set(plan.items.map(row => row.id)).size === plan.items.length;
  }
  function requestReview(page, target) {
    if (running || page.review || !interactive(page)) return;
    const item = target.kind === "item";
    let peerObservation;
    if (item && target.pair) {
      const pair = pairedSetting(page,target.id);
      if (target.restore || page.pairId !== target.id || pair?.peerId !== target.peerId || !pairedChoice(pair,target.index)) return;
      peerObservation = pair.peer.observation;
      page.pairId = null;
    } else if (item) {
      const state = page.states?.[target.id];
      if (!state?.observation || state.unsupported ||
          (target.restore ? state.canRevert !== true : state.canApply !== true || !state.options[target.index])) return;
    } else if (!page.presets.some(p => p.id === target.id && p.exists === true && p.count > 0)) return;
    page.notice = "";
    void perform(page, "preview", async ticket => {
      const plan = item
        ? await page.api.rpc("previewOptimizeItem", {id:target.id,index:target.index,restore:target.restore,
            observation:page.states[target.id].observation,
             ...(target.pair ? {pair:true,peerObservation} : {})})
        : await page.api.rpc("previewOptimizePreset", {id:target.id});
      if (!interactive(page) || page.epoch !== ticket.epoch) { release(page,plan?.token); return; }
      if (!validPreview(plan,target)) {
        release(page,plan?.token);
        throw new Error(plan?.error || "没有收到完整的改动清单，未执行。请刷新。");
      }
      page.review = {...target,token:plan.token,name:plan.name,rows:item && !target.pair ? [plan] : plan.items,
        change:item ? target.pair ? plan.items.filter(row => !row.same).length : 1 : plan.change,
        same:plan.same ?? 0, skipped:plan.skipped || [],
        warning:item && !target.pair && label(plan.warning) ? plan.warning : "",
        coverage:target.kind === "preset" ? legacyCoverageLabel({id:target.id,legacyCoverage:plan.legacyCoverage}) : ""};
    });
    page.api.render();
  }

  function execute(page, request) {
    if (running || !interactive(page)) return;
    if (request.kind === "machine-export" && (!request.id?.startsWith("machine.") ||
        !catalog.byId.has(request.id) || page.states?.[request.id]?.canExportBackup !== true)) return;
    if (request.kind === "link" && (catalog.byId.get(request.id)?.control !== "link" ||
        !page.states?.[request.id] || page.states[request.id].unsupported)) return;
    if (["item","preset","import","capture"].includes(request.kind)) {
      if (request !== page.review || (request.rows && request.change === 0)) return;
      page.review = null; // Consume this exact dialog before invoking the host.
    }
    const {kind,id,token,index,restore,pair} = request;
    const [method,args] = {
      item:[restore ? "revertOptimizeItem" : "applyOptimizeState", {id,index,token,...(pair ? {pair:true} : {})}],
      preset:["applyOptimizePreset",{id,token}],
      import:["importOptimizePreset",{}], export:["exportOptimizePreset",{id:"current"}],
      capture:["captureOptimizePreset",{id:"current",name:"我的配置"}],
      "machine-export":["exportMachinePreferenceBackup",{id}],
      link:["openOptimizeSettings",{id}]
    }[kind];
    page.notice = "";
    page.progress = null;
    void perform(page, kind, async () => {
      let message = "操作结果未确认，请刷新后核对。", success = false;
      try {
        const result = await page.api.rpc(method,args);
        if (result?.canceled === true) { message = ""; return; }
        success = result?.ok === true && (kind !== "item" || result.id === id) && (!pair || result.paired === true);
        if (success) message = result.message || "操作已完成。";
        else if (result?.ok !== true) message = result?.error || result?.message || message;
        if (kind === "preset" && result?.errors?.length) message = result.message || result.errors.join("；");
      } finally {
        // A failed/uncertain batch may have changed a subset. Never paint a
        // guessed state; read the host again even on timeout or partial failure.
        if (!["link","export","machine-export"].includes(kind)) {
          sharedDirty = true;
          sharedStates = null;
          sharedPresetsLoaded = false;
          try { page.api.onOptimizeMutated?.({ kind, id, restore, pair, success }); } catch {}
        }
        if (active === page) {
          page.progress = null;
          if (!["link","export","machine-export"].includes(kind)) {
            page.loaded = false;
          }
          if (message) page.api.showToast(message,success ? "info" : "warn");
          page.result = message;
        }
      }
    });
    page.api.render();
  }
  window.chrome?.webview?.addEventListener("message", event => {
    if (!active || running?.kind !== "preset" || running.page !== active) return;
    const data = event.data;
    if (data?.type !== "event" || data.eventName !== "optimizeProgress") return;
    const {current,total,name} = data.data || {};
    if (!validCount(current) || !validCount(total) || current > total) return;
    active.progress = `正在应用 ${current}/${total} · ${name || ""}`;
    const host = document.querySelector("[data-opt-progress]");
    if (host) host.textContent = active.progress;
  });

  function dialog(page) {
    const choice = page.review;
    if (!choice) return "";
    const {esc} = page.api;
    const noChanges = !!choice.rows && choice.change === 0;
    const summary = choice.pair ? "一次确认后核对插电和电池两档。如果后一步失败，MaxTool 会尝试退回此前已改的值，不覆盖期间发生的外部改动。"
      : `将改动 ${choice.change || 0} 项 · 已符合 ${choice.same} 项 · 跳过 ${choice.skipped?.length || 0} 项`;
    const details = choice.rows ? `<p>${esc(summary)}</p>
      <ol class="mt-opt-change-list" tabindex="0" data-native-arrows data-focusable="true" aria-label="本次系统改动">
        ${choice.rows.map(row => {
          const name = choice.pair ? catalog.byId.get(row.id)?.name || row.name : row.name;
          return `<li>${esc(name)}：${esc(row.from)} → ${esc(row.to)}${row.same === true ? "（原档已符合）" : ""}</li>`;
        }).join("")}
        ${choice.skipped.map(reason => `<li>跳过：${esc(reason)}</li>`).join("")}
      </ol>` : `<p>${esc(choice.detail)}</p>`;
    return `<div class="ac-modal-mask" data-dialog-key="optimize-review">
      <div class="ac-modal-backdrop" data-opt-cancel></div>
      <section class="ac-modal-box" role="dialog" aria-modal="true" aria-labelledby="optReviewTitle">
        <div class="ac-modal-head"><span id="optReviewTitle">${esc(choice.name)}</span>
          <button type="button" class="ac-modal-x" data-opt-cancel data-focusable="true" aria-label="取消">×</button></div>
        ${choice.warning ? `<p class="oz-hint" role="note" data-opt-feedback-warning>${esc(choice.warning)}</p>` : ""}
        ${choice.coverage ? `<p class="oz-hint" data-opt-legacy-coverage>${esc(choice.coverage)}</p>` : ""}
        ${details}
        <div class="mt-ux-actions">
          <button class="btn" type="button" data-dialog-default data-opt-cancel data-focusable="true">${noChanges ? "关闭" : "取消"}</button>
          ${noChanges ? "" : `<button class="btn btn-primary" type="button" data-opt-confirm data-focusable="true">${choice.confirm || (choice.restore ? "确认还原" : "确认应用")}</button>`}
        </div>
      </section>
    </div>`;
  }

  function rail(page, categories) {
    const {esc} = page.api;
    const options = [{id:"presets",title:"一键配置"},...categories];
    return `<div class="oz-rail">${options.map(group => {
      const selected = page.view.cat === group.id;
      const items = catalog.items.filter(item => item.category === group.id);
      const links = items.filter(i => i.control === "link").length;
      return `<button class="oz-rail-item ${selected ? "active" : ""} ${group.id === "presets" ? "oz-rail-preset" : ""}"
        data-opt-cat="${group.id}" aria-pressed="${selected}" data-focusable="true">
        <span class="oz-rail-icon" aria-hidden="true">${esc(chips[group.id] || "·")}</span>
        <span class="oz-rail-copy"><span class="oz-rail-title">${esc(group.title)}</span>
        <span class="oz-rail-sub">${group.id === "presets" ? "预览与还原" : `${items.length - links} 项偏好 · ${links} 个入口`}</span></span>
      </button>`;
    }).join("")}</div>`;
  }
  function row(page,item) {
    const {esc} = page.api;
    const {id,name,description,control} = item;
    const st = page.states[id];
    const link = control === "link", unavailable = !!st.unsupported;
    const pair = pairedSetting(page,id);
    const pairing = !!pair && page.pairId === id;
    const readyPair = !!pair && st.options.some((_,i) => pairedChoice(pair,i));
    const toggle = !pairing && !unavailable && control === "toggle" && st.options.length === 2 && st.current >= 0;
    const availableNative = !link && !unavailable && (st.canApply || st.canRevert || readyPair);
    const disabled = running || unavailable || (pairing ? !readyPair : !st.canApply) ? "disabled" : "";
    const titleId = "oz-label-" + id;
    let action = "";
    if (link) {
      action = `<button class="btn btn-sm" data-opt-open="${id}" data-focusable="true" ${running || unavailable ? "disabled" : ""}>打开设置 ↗</button>`;
    } else if (toggle) {
      const on = st.current === 0;
      action = `<button class="cw-switch ${on ? "on" : ""}" data-opt-tap="${id}" role="switch"
        aria-checked="${on}" aria-labelledby="${titleId}" data-focusable="true" ${disabled}><span class="cw-switch-thumb"></span></button>`;
    } else if (st.options.length) {
      action = `<select class="oz-select" data-opt-select="${id}" data-focusable="true" data-native-arrows aria-labelledby="${titleId}" ${disabled}>
        ${pairing ? '<option value="-1" disabled selected>选择共同档位</option>'
          : st.current < 0 ? `<option value="-1" disabled selected>${esc(st.label || "自定义")}</option>` : ""}
        ${st.options.map((value,n) => `<option value="${n}" ${!pairing && n === st.current ? "selected" : ""}
          ${pairing && !pairedChoice(pair,n) ? "disabled" : ""}>${esc(value.label)}</option>`).join("")}
      </select>`;
    }
    return `<div class="oz-row ${toggle && st.current === 0 ? "on" : ""}" data-opt-row="${id}">
      <div class="oz-row-copy">
        <span class="oz-row-title" id="${titleId}">${esc(name)}</span>
        <span class="oz-row-sub">${esc(description)}</span>
        <span class="oz-row-badges">
          <span class="oz-badge ${unavailable ? "warn" : availableNative ? "on" : ""}">${unavailable ? "当前不可用" :
            link ? "系统设置入口" : availableNative ? "原生调整" : "仅显示状态"}</span>
          ${link ? "" : `<span class="oz-badge">当前：${esc((unavailable && st.current === -1 && !st.options.length ? "未确认" : st.label) || "未确认")}</span>`}
        </span>
        ${st.unsupported ? `<span class="oz-row-sub">${esc(st.unsupported)}</span>` : ""}
        ${st.notice ? `<span class="oz-row-sub">${esc(st.notice)}</span>` : ""}
      </div>
      <div class="oz-row-ctl">${action}
        ${pair ? `<button class="btn btn-sm ${pairing ? "btn-primary" : ""}" data-opt-pair="${id}" data-focusable="true"
          aria-pressed="${pairing}" ${running || !readyPair ? "disabled" : ""}>同时设置插电和电池</button>` : ""}
        ${id.startsWith("machine.") && st.canExportBackup === true ? `<button class="oz-mini" data-opt-machine-export="${id}" data-focusable="true" ${running ? "disabled" : ""}>导出原值备份</button>` : ""}
        ${st.canRevert ? `<button class="oz-mini" data-opt-revert="${id}" data-focusable="true" ${running || unavailable ? "disabled" : ""}>还原</button>` : ""}
      </div>
    </div>`;
  }
  function sections(page) {
    const {esc} = page.api;
    const {cat,filter,query} = page.view;
    const needle = query.trim().toLowerCase();
    const scoped = isTopicScope(page.scope);
    const groups = new Map();
    for (const item of catalog.items) {
      if (!inScopeItem(page.scope,item)) continue;
      const category = catalog.groups.find(group => group.id === item.category).title;
      if (needle ? ![category,item.group,item.name,item.description].join(" ").toLowerCase().includes(needle)
        : (!scoped && item.category !== cat)) continue;
      const st = page.states[item.id];
      if (filter === "link" && item.control !== "link" || filter === "undo" && (!st.canRevert || st.unsupported) ||
          filter === "native" && (item.control === "link" || st.unsupported || !(st.canApply || st.canRevert)) ||
          filter === "unavailable" && !st.unsupported ||
          filter === "on" && !(item.control === "toggle" && !st.unsupported && st.current === 0) ||
          filter === "off" && !(item.control === "toggle" && !st.unsupported && st.current === 1)) continue;
      const group = (needle && !scoped ? category + " · " : "") + (item.group || "常规");
      if (!groups.has(group)) groups.set(group,[]);
      groups.get(group).push(item);
    }
    const rank = item => {
      const st = page.states[item.id];
      if (st?.unsupported) return 2;
      if (item.control === "link") return 1;
      return 0;
    };
    return [...groups].map(([title,list]) => {
      const sorted = list.map((item, idx) => ({ item, idx, r: rank(item) }))
        .sort((a, b) => a.r - b.r || a.idx - b.idx)
        .map(x => x.item);
      return `<section class="hh-card oz-group-card">
      <div class="hh-card-head"><span class="hh-card-title">${esc(title)}</span><span class="hh-card-badge">${sorted.length} 项</span></div>
      <div class="oz-list">${sorted.map(i => row(page,i)).join("")}</div>
    </section>`;
    }).join("") || '<div class="oz-hint" role="status">没有匹配的设置。</div>';
  }
  function legacyCoverageLabel(preset) {
    if (preset?.id !== "legacy-compatible" || !preset.legacyCoverage) return "";
    const {total,mapped,remaining} = preset.legacyCoverage;
    if (total !== 174 || !validCount(mapped) || !validCount(remaining) || mapped + remaining !== total)
      return "暂未能核对旧推荐的覆盖数，不能视为完整配置。";
    return `旧推荐已核对 ${mapped} / ${total} 条；其余 ${remaining} 条不会自动应用。当前电脑能改的项目以预览为准。`;
  }
  function presets(page) {
    const {esc} = page.api;
    const renderCard = (p, extraClass = "") => {
      const personal = p.id === "current";
      const undo = p.id === "system-default";
      const winDef = p.id === "windows-default";
      const disabled = running || !p.exists || !p.count || p.error ? "disabled" : "";
      const badgeTone = p.error ? "warn" : personal ? (p.count > 0 ? "live" : "") : (p.id === "rec-handheld-balanced" ? "live" : "blue");
      const badgeText = p.error ? "无法读取" : (p.badge || `${p.count} 项`);
      const tags = Array.isArray(p.tags) ? p.tags.filter(t => typeof t === "string" && t.trim()) : [];
      const help = p.error || p.summary || (personal
        ? "打包当前电脑的全部可移植设置；重装系统后直接导入即可一键恢复。"
        : undo ? "仅还原由 MaxTool 记录并核对过原值的设置。" : "先预览差异，确认后再应用。");
      return `<section class="hh-card oz-preset-card ${extraClass}">
        <div class="hh-card-head">
          <span class="hh-card-title">${esc(p.name)}</span>
          <div class="oz-preset-badges">
            ${p.count > 0 && !p.error ? `<span class="hh-card-badge">${p.count} 项</span>` : ""}
            <span class="hh-card-badge ${badgeTone}">${esc(badgeText)}</span>
          </div>
        </div>
        <div class="oz-hint oz-preset-summary">${esc(help)}${p.createdAt ? ` · 上次保存：${esc(p.createdAt)}` : ""}</div>
        ${tags.length ? `<div class="oz-preset-tags">${tags.map(t => `<span class="oz-preset-chip">${esc(t)}</span>`).join("")}</div>` : ""}
        <div class="oz-preset-actions">
        ${personal ? `<button class="btn btn-sm" data-opt-file="capture" ${running || p.error ? "disabled" : ""} data-focusable="true">保存当前配置</button>
          <button class="btn btn-sm" data-opt-file="export" ${disabled} data-focusable="true">导出文件</button>
          <button class="btn btn-sm" data-opt-file="import" ${running || p.error ? "disabled" : ""} data-focusable="true">导入配置</button>` : ""}
        <button class="btn btn-sm btn-primary" data-opt-preset-apply="${p.id}" data-focusable="true" ${disabled}>${undo ? "预览撤销" : winDef ? "预览恢复默认" : "预览与应用"}</button>
        </div>
      </section>`;
    };

    const personalItems = page.presets.filter(p => p.group === "personal" || p.id === "current");
    const recItems = page.presets.filter(p => p.group === "recommended");
    const recoveryItems = page.presets.filter(p => p.group === "recovery" || p.id === "windows-default" || p.id === "system-default");
    const others = page.presets.filter(p => !personalItems.includes(p) && !recItems.includes(p) && !recoveryItems.includes(p));

    return `<div class="oz-preset-wrap">
      ${personalItems.length ? `<div class="oz-preset-section-head">我的电脑配置（重装系统备份 / 导入导出）</div>
        ${personalItems.map(p => renderCard(p, "is-hero")).join("")}` : ""}
      ${recItems.length ? `<div class="oz-preset-section-head">场景推荐方案（4 套定制）</div>
        <div class="oz-preset-grid">${recItems.map(p => renderCard(p)).join("")}</div>` : ""}
      ${recoveryItems.length ? `<div class="oz-preset-section-head">恢复与撤销</div>
        <div class="oz-preset-grid">${recoveryItems.map(p => renderCard(p)).join("")}</div>` : ""}
      ${others.length ? `<div class="oz-preset-grid">${others.map(p => renderCard(p)).join("")}</div>` : ""}
    </div>`;
  }

  function render(api,opts) {
    const scope = api.optimizeScope, {esc} = api;
    if (!active || active.scope !== scope) {
      leave();
      if (!views.has(scope)) views.set(scope,{cat:"",filter:"all",query:""});
      active = {api,scope,view:views.get(scope),epoch:0};
    }
    const page = active;
    page.api = api;
    if (!page.loaded && !running) reload(page);
    const retry = `<button class="btn btn-sm" data-opt-refresh="1" data-focusable="true" ${running ? "disabled" : ""}>刷新状态</button>`;
    const wrap = body => opts?.embedded ? `<div class="oz-embed">${body}</div>` : `<div class="page-scroll oz-split">${body}</div>`;
    if (!page.states) return wrap(`<div class="hh-card oz-group-card" role="status">
      ${page.error ? `${esc(page.error)} ${retry}` : "正在读取 Windows 设置…"}
    </div>`);
    const scoped = isTopicScope(scope);
    const meta = scoped ? SCOPE_META[scope] : null;
    const view = page.view, categories = catalog.groups.filter(g => inScope(scope,g.id));
    if (!scoped && view.cat !== "presets" && !categories.some(c => c.id === view.cat)) view.cat = categories[0]?.id;
    const library = !scoped && view.cat === "presets";
    const heading = scoped ? meta.title : library ? "一键配置" : categories.find(c => c.id === view.cat)?.title;
    const syncBadge = scoped ? `<span class="hh-card-badge oz-sync-badge">与 Windows 高级工具实时同步</span>` : "";
    const toolbar = `<div class="oz-toolbar">
      <input class="oz-search" data-focusable="true" type="text" data-opt-search="1" aria-label="搜索设置"
        placeholder="${scoped ? esc(meta.placeholder) : scope === "power" ? "搜索电源设置…" : "搜索全部分类…"}" value="${esc(view.query)}" />
      <div class="oz-filters">${filters.map(([key,title]) => `<button class="oz-filter ${view.filter === key ? "active" : ""}"
        data-opt-filter="${key}" data-focusable="true" aria-pressed="${view.filter === key}">${title}</button>`).join("")}</div>
    </div>`;
    const status = running?.kind === "preview" ? "正在核对差异…" :
      running && running.kind !== "read" ? page.progress || "正在处理…" : page.notice || page.result;
    const help = library ? "仅预览和应用此版本支持的配置。旧配置不会自动套用。"
      : "原生调整需先确认。Windows 设置入口只打开页面，不会代你更改。";
    return wrap(`${scope === "power" || scoped ? "" : rail(page,categories)}
      <div class="oz-panel">
        <div class="oz-panel-head"><span class="oz-panel-title">${esc(heading)}</span>${syncBadge}${retry}</div>
        <p class="oz-hint">${esc(help)}</p>
        ${page.error || page.legacy ? `<div class="oz-hint" role="alert">${esc(page.error || page.legacy)}</div>` : ""}
        ${status ? `<div class="oz-hint" role="status" data-opt-progress>${esc(status)}</div>` : ""}
        ${library ? presets(page) : `${toolbar}<div class="oz-results-host">${sections(page)}</div>`}
      </div>`) + dialog(page);
  }

  function bindRows(page,root) {
    for (const button of root.querySelectorAll("[data-opt-pair]")) {
      button.addEventListener("click", () => {
        if (running || page.review || !interactive(page) || button.disabled) return;
        const id = button.dataset.optPair, pair = pairedSetting(page,id);
        if (!pair || !pair.state.options.some((_,i) => pairedChoice(pair,i))) return;
        page.pairId = page.pairId === id ? null : id;
        page.api.render();
      });
    }
    const edit = (id,index) => requestReview(page, {kind:"item",id,index,restore:index === -1});
    for (const button of root.querySelectorAll("[data-opt-machine-export]"))
      button.addEventListener("click", () => execute(page,{kind:"machine-export",id:button.dataset.optMachineExport}));
    for (const button of root.querySelectorAll("[data-opt-open]"))
      button.addEventListener("click", () => execute(page,{kind:"link",id:button.dataset.optOpen}));
    for (const button of root.querySelectorAll("[data-opt-revert]"))
      button.addEventListener("click", () => edit(button.dataset.optRevert,-1));
    for (const button of root.querySelectorAll("[data-opt-tap]")) {
      const id = button.dataset.optTap;
      button.addEventListener("click", () => edit(id,page.states[id].current === 0 ? 1 : 0));
    }
    for (const control of root.querySelectorAll("[data-opt-select]")) {
      const id = control.dataset.optSelect;
      control.addEventListener("change", () => {
        const next = Number(control.value);
        if (page.pairId === id) {
          const pair = pairedSetting(page,id);
          control.value = "-1";
          if (pairedChoice(pair,next))
            requestReview(page,{kind:"item",id,index:next,restore:false,pair:true,peerId:pair.peerId});
        } else {
          control.value = String(page.states[id].current);
          if (next >= 0 && next !== page.states[id].current) edit(id,next);
        }
      });
    }
  }

  function bind(api) {
    const page = active;
    if (!page || page.scope !== api.optimizeScope) return;
    document.querySelector("[data-opt-refresh]")?.addEventListener("click", () => {
      if (running) return;
      page.result = "";
      reload(page, true);
      api.render();
    });
    if (!page.states) return;
    const results = document.querySelector(".oz-results-host");
    if (results) {
      bindRows(page,results);
      document.querySelector("[data-opt-search]")?.addEventListener("input", event => {
        if (active !== page) return;
        page.view.query = event.currentTarget.value;
        results.innerHTML = sections(page);
        bindRows(page,results);
      });
    }
    for (const button of document.querySelectorAll("[data-opt-filter],[data-opt-cat]")) {
      button.addEventListener("click", () => {
        if (running || page !== active || page.review) return;
        page.pairId = null;
        if (button.dataset.optFilter) page.view.filter = button.dataset.optFilter;
        else Object.assign(page.view,{cat:button.dataset.optCat,filter:"all",query:""});
        page.notice = page.result = "";
        api.render();
      });
    }
    for (const button of document.querySelectorAll("[data-opt-preset-apply]"))
      button.addEventListener("click", () => requestReview(page,{kind:"preset",id:button.dataset.optPresetApply}));
    for (const button of document.querySelectorAll("[data-opt-file]")) {
      button.addEventListener("click", () => {
        if (running || !interactive(page) || page.review) return;
        const kind = button.dataset.optFile;
        if (kind === "export") return execute(page,{kind});
        page.review = kind === "capture"
          ? {kind,name:"保存当前偏好？",detail:"会替换「我的配置」，不改动 Windows 设置或还原记录。",confirm:"确认保存"}
          : {kind,name:"导入配置？",detail:"选择文件并通过校验后，将替换「我的配置」。不会自动应用到系统。",confirm:"选择文件"};
        api.render();
      });
    }
    const choice = page.review;
    if (!choice) return;
    for (const button of document.querySelectorAll("[data-opt-cancel]"))
      button.addEventListener("click", () => {
        if (page !== active || page.review !== choice) return;
        cancel(page);
        api.render();
      });
    document.querySelector("[data-opt-confirm]")?.addEventListener("click", event => {
      if (event.currentTarget.isConnected && page.review === choice) execute(page,choice);
    });
  }
  function refreshStates(api) {
    if (active && active.scope === api.optimizeScope) { reload(active, true); api.render(); }
  }
  function invalidate(opts = {}) {
    sharedDirty = true;
    sharedStates = null;
    sharedPresetsLoaded = false;
    if (active) {
      active.loaded = false;
      active.states = null;
      if (!running && opts.reloadNow !== false) {
        reload(active, true);
        active.api.render();
      }
    }
  }
  window.HZOptimize = {render,bind,refreshStates,invalidate,leave};
})();
