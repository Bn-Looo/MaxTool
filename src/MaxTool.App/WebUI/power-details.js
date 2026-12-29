(() => {
  "use strict";
  const root = document;
  const el = (tag, text) => {
    const node = root.createElement(tag);
    if (text != null) node.textContent = text;
    return node;
  };
  const button = (label, action) => {
    const node = el("button", label);
    node.type = "button";
    node.className = "btn btn-sm";
    node.dataset.focusable = "true";
    node.addEventListener("click", action);
    return node;
  };
  const globalApi = {
    install({ rpc, focus, showToast }) {
      let serial = 0, preferencePending = null;
      const modal = (name, subtitle) => {
        const dialog = root.getElementById("modalBackdrop");
        const heading = root.getElementById("modalTitle");
        const body = root.getElementById("modalBody");
        const token = ++serial;
        heading.textContent = name;
        root.getElementById("modalSubtitle").textContent = subtitle;
        body.replaceChildren();
        dialog.classList.remove("hidden");
        const showing = () => token === serial && heading.textContent === name && !dialog.classList.contains("hidden");
        return { body, dialog, showing };
      };

      const preference = async () => {
        const { body, showing } = modal("处理器与显卡性能倾向", "只调整支持的 Windows 处理器能效策略，不超频或锁显卡。");
        const status = el("p", "读取当前策略…");
        status.setAttribute("role", "status");
        body.append(status);
        const modes = [
          ["auto", "系统自动", "恢复调整前原有的插电/电池策略。"],
          ["cpu", "处理器响应优先", "适合编译、计算或明显受 CPU 限制的场景。"],
          ["balanced", "平衡", "优先兼顾响应和能耗。"],
          ["graphics-budget", "减少 CPU 抢功耗", "适合 CPU 与核显共用功耗预算的游戏。它只降低 CPU 冲频倾向，不保证核显提速；独显和显卡坞不直接调节。"]
        ];
        try {
          if (preferencePending) {
            status.textContent = "上一笔策略正在核验，完成后重新读取…";
            await preferencePending.catch(() => {});
            if (!showing()) return;
          }
          const state = await rpc("performancePreference");
          if (!showing()) return;
          status.textContent = state?.supported ? "当前：" + (modes.find(row => row[0] === state.mode)?.[1] ?? "未识别的策略") : state?.reason || "当前机型或电源计划不支持";
          const choices = [];
          let saving = false;
          for (const [mode, label, detail] of modes) {
            const row = el("div");
            row.className = "cw-row";
            const desc = el("p", detail);
            const choose = button(label, async () => {
              if (!showing() || saving || preferencePending || !state?.supported) return;
              saving = true;
              for (const item of choices) item.disabled = true;
              try {
                preferencePending = rpc("setPerformancePreference", { mode });
                const result = await preferencePending;
                if (!showing()) return;
                status.textContent = result?.message || "未确认修改";
                showToast(result?.message || "未确认修改", result?.ok ? "success" : "warn");
              } catch (error) {
                if (showing()) status.textContent = error?.message || "策略未核验";
              } finally {
                preferencePending = null;
                saving = false;
                if (showing()) for (const item of choices) item.disabled = false;
              }
            });
            choices.push(choose);
            choose.disabled = !state?.supported;
            row.append(desc, choose);
            body.append(row);
          }
          focus();
        } catch (error) { if (showing()) status.textContent = error?.message || "无法读取 CPU 策略"; }
      };

      const conflict = async () => {
        const { body, showing } = modal("控制冲突", "只看证据和可见的程序，不会关掉其他软件。");
        body.append(el("p", "读取当前证据…"));
        focus();
        try {
          const data = await rpc("powerConflict");
          if (!showing()) return;
          const candidates = Array.isArray(data?.candidates) && data.candidates.length ? data.candidates.join("、") : "未观察到常见的外部功耗工具";
          body.replaceChildren(el("p", data?.evidence || "没有可核对的证据"), el("p", "可能相关：" + candidates + "。运行中不代表存在冲突。"), el("p", data?.next));
        } catch (error) { if (showing()) body.textContent = error?.message || "暂时无法读取证据"; }
      };

      const measure = async () => {
        const { body, dialog, showing } = modal("游戏能效测试", "每档采样约12秒。手动只读；自动仅从当前已核验的高档降至低档，结束尝试恢复，手动接管或环境变化时保留新设置。比较的是芯片功耗。");
        const inputs = el("div");
        inputs.className = "mt-inline-actions";
        const field = (label, value) => {
          const wrap = el("label", label + " ");
          const input = el("input");
          input.type = "number";
          input.min = "3";
          input.max = "120";
          input.value = String(value);
          input.dataset.focusable = "true";
          wrap.append(input);
          inputs.append(wrap);
          return input;
        };
        const low = field("较低瓦数", 25), high = field("较高瓦数", 35);
        const goal = el("select");
        goal.setAttribute("aria-label", "自动对比目标帧率");
        for (const n of [30,40,45,60,72,90,120,144,165]) {
          const opt = el("option", "目标 " + n + " 帧");
          opt.value = String(n); goal.append(opt);
        }
        goal.value = "60";
        const status = el("p","手动：自行换档后分别记录。自动：先设高档，插电且低档不低于10 W，最多降15 W。保持同一游戏场景，推荐不会自动保存。");
        status.setAttribute("role", "status");
        const result = el("div");
        let activeId = "", ownedId = "", changing = false, polling = false, revision = 0;
        let initialized = false, editing = false, keepMessage = false, stopErrorHold = false;
        const lockFields = locked => { low.disabled = high.disabled = goal.disabled = locked; auto.disabled = start.disabled || locked; };
        for (const input of [low, high]) input.addEventListener("input", () => { editing = true; });
        const stopOwned = id => {
          if (!id) return;
          ownedId = "";
          void rpc("stopPowerTest", { testId: id }).catch(() => {
            console.warn("未确认能效采样已停止，重新打开后可查看状态。");
          });
        };
        const show = async () => {
          if (!showing() || polling || changing) return;
          const ticket = revision;
          polling = true;
          try {
            const data = await rpc("readPowerTest");
            if (!showing() || ticket !== revision) return;
            if (!data || typeof data.active !== "boolean") throw new Error("未取得测试状态，请等待重试");
            activeId = data.active ? data.testId || "" : "";
            if (!data.active || (ownedId && activeId && ownedId !== activeId)) ownedId = "";
            if (!data.active) stopErrorHold = false;
            start.disabled = data.active;
            stop.disabled = !activeId;
            lockFields(data.active);
            if (data.active || (!initialized && !editing)) {
              if (data.automatic && Number.isInteger(data.goal)) goal.value = String(data.goal);
              if (Number.isInteger(data.low)) low.value = String(data.low);
              if (Number.isInteger(data.high)) high.value = String(data.high);
            }
            initialized = true;
            if (data.active && !stopErrorHold) keepMessage = false;
            if (!keepMessage && !stopErrorHold && data.status && data.status !== "未开始")
              status.textContent = data.status + (data.active && data.sampleCount ? "，有效样本 " + data.sampleCount : "");
            result.replaceChildren();
            for (const part of [data.first, data.second].filter(Boolean)) {
              if (![part.limitWatts, part.fps, part.apuWatts, part.samples].every(Number.isFinite)) continue;
              const lowText = Number.isFinite(part.lowFps) && part.lowFps > 0 ? part.lowFps.toFixed(1) : "未知";
              const peak = Number.isFinite(part.peakTempC) && part.peakTempC > 0 ? part.peakTempC + " ℃" : "未知";
              result.append(el("p", part.limitWatts + " W 档 · 帧率中位 " + part.fps.toFixed(1) + " 帧/秒，1% 低帧中位 " + lowText +
                "，APU 实耗中位 " + part.apuWatts.toFixed(1) + " W，报告峰温 " + peak + "，" + part.samples + " 条有效样本"));
            }
            if (data.restore && data.restore !== "未曾更改") result.append(el("p", data.restore));
          } catch (error) {
            if (showing() && ticket === revision) {
              status.textContent = error?.message || "无法读取当前测试";
              result.replaceChildren();
              start.disabled = true;
              stop.disabled = !activeId;
              lockFields(!!activeId);
            }
          } finally { if (ticket === revision) polling = false; }
        };
        // An earlier read must never undo a later button press, even after reopening.
        const beginChange = () => {
          ++revision;
          changing = true;
          polling = false;
          keepMessage = false;
          start.disabled = stop.disabled = true;
          lockFields(true);
        };
        const submit = async automatic => {
          if (!showing() || changing || activeId) return;
          const a = Number(low.value), b = Number(high.value);
          if (!Number.isInteger(a) || !Number.isInteger(b) || a < 3 || b > 120 || a >= b) {
            status.textContent = "请填 3 到 120 之间的两个整数，较低瓦数写在前面。";
            keepMessage = true;
            return;
          }
          beginChange();
          try {
            const data = await rpc("startPowerTest", { low: a, high: b, automatic, goal: automatic ? Number(goal.value) : 60 });
            if (!showing()) {
              if (data?.ok) stopOwned(data.testId);
              return;
            }
            status.textContent = data?.message || "测试状态未知";
            if (data?.ok && data.testId) ownedId = activeId = data.testId;
            else keepMessage = true;
          } catch (error) {
            if (showing()) status.textContent = error?.message || "无法开始测试";
            keepMessage = true;
          } finally { changing = false; }
          await show();
        };
        const start = button("记录当前瓦数档", () => submit(false));
        const auto = button("自动降档对比", e => {
          if (e?.isTrusted && !changing && !activeId &&
              window.confirm("将从已确认的高档临时降到 " + low.value + " W。请在 15 秒内回到游戏，保持同一场景。停止时会核对并尝试恢复，控制权改变则不覆盖。继续？")) return submit(true);
        });
        const stop = button("停止采样", async () => {
          if (!showing() || changing || !activeId) return;
          beginChange();
          const testId = activeId;
          try {
            const res = await rpc("stopPowerTest", { testId });
            if (res && res.ok === false) {
              stopErrorHold = true;
              keepMessage = true;
              if (showing()) status.textContent = res.message || "没有确认停止";
            } else {
              stopErrorHold = false;
              if (ownedId === testId) ownedId = "";
            }
          } catch (error) {
            stopErrorHold = true;
            keepMessage = true;
            if (showing()) status.textContent = error?.message || "没有确认停止";
          } finally { changing = false; }
          await show();
        });
        start.disabled = stop.disabled = auto.disabled = true;
        inputs.append(start, stop, goal, auto);
        body.append(inputs, status, result);
        focus();
        let timer = 0;
        const observer = new MutationObserver(() => {
          if (showing()) return;
          observer.disconnect();
          clearInterval(timer);
          stopOwned(ownedId);
        });
        observer.observe(dialog, { attributes: true, childList: true, subtree: true });
        timer = setInterval(show, 850);
        await show();
      };

      root.addEventListener("click", (event) => {
        if (!(event.target instanceof Element)) return;
        if (event.target.closest("[data-performance-preference]")) void preference();
        if (event.target.closest("[data-power-conflict]")) void conflict();
        if (event.target.closest("[data-power-test]")) void measure();
      });
    }
  };
  globalThis.MaxToolPowerDetails = globalApi;
})();