/* MaxTool original: local-only input health and feedback. No device, network, or installer writes. */
(function (root) {
  "use strict";

  const labels = {
    zh: {
      issues: { frames: "游戏丢帧", fan: "风扇不响应", display: "外屏无信号" },
      unknown: "未知", yes: "是", no: "否", report: "MaxTool 群友反馈卡",
      issue: "现象", version: "MaxTool 版本", elevated: "以管理员运行",
      service: "硬件服务运行", fan: "EC 控制通道就绪", rtss: "RTSS 运行",
      hd: "显示刷新率（Hz）", controller: "检测到的手柄数量",
      noSamples: "未读取到手柄输入。让这个窗口保持前台，按一下手柄；没有信号不等于硬件损坏。",
      unavailable: "当前界面引擎不提供手柄采样，无法判断。",
      notStandard: "布局不是标准手柄，无法判断摇杆与扳机。",
      noOwnVirtual: "未记录 MaxTool 自有虚拟输出；其他软件创建的虚拟设备不在此栏。",
      ownVirtual: "MaxTool 自有虚拟输出：已连接。不能从浏览器列表反向判断对应的是哪一条。",
      unknownSources: "来源待确认：标准输入接口不能可靠区分实体手柄与虚拟手柄。此栏不把未核实设备算作实体。",
      duplicate: "两路连续输入一致，疑似重复；也可能是两个手柄恰好同步，不自动处理。",
      noDuplicate: "本次观察还未发现两路连续输入一致；不代表已排除重复。",
      axis: "摇杆 X/Y", triggers: "扳机 当前·最高", drift: "回中观察偏移峰值",
      startCenter: "观察 1 秒回中", centerNote: "先松开两侧摇杆，再按此按钮。只读观察，不改死区。",
      centerRunning: "观察中，请勿拨动摇杆…", centerDone: "已完成回中观察；峰值超过 0.12 仅提示复核。",
      ready: "检测到偏移，请复核", recheck: "未超过提示阈值",
      close: "关闭", copy: "复制这张卡", copied: "已复制预览中的反馈卡。没有上传。",
      copyError: "复制失败。可选中预览内容手动复制。",
      feedback: "预览群友反馈卡", health: "只读输入测试",
      previewNote: "群里能看到的就是下方这些文字。不包含路径、账号、设备编号、日志、设置、游戏名称或自定义文本；不会发送。"
    },
    en: {
      issues: { frames: "Dropped frames", fan: "Fan not responding", display: "External display has no signal" },
      unknown: "Unknown", yes: "Yes", no: "No", report: "MaxTool support card",
      issue: "Symptom", version: "MaxTool version", elevated: "Running as administrator",
      service: "Hardware service running", fan: "EC control ready", rtss: "RTSS running",
      hd: "Display refresh (Hz)", controller: "Detected controllers",
      noSamples: "No input sampled. Keep this window active and press a controller button; no sample is not proof of a fault.",
      unavailable: "This web view does not provide controller sampling.",
      notStandard: "Non-standard layout; stick and trigger results are unknown.",
      noOwnVirtual: "No MaxTool virtual output recorded; external virtual devices are not listed here.",
      ownVirtual: "MaxTool virtual output: connected. Browser samples cannot be matched reliably to this output.",
      unknownSources: "Unverified source: the standard input interface cannot reliably distinguish physical from virtual controllers.",
      duplicate: "Two input streams have been moving together, suggesting duplicates. No automatic action was taken.",
      noDuplicate: "No matching moving input streams observed yet. This does not rule out duplicate input.",
      axis: "Stick X/Y", triggers: "Triggers now · maximum", drift: "Center test peak",
      startCenter: "Observe center for 1 second", centerNote: "Release both sticks, then choose this button. The test does not change deadzones.",
      centerRunning: "Observing. Keep the sticks centered.", centerDone: "Center test complete. Values above 0.12 warrant a second check.",
      ready: "Check observed offset", recheck: "Below warning threshold",
      close: "Close", copy: "Copy this exact card", copied: "Copied the previewed card. Nothing was uploaded.",
      copyError: "Could not copy. Select the text to copy it manually.",
      feedback: "Preview a support card", health: "Read-only input test",
      previewNote: "Only the following text will be copied. No paths, account names, device IDs, logs, settings, game names, or free-form values. Nothing is sent."
    }
  };

  const status = v => typeof v === "boolean" ? v : null;
  const bounded = (v, min, max) => Number.isInteger(v) && v >= min && v <= max ? v : null;

  function buildFeedback(snapshot, issueId, count, english) {
    const t = english ? labels.en : labels.zh;
    const issue = Object.hasOwn(t.issues, issueId) ? t.issues[issueId] : null;
    if (!issue) return null;
    const sys = snapshot?.systemControl;
    const hw = sys?.hardwareService;
    const version = snapshot?.appVersion;
    let appVersion = null;
    if (typeof version === "string" && version.length <= 45 && !/\s/u.test(version)) {
      const match = /^(\d{1,3}(?:\.\d{1,4}){1,3})(?:-local\.(20\d{2})(\d{2})(\d{2})\.r([1-9]\d{0,3}))?$/.exec(version);
      if (match) {
        if (!match[2]) appVersion = version;
        else {
          const y=Number(match[2]), m=Number(match[3]), d=Number(match[4]), day=new Date(Date.UTC(y,m-1,d));
          if (day.getUTCFullYear()===y && day.getUTCMonth()===m-1 && day.getUTCDate()===d) appVersion=version;
        }
      }
    }
    const show = v => v == null ? t.unknown : v === true ? t.yes : v === false ? t.no : String(v);
    return [t.report, t.issue + "：" + issue,
      t.version + "：" + show(appVersion),
      t.elevated + "：" + show(status(snapshot?.isElevated)),
      t.service + "：" + show(status(hw?.serviceRunning)),
      t.fan + "：" + show(status(hw?.ecReady)),
      t.rtss + "：" + show(status(sys?.rtssRunning)),
      t.hd + "：" + show(bounded(sys?.refreshRateHz, 1, 1000)),
      t.controller + "：" + show(bounded(count, 0, 16))
    ].join("\n");
  }

  const unit = (v, lo) => Number.isFinite(v) && v >= lo && v <= 1 ? v : null;
  const padTrigger = v => unit(v?.value, 0);

  function samplePads(pads) {
    const points = new Map();
    for (const pad of Array.from(pads || []).slice(0, 16)) {
      if (!pad ||
          pad.connected !== true ||
          !Number.isInteger(pad.index) || pad.index < 0 || pad.index > 31) continue;
      if (pad.mapping !== "standard" || pad.axes?.length < 4 || pad.buttons?.length < 8) {
        points.set(pad.index, { standard: false });
        continue;
      }
      const axes = Array.from({ length: 4 }, (_, i) => unit(pad.axes?.[i], -1));
      const triggers = [padTrigger(pad.buttons?.[6]), padTrigger(pad.buttons?.[7])];
      const buttons = Array.from({ length: 16 }, (_, i) => pad.buttons?.[i]?.pressed === true);
      if (axes.includes(null) || triggers.includes(null)) {
        points.set(pad.index, { standard: false });
        continue;
      }
      points.set(pad.index, { standard: true, axes, triggers, buttons });
    }
    return points;
  }

  const healthButtons = ["A","B","X","Y","LB","RB","LT","RT","Back","Start","LS","RS","↑","↓","←","→"];
  function createPadCheck() {
    const records = new Map();
    const pairs = new Map();
    let centerEnd = null;
    function reset() { records.clear(); pairs.clear(); centerEnd = null; }
    function disconnect(index) {
      records.delete(index);
      for (const key of pairs.keys()) if (key.split(":").map(Number).includes(index)) pairs.delete(key);
    }
    function observe(pads, now) {
      const points = samplePads(pads);
      for (const index of records.keys()) if (!points.has(index)) disconnect(index);
      for (const [index, point] of points) {
        if (!point.standard) { disconnect(index); records.set(index, point); continue; }
        const old = records.get(index);
        const peak = centerEnd !== null && now <= centerEnd
          ? Math.max(old?.centerPeak || 0, Math.hypot(point.axes[0], point.axes[1]), Math.hypot(point.axes[2], point.axes[3]))
          : old?.centerPeak ?? null;
        records.set(index, {
          ...point, centerPeak: peak,
          lastSignal: point.buttons.some((b,i)=>b&&!old?.buttons?.[i])
            ? point.buttons.map((b,i)=>b&&!old?.buttons?.[i]?healthButtons[i]:null).filter(Boolean).join("+")
            : point.axes.some((v,i)=>Math.abs(v)>.22 && Math.abs(v-(old?.axes?.[i]||0))>.10)
              ? (Math.abs(point.axes[0])+Math.abs(point.axes[1])>=Math.abs(point.axes[2])+Math.abs(point.axes[3])?"LS":"RS")
              : old?.lastSignal || "",
          maxima: point.triggers.map((v, i) => Math.max(v, old?.maxima?.[i] || 0))
        });
      }
      const active = Array.from(points).filter(([, p]) => p.standard).sort(([a], [b]) => a - b);
      for (let i = 0; i < active.length; ++i) {
        for (let j = i + 1; j < active.length; ++j) {
          const [a, p] = active[i], [b, q] = active[j];
          const key = a + ":" + b;
          const matches = p.axes.every((v, k) => Math.abs(v - q.axes[k]) <= 0.04) &&
            p.triggers.every((v, k) => Math.abs(v - q.triggers[k]) <= 0.04) &&
            p.buttons.every((v, k) => v === q.buttons[k]);
          const vector = [...p.axes, ...p.triggers, ...p.buttons.map(Number)];
          const activeInput = vector.some(v => Math.abs(v) > 0.18);
          let previous = pairs.get(key);
          if (previous && now - previous.lastChange > 1800) {
            pairs.delete(key);
            previous = null;
          }
          if (!matches) { pairs.delete(key); continue; }
          if (!activeInput) continue;
          const different = !previous || vector.some((v, k) => Math.abs(v - previous.vector[k]) > 0.08);
          if (different) pairs.set(key, { vector, changes: (previous?.changes || 0) + 1, lastChange: now });
        }
      }
      return { records: new Map(records), duplicate: Array.from(pairs.values()).some(v => v.changes >= 3),
        center: centerEnd === null ? "idle" : now <= centerEnd ? "running" : "done" };
    }
    return { reset, disconnect, observe, begin(now) {
      if (!Number.isFinite(now)) return;
      for (const rec of records.values()) delete rec.centerPeak;
      centerEnd = now + 1000;
    } };
  }

  function createReleaseGate(clock, valid, ttl = 5000) {
    let enabled = false, serial = 0, lease = null;
    return {
      setEnabled(on) { enabled = on === true; if (!enabled) lease = null; },
      begin(owner) {
        const now = clock();
        if (!enabled || !Number.isFinite(now) || owner == null) return null;
        if (lease && now < lease.expires) return null;
        lease = { serial: ++serial, owner, expires: now + ttl, choice: null };
        return serial;
      },
      choose(id, owner, value) {
        const now = clock();
        if (!lease || lease.serial !== id || lease.owner !== owner || !Number.isFinite(now) || now >= lease.expires) return false;
        lease.choice = valid(value) ? value : null;
        return true;
      },
      release(id, owner) {
        if (!lease || lease.serial !== id || lease.owner !== owner) return null;
        const pending = lease;
        const now = clock();
        lease = null; // consume before an action; duplicate releases cannot replay it
        return enabled && Number.isFinite(now) && now < pending.expires ? pending.choice : null;
      },
      cancel() { lease = null; }
    };
  }


  function createTouchZones() {
    const touches = new Map();
    const state = new Map();
    const now = side => state.get(side) || { x: 0, y: 0 };
    function put(id, x, y) {
      const side = touches.get(id);
      if (!side || !Number.isFinite(x) || !Number.isFinite(y)) return false;
      state.set(side, { x: Math.max(-1, Math.min(1, x)), y: Math.max(-1, Math.min(1, y)) });
      return true;
    }
    function release(id) {
      const side = touches.get(id);
      if (!side) return false;
      touches.delete(id);
      state.delete(side);
      return true;
    }
    return {
      start(side, id, x, y) {
        if (!["left", "right"].includes(side) || !Number.isInteger(id) ||
            touches.has(id) || Array.from(touches.values()).includes(side)) return false;
        touches.set(id, side);
        if (put(id, x, y)) return true;
        release(id);
        return false;
      },
      move: put, release, now,
      reset() { touches.clear(); state.clear(); }
    };
  }

  function wheelDirection(x, y, deadzone = 22) {
    if (!Number.isFinite(x) || !Number.isFinite(y) || Math.hypot(x, y) <= deadzone) return null;
    if (Math.abs(x) > Math.abs(y)) return x > 0 ? 1 : 3;
    return y > 0 ? 2 : 0;
  }

  function mount({ snapshot, count, copyText, english, runAction = () => {}, touchRoute = () => false, healthRoute = () => true, wheelRoute = () => true, inputTest = null, nativeTouch = null, gameBridge = null, gameList = () => [] }) {
    let current = null;
    const doc = root.document;

    function node(name, text, css) {
      const element = doc.createElement(name);
      if (text) element.textContent = text;
      if (css) element.className = css;
      return element;
    }

    function button(text) {
      const b = node("button", text, "btn btn-sm");
      b.type = "button";
      return b;
    }

    function open(trigger, title) {
      if (current || doc.querySelector("dialog[open]")) return null;
      const dialog = node("dialog", null, "mt-safe-tools-dialog");
      const heading = node("h2", title);
      heading.id = "mt-safe-tools-title";
      dialog.setAttribute("aria-labelledby", heading.id);
      dialog.append(heading);
      doc.body.append(dialog);
      const item = { dialog, trigger, cleanups: [] };
      current = item;
      const clear = () => {
        if (current !== item) return;
        current = null;
        for (const f of item.cleanups) f();
        dialog.remove();
        if (trigger?.isConnected) trigger.focus({ preventScroll: true });
      };
      item.close = () => { if (dialog.open) dialog.close(); clear(); };
      dialog.addEventListener("close", clear, { once: true });
      dialog.addEventListener("keydown", e => e.stopPropagation());
      try { dialog.showModal(); } catch { clear(); return null; }
      return item;
    }

    function openFeedback(trigger) {
      const en = english();
      const t = en ? labels.en : labels.zh;
      const item = open(trigger, t.feedback);
      if (!item) return;
      const { dialog } = item;
      const note = node("p", t.previewNote + (en ? " Confirm with mouse, touch, or a keyboard." : "请用鼠标、触摸或键盘确认复制。"));
      const selector = node("select");
      selector.setAttribute("aria-label", t.issue);
      for (const [key, value] of Object.entries(t.issues)) {
        const option = node("option", value);
        option.value = key;
        selector.append(option);
      }
      const preview = node("pre", "", "mt-safe-preview");
      preview.tabIndex = 0;
      const announce = node("p");
      announce.setAttribute("role", "status");
      const cancel = button(t.close), copy = button(t.copy);
      copy.classList.add("btn-primary");
      const controls = node("div", null, "mt-safe-actions");
      controls.append(cancel, copy);
      dialog.append(note, selector, preview, announce, controls);
      const source = snapshot();
      const seen = count();
      let copyBusy = false;
      const update = () => {
        preview.textContent = buildFeedback(source, selector.value, seen, en) || "";
        copy.disabled = copyBusy || !preview.textContent;
        announce.textContent = "";
      };
      selector.addEventListener("change", update);
      update();
      cancel.addEventListener("click", item.close);
      copy.addEventListener("click", async e => {
        if (!e.isTrusted || copyBusy || current !== item || !dialog.open || !doc.hasFocus() || doc.hidden || !preview.textContent) return;
        const displayed = preview.textContent;
        copyBusy = true;
        selector.disabled = true;
        copy.disabled = true;
        try {
          await copyText(displayed);
          if (current === item) announce.textContent = t.copied;
        } catch {
          if (current === item) announce.textContent = t.copyError;
        } finally {
          copyBusy = false;
          if (current === item) {
            selector.disabled = false;
            copy.disabled = !preview.textContent;
          }
        }
      });
      cancel.focus({ preventScroll:true });
    }

    function openHealth(trigger) {
      const originRoute = healthRoute();
      if (!originRoute) return;
      const en = english();
      const t = en ? labels.en : labels.zh;
      const item = open(trigger, t.health);
      if (!item) return;
      const { dialog } = item, check = createPadCheck();
      const start = button(t.startCenter), close = button(t.close);
      const signals = node("pre", null, "mt-safe-preview");
      signals.tabIndex = 0;
      const statuses = node("p");
      statuses.setAttribute("role", "status");
      const virtual = node("p", snapshot()?.gyroStatus?.viGEmConnected === true ? t.ownVirtual : t.noOwnVirtual);
      const controls = node("div", null, "mt-safe-actions");
      controls.append(start, close);
      item.kind="health";
      item.healthRoute=originRoute;
      dialog.append(node("p", en ? "Esc closes this test. It does not save a mapping." : "按 Esc 退出。试按不保存映射。"), node("p", t.centerNote), virtual, node("p", t.unknownSources), signals, statuses, controls);
      start.disabled = true;
      let loop = 0, active = !inputTest, timeout=0, operation=null;
      const deadline=root.performance.now()+15000;
      let last = 0;
      const read = typeof root.navigator.getGamepads === "function"
        ? () => root.navigator.getGamepads() : null;
      function neutral() {
        check.reset();
        signals.textContent = read ? t.noSamples : t.unavailable;
        start.disabled = true;
        statuses.textContent = "";
      }
      function poll(now) {
        if (current !== item || !dialog.open || originRoute !== healthRoute() || (inputTest && root.performance.now()>=deadline)) { item.close(); return; }
        if (!active) return;
        loop = root.requestAnimationFrame(poll);
        if (now - last < 45) return;
        last = now;
        if (!read || doc.hidden || !doc.hasFocus()) { neutral(); return; }
        let state;
        try { state = check.observe(read(), now); } catch { neutral(); return; }
        virtual.textContent = snapshot()?.gyroStatus?.viGEmConnected === true ? t.ownVirtual : t.noOwnVirtual;
        const rows = [];
        const f = v => v.toFixed(2);
        const sorted = Array.from(state.records, ([index,rec])=>({index,...rec}));
        for (let i = 0; i < sorted.length; ++i) {
          const rec = sorted[i];
          const label = (en ? "Input channel " : "输入通道 ") + (rec.index + 1);
          if (!rec.standard) { rows.push(label + " · " + t.notStandard); continue; }
          rows.push(label, (en ? "Buttons: " : "按键：") + (rec.buttons.map((v,i)=>v?healthButtons[i]:null).filter(Boolean).join("+") || "—"),
            (en ? "Last input: " : "最近动作：") + (rec.lastSignal || "—"), t.axis + ": " + rec.axes.map(f).join("  "),
            t.triggers + ": " + rec.triggers.map((v, k) => f(v) + " · " + f(rec.maxima[k])).join("  "));
          if (state.center === "done" && rec.centerPeak != null) {
            rows.push(t.drift + ": " + f(rec.centerPeak) + " · " + (rec.centerPeak > 0.12 ? t.ready : t.recheck));
          }
          rows.push("");
        }
        const value = rows.length ? rows.join("\n") + (state.duplicate ? t.duplicate : t.noDuplicate) : t.noSamples;
        if (signals.textContent !== value) signals.textContent = value;
        start.disabled = state.center === "running" || !sorted.some(r => r.standard);
        const announcement = state.center === "running" ? t.centerRunning : state.center === "done" ? t.centerDone : "";
        if (statuses.textContent !== announcement) statuses.textContent = announcement;
      }
      const disconnectEvent = e => {
        check.disconnect(e.gamepad?.index);
        // Remove old values immediately; remaining inputs appear on the next frame.
        signals.textContent = t.noSamples;
        statuses.textContent = "";
        start.disabled = true;
      };
      root.addEventListener("gamepaddisconnected", disconnectEvent);
      const leave=()=>{ if(inputTest) item.close(); else neutral(); };
      const visibility=()=>{if(doc.hidden)leave();};
      root.addEventListener("blur", leave);
      root.addEventListener("pagehide", leave);
      doc.addEventListener("visibilitychange", visibility);
      item.cleanups.push(() => {
        root.removeEventListener("gamepaddisconnected", disconnectEvent);
        active=false;
        root.clearTimeout(timeout);
        if (operation) void inputTest(false,{operation}).catch(()=>{});
        root.removeEventListener("blur", leave);
        root.removeEventListener("pagehide", leave);
        doc.removeEventListener("visibilitychange", visibility);
        root.cancelAnimationFrame(loop);
        check.reset();
        signals.textContent = statuses.textContent = "";
      });
      neutral();
      start.addEventListener("click", () => check.begin(root.performance.now()));
      close.addEventListener("click", item.close);
      if(inputTest) {
        signals.textContent=en?"Waiting for shortcut isolation…":"正在确认快捷键已暂停…";
        const failed=()=>{if(current===item)signals.textContent=en?"Test not started: could not confirm shortcut isolation.":"未确认暂停快捷键，未开始试按。";};
        if (!read || !root.crypto?.randomUUID || doc.hidden || !doc.hasFocus()) failed();
        else {
          operation=root.crypto.randomUUID();
          timeout=root.setTimeout(item.close,15000);
          void inputTest(true,{operation,expiresAt:Date.now()+2000}).then(reply=>{
            if(current!==item) return;
            if(originRoute!==healthRoute() || doc.hidden || !doc.hasFocus()) { item.close(); return; }
            if(reply?.ok!==true || root.performance.now()>=deadline){failed();return;}
            active=true; neutral(); loop=root.requestAnimationFrame(poll);
          }).catch(failed);
        }
      } else if(read) loop=root.requestAnimationFrame(poll);
      close.focus({ preventScroll:true });
    }


    const actions = [
      ["", "不分配", "Unassigned"],
      ["home", "快捷总控", "Quick control"],
      ["games", "游戏库", "Game library"],
      ["input", "手柄和震动", "Gamepad and rumble"],
      ["settings", "系统偏好", "System preferences"],
      ["qam", "切换快捷侧栏", "Toggle quick panel"],
      ["feedback", "预览反馈卡", "Preview support card"]
    ];
    const isAction = id => actions.some(([action]) => action && action === id);
    const wheel = createReleaseGate(() => root.performance.now(), isAction);
    const slots = ["qam", "games", "input", "settings"];
    let wheelEnabled = false;
    let touchPreview = null;
    let nativeOperation = null;

    function openWheel(trigger) {
      const en = english();
      const tx = (zh, eng) => en ? eng : zh;
      if (!wheelRoute()) return;
      const item = open(trigger, tx("快捷轮盘编辑", "Edit shortcut wheel"));
      if (!item) return;
      const { dialog } = item;
      item.kind="wheel";
      const switchLabel = node("label", null, "mt-safe-wheel-enable");
      const option = node("input");
      option.type = "checkbox";
      option.checked = wheelEnabled;
      switchLabel.append(option, node("span", tx("本次打开 MaxTool 时启用轮盘", "Enable during this MaxTool session")));
      const note = node("p", tx("应用内：长按中心，向方向拖动后松手；回中心取消。也可按住空格并按方向键，或按住手柄右摇杆键、拨左摇杆再松手。MaxTool 在前台时可指定一个标准输入通道；多个手柄不会混着用。游戏内背键暂未绑定，不会拦截原按键。", "In MaxTool, hold the center, point and release; return to center to cancel. Or hold Space plus an arrow, or hold the right stick button and point using the left stick. Pick one standard input channel while MaxTool has focus. Inputs never mix across controllers. In-game rear buttons are not connected; original input is not intercepted."));
      const inputLabel = node("label", null, "mt-safe-wheel-enable");
      const inputPick = node("select");
      let preferred = "auto", rosterSignature = null;
      inputLabel.append(node("span", tx("手柄输入通道", "Controller input channel")), inputPick);
      const dirs = [tx("上", "Up"), tx("右", "Right"), tx("下", "Down"), tx("左", "Left")];
      const keys = ["ArrowUp", "ArrowRight", "ArrowDown", "ArrowLeft"];
      const layout = node("div", null, "mt-safe-wheel");
      const selected = node("p");
      selected.setAttribute("role", "status");
      const center = button(tx("按住中心", "Hold center"));
      center.classList.add("mt-safe-wheel-center");
      center.disabled = !wheelEnabled;
      const cycle = { owner: null, lease: null, x: 0, y: 0, start: 0, picked: null, pointer: null };
      const sectors = dirs.map((dir, index) => {
        const field = node("label", null, "mt-safe-wheel-sector mt-safe-wheel-sector-" + index);
        const pick = node("select");
        pick.setAttribute("aria-label", dir);
        for (const [id, zh, eng] of actions) {
          const choice = node("option", tx(zh, eng));
          choice.value = id;
          pick.append(choice);
        }
        pick.value = slots[index];
        pick.addEventListener("change", () => {
          abort();
          slots[index] = pick.value;
        });
        field.append(node("span", dir), pick);
        return field;
      });
      const paint = () => sectors.forEach((field, i) => field.classList.toggle("picked", i === cycle.picked));
      function pick(next) {
        cycle.picked = next;
        paint();
        if (cycle.lease === null) return;
        const chosen = next == null ? "" : slots[next];
        wheel.choose(cycle.lease, cycle.owner, chosen);
        const action = actions.find(a => a[0] === chosen);
        selected.textContent = chosen && action ? tx(action[1], action[2]) : tx("未选择，松开取消", "Nothing selected; release to cancel");
      }
      let timeout = 0;
      function abort(disconnect = false) {
        const pointer = cycle.pointer;
        cycle.owner = null;
        cycle.lease = null;
        cycle.pointer = null;
        wheel.cancel();
        root.clearTimeout(timeout);
        if (pointer != null && center.hasPointerCapture?.(pointer)) center.releasePointerCapture(pointer);
        pick(null);
        selected.textContent = disconnect ? tx("输入断开，已取消", "Input disconnected; cancelled") : "";
      }
      function hold(owner, pointer, x, y) {
        if (!wheelEnabled || doc.hidden || !doc.hasFocus() || cycle.owner !== null) return false;
        const lease = wheel.begin(owner);
        if (lease === null) return false;
        Object.assign(cycle, { owner, pointer, lease, x, y, start: root.performance.now() });
        pick(null);
        timeout = root.setTimeout(() => abort(), 5000);
        return true;
      }
      function finish(owner) {
        if (cycle.owner !== owner) return;
        const held = root.performance.now() - cycle.start >= 280;
        const action = wheel.release(cycle.lease, owner);
        abort();
        if (held && action && current===item && wheelRoute() && !doc.hidden && doc.hasFocus()) {
          item.close();
          if (action === "feedback") openFeedback(trigger);
          else runAction(action);
        }
      }
      function rightMod(e) { return !(e.altKey || e.ctrlKey || e.metaKey); }
      option.addEventListener("change", () => {
        wheelEnabled = option.checked === true;
        wheel.setEnabled(wheelEnabled);
        killController();
        center.disabled = !wheelEnabled;
        if (!wheelEnabled) abort();
      });
      center.addEventListener("pointerdown", e => {
        if (!e.isTrusted || e.button !== 0 || e.isPrimary === false ||
            !hold("pointer-" + e.pointerId, e.pointerId, e.clientX, e.clientY)) return;
        try { center.setPointerCapture(e.pointerId); }
        catch { abort(); }
      });
      center.addEventListener("pointermove", e => {
        if (!e.isTrusted || e.pointerId !== cycle.pointer) return;
        pick(wheelDirection(e.clientX - cycle.x, e.clientY - cycle.y));
      });
      center.addEventListener("pointerup", e => {
        if (!e.isTrusted || e.pointerId !== cycle.pointer) return;
        pick(wheelDirection(e.clientX - cycle.x, e.clientY - cycle.y));
        finish("pointer-" + e.pointerId);
      });
      for (const type of ["pointercancel", "lostpointercapture"]) center.addEventListener(type, e => {
        if (e.pointerId === cycle.pointer) abort();
      });
      center.addEventListener("keydown", e => {
        if (!e.isTrusted) return;
        if (e.code === "Space" && rightMod(e)) {
          e.preventDefault();
          if (!e.repeat) hold("keyboard", null, 0, 0);
        } else if (cycle.owner === "keyboard" && keys.includes(e.key)) {
          e.preventDefault();
          pick(keys.indexOf(e.key));
        } else if (cycle.owner === "keyboard" && e.key === "Backspace") {
          e.preventDefault();
          pick(null);
        }
      });
      center.addEventListener("keyup", e => {
        if (!e.isTrusted) return;
        if (e.code === "Space") { e.preventDefault(); finish("keyboard"); }
        else if (cycle.owner === "keyboard" && cycle.picked === keys.indexOf(e.key)) pick(null);
      });
      center.addEventListener("blur", () => abort());
      let controllerLoop = 0, controllerSource = null, controllerIsUp = false;
      function paintControllerChoices(points) {
        const indexes = [...points].filter(([,point]) => point.standard).map(([index]) => index).sort((a,b) => a-b);
        const signature = indexes.join(",") + "/" + preferred + "/" + wheelEnabled;
        if (signature === rosterSignature) return;
        rosterSignature = signature;
        inputPick.replaceChildren();
        function add(value, caption, disabled = false) {
          const o = node("option", caption); o.value = value; o.disabled = disabled; inputPick.append(o);
        }
        add("auto", tx("自动（只有一只时）", "Automatic (one device only)"));
        if (preferred === "reselect") add("reselect", tx("设备断开，请重新选择", "Disconnected; choose again"), true);
        indexes.forEach(index => add(String(index), (en ? "Input channel " : "输入通道 ") + (index + 1)));
        inputPick.value = preferred;
        inputPick.disabled = !wheelEnabled || indexes.length === 0;
      }
      inputPick.addEventListener("change", () => {
        const selected = inputPick.value;
        if (selected !== "auto" && !/^(?:0|[1-9]|[12][0-9]|3[01])$/.test(selected)) return;
        preferred = selected;
        killController();
        abort();
      });
      function killController(disconnected = false) {
        controllerSource = null;
        controllerIsUp = false;
        if (cycle.owner?.startsWith("pad-")) abort(disconnected);
      }
      function pollController() {
        if (current !== item || !dialog.open) return;
        controllerLoop = root.requestAnimationFrame(pollController);
        if (!wheelEnabled || doc.hidden || !doc.hasFocus()) { killController(); paintControllerChoices(new Map()); return; }
        let pads;
        try { pads = samplePads(root.navigator.getGamepads()); }
        catch {
          preferred = "reselect";
          killController(true);
          paintControllerChoices(new Map());
          return;
        }
        if (preferred !== "auto" && preferred !== "reselect" && !pads.get(Number(preferred))?.standard) {
          preferred = "reselect";
          killController(true);
        }
        paintControllerChoices(pads);
        if (preferred === "reselect" || preferred === "auto" && pads.size !== 1) { killController(true); return; }
        const [index, point] = preferred === "auto" ? pads.entries().next().value : [Number(preferred), pads.get(Number(preferred))];
        if (!point?.standard) { killController(); return; }
        const owner = "pad-" + index;
        const down = point.buttons[11]; // Standard right-stick press. Never a manufacturer back button.
        if (controllerSource !== owner) {
          killController();
          controllerSource = owner;
          controllerIsUp = !down;
          return;
        }
        const canBegin = down && controllerIsUp;
        controllerIsUp = !down;
        if (canBegin) hold(owner, null, 0, 0);
        if (cycle.owner !== owner) return;
        pick(wheelDirection(100 * point.axes[0], 100 * point.axes[1], 28));
        if (!down) finish(owner);
      }
      const cancelled = () => { killController(); abort(); };
      const disconnected = e => {
        if (preferred !== "auto" && preferred !== "reselect" && (e?.gamepad?.index == null || Number(preferred) === e.gamepad.index)) {
          preferred = "reselect";
          paintControllerChoices(new Map());
        }
        killController(true);
        abort(true);
      };
      root.addEventListener("blur", cancelled);
      root.addEventListener("gamepaddisconnected", disconnected);
      doc.addEventListener("visibilitychange", cancelled);
      item.cleanups.push(() => {
        abort();
        if (controllerLoop) root.cancelAnimationFrame(controllerLoop);
        root.removeEventListener("blur", cancelled);
        root.removeEventListener("gamepaddisconnected", disconnected);
        doc.removeEventListener("visibilitychange", cancelled);
      });
      const close = button(tx("关闭", "Close"));
      close.addEventListener("click", item.close);
      layout.append(...sectors, center);
      paintControllerChoices(new Map());
      dialog.append(switchLabel, note, inputLabel, layout, selected, close);
      if (gameBridge) {
        const launch = button(tx("配置游戏窗口轮盘", "Set up a game window wheel"));
        launch.addEventListener("click", () => { item.close(); openGameCompanion(trigger, "wheel"); });
        dialog.append(launch);
      }
      if (typeof root.navigator?.getGamepads === "function" && typeof root.requestAnimationFrame === "function" &&
          typeof root.cancelAnimationFrame === "function") controllerLoop = root.requestAnimationFrame(pollController);
      close.focus({ preventScroll:true });
    }

    let touchWidth = 19, touchOpacity = 55;

    function showTouchPreview(trigger) {
      if (touchPreview || doc.hidden || !doc.hasFocus() || !touchRoute()) return;
      const en = english(), tx = (zh, eng) => en ? eng : zh;
      const frame = node("section", null, "mt-safe-touch-frame");
      frame.setAttribute("aria-label", tx("双触摸板本地预览", "Local dual touchpad preview"));
      frame.style.setProperty("--safe-touch-width", String(touchWidth) + "vw");
      frame.style.setProperty("--safe-touch-opacity", String(touchOpacity / 100));
      const stop = button(tx("关闭触摸板（Esc）", "Close touchpads (Esc)"));
      stop.classList.add("mt-safe-touch-stop");
      const touch = createTouchZones();
      const pointers = new Map();
      const pads = ["left", "right"].map(side => {
        const area = node("div", null, "mt-safe-touch-pad mt-safe-touch-" + side);
        const marker = node("span", null, "mt-safe-touch-marker");
        const caption = node("span", side === "left" ? tx("左触摸板", "Left touchpad") : tx("右触摸板", "Right touchpad"));
        area.append(marker, caption);
        const place = () => {
          const { x, y } = touch.now(side);
          marker.style.left = String(50 + x * 46) + "%";
          marker.style.top = String(50 + y * 46) + "%";
        };
        const point = e => {
          const rect = area.getBoundingClientRect();
          return [2 * (e.clientX - rect.left) / rect.width - 1, 2 * (e.clientY - rect.top) / rect.height - 1];
        };
        area.addEventListener("pointerdown", e => {
          if (!e.isTrusted || !["mouse", "touch", "pen"].includes(e.pointerType) || e.button !== 0) return;
          if (!touch.start(side, e.pointerId, ...point(e))) return;
          try {
            area.setPointerCapture(e.pointerId);
            pointers.set(e.pointerId, area);
            place();
          } catch { touch.release(e.pointerId); }
        });
        area.addEventListener("pointermove", e => {
          if (pointers.get(e.pointerId) === area && e.isTrusted && touch.move(e.pointerId, ...point(e))) place();
        });
        for (const name of ["pointerup", "pointercancel", "lostpointercapture"]) {
          area.addEventListener(name, e => {
            if (pointers.get(e.pointerId) !== area) return;
            pointers.delete(e.pointerId);
            touch.release(e.pointerId);
            place();
            if (area.hasPointerCapture(e.pointerId)) area.releasePointerCapture(e.pointerId);
          });
        }
        return area;
      });
      const emergency = e => { if (e.isTrusted && e.key === "Escape") { e.preventDefault?.(); e.stopImmediatePropagation?.(); end(); } };
      const end = () => {
        if (touchPreview !== end) return;
        touchPreview = null;
        touch.reset();
        for (const [id, area] of pointers) if (area.hasPointerCapture(id)) area.releasePointerCapture(id);
        pointers.clear();
        root.removeEventListener("keydown", emergency, true);
        root.removeEventListener("blur", end);
        root.removeEventListener("pagehide", end);
        root.removeEventListener("gamepaddisconnected", end);
        doc.removeEventListener("visibilitychange", end);
        frame.remove();
        if (trigger?.isConnected) trigger.focus({ preventScroll: true });
      };
      touchPreview = end;
      stop.addEventListener("click", end);
      doc.body.append(frame);
      frame.append(...pads, stop);
      root.addEventListener("keydown", emergency, true);
      root.addEventListener("blur", end);
      root.addEventListener("pagehide", end);
      root.addEventListener("gamepaddisconnected", end);
      doc.addEventListener("visibilitychange", end);
    }

    async function stopNative() {
      const operation = nativeOperation;
      nativeOperation = null;
      if (operation && nativeTouch) await nativeTouch(false, { operation }).catch(() => {});
    }

    function openTouch(trigger) {
      const en = english(), tx = (zh, eng) => en ? eng : zh;
      if (touchPreview) { touchPreview(); return; }
      const item = open(trigger, tx("双触摸板", "Dual touchpads"));
      if (!item) return;
      const { dialog } = item;
      const note = node("p", tx("可在本页预览，也可用两个独立窗口测试。只在 MaxTool 前台工作，不会向游戏发送输入。实体触摸不关闭。按 Esc 急停，失焦时自动释放两侧。", "Preview on this page or use two separate windows. Only works with MaxTool in the foreground. No game input is sent and physical touch stays on. Press Esc to stop; losing focus releases both areas."));
      function setting(text, lo, hi, actual, update, unitText) {
        const label = node("label", null, "mt-safe-touch-setting");
        const title = node("span", text);
        const slider = node("input");
        slider.type = "range"; slider.min = String(lo); slider.max = String(hi); slider.value = String(actual);
        const number = node("output", String(actual) + unitText);
        slider.addEventListener("input", () => {
          const value = Number(slider.value);
          if (!Number.isInteger(value) || value < lo || value > hi) return;
          update(value);
          number.textContent = String(value) + unitText;
        });
        label.append(title, slider, number);
        return label;
      }
      const map = node("div", null, "mt-safe-touch-map");
      map.setAttribute("aria-hidden", "true");
      const leftArea = node("span"), rightArea = node("span");
      map.append(leftArea, rightArea);
      function updateMap() {
        for (const pane of [leftArea, rightArea]) {
          pane.style.width = String(touchWidth) + "%";
          pane.style.opacity = String(touchOpacity / 100);
        }
      }
      updateMap();
      const actions = node("div", null, "mt-safe-actions");
      const close = button(tx("关闭", "Close")), openPreview = button(tx("预览左右区域", "Preview touch areas"));
      close.addEventListener("click", item.close);
      openPreview.addEventListener("click", async () => { if (nativeOperation) await stopNative(); item.close(); showTouchPreview(trigger); });
      actions.append(close, openPreview);
      if (nativeTouch && typeof root.crypto?.randomUUID === "function") {
        const native = button(tx("打开独立触摸区域", "Open separate touch areas"));
        const result = node("p");
        result.setAttribute("role", "status");
        dialog.append(result);
        native.addEventListener("click", async e => {
          if (!e.isTrusted || current !== item || doc.hidden || !doc.hasFocus() || !touchRoute()) return;
          native.disabled = true;
          await stopNative();
          if (current !== item || doc.hidden || !doc.hasFocus() || !touchRoute()) { native.disabled = false; return; }
          const operation = root.crypto.randomUUID();
          nativeOperation = operation;
          try {
            const reply = await nativeTouch(true, { operation, expiresAt: Date.now() + 2000,
              width: touchWidth, opacity: touchOpacity, english: en });
            if (nativeOperation !== operation || current !== item || !touchRoute()) {
              void nativeTouch(false, { operation }).catch(() => {});
            } else if (reply?.ok) item.close();
            else {
              nativeOperation = null;
              result.textContent = tx("无法核验前台窗口或位置，没有打开触摸区域。请还原 MaxTool 窗口后再试。", "Could not verify window ownership or placement, so the touch areas did not open. Restore MaxTool and try again.");
            }
          } catch {
            if (nativeOperation === operation) await stopNative();
            if (current === item) result.textContent = tx("无法打开窗口。仍可用本页预览。", "Could not open the windows. The in-app preview is still available.");
          }
          if (current === item) native.disabled = false;
        });
        actions.append(native);
      }
      dialog.append(note, map, setting(tx("宽度（每侧占屏宽）", "Width per side (% of window)"), 12, 24, touchWidth, v => { touchWidth = v; updateMap(); }, "%"),
        setting(tx("不透明度", "Opacity"), 20, 85, touchOpacity, v => { touchOpacity = v; updateMap(); }, "%"), actions);
      if (gameBridge) {
        const launch = button(tx("在游戏窗口开启双触区域", "Set up touch areas over a game window"));
        launch.addEventListener("click", () => { item.close(); openGameCompanion(trigger, "pads"); });
        dialog.append(launch);
      }
      close.focus({ preventScroll:true });
    }

    function openGameCompanion(trigger, mode) {
      const en = english(), tx = (zh, eng) => en ? eng : zh;
      const item = open(trigger, mode === "wheel" ? tx("游戏窗口轮盘", "Game window wheel") : tx("游戏窗口双触区域", "Game window touch areas"));
      if (!item) return;
      const { dialog } = item;
      const hint = node("p", tx("选择已登记游戏和一个 Windows 快捷键。注册成功后在 30 秒内切回有标题栏的游戏窗口，再按快捷键。冲突时不接管。Esc、离开游戏窗口或到期会结束；独占全屏不用。不会更改手柄映射。", "Pick a registered game and a Windows hotkey. After arming, switch to its captioned window within 30 seconds and press the hotkey. Conflicts are refused. Esc, switching away, or expiration ends the session. No exclusive fullscreen or controller remapping."));
      const select = (label) => { const e = node("select"); e.setAttribute("aria-label", label); return e; };
      const add = (e, id, name) => { const opt = node("option", name); opt.value = id; e.append(opt); };
      const game = select(tx("已登记游戏", "Registered game"));
      add(game, "", tx("选择游戏", "Choose a game"));
      for (const g of gameList().slice(0, 1000)) if (typeof g?.id === "string" && typeof g?.title === "string")
        add(game, g.id, g.title);
      const key = select(tx("Windows 快捷键", "Windows hotkey"));
      add(key, "", tx("选择快捷键", "Choose a hotkey"));
      for (const code of [119, 120, 121]) add(key, String(code), "Ctrl + Alt + F" + (code - 111));
      const output = select(tx("触控输出", "Touch output"));
      add(output, "preview", tx("只预览（默认）","Preview only"));
      add(output, "pointer", tx("左侧滚轮 · 右侧移动鼠标","Left scroll · right pointer"));
      const slot = select(tx("XInput 手柄槽位", "XInput controller slot"));
      add(slot, "", tx("选择手柄槽位", "Choose a controller slot"));
      for (let i = 0; i < 4; i++) add(slot, String(i), (en ? "XInput slot " : "XInput 槽位 ") + (i + 1));
      const details = node("p", mode === "wheel" ? tx("长按快捷键并拨所选手柄左摇杆。松开执行，摇杆回中取消。背键可由你已有的厂商工具提前映射到这组键，MaxTool 不替你更改。", "Hold the chosen hotkey and point with the selected controller's left stick. Release to act; center cancels. A rear button may be mapped in your existing vendor tool, but MaxTool does not change it.") :
        tx("仅限已登记的普通窗口。选择鼠标模式后，用手指滑动，不模拟按住、点击或手柄。切走立即停止。", "Optional pointer output uses finger movement only. No clicks or held keys."));
      const status = node("p");
      status.setAttribute("role", "status");
      const controls = node("div", null, "mt-safe-actions");
      const close = button(tx("关闭", "Close")), stop = button(tx("停用快捷键", "Disarm hotkey")), arm = button(tx("本次启用", "Arm for this session"));
      let generation=0;
      const busy=(v)=>{game.disabled=key.disabled=slot.disabled=arm.disabled=v;};
      controls.append(close, stop, arm);
      dialog.append(hint, game, key);
      if (mode === "wheel") dialog.append(slot); else dialog.append(output);
      dialog.append(details, status, controls);
      close.addEventListener("click", item.close);
      stop.addEventListener("click", async e => {
        if (!e.isTrusted) return;
        const epoch=++generation; busy(true);
        try { const reply=await gameBridge(false, {}); if(current===item && epoch===generation) status.textContent=reply?.ok===true?tx("已停用。","Disarmed."):tx("未确认停用。","Could not confirm disarm."); }
        catch { if(current===item && epoch===generation) status.textContent=tx("未确认停用。","Could not confirm disarm."); }
        finally { if(current===item && epoch===generation) busy(false); }
      });
      arm.addEventListener("click", async e => {
        if (!e.isTrusted || doc.hidden || !doc.hasFocus() || !game.value || !key.value || mode === "wheel" && !slot.value) return;
        if(arm.disabled) return;
        const epoch=++generation; busy(true);
        try {
          const reply = await gameBridge(true, { gameId: game.value, key: Number(key.value), slot: mode === "pads" ? 0 : Number(slot.value),
            mode, pointer: mode === "pads" && output.value === "pointer", width: touchWidth, opacity: touchOpacity, english: en });
          if (current === item && generation===epoch) status.textContent = reply?.ok===true ? tx("已注册。请现在切回所选游戏窗口，再按选定的快捷键。", "Registered. Switch to the selected game window and press the hotkey now.") :
            tx("注册未成功。该组合键可能已被占用，或游戏未登记；没有启用。", "Not armed. The hotkey may be occupied or the game is not registered.");
        } catch { if (current === item && generation===epoch) status.textContent = tx("桌面程序未确认。没有自动换键。", "The desktop did not confirm. No alternative hotkey was registered."); }
        finally { if (current === item && generation===epoch) busy(false); }
      });
      close.focus({ preventScroll:true });
    }

    function openVirtual(trigger) {
      const en = english(), tx = (zh, eng) => en ? eng : zh;
      const item = open(trigger, tx("虚拟设备", "Virtual devices"));
      if (!item) return;
      const { dialog } = item;
      const unsupported = node("p", tx("Steam Deck 虚拟手柄：本机暂不支持，当前实体输入保持不变。", "Steam Deck virtual controller: unavailable on this computer. Current physical input stays unchanged."));
      const why = node("p", tx("现有输出没有 Steam Deck 设备能力，且尚无可信的实虚输入去重链路。本轮不安装驱动、不创建虚拟设备，也不屏蔽实体设备。", "The existing output does not provide a Steam Deck device, and there is no verified physical/virtual deduplication path. No driver or virtual device is installed, and no physical device is hidden."));
      const status = node("p", tx("没有变更需要恢复。可先在输入测试里观察疑似重复。", "There are no changes to undo. Use the input test to inspect possible duplicates."));
      const drv = snapshot()?.gyroStatus?.viGEmInstalled;
      const driver = node("p", drv === true ? tx("最近一次读取：检测到 ViGEmBus。它不是 Steam Deck 手柄。", "Last reading: ViGEmBus was detected. It is not a Steam Deck controller.") : drv === false ? tx("最近一次读取：未检测到 ViGEmBus。", "Last reading: ViGEmBus was not detected.") : tx("虚拟驱动状态暂未读取。", "Current virtual driver status is unknown."));
      const close = button(tx("关闭", "Close"));
      close.addEventListener("click", item.close);
      const check = button(tx("打开输入测试", "Open input test"));
      check.addEventListener("click", () => { item.close(); openHealth(trigger); });
      const controls = node("div", null, "mt-safe-actions");
      controls.append(close, check);
      dialog.append(unsupported, why, driver, status, controls);
      close.focus({ preventScroll:true });
    }

    return { openFeedback, openHealth, openWheel, openTouch, openVirtual,
      checkRoute() {
        if(current?.kind==="wheel" && !wheelRoute() || current?.kind==="health" && healthRoute()!==current.healthRoute) current.close();
        if (touchRoute()) return;
        if (touchPreview) touchPreview();
        if (nativeOperation) void stopNative();
      },
      isTestingInput: () => current?.kind==="health",
      isOpen: () => current !== null };
  }

  const api = { buildFeedback, samplePads, createPadCheck, createReleaseGate, createTouchZones, wheelDirection, mount };
  if (typeof module === "object" && module.exports) module.exports = api;
  else root.MaxToolSafeTools = Object.freeze(api);
})(typeof window === "object" ? window : globalThis);
