/* ============================================================================
 * MaxTool · 游戏存档管理（本地备份闭环）
 * ----------------------------------------------------------------------------
 * 后端：MaxTool.Core.Saves.SaveGameService（RPC 前缀 save*）
 * 数据根：%LOCALAPPDATA%\MaxTool\Saves
 *
 * 对外接口（app.js 里调用）：
 *   window.HZSave.render(api)          -> 「存档管理」子页签整页 HTML
 *   window.HZSave.cardButton(api, g)   -> 游戏海报卡片上的「存档」按钮 HTML
 *   window.HZSave.modal(api)           -> 单游戏存档弹窗（state.savePage.panel 打开时）
 *   window.HZSave.bind(api)            -> 每次重绘后绑定（内部去重）
 * ========================================================================= */
(function () {
  "use strict";

  const NS = "savePage";

  function ns(api) {
    if (!api || !api.state) {
      return { config: null, loaded: false, panel: null, busy: null };
    }
    if (!api.state[NS]) {
      api.state[NS] = {
        config: null,
        loaded: false,
        loading: false,
        panel: null,
        busy: null,
        error: "",
        scan: null,
        scanAutoStarted: false
      };
    }
    return api.state[NS];
  }

  function esc(api, value) {
    if (api && typeof api.esc === "function") return api.esc(value == null ? "" : String(value));
    return String(value == null ? "" : value).replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
  }

  function errText(err) {
    if (!err) return "未知错误";
    return (err && err.message) || String(err);
  }

  function fmtBytes(n) {
    const v = Number(n) || 0;
    if (v >= 1024 * 1024 * 1024) return (v / 1024 / 1024 / 1024).toFixed(2) + " GB";
    if (v >= 1024 * 1024) return (v / 1024 / 1024).toFixed(1) + " MB";
    if (v >= 1024) return (v / 1024).toFixed(1) + " KB";
    return v + " B";
  }

  function fmtTime(iso) {
    if (!iso) return "从未";
    const d = new Date(iso);
    if (Number.isNaN(d.getTime())) return "—";
    const p = (n) => String(n).padStart(2, "0");
    return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}`;
  }

  function gameFromSnapshot(api, gameId) {
    const games = (api && api.state && api.state.snapshot && api.state.snapshot.games) || [];
    return games.find((g) => g && g.id === gameId) || null;
  }

  // ---------------- 数据 ----------------

  function loadConfig(api, force) {
    const s = ns(api);
    if ((s.loaded && !force) || s.loading) return;
    s.loading = true;
    return api.rpc("saveGetConfig")
      .then((res) => {
        if (!Array.isArray(res?.games)) throw new Error("存档配置未就绪");
        s.config = res;
        s.loaded = true;
        s.error = "";
        s.loading = false;
        const waiting = s.waitingGame;
        s.waitingGame = null;
        if (waiting && api.state.tab === "opti") openPanel(api, waiting);
        else api.render();
      })
      .catch((err) => {
        s.waitingGame = null;
        s.loaded = false;
        s.error = errText(err);
        api.showToast("读取存档配置失败：" + s.error, "error");
        api.render();
      })
      .finally(() => {
        s.loading = false;
      });
  }

  const pathKey = value => String(value || "").replaceAll("/", "\\").replace(/[\\]+$/, "").toLowerCase();
  function keepConfigured(panel, candidates) {
    const rows = Array.isArray(candidates) ? candidates.slice() : [];
    const seen = new Set(rows.map(row => pathKey(row.path)));
    for (const path of panel.selected) if (!seen.has(pathKey(path))) {
      rows.push({ path, reason: "已配置", probeState: "unknown", selected: true });
      seen.add(pathKey(path));
    }
    panel.candidates = rows;
  }
  function describeProbe(c) {
    if (c.probeState === "missing" || (c.probeState == null && c.exists === false)) return "目录不存在";
    if (c.probeState === "partial") return "目录存在 · 未完全统计";
    if (c.probeState === "unknown" || c.exists !== true || !Number.isFinite(c.sizeBytes) || !Number.isInteger(c.fileCount)) return "路径或内容未核实";
    return fmtBytes(c.sizeBytes) + " · " + c.fileCount + " 个文件";
  }
  function receipt(res, success, failure) {
    if (res?.ok === true) return res.message || success;
    if (res?.ok === false) return res.message || failure;
    return "未收到有效回执，操作结果未确认";
  }
  function toastReceipt(api, res, yes, no) {
    api.showToast(receipt(res, yes, no), res?.ok === true ? "success" : "error");
  }
  function openPanel(api, gameId) {
    const game = gameFromSnapshot(api, gameId);
    const s = ns(api);
    if (s.loading || !s.loaded) {
      s.waitingGame = gameId;
      if (!s.loading) loadConfig(api, true);
      api.showToast("正在读取存档配置，请稍候", "info");
      return;
    }
    const title = game?.title || s.config?.games?.find(g => g.gameId === gameId)?.title || "";
    const installDir = (game && game.installDirectory) || "";
    s.panel = {
      gameId: gameId,
      title: title,
      installDir: installDir,
      candidates: [],
      selected: [],
      manualPath: "",
      backups: [],
      backupsLoading: false,
      backupsError: "",
      loading: true,
      busy: null,
      message: "",
      autoBackupOnExit: true,
      autoTimedBackup: false,
      autoWatchBackup: false,
      verify: null
    };
    const cfg = s.config;
    const target = cfg && Array.isArray(cfg.games) ? cfg.games.find((g) => g.gameId === gameId) : null;
    s.panel.selected = target && Array.isArray(target.paths) ? target.paths.slice() : [];
    if (target) {
      s.panel.autoBackupOnExit = target.autoBackupOnExit !== false;
      s.panel.autoTimedBackup = target.autoTimedBackup === true;
      s.panel.autoWatchBackup = target.autoWatchBackup === true;
    }

    const panel = s.panel;
    panel.savedPaths = panel.selected.slice();
    api.render();
    api.rpc("saveDetectPaths", { gameId: gameId, title: title, installDir: installDir })
      .then((res) => {
        if (s.panel !== panel) return;
        if (res?.ok !== true || !Array.isArray(res.candidates)) throw new Error(res?.message || "未收到有效路径结果");
        keepConfigured(panel, res.candidates);
        panel.loading = false;
        api.render();
      })
      .catch((err) => {
        if (s.panel !== panel) return;
        s.panel.loading = false;
        keepConfigured(panel, []);
        s.panel.message = "探测失败：" + errText(err);
        api.render();
      });

    refreshPanelBackups(api);
  }

  function closePanel(api) {
    const s = ns(api);
    s.panel = null;
    api.render();
  }

  function refreshAfterWrite(api, panelToo) {
    const s = ns(api);
    loadConfig(api, true);
    if (panelToo) refreshPanelBackups(api);
  }

  function saveTarget(api) {
    const s = ns(api);
    const p = s.panel;
    if (!p) return;
    if (!s.loaded || s.loading || p.loading || s.busy) return;
    if (!p.selected.length && !window.confirm("确定清空「" + p.title + "」的所有存档目录？清空后将无法备份。")) return;
    const submitted = p.selected.slice();
    s.busy = "save";
    api.render();
    api.rpc("saveSetTarget", {
      gameId: p.gameId,
      title: p.title,
      paths: p.selected.slice(),
      enabled: true,
      autoBackupOnExit: p.autoBackupOnExit !== false,
      autoTimedBackup: p.autoTimedBackup === true,
      autoWatchBackup: p.autoWatchBackup === true
    })
      .then((res) => {
        s.busy = null;
        const msg = receipt(res, "已保存", "存档路径保存失败");
        if (s.panel === p) {
          p.message = msg;
          if (res?.ok === true) p.savedPaths = submitted;
        }
        api.showToast(msg, res?.ok === true ? "success" : "error");
        refreshAfterWrite(api, false);
        api.render();
      })
      .catch((err) => {
        s.busy = null;
        api.showToast("保存失败：" + errText(err), "error");
        api.render();
      });
  }

  function createBackup(api, gameId, kind) {
    const s = ns(api);
    if (s.busy) return;
    if (!s.loaded || s.loading) return api.showToast("请等存档配置读取完成", "info");
    const p = s.panel;
    if (p && p.gameId === gameId && (p.loading || JSON.stringify(p.selected) !== JSON.stringify(p.savedPaths))) {
      return api.showToast("目录有改动，请先保存配置再备份", "warn");
    }
    s.busy = "backup";
    api.showToast("正在打包存档…", "info");
    api.rpc("saveCreateBackup", { gameId: gameId, kind: kind || "manual" })
      .then((res) => {
        s.busy = null;
        if (res && res.warning) {
          // 后端发现这份备份内容可疑（例如只备份到了 Steam 云同步文件），必须显式提示，不能当成功。
          const text = ((res.message || "") + (res.message ? "；" : "")) + (res.warningMessage || "备份内容可疑");
          api.showToast(text, "error");
        } else {
          api.showToast(res?.message || (res?.ok === true ? "备份完成" : "没有确认备份完成"), res?.ok === true ? "success" : "error");
        }
        refreshAfterWrite(api, true);
        api.render();
      })
      .catch((err) => {
        s.busy = null;
        api.showToast("备份失败：" + errText(err), "error");
        api.render();
      });
  }

  function confirmBackup(s, gameId, backupId, action) {
    const panel = s.panel;
    const item = panel?.backups.find(b => b.id === backupId);
    if (!item || panel.gameId !== gameId || s.busy || panel.backupsLoading || panel.backupsError) return false;
    return window.confirm("「" + (panel.title || gameId) + "」 " + fmtTime(item.createdAt) + "\n" + action);
  }

  function trackRestoreRoute(api, state) {
    const route = [api.state?.tab || "", api.state?.optiSubTab || "", api.state?.mode || ""].join("/");
    if (state.restoreRoute !== route) {
      // A pending card click is owned by this visit, not by a later visit to the same tab.
      state.waitingGame = null;
      state.restoreRoute = route;
      state.restoreRouteVersion = (state.restoreRouteVersion || 0) + 1;
    }
    return state.restoreRouteVersion;
  }

  async function restoreBackup(api, gameId, backupId) {
    const s = ns(api);
    const panel = s.panel;
    if (s.busy || !panel || panel.gameId !== gameId || panel.backupsLoading || panel.backupsError ||
        !panel.backups.some(b => b.id === backupId)) return;
    const routeVersion = trackRestoreRoute(api, s);
    const stillHere = () => s.panel === panel && panel.gameId === gameId &&
      trackRestoreRoute(api, s) === routeVersion;
    s.busy = panel.busy = "restore-preview";
    api.render();
    let requestedWrite = false;
    try {
      const result = await api.rpc("savePreviewRestore", { gameId, backupId });
      if (!stillHere()) return;
      const plan = result?.preview;
      if (result?.ok !== true || !plan?.token) {
        api.showToast(result?.message || "预演未完成，没有改动存档", "error");
        return;
      }
      const targetRoots = Array.isArray(plan.targetRoots) ? plan.targetRoots.filter(Boolean) : [];
      const sampleFiles = Array.isArray(plan.sampleTargetPaths) && plan.sampleTargetPaths.length
        ? plan.sampleTargetPaths.filter(Boolean).slice(0, 4)
        : Array.isArray(plan.sampleFiles) ? plan.sampleFiles.filter(Boolean).slice(0, 4) : [];
      const rootMappings = Array.isArray(plan.rootMappings) ? plan.rootMappings.filter(Boolean) : [];
      const english = window.HD_I18N?.getLang?.() === "en-US";
      const summary = english
        ? `Restore preview: ${panel.title || gameId}\nBackup: ${fmtTime(plan.backupCreatedAt)}\n`
          + (targetRoots.length ? "Destination folders: " + targetRoots.join("; ") + "\n" : "")
          + (rootMappings.length ? "Folder mapping (backup → current): " + rootMappings.join("; ") + "\n" : "")
          + `Overwrite ${plan.overwriteCount} files (${plan.newerThanBackupCount} newer than backup)\nAdd ${plan.newFileCount}; unchanged ${plan.unchangedCount}`
          + (plan.sidecarRemovalCount ? `; move aside ${plan.sidecarRemovalCount} database sidecars` : "")
          + (sampleFiles.length ? "\nActual destinations (examples): " + sampleFiles.join("; ") : "")
          + "\nConfirm only after checking these paths. A safety snapshot is kept before restore."
        : "「" + (panel.title || gameId) + "」一键还原预览\n" +
          "备份时间：" + fmtTime(plan.backupCreatedAt) + "\n" +
          (targetRoots.length ? "写入目录：" + targetRoots.join("；") + "\n" : "") +
          (rootMappings.length ? "目录映射（备份 → 当前）：" + rootMappings.join("；") + "\n" : "") +
          "覆盖 " + plan.overwriteCount + " 个文件（其中 " + plan.newerThanBackupCount + " 个比备份更新）\n" +
          "新增 " + plan.newFileCount + " 个，不变 " + plan.unchangedCount + " 个" +
          (plan.sidecarRemovalCount ? "，移开 " + plan.sidecarRemovalCount + " 个数据库临时件" : "") +
          (sampleFiles.length ? "\n实际写入目标示例：" + sampleFiles.join("、") : "") +
          "\n提示：确认后才会覆盖本地存档，并在还原前自动保留一份旧档快照。";
      if (result.restoreAllowed !== true) {
        window.alert(summary + (english ? "\n\nCannot confirm the game has exited. Exit it and try again." : "\n\n无法确认游戏已经退出。请手动退出后重试。"));
        return;
      }
      if (!window.confirm(summary + (english ? "\n\nRestore and overwrite these saves?" : "\n\n确定还原并覆盖上述存档吗？")) || !stillHere()) return;
      s.busy = panel.busy = "restore";
      requestedWrite = true;
      const reply = await api.rpc("saveRestoreBackup", { gameId, backupId, previewToken: plan.token });
      api.showToast(reply?.message || (reply?.ok === true ? "已还原" : "没有确认还原完成"), reply?.ok === true ? "success" : "error");
    } catch (error) {
      api.showToast((requestedWrite ? "还原失败：" : "预演失败：") + errText(error), "error");
    } finally {
      s.busy = null;
      panel.busy = null;
      if (requestedWrite) refreshAfterWrite(api, true);
      api.render();
    }
  }

  function deleteBackup(api, gameId, backupId) {
    const s = ns(api);
    if (!confirmBackup(s, gameId, backupId, "永久删除这份备份？此操作无法撤销。")) return;
    s.busy = "delete";
    api.rpc("saveDeleteBackup", { gameId: gameId, backupId: backupId })
      .then((res) => {
        toastReceipt(api, res, "已删除", "备份删除失败");
        refreshAfterWrite(api, true);
        api.render();
      })
      .catch((err) => api.showToast("删除失败：" + errText(err), "error"))
      .finally(() => { s.busy = null; api.render(); });
  }

  function removeTarget(api, gameId) {
    const s = ns(api);
    const name = s.config?.games?.find(g => g.gameId === gameId)?.title || gameId;
    if (s.busy || !window.confirm("移除「" + name + "」的存档配置？已有备份会保留。")) return;
    s.busy = "remove";
    api.rpc("saveRemoveTarget", { gameId: gameId })
      .then((res) => {
        toastReceipt(api, res, "已移除", "存档配置移除失败");
        loadConfig(api, true);
        api.render();
      })
      .catch((err) => api.showToast("移除失败：" + errText(err), "error"))
      .finally(() => { s.busy = null; api.render(); });
  }

  function exportBundle(api, gameId) {
    const s = ns(api);
    if (s.busy === "export") return;
    s.busy = "export";
    api.render();
    api.rpc("saveExportBundle", { gameId })
      .then((res) => {
        if (res?.ok !== true) {
          const msg = receipt(res, "", "导出失败");
          if (msg !== "已取消") api.showToast(msg, "error");
          return;
        }
        api.showToast((res.message || "导出完成") + (res.path ? "，已保存到 " + res.path : ""), "success");
      })
      .catch((err) => api.showToast("导出失败：" + errText(err), "error"))
      .finally(() => {
        s.busy = null;
        refreshAfterWrite(api, false);
      });
  }

  function importBundle(api, targetGameId) {
    const s = ns(api);
    if (s.busy) return;
    s.busy = "import";
    api.render();
    const payload = targetGameId ? { gameId: targetGameId } : {};
    api.rpc("saveImportBundle", payload)
      .then((res) => {
        const msg = receipt(res, "导入完成", "导入失败");
        if (res?.ok !== true) {
          if (msg !== "已取消") api.showToast(msg, "error");
          return;
        }
        const hasProblem = (res.skippedMissing || 0) > 0 || (res.skippedInvalid || 0) > 0;
        api.showToast(msg, hasProblem ? "error" : (res.imported || 0) > 0 ? "success" : "info");
        refreshAfterWrite(api, false);
        const importedGameId = res.gameId || targetGameId || "";
        if (s.panel && (!importedGameId || String(s.panel.gameId).toLowerCase() === String(importedGameId).toLowerCase())) {
          refreshPanelBackups(api);
        } else if (importedGameId && (res.imported || 0) > 0) {
          // 外部导入成功后自动弹出该游戏的管理与还原面板，避免玩家找不到「一键还原」入口
          s.busy = null;
          openPanel(api, importedGameId);
        }
      })
      .catch((err) => api.showToast("导入失败：" + errText(err), "error"))
      .finally(() => {
        s.busy = null;
        api.render();
      });
  }

  function saveLimits(api) {
    const s = ns(api);
    const maxInput = document.querySelector("[data-save-max-backups]");
    const sizeInput = document.querySelector("[data-save-max-size]");
    const maxBackups = maxInput ? Number(maxInput.value) : 20;
    const maxSize = sizeInput ? Number(sizeInput.value) : 4;
    const submitted = JSON.stringify(s.limitDraft || {});
    const ticket = s.limitTicket = (s.limitTicket || 0) + 1;
    api.rpc("saveSetLimits", {
      maxBackupsPerGame: Number.isFinite(maxBackups) ? maxBackups : 20,
      maxTotalSizeGbPerGame: Number.isFinite(maxSize) ? maxSize : 4
    })
      .then((res) => {
        if (res?.ok !== true) throw new Error(receipt(res, "", "保存失败"));
        if (ticket !== ns(api).limitTicket || submitted !== JSON.stringify(ns(api).limitDraft || {})) return;
        ns(api).limitDraft = {};
        api.showToast((res && res.message) || "已保存", "success");
        loadConfig(api, true);
        api.render();
      })
      .catch((err) => api.showToast("保存失败：" + errText(err), "error"));
  }

  /** 三条自动备份线的全局总闸。只提交界面上存在的值，后端按字段是否存在决定改不改。 */
  function saveAuto(api) {
    const q = (sel) => document.querySelector(sel);
    const exitEl = q("[data-save-auto-exit-enabled]");
    const exitDelayEl = q("[data-save-auto-exit-delay]");
    const timedEl = q("[data-save-auto-timed-enabled]");
    const timedMinEl = q("[data-save-auto-timed-minutes]");
    const watchEl = q("[data-save-auto-watch-enabled]");
    const watchDebounceEl = q("[data-save-auto-watch-debounce]");
    const payload = {
      autoOnExitEnabled: !!(exitEl && exitEl.checked),
      autoOnExitDelaySeconds: exitDelayEl ? Number(exitDelayEl.value) : 6,
      autoTimedEnabled: !!(timedEl && timedEl.checked),
      autoTimedIntervalMinutes: timedMinEl ? Number(timedMinEl.value) : 30,
      autoWatchEnabled: !!(watchEl && watchEl.checked),
      autoWatchDebounceSeconds: watchDebounceEl ? Number(watchDebounceEl.value) : 45
    };
    api.rpc("saveSetAuto", payload)
      .then((res) => {
        if (res?.ok === true) ns(api).autoDraft = {};
        toastReceipt(api, res, "自动备份设置已保存", "自动备份设置保存失败");
        loadConfig(api, true);
        api.render();
      })
      .catch((err) => api.showToast("保存失败：" + errText(err), "error"));
  }

  /** 选一个新的备份存放目录（可直接选坚果云等网盘的同步文件夹），选完把老备份迁过去。 */
  function pickBackupRoot(api) {
    const s = ns(api);
    if (s.busyRoot) return;
    s.busyRoot = true;
    api.showToast("正在打开目录选择框…", "info");
    const cancelled = Symbol("picker cancelled");
    api.rpc("savePickBackupRoot", {})
      .then((picked) => {
        if (!picked || !picked.path) return cancelled;
        return api.rpc("saveSetBackupRoot", { path: picked.path });
      })
      .then((res) => {
        if (res === cancelled) return;
        toastReceipt(api, res, "备份位置已更新", "备份位置更新失败");
        loadConfig(api, true);
        api.render();
      })
      .catch((err) => api.showToast("切换位置失败：" + errText(err), "error"))
      .finally(() => {
        s.busyRoot = false;
      });
  }

  /** 回到默认备份目录（%LOCALAPPDATA%\MaxTool\Saves\backups），老备份一起搬回来。 */
  function resetBackupRoot(api) {
    const s = ns(api);
    if (s.busyRoot) return;
    s.busyRoot = true;
    api.rpc("saveSetBackupRoot", { path: "" })
      .then((res) => {
        toastReceipt(api, res, "已回到默认位置", "恢复默认位置失败");
        loadConfig(api, true);
        api.render();
      })
      .catch((err) => api.showToast("恢复默认失败：" + errText(err), "error"))
      .finally(() => {
        s.busyRoot = false;
      });
  }

  /** 完整性检查：只读 zip 逐条算 CRC，报「几个文件、多大、坏几条」，不删不改。 */
  function verifyBackup(api, gameId, backupId) {
    const s = ns(api);
    const panel = s.panel;
    api.showToast("正在校验备份包…", "info");
    api.rpc("saveVerify", { gameId: gameId, backupId: backupId })
      .then((res) => {
        if (panel && s.panel === panel && panel.gameId === gameId) {
          s.panel.verify = res || null;
          s.panel.message = (res && res.message) || "";
          s.panel.backups = (s.panel.backups || []).map((b) =>
            b.id === backupId ? Object.assign({}, b, { verifyOk: res && res.ok, verifyBad: res && Array.isArray(res.badEntries) ? res.badEntries.length : 0 }) : b);
        }
        toastReceipt(api, res, "校验完成", "校验未通过");
        api.render();
      })
      .catch((err) => api.showToast("校验失败：" + errText(err), "error"));
  }

  // ---------------- 渲染：卡片按钮 ----------------

  function cardButton(api, game) {
    if (!game || !game.id) return "";
    return `<button class="poster-save-btn" data-save-open="${esc(api, game.id)}" data-focusable="true" title="存档备份">存档</button>`;
  }

  function renderRestoreRecovery(s) {
    const notice = s.config?.restoreRecoveryNotice;
    if (!notice || !["pending", "blocked", "recovered"].includes(notice.state)) return "";
    const corrected = notice.state === "recovered";
    const title = corrected ? "中断的存档处理已收尾" : "上次存档还原没有完成";
    const advice = notice.canRetry === true
      ? "先退掉相关游戏，确认存档目录可以打开，再重试。"
      : "不要删除恢复材料，先保留现状。";
    const details = corrected ? "刷新备份列表后可继续操作。"
      : (notice.state === "blocked" ? "没能确认可以安全恢复，没有强行覆盖存档。"
        : "为避免把一半新、一半旧的存档做成备份，已暂停相关操作。") + advice;
    const action = !corrected && notice.canRetry === true
      ? '<button type="button" class="btn btn-sm" data-save-recovery-retry="1" data-focusable="true"' +
        (s.busy || s.loading ? " disabled" : "") + '>' + (s.busy === "restore-recovery" ? "正在检查…" : "重试恢复") + '</button>'
      : "";
    return '<section class="save-section" data-save-recovery-state="' + notice.state + '" aria-label="存档恢复">' +
      '<div class="save-section-title"><span>' + title + '</span>' + action + '</div>' +
      '<div class="save-empty-sub">' + details + '</div></section>';
  }

  async function retryRestoreRecovery(api) {
    const s = ns(api);
    const notice = s.config?.restoreRecoveryNotice;
    if (!s.loaded || s.loading || s.busy || notice?.canRetry !== true ||
        !["pending", "blocked"].includes(notice.state)) return;
    if (!window.confirm("请先退出相关游戏，确认原存档目录能打开。只在确认没有新的存档变动时才会恢复。现在重试？")) return;
    s.busy = "restore-recovery";
    api.render();
    try {
      const reply = await api.rpc("saveRetryInterruptedRestore", {});
      if (reply?.ok === true) api.showToast("恢复检查已完成，请看当前存档状态。", "success");
      else api.showToast("这次没有确认恢复。请查看当前状态，不要删除恢复材料。", "error");
    } catch {
      api.showToast("没有收到恢复结果。请先刷新查看状态。", "error");
    } finally {
      s.busy = null;
      refreshAfterWrite(api, true);
      api.render();
    }
  }

  // ---------------- 渲染：整页 ----------------

  function render(api) {
    const s = ns(api);
    if (!s.loaded && !s.loading && !s.error) loadConfig(api);
    // 进页面自动扫一次（不等点按钮）；只触发一次，之后靠「重新扫描」手动刷新
    if (s.config?.configUnreadable) return '<div class="save-shell" role="alert">存档规则读取失败，已保留原文件，请修复后重启</div>';
    if (s.loaded) ensureAutoScan(api);

    const cfg = s.config;
    const rows = (cfg && Array.isArray(cfg.games) ? cfg.games : [])
      .slice()
      .sort((a, b) => {
        const ta = a.lastBackupAt ? new Date(a.lastBackupAt).getTime() : 0;
        const tb = b.lastBackupAt ? new Date(b.lastBackupAt).getTime() : 0;
        return tb - ta || String(a.title).localeCompare(String(b.title));
      });

    return `
      <div class="save-shell">
        <div class="save-toolbar">
          <div class="save-toolbar-info">
            <span class="save-title" title="${cfg ? `备份目录：${esc(api, cfg.backupRoot || "")}` : ""}">存档管理</span>
          </div>
          <div class="save-toolbar-actions">
            <button class="btn btn-sm btn-primary" data-save-scanall="1" data-focusable="true" ${s.scan?.loading || s.scan?.busyAdd ? "disabled" : ""} title="重新扫描本机所有游戏（含 Steam 和学习版）的存档目录">重新扫描</button>
            <button class="btn btn-sm" data-save-import="1" data-focusable="true" ${s.busy ? "disabled" : ""} title="支持导入 .mtsave 存档包或从云备份下载的 .zip 单次备份文件">导入备份包</button>
            <button class="btn btn-sm" data-save-cloud="1" data-focusable="true" title="坚果云同步：把备份传到云端；换机或重装后在这里把云端存档拉回来">云同步</button>
            <button class="btn btn-sm" data-save-refresh="1" data-focusable="true">刷新</button>
          </div>
        </div>

        <div class="save-settings">
          <label class="save-limit-item">
            <span>保留</span>
            <input type="number" min="1" max="200" step="1" value="${cfg ? cfg.maxBackupsPerGame : 20}" data-save-max-backups />
            <span>份</span>
          </label>
          <label class="save-limit-item">
            <span>上限</span>
            <input type="number" min="0.1" max="200" step="0.5" value="${cfg ? cfg.maxTotalSizeGbPerGame : 4}" data-save-max-size />
            <span>GB</span>
          </label>
          <button class="btn btn-sm btn-primary" data-save-limits="1" data-focusable="true" title="保存保留份数与占用上限">保存</button>
          <span class="save-vsep"></span>
          <span class="save-auto-label">自动备份</span>
          <label class="save-limit-item" title="游戏退出后自动备份">
            <input type="checkbox" data-save-auto-exit-enabled ${cfg && cfg.autoOnExitEnabled ? "checked" : ""} />
            <span>退出</span>
            <input type="number" min="0" max="300" step="1" value="${cfg ? cfg.autoOnExitDelaySeconds : 6}" data-save-auto-exit-delay />
            <span>秒</span>
          </label>
          <label class="save-limit-item" title="定时自动备份">
            <input type="checkbox" data-save-auto-timed-enabled ${cfg && cfg.autoTimedEnabled ? "checked" : ""} />
            <span>定时</span>
            <input type="number" min="5" max="1440" step="1" value="${cfg ? cfg.autoTimedIntervalMinutes : 30}" data-save-auto-timed-minutes />
            <span>分钟</span>
          </label>
          <label class="save-limit-item" title="存档文件变动后安静若干秒再打包">
            <input type="checkbox" data-save-auto-watch-enabled ${cfg && cfg.autoWatchEnabled ? "checked" : ""} />
            <span>变动</span>
            <input type="number" min="10" max="3600" step="5" value="${cfg ? cfg.autoWatchDebounceSeconds : 45}" data-save-auto-watch-debounce />
            <span>秒</span>
          </label>
          <button class="btn btn-sm btn-primary" data-save-auto-save="1" data-focusable="true" title="保存自动备份设置">保存</button>
          <span class="save-hint" title="超出保留份数或占用上限的旧备份自动删除，最新一份永远不删；三条自动线只对勾了对应项的游戏生效">超限删旧、最新留存</span>
          <span class="save-vsep"></span>
          <button class="btn btn-sm" data-save-pick-root="1" data-focusable="true" title="当前备份目录：${cfg ? esc(api, cfg.backupRoot || "") : "(未加载)"}｜点这里换到别的目录，例如坚果云的同步文件夹">自定义存档位置${cfg && cfg.backupRootIsCustom ? "·已改" : ""}</button>
          ${cfg && cfg.backupRootIsCustom ? `<button class="btn btn-sm" data-save-reset-root="1" data-focusable="true" title="回到默认目录 %LOCALAPPDATA%\\MaxTool\\Saves\\backups">默认</button>` : ""}
        </div>

        ${renderRestoreRecovery(s)}

        ${rows.length === 0 && scanGameCount(api) === 0 ? `
          <div class="save-empty">
            <div class="save-empty-title">还没有配置任何游戏</div>
            <div class="save-empty-sub">去「游戏海报库」，鼠标移到游戏封面右下角点「存档」，就能探测并配置它的存档目录。</div>
            <button class="btn btn-sm btn-primary" data-opti-sub="library" data-focusable="true">去游戏海报库</button>
          </div>
        ` : `
          <div class="save-grid">
            ${rows.map((g) => {
              const snapGame = gameFromSnapshot(api, g.gameId);
              const cover = snapGame && snapGame.coverImageUrl ? snapGame.coverImageUrl : "";
              const title = g.title || g.gameId;
              const initial = String(title).trim().charAt(0).toUpperCase() || "?";
              const busy = s.busy ? `<span class="save-busy">处理中…</span>` : "";
              return `
                <div class="save-card">
                  <button class="save-card-x" data-save-remove="${esc(api, g.gameId)}" data-focusable="true" title="移除这个游戏的存档配置">×</button>
                  <div class="save-card-art">
                    ${cover
                      ? `<img class="save-card-img" src="${esc(api, cover)}" alt="${esc(api, title)}" loading="lazy" onerror="this.style.display='none';this.nextElementSibling.style.display='flex';" /><div class="save-card-fallback" style="display:none">${esc(api, initial)}</div>`
                      : `<div class="save-card-fallback">${esc(api, initial)}</div>`}
                    <div class="save-card-scrim"></div>
                    <span class="save-card-badge">${g.backupCount} 份</span>
                  </div>
                  <div class="save-card-body">
                    <div class="save-card-title" title="${esc(api, title)}">${esc(api, title)}${busy}</div>
                    <div class="save-card-meta">${fmtBytes(g.backupBytes)} · 上次 ${fmtTime(g.lastBackupAt)}</div>
                    <div class="save-card-paths">
                      ${(g.paths || []).map((p) => `<span class="save-path-chip" title="${esc(api, p)}">${esc(api, p)}</span>`).join("")}
                    </div>
                    <div class="save-card-actions">
                      <button class="btn btn-sm save-card-btn" data-save-open="${esc(api, g.gameId)}" data-focusable="true" title="管理存档目录与一键还原备份">管理 / 还原</button>
                      <button class="btn btn-sm btn-primary save-card-btn" data-save-backup="${esc(api, g.gameId)}" data-focusable="true" title="立即备份">备份</button>
                      <button class="btn btn-sm save-card-btn" data-save-export="${esc(api, g.gameId)}" data-focusable="true" title="把这个游戏的备份打包成一个文件，可以拷到网盘或别的电脑">导出</button>
                    </div>
                  </div>
                </div>`;
            }).join("")}
            ${scanCards(api)}
          </div>
        `}

        ${scanNote(api)}

        ${cloudPanel(api)}

        ${cfg ? `
          <div class="save-foot">
            <span>备份为 zip；还原前会先自动存一份「还原前快照」，出错可回滚。</span>
          </div>` : ""}
      </div>
    `;
  }

  // ---------------- 渲染：自动扫描结果（海报卡片网格） ----------------

  /** 进页面自动扫一次；只跑一次，之后靠「重新扫描」手动刷新。 */
  function ensureAutoScan(api) {
    const s = ns(api);
    if (s.scanAutoStarted) return;
    s.scanAutoStarted = true;
    // 延到本次渲染结束后再发 RPC，避免 render 递归
    setTimeout(() => {
      if (!s.scan) startScan(api, true);
    }, 40);
  }

  /** 扫描到的、还没加入的游戏数量 */
  function scanGameCount(api) {
    const s = ns(api);
    const sc = s.scan;
    const res = sc && sc.result;
    return res && Array.isArray(res.games) ? res.games.length : 0;
  }

  /** 扫描到但还没加入的游戏：卡片直接接在已配置卡片后面 */
  function scanCards(api) {
    const s = ns(api);
    const sc = s.scan;
    if (!sc || sc.loading) return "";
    const busyAdd = !!sc.busyAdd;
    const res = sc.result;
    const picked = sc.picked || new Set();
    const games = res && Array.isArray(res.games) ? res.games : [];
    if (games.length === 0) return "";

    return games.map((g) => {
      const cands = Array.isArray(g.candidates) ? g.candidates : [];
      const snapGame = gameFromSnapshot(api, g.gameId);
      const cover = snapGame && snapGame.coverImageUrl ? snapGame.coverImageUrl : "";
      const title = g.title || g.gameId;
      const initial = String(title).trim().charAt(0).toUpperCase() || "?";
      const ownPicked = cands.filter((c) => picked.has(String(g.gameId) + "::" + String(c.path))).length;
      return `
        <div class="save-card save-scan-card">
          <div class="save-card-art">
            ${cover
              ? `<img class="save-card-img" src="${esc(api, cover)}" alt="${esc(api, title)}" loading="lazy" onerror="this.style.display='none';this.nextElementSibling.style.display='flex';" /><div class="save-card-fallback" style="display:none">${esc(api, initial)}</div>`
              : `<div class="save-card-fallback">${esc(api, initial)}</div>`}
            <div class="save-card-scrim"></div>
            <span class="save-card-badge">${cands.length} 条候选</span>
          </div>
          <div class="save-card-body">
            <div class="save-card-title" title="${esc(api, title)}">${esc(api, title)}</div>
            <div class="save-scan-cands">
              ${cands.map((c) => {
                const key = String(g.gameId) + "::" + String(c.path);
                const on = picked.has(key);
                const score = typeof c.score === "number" ? c.score : 0;
                return `
                  <label class="save-scan-cand${on ? " on" : ""}" title="${esc(api, c.path)}">
                    <input type="checkbox" ${on ? "checked" : ""} data-save-scan-pick="${esc(api, key)}" />
                    <span class="save-scan-cand-body">
                      <span class="save-scan-path">${esc(api, c.path)}</span>
                      <span class="save-scan-meta">${esc(api, describeProbe(c))} · ${score} 分</span>
                    </span>
                  </label>`;
              }).join("")}
            </div>
            <div class="save-card-actions">
              <button class="btn btn-sm btn-primary save-card-btn" data-save-scan-add="${esc(api, g.gameId)}" data-focusable="true" ${busyAdd || ownPicked === 0 ? "disabled" : ""}>${busyAdd ? "加入中…" : `加入${ownPicked ? `（${ownPicked}）` : ""}`}</button>
            </div>
          </div>
        </div>`;
    }).join("");
  }

  /** 网格下面那行扫描状态说明 */
  function scanNote(api) {
    const s = ns(api);
    const sc = s.scan;
    if (!sc) return "";
    if (sc.loading) {
      return `<div class="save-scan-note">正在扫描本机所有游戏的存档目录…第一次要十几秒，别关窗口。</div>`;
    }
    const res = sc.result;
    if (!res) return "";
    const games = res && Array.isArray(res.games) ? res.games : [];
    if (games.length === 0) {
      return `<div class="save-scan-note">${esc(api, res.message || "没有发现新的候选存档目录。")}</div>`;
    }
    // 后端 message 已经带「勾选后点卡片上的加入保存」这句，这里不要再补一遍
    return `<div class="save-scan-note">${esc(api, res.message || "")}</div>`;
  }

  // ---------------- 云同步（坚果云 WebDAV）----------------

  /** 配置和列表都只是读取；尚未配置时不发云端列表请求。 */
  function openCloud(api) {
    const s = ns(api);
    s.cloud = s.cloud || {};
    const c = s.cloud;
    c.open = true;
    if (!c.form) c.form = { user: "", password: "", remoteDir: "" };
    loadCloud(api, true);
  }

  function closeCloud(api) {
    const c = ns(api).cloud;
    if (c) {
      c.open = false;
      c.disconnectConfirm = false;
      if (c.form) c.form.password = "";
    }
    api.render();
  }

  async function loadCloud(api, first) {
    const s = ns(api);
    const c = s.cloud = s.cloud || {};
    if (c.loading || !c.open) { if (first && c.open) api.render(); return; }
    const epoch = c.epoch = (c.epoch || 0) + 1;
    if (first) {
      c.configReady = false;
      c.dirtyFields = new Set();
    }
    c.loading = true;
    api.render();
    try {
      const cfg = await api.rpc("saveCloudGetConfig");
      if (c.epoch !== epoch) return;
      if (!cfg?.ok) throw new Error(cfg?.message || "未能读取本机配置");
      c.cfg = cfg;
      c.configReady = true;
      c.form = c.form || { user: "", password: "", remoteDir: "" };
      const dirty = c.dirtyFields instanceof Set ? c.dirtyFields : new Set();
      if (!dirty.has("user")) c.form.user = cfg.user || "";
      if (!dirty.has("remoteDir")) c.form.remoteDir = cfg.remoteDir || "";
      if (first && !dirty.has("password")) c.form.password = "";
      if (cfg.configured && c.open) {
        const res = await api.rpc("saveCloudList");
        if (c.epoch !== epoch) return;
        c.list = res || { ok: false, message: "没有收到云端列表" };
      } else c.list = {};
    } catch (err) {
      if (c.epoch !== epoch) return;
      c.list = { ok: false, message: "读取失败：" + (err?.message || err) };
    } finally {
      if (c.epoch === epoch) {
        c.loading = false;
        if (c.open) api.render();
      }
    }
  }

  async function cloudDisconnect(api) {
    const c = ns(api).cloud;
    if (!c?.disconnectConfirm || !cloudBusyStart(api)) return;
    c.disconnectConfirm = false;
    c.epoch = (c.epoch || 0) + 1;
    c.loading = false;
    try {
      const res = await api.rpc("saveCloudDisconnect", {});
      if (!res?.ok || res.configured !== false || res.hasPassword !== false) throw new Error(res?.message || "未确认本机账号和密码均已清除");
      c.cfg = { ...res, user: "", remoteDir: "" };
      c.configReady = true;
      c.dirtyFields = new Set();
      c.form = { user: "", password: "", remoteDir: "" };
      c.list = {};
      api.showToast("已断开并清除本机云同步凭据；备份文件保持不变", "success");
    } catch (err) {
      api.showToast("断开失败：" + (err?.message || err), "error");
    } finally {
      c.busy = false;
      api.render();
    }
  }

  /** 云操作的统一收尾：提示 + 刷新列表 */
  function cloudFinish(api, res, fallbackOk, fallbackErr) {
    const s = ns(api);
    if (s.cloud) s.cloud.busy = false;
    const ok = res?.ok === true;
    const text = receipt(res, fallbackOk, fallbackErr);
    if (typeof api.showToast === "function") api.showToast(text, ok ? "ok" : "error");
    loadCloud(api, false);
    if (ok && typeof loadConfig === "function") loadConfig(api, true);
  }

  function cloudBusyStart(api) {
    const s = ns(api);
    s.cloud = s.cloud || {};
    if (s.cloud.busy) return false;
    s.cloud.busy = true;
    s.cloud.lastUpload = "";
    api.render();
    return true;
  }

  function cloudSaveCfg(api) {
    const s = ns(api);
    if (!s.cloud?.configReady) {
      if (typeof api.showToast === "function") api.showToast("正在读取本机云同步配置，请稍候完成后再保存", "info");
      return;
    }
    const f = (s.cloud && s.cloud.form) || {};
    if (!cloudBusyStart(api)) return;
    api.rpc("saveCloudSet", { user: f.user || "", password: f.password || "", remoteDir: f.remoteDir || "" })
      .then((res) => {
        if (res && res.ok) {
          if (s.cloud.form) s.cloud.form.password = "";
          s.cloud.dirtyFields = new Set();
        }
        cloudFinish(api, res, "设置已保存", "保存失败");
      })
      .catch((err) => {
        s.cloud.busy = false;
        if (typeof api.showToast === "function") api.showToast("保存失败：" + err, "error");
        api.render();
      });
  }

  function cloudTest(api) {
    if (!cloudBusyStart(api)) return;
    api.rpc("saveCloudTest")
      .then((res) => cloudFinish(api, res, "连接成功", "连接失败"))
      .catch((err) => {
        ns(api).cloud.busy = false;
        if (typeof api.showToast === "function") api.showToast("连接失败：" + err, "error");
        api.render();
      });
  }

  function cloudSyncAll(api) {
    if (!cloudBusyStart(api)) return;
    const c = ns(api).cloud;
    c.progress = "正在核对本地和云端备份…";
    api.render();
    let active = true, timer;
    async function poll() {
      try {
        const p = await api.rpc("saveCloudProgress");
        if (active && p?.text && p.text !== c.progress) {
          c.progress = p.text;
          if (c.open) api.render();
        }
      } catch { /* Summary still arrives via the original request. */ }
      if (active) timer = setTimeout(poll, 500);
    }
    timer = setTimeout(poll, 250);
    api.rpc("saveCloudSyncAll")
      .catch(() => ({ok:false,message:"连接中断，请刷新核对已上传的备份后再试。"}))
      .then(res => {
        active = false;
        clearTimeout(timer);
        c.progress = "";
        c.lastUpload = res?.message || "";
        cloudFinish(api,res,"上传完成","上传失败");
        if(c.open) api.render();
      });
  }

  function cloudUploadOne(api, key) {
    const parts = String(key || "").split("::");
    if (parts.length < 2 || !cloudBusyStart(api)) return;
    api.rpc("saveCloudUpload", { gameId: parts[0], backupId: parts[1] })
      .then((res) => cloudFinish(api, res, "已上传", "上传失败"))
      .catch((err) => {
        ns(api).cloud.busy = false;
        if (typeof api.showToast === "function") api.showToast("上传失败：" + err, "error");
        api.render();
      });
  }

  function cloudDownloadOne(api, key) {
    const parts = String(key || "").split("::");
    if (parts.length < 2 || !cloudBusyStart(api)) return;
    api.rpc("saveCloudDownload", { gameId: parts[0], backupId: parts[1] })
      .then((res) => cloudFinish(api, res, "已下载到本地", "下载失败"))
      .catch((err) => {
        ns(api).cloud.busy = false;
        if (typeof api.showToast === "function") api.showToast("下载失败：" + err, "error");
        api.render();
      });
  }

  /** 云端/待上传列表里的一行 */
  function cloudLine(api, item, direction) {
    const key = String(item.gameId) + "::" + String(item.id);
    const right = direction === "remote"
      ? item.existsLocal
        ? `<span class="save-cloud-tag">已在本地</span>`
        : `<button class="btn btn-sm btn-primary" data-save-cloud-dl="${esc(api, key)}" data-focusable="true">下载到本地</button>`
      : `<button class="btn btn-sm btn-primary" data-save-cloud-up="${esc(api, key)}" data-focusable="true">上传</button>`;
    return `
      <div class="save-cloud-row">
        <div class="save-cloud-row-main">
          <div class="save-cloud-row-title">${esc(api, item.gameTitle || item.gameId)}</div>
          <div class="save-cloud-row-meta">${fmtTime(item.createdAt)} · ${fmtBytes(item.sizeBytes)} · ${item.fileCount || 0} 个文件</div>
        </div>
        ${right}
      </div>`;
  }

  function cloudPanel(api) {
    const s = ns(api);
    const c = s.cloud;
    if (!c || !c.open) return "";
    const cfg = c.cfg || {};
    const list = c.list || {};
    const form = c.form || {};
    const remote = Array.isArray(list.remote) ? list.remote : [];
    const pending = Array.isArray(list.pending) ? list.pending : [];
    const busy = !!c.busy;
    const configured = !!cfg.configured;
    const msg = list.message || (c.loading ? "正在连接坚果云…" : "");
    const guideOpen = !!c.guideOpen;

    return `
      <div class="ac-modal-mask" data-dialog-key="save-cloud">
        <div class="ac-modal-backdrop" data-save-cloud-close="1"></div>
        <div class="ac-modal-box save-modal save-cloud-modal" role="dialog" aria-modal="true" aria-labelledby="saveCloudTitle">
          <div class="ac-modal-head">
            <div>
              <div class="ac-modal-title" id="saveCloudTitle">云同步 · 坚果云</div>
              <div class="ac-modal-sub">把备份传到坚果云；换电脑或重装后，在这里把云端存档拉回本地，再打开对应游戏点「一键还原」确认覆盖即可。</div>
            </div>
            <button class="ac-modal-x" data-save-cloud-close="1" data-focusable="true" aria-label="关闭">✕</button>
          </div>
          <div class="save-modal-body">
            <div class="save-section">
              <div class="save-section-title">坚果云账号</div>
              <div class="save-cloud-form">
                <label class="save-cloud-field">
                  <span>账号（邮箱）</span>
                  <input type="text" data-save-cloud-user="1" data-focusable="true" ${busy || (c.loading && !c.cfg) ? "disabled" : ""} value="${esc(api, form.user || "")}" placeholder="you@example.com" spellcheck="false" />
                </label>
                <label class="save-cloud-field">
                  <span>应用密码</span>
                  <input type="password" data-save-cloud-pass="1" data-focusable="true" ${busy || (c.loading && !c.cfg) ? "disabled" : ""} value="${esc(api, form.password || "")}" placeholder="${cfg.hasPassword ? "已保存，留空表示不修改" : "坚果云生成的「应用密码」"}" spellcheck="false" />
                </label>
                <label class="save-cloud-field">
                  <span>云端目录</span>
                  <input type="text" data-save-cloud-dir="1" data-focusable="true" ${busy || (c.loading && !c.cfg) ? "disabled" : ""} value="${esc(api, form.remoteDir || "")}" placeholder="MaxTool存档" spellcheck="false" />
                </label>
              </div>
              <div class="save-cloud-help">
                <div class="save-cloud-help-head">
                  <span>应用密码要单独生成，和登录密码不是一回事</span>
                  <button type="button" class="save-link" data-save-cloud-guide="1" data-focusable="true">${guideOpen ? "收起步骤 ▲" : "怎么拿？5 步 ▾"}</button>
                  <button type="button" class="save-link" data-save-cloud-open="1" data-focusable="true">打开坚果云 ↗</button>
                </div>
                ${guideOpen ? `<div class="save-cloud-help-body">
                  <ol class="save-cloud-steps">
                    <li>先下载安装坚果云<b>电脑客户端</b>并登录（网页端里找不到这个开关）。</li>
                    <li>打开客户端，点右上角<b>设置</b>。</li>
                    <li>找到 <b>第三方应用管理</b> → 点 <b>添加应用</b>。</li>
                    <li>名字随便填（例如 MaxTool），点 <b>生成密码</b>。</li>
                    <li>复制那串字符，粘到上面的「应用密码」框，再点「保存设置」。</li>
                  </ol>
                  <div class="save-cloud-help-note">官方说明 help.jianguoyun.com/?p=2064　·　单次上传上限 500 MB　·　免费版每 30 分钟最多 600 次请求（上传、下载、列目录都算）。</div>
                </div>` : ""}
              </div>
              <div class="save-cloud-actions">
                <button class="btn btn-sm btn-primary" data-save-cloud-save="1" data-focusable="true" ${busy || !c.configReady ? "disabled" : ""}>保存设置</button>
                <button class="btn btn-sm" data-save-cloud-test="1" data-focusable="true" ${busy || !configured ? "disabled" : ""}>测试连接</button>
                <button class="btn btn-sm" data-save-cloud-syncall="1" data-focusable="true" ${busy || !configured || pending.length === 0 ? "disabled" : ""}>全部上传</button>
                <button class="btn btn-sm" data-save-cloud-reload="1" data-focusable="true" ${busy || c.loading ? "disabled" : ""}>刷新</button>
                 ${cfg.configured || cfg.user || cfg.hasPassword ? `<button class="btn btn-sm" data-save-cloud-disconnect="1" data-focusable="true" data-i18n-en="Disconnect and clear local credentials" ${busy ? "disabled" : ""}>断开并清除本机凭据</button>` : ""}
               </div>
               ${c.disconnectConfirm ? `<div class="save-cloud-msg" role="group" aria-label="确认断开">
                 <p data-i18n-en="Only the account and app password stored on this PC will be cleared. Local backups and cloud files stay intact.">只清除这台电脑保存的账号和应用密码，不删除本地备份或云端文件。</p>
                 <div class="mt-ux-actions">
                   <button class="btn btn-sm" data-save-cloud-disconnect-cancel="1" data-focusable="true" data-i18n-en="Cancel">取消</button>
                   <button class="btn btn-sm btn-primary" data-save-cloud-disconnect-commit="1" data-focusable="true" data-i18n-en="Confirm disconnect">确认断开</button>
                 </div>
               </div>` : ""}
             </div>

             ${c.progress || c.lastUpload ? `<div class="save-cloud-msg" role="status">${esc(api,c.progress || c.lastUpload)}</div>` : ""}
             ${msg ? `<div class="save-cloud-msg${list.ok === false ? " is-err" : ""}">${esc(api, msg)}</div>` : ""}

            <div class="save-section">
              <div class="save-section-title">云端备份${remote.length ? `（${remote.length}）` : ""}</div>
              ${remote.length === 0
                ? `<div class="save-hint">${!configured ? "先填账号和应用密码，再点「保存设置」。" : list.ok === false ? "连不上云端，先按上面的提示修好账号密码。" : "云端还没有备份。"}</div>`
                : `<div class="save-cloud-list">${remote.map((it) => cloudLine(api, it, "remote")).join("")}</div>`}
            </div>

            <div class="save-section">
              <div class="save-section-title">本地还没上传${pending.length ? `（${pending.length}）` : ""}</div>
              ${pending.length === 0
                ? `<div class="save-hint">${!configured ? "先填账号和应用密码，再点「保存设置」。" : list.ok === false ? "连不上云端，暂时算不出哪些没传。" : "本地备份都已经在云端了。"}</div>`
                : `<div class="save-cloud-list">${pending.map((it) => cloudLine(api, it, "pending")).join("")}</div>`}
            </div>
          </div>
        </div>
      </div>`;
  }

  // ---------------- 渲染：单游戏弹窗 ----------------

  function modal(api) {
    const s = ns(api);
    const p = s.panel;
    if (!p) return "";

    const busy = !!(p.busy || s.busy || p.loading || !s.loaded || s.loading);
    const candidates = p.candidates || [];
    const selectedSet = new Set((p.selected || []).map(pathKey));
    const backups = p.backups || [];

    const candidateHtml = p.loading
      ? `<div class="save-empty-sub">正在探测常见存档位置…</div>`
      : (candidates.length === 0
        ? `<div class="save-empty-sub">没探测到。手动粘贴路径后点「添加」：常见位置在 文档\\My Games\\游戏名、%APPDATA%\\游戏名、Saved Games\\游戏名。</div>`
        : `<div class="save-cand-list">
            ${candidates.map((c) => {
              const checked = selectedSet.has(pathKey(c.path));
              // Steam userdata 里有很多目录只放云同步元数据（remotecache.vdf），不是真存档。
              const suspectCloud = String(c.source || "").indexOf("steam-userdata") >= 0 && c.probeState === "present" && Number.isInteger(c.fileCount) && c.fileCount > 0 && c.fileCount <= 8;
              return `
                <label class="save-cand ${checked ? "is-on" : ""} ${c.exists ? "" : "is-missing"}">
                  <input type="checkbox" ${checked ? "checked" : ""} data-save-cand="${esc(api, c.path)}" />
                  <span class="save-cand-body">
                    <span class="save-cand-path">${esc(api, c.path)}</span>
                    <span class="save-cand-meta">${esc(api, c.reason || "")} · ${esc(api, describeProbe(c))}${c.source ? ` · 来源 ${esc(api, c.source)}` : ""}${typeof c.score === "number" ? ` · 可信度 ${c.score}` : ""}</span>
                    ${suspectCloud ? `<span style="display:block;color:#e05c5c;font-size:11px;margin-top:2px;">疑似 Steam 云同步缓存（只有 vdf 之类的元数据），不是真存档，别勾这个。</span>` : ""}
                  </span>
                </label>`;
            }).join("")}
          </div>`);

    return `
      <div class="ac-modal-mask">
        <div class="ac-modal-backdrop" data-save-close="1"></div>
        <div class="ac-modal-box save-modal">
          <div class="ac-modal-head">
            <div>
              <div class="ac-modal-title">存档 · ${esc(api, p.title || p.gameId)}</div>
              <div class="ac-modal-sub">勾选要备份的目录；备份为 zip，还原前自动快照。</div>
            </div>
            <button class="ac-modal-x" data-save-close="1" data-focusable="true">✕</button>
          </div>

          <div class="save-modal-body">
            ${renderRestoreRecovery(s)}
            <div class="save-section">
              <div class="save-section-title">
                存档目录
                <button class="btn btn-sm" data-save-open-folder="${esc(api, p.gameId)}" data-focusable="true" ${selectedSet.size === 0 ? "disabled" : ""} title="在资源管理器中打开本机存档目录">打开存档目录</button>
              </div>
              ${candidateHtml}
              <div class="save-manual">
                <input type="text" class="save-manual-input" data-save-manual="1"
                       placeholder="手动粘贴完整路径，例如 C:\\Users\\你\\Documents\\My Games\\某游戏"
                       value="${esc(api, p.manualPath || "")}" spellcheck="false" />
                <button class="btn btn-sm" data-save-addpath="1" data-focusable="true">添加</button>
              </div>
              ${selectedSet.size > 0 ? `
                <div class="save-selected">
                  ${p.selected.map((path) => `<span class="save-path-chip is-selected">${esc(api, path)}<button class="save-chip-x" data-save-rmpath="${esc(api, path)}" data-focusable="true">✕</button></span>`).join("")}
                </div>` : `<div class="save-hint">还没选目录，备份会失败。</div>`}
            </div>

            <div class="save-section">
              <div class="save-section-title">自动备份（这个游戏）</div>
              <div class="save-auto-row">
                <label class="save-check"><input type="checkbox" data-save-auto-game="exit" ${p.autoBackupOnExit !== false ? "checked" : ""} /> 退出后自动备份</label>
                <label class="save-check"><input type="checkbox" data-save-auto-game="timed" ${p.autoTimedBackup ? "checked" : ""} /> 参与定时备份</label>
                <label class="save-check"><input type="checkbox" data-save-auto-game="watch" ${p.autoWatchBackup ? "checked" : ""} /> 参与变动后备份</label>
              </div>
              <div class="save-hint">三项都要先在「存档管理」页打开全局开关；勾完记得点右下角「保存配置」。</div>
            </div>

            <div class="save-section">
              <div class="save-section-title">
                备份历史
                <button class="btn btn-sm" data-save-import-game="${esc(api, p.gameId)}" data-focusable="true" ${busy ? "disabled" : ""} title="导入 .mtsave 存档包、云备份下载的 .zip 或普通存档压缩包到此游戏">导入备份包</button>
                <button class="btn btn-sm" data-save-refresh-backups="1" data-focusable="true">刷新</button>
              </div>
              ${p.backupsLoading ? `<div class="save-empty-sub" role="status">正在读取备份……</div>` : p.backupsError ? `<div class="save-empty-sub" role="alert">读取备份失败：${esc(api, p.backupsError)}。请点「刷新」重试。</div>` : backups.length === 0
                ? `<div class="save-empty-sub">还没有备份。</div>`
                : `<div class="save-bk-list">
                    ${backups.slice().sort((a, b) => {
                      const aPre = a.kind === "pre-restore" ? 1 : 0;
                      const bPre = b.kind === "pre-restore" ? 1 : 0;
                      return aPre - bPre;
                    }).map((b) => {
                      const isPre = b.kind === "pre-restore";
                      return `
                      <div class="save-bk-row${isPre ? " is-pre-restore" : ""}">
                        <div class="save-bk-main">
                          <span class="save-bk-time">${fmtTime(b.createdAt)}${isPre ? " · 防后悔旧档（还原前快照）" : ""}</span>
                          <span class="save-bk-meta">${b.kind === "auto" ? "自动备份 · " : isPre ? "仅用于出错回滚 · " : ""}${fmtBytes(b.sizeBytes)} · ${b.fileCount} 个文件${b.verifyOk === true ? " · 已校验通过" : b.verifyOk === false ? ` · 校验失败 ${b.verifyBad} 处` : ""}</span>
                        </div>
                        <div class="save-bk-actions">
                          <button class="btn btn-sm" data-save-verify="${esc(api, b.id)}" data-focusable="true">校验</button>
                          <button class="btn btn-sm${isPre ? "" : " btn-primary"}" data-save-restore="${esc(api, b.id)}" data-focusable="true" ${busy ? "disabled" : ""}>${isPre ? "回滚旧档" : "一键还原"}</button>
                          <button class="btn btn-sm" data-save-del="${esc(api, b.id)}" data-focusable="true">删除</button>
                        </div>
                      </div>`;
                    }).join("")}
                  </div>`}
            </div>

            ${p.message ? `<div class="save-hint">${esc(api, p.message)}</div>` : ""}
          </div>

          <div class="ac-modal-foot save-modal-foot">
            <span class="save-hint">只备份所选目录里的文件，不动游戏安装和系统。</span>
            <button class="btn btn-sm btn-primary" data-save-backup="${esc(api, p.gameId)}" data-focusable="true" ${busy || selectedSet.size === 0 ? "disabled" : ""}>
              ${busy ? "处理中…" : "立即备份"}
            </button>
            <button class="btn btn-sm btn-primary" data-save-savecfg="1" data-focusable="true" ${busy ? "disabled" : ""}>保存配置</button>
          </div>
        </div>
      </div>
    `;
  }

  // ---------------- 事件 ----------------

  let delegateBound = false;
  let currentApi = null;

  function toggleCandidate(api, path, on) {
    const s = ns(api);
    const p = s.panel;
    if (!p) return;
    const prior = (p.selected || []).filter(value => pathKey(value) !== pathKey(path));
    if (on) prior.push(path);
    p.selected = prior;
    api.render();
  }

  function addManualPath(api) {
    const s = ns(api);
    const p = s.panel;
    if (!p) return;
    const input = document.querySelector("[data-save-manual]");
    const raw = (input ? input.value : p.manualPath || "").trim();
    if (!raw) return;
    const set = new Set(p.selected || []);
    set.add(raw);
    p.selected = Array.from(set);
    p.manualPath = "";
    api.render();
  }

  function removePath(api, path) {
    const s = ns(api);
    const p = s.panel;
    if (!p) return;
    p.selected = (p.selected || []).filter((x) => x !== path);
    api.render();
  }

  function refreshPanelBackups(api) {
    const s = ns(api);
    const p = s.panel;
    if (!p) return;
    const request = p.backupsRequest = {};
    const isCurrent = () => s.panel === p && p.backupsRequest === request;
    p.backupsLoading = true;
    p.backupsError = "";
    api.render();
    return api.rpc("saveListBackups", { gameId: p.gameId })
      .then((res) => {
        if (!isCurrent()) return;
        if (res?.ok === false || !Array.isArray(res?.backups)) {
          throw new Error(res?.message || "未收到有效的备份列表");
        }
        p.backups = res.backups;
      })
      .catch((err) => {
        if (isCurrent()) p.backupsError = errText(err);
      })
      .finally(() => {
        if (!isCurrent()) return;
        p.backupsLoading = false;
        api.render();
      });
  }

  // ---------------- 扫描全部 ----------------

  function startScan(api, silent) {
    const s = ns(api);
    if (s.scan?.loading || s.scan?.busyAdd) return;
    const sc = s.scan = { loading: true, busyAdd: false, result: null, picked: new Set() };
    api.render();
    if (!silent) api.showToast("正在重新扫描全部游戏存档…", "info");
    api.rpc("saveScanAll", {})
      .then((res) => {
        if (s.scan !== sc) return;
        sc.loading = false;
        sc.result = res || null;
        // 只列出来不自动勾：扫描结果可能含 steam userdata 这类低价值路径，勾错了会备份错目录
        sc.picked = new Set();
        api.render();
      })
      .catch((err) => {
        if (s.scan !== sc) return;
        sc.loading = false;
        api.showToast("扫描失败：" + errText(err), "error");
        api.render();
      });
  }

  function closeScan(api) {
    const s = ns(api);
    s.scan = null;
    api.render();
  }

  /** 把勾选的路径按游戏分组，逐个 saveSetTarget 写入（串行，避免并发写配置）。传 onlyGameId 时只提交那一个游戏。 */
  function addScanned(api, onlyGameId) {
    const s = ns(api);
    const sc = s.scan;
    if (!sc || sc.loading || sc.busyAdd) return;
    const picked = sc.picked || new Set();
    if (picked.size === 0) {
      api.showToast("还没勾选任何路径", "info");
      return;
    }

    const res = sc.result;
    const games = res && Array.isArray(res.games) ? res.games : [];
    const titles = new Map();
    games.forEach((g) => titles.set(String(g.gameId), g.title || g.gameId));

    const group = new Map();
    picked.forEach((key) => {
      const idx = String(key).indexOf("::");
      if (idx < 0) return;
      const gameId = String(key).slice(0, idx);
      const path = String(key).slice(idx + 2);
      if (onlyGameId && gameId !== String(onlyGameId)) return;
      if (!group.has(gameId)) group.set(gameId, []);
      group.get(gameId).push(path);
    });

    if (group.size === 0) {
      api.showToast("这个游戏还没勾选任何路径", "info");
      return;
    }

    const addedIds = new Set(Array.from(group.keys()).map((x) => String(x)));
    const items = Array.from(group.entries());
    sc.busyAdd = true;
    api.render();

    let done = 0;
    let failed = 0;
    const okIds = new Set();
    const step = () => {
      if (items.length === 0) {
        // 只有加入成功的才从候选卡片里移除；失败的留着，让人看得见还能再点一次
        const sc2 = s.scan;
        if (!sc2 || !sc2.result) {
          s.scan = null;
          refreshAfterWrite(api, false);
          api.render();
          return;
        }
        const keep = (sc2.result.games || []).filter((g) => !okIds.has(String(g.gameId)));
        sc2.result.games = keep;
        const pk = sc2.picked || new Set();
        Array.from(pk).forEach((k) => {
          if (okIds.has(String(k).split("::")[0])) pk.delete(k);
        });
        sc2.busyAdd = false;
        if (keep.length === 0) s.scan = null;
        api.showToast(`已加入 ${done} 个游戏${failed ? `，${failed} 个失败` : ""}`, failed ? "error" : "success");
        refreshAfterWrite(api, false);
        api.render();
        return;
      }

      const [gameId, paths] = items.shift();
      api.rpc("saveSetTarget", {
        gameId: gameId,
        mergeScan: true,
        title: titles.get(gameId) || gameId,
        paths: paths,
        enabled: true,
        autoBackupOnExit: true,
        autoTimedBackup: false,
        autoWatchBackup: false
      })
        .then((r) => {
          if (r?.ok === true) { done++; okIds.add(String(gameId)); }
          else failed++;
          step();
        })
        .catch(() => {
          failed++;
          step();
        });
    };
    step();
  }

  function onDocumentClick(event) {
    const api = currentApi;
    if (!api) return;
    const target = event.target;
    if (!target || typeof target.closest !== "function") return;

    const openEl = target.closest("[data-save-open]");
    if (openEl) {
      event.stopPropagation();
      openPanel(api, openEl.getAttribute("data-save-open"));
      return;
    }

    if (target.closest("[data-save-scanall]")) {
      startScan(api, false);
      return;
    }

    const scanAddEl = target.closest("[data-save-scan-add]");
    if (scanAddEl) {
      addScanned(api, scanAddEl.getAttribute("data-save-scan-add") || "");
      return;
    }

    if (target.closest("[data-save-close]")) {
      closePanel(api);
      return;
    }

    if (target.closest("[data-save-recovery-retry]")) {
      void retryRestoreRecovery(api);
      return;
    }

    if (target.closest("[data-save-refresh]")) {
      loadConfig(api, true);
      return;
    }

    if (target.closest("[data-save-refresh-backups]")) {
      refreshPanelBackups(api);
      return;
    }

    const openFolderEl = target.closest("[data-save-open-folder]");
    if (openFolderEl) {
      const gameId = openFolderEl.getAttribute("data-save-open-folder") || ns(api).panel?.gameId || "";
      const firstPath = ns(api).panel?.selected?.[0] || "";
      api.rpc("saveOpenFolder", { gameId, path: firstPath })
        .then((res) => {
          if (res?.ok === false) api.showToast(res.message || "打开存档目录失败", "error");
        })
        .catch((err) => api.showToast("打开存档目录失败：" + errText(err), "error"));
      return;
    }

    if (target.closest("[data-save-limits]")) {
      saveLimits(api);
      return;
    }

    if (target.closest("[data-save-auto-save]")) {
      saveAuto(api);
      return;
    }

    if (target.closest("[data-save-pick-root]")) {
      pickBackupRoot(api);
      return;
    }

    if (target.closest("[data-save-reset-root]")) {
      resetBackupRoot(api);
      return;
    }

    if (target.closest("[data-save-cloud]")) {
      openCloud(api);
      return;
    }

    if (target.closest("[data-save-cloud-close]")) {
      closeCloud(api);
      return;
    }

    if (target.closest("[data-save-cloud-disconnect]")) {
      const cloud = ns(api).cloud;
      if (!cloud || cloud.busy) return;
      cloud.disconnectConfirm = true;
      api.render();
      document.querySelector("[data-save-cloud-disconnect-cancel]")?.focus({ preventScroll: true });
      return;
    }
    if (target.closest("[data-save-cloud-disconnect-cancel]")) {
      const cloud = ns(api).cloud;
      if (cloud) cloud.disconnectConfirm = false;
      api.render();
      document.querySelector("[data-save-cloud-disconnect]")?.focus({ preventScroll: true });
      return;
    }
    if (target.closest("[data-save-cloud-disconnect-commit]")) {
      void cloudDisconnect(api);
      return;
    }

    if (target.closest("[data-save-cloud-guide]")) {
      const st = ns(api);
      if (st.cloud) {
        st.cloud.guideOpen = !st.cloud.guideOpen;
        api.render();
      }
      return;
    }

    if (target.closest("[data-save-cloud-open]")) {
      api.showToast("正在用默认浏览器打开坚果云设置页…", "info");
      api.rpc("saveCloudOpen", {}).then((res) => {
        if (res && res.ok === false) {
          api.showToast(res.message || "打开浏览器失败。", "error");
        }
      }).catch(() => {
        api.showToast("打开浏览器失败。", "error");
      });
      return;
    }

    if (target.closest("[data-save-cloud-save]")) {
      cloudSaveCfg(api);
      return;
    }

    if (target.closest("[data-save-cloud-test]")) {
      cloudTest(api);
      return;
    }

    if (target.closest("[data-save-cloud-syncall]")) {
      cloudSyncAll(api);
      return;
    }

    if (target.closest("[data-save-cloud-reload]")) {
      loadCloud(api, false);
      return;
    }

    const cloudUp = target.closest("[data-save-cloud-up]");
    if (cloudUp) {
      cloudUploadOne(api, cloudUp.getAttribute("data-save-cloud-up"));
      return;
    }

    const cloudDl = target.closest("[data-save-cloud-dl]");
    if (cloudDl) {
      cloudDownloadOne(api, cloudDl.getAttribute("data-save-cloud-dl"));
      return;
    }

    const verifyEl = target.closest("[data-save-verify]");
    if (verifyEl) {
      const s = ns(api);
      const gameId = s.panel ? s.panel.gameId : "";
      if (gameId) verifyBackup(api, gameId, verifyEl.getAttribute("data-save-verify"));
      return;
    }

    if (target.closest("[data-save-addpath]")) {
      addManualPath(api);
      return;
    }

    if (target.closest("[data-save-savecfg]")) {
      saveTarget(api);
      return;
    }

    const importGameEl = target.closest("[data-save-import-game]");
    if (importGameEl) {
      importBundle(api, importGameEl.getAttribute("data-save-import-game") || "");
      return;
    }

    if (target.closest("[data-save-import]")) {
      importBundle(api, "");
      return;
    }

    const exportEl = target.closest("[data-save-export]");
    if (exportEl) {
      event.stopPropagation();
      exportBundle(api, exportEl.getAttribute("data-save-export"));
      return;
    }

    const bkEl = target.closest("[data-save-backup]");
    if (bkEl) {
      event.stopPropagation();
      createBackup(api, bkEl.getAttribute("data-save-backup"), "manual");
      return;
    }

    const restoreEl = target.closest("[data-save-restore]");
    if (restoreEl) {
      const s = ns(api);
      const gameId = s.panel ? s.panel.gameId : "";
      if (gameId) restoreBackup(api, gameId, restoreEl.getAttribute("data-save-restore"));
      return;
    }

    const delEl = target.closest("[data-save-del]");
    if (delEl) {
      const s = ns(api);
      const gameId = s.panel ? s.panel.gameId : "";
      if (gameId) deleteBackup(api, gameId, delEl.getAttribute("data-save-del"));
      return;
    }

    const rmEl = target.closest("[data-save-rmpath]");
    if (rmEl) {
      removePath(api, rmEl.getAttribute("data-save-rmpath"));
      return;
    }

    const rmTargetEl = target.closest("[data-save-remove]");
    if (rmTargetEl) {
      removeTarget(api, rmTargetEl.getAttribute("data-save-remove"));
      return;
    }
  }

  function onDocumentChange(event) {
    trackSettings(event.target);
    const target = event.target;
    if (!target || typeof target.closest !== "function") return;
    const api0 = currentApi;

    const pickEl = target.closest("[data-save-scan-pick]");
    if (pickEl) {
      if (!api0) return;
      const s1 = ns(api0);
      if (!s1.scan) return;
      if (!s1.scan.picked) s1.scan.picked = new Set();
      const key = pickEl.getAttribute("data-save-scan-pick");
      if (pickEl.checked) s1.scan.picked.add(key);
      else s1.scan.picked.delete(key);
      api0.render();
      return;
    }

    const autoEl = target.closest("[data-save-auto-game]");
    if (autoEl) {
      if (!api0) return;
      const s0 = ns(api0);
      if (!s0.panel) return;
      const kind = autoEl.getAttribute("data-save-auto-game");
      if (kind === "exit") s0.panel.autoBackupOnExit = !!autoEl.checked;
      else if (kind === "timed") s0.panel.autoTimedBackup = !!autoEl.checked;
      else if (kind === "watch") s0.panel.autoWatchBackup = !!autoEl.checked;
      return;
    }

    const candEl = target.closest("[data-save-cand]");
    if (!candEl) return;
    const api = currentApi;
    if (!api) return;
    toggleCandidate(api, candEl.getAttribute("data-save-cand"), !!candEl.checked);
  }

  function trackSettings(input) {
    if (!currentApi || !input?.closest?.(".save-settings")) return;
    const s = ns(currentApi);
    const attr = input.getAttributeNames().find(k => /^data-save-(max-|auto-)/.test(k));
    if (!attr) return;
    const group = attr.startsWith("data-save-max-") ? "limitDraft" : "autoDraft";
    (s[group] ||= {})[attr] = input.type === "checkbox" ? input.checked : input.value;
  }

  function onDocumentInput(event) {
    trackSettings(event.target);
    const target = event.target;
    if (!target || typeof target.closest !== "function") return;

    // 云同步表单：把输入同步进 state，避免 1Hz 重绘把刚打的字冲掉
    const cloudField =
      target.closest("[data-save-cloud-user]") ? "user" :
      target.closest("[data-save-cloud-pass]") ? "password" :
      target.closest("[data-save-cloud-dir]") ? "remoteDir" : "";
    if (cloudField) {
      const api0 = currentApi;
      if (!api0) return;
      const s0 = ns(api0);
      s0.cloud = s0.cloud || {};
      s0.cloud.form = s0.cloud.form || { user: "", password: "", remoteDir: "" };
      s0.cloud.form[cloudField] = target.value;
      if (!(s0.cloud.dirtyFields instanceof Set)) s0.cloud.dirtyFields = new Set();
      s0.cloud.dirtyFields.add(cloudField);
      return;
    }

    if (!target.closest("[data-save-manual]")) return;
    const api = currentApi;
    if (!api) return;
    // 1Hz 重绘会重建 DOM，先把输入同步进 state，重绘后 value 才不会退回旧值
    const s = ns(api);
    if (s.panel) s.panel.manualPath = target.value;
  }

  function onDocumentKeydown(event) {
    if (event.key !== "Enter") return;
    const target = event.target;
    if (!target || typeof target.closest !== "function") return;
    if (!target.closest("[data-save-manual]")) return;
    event.preventDefault();
    const api = currentApi;
    if (api) addManualPath(api);
  }

  function bind(api) {
    currentApi = api;
    if (!delegateBound) {
      delegateBound = true;
      document.addEventListener("click", onDocumentClick, true);
      document.addEventListener("change", onDocumentChange, true);
      document.addEventListener("input", onDocumentInput, true);
      document.addEventListener("keydown", onDocumentKeydown, true);
    }
    const s = ns(api);
    trackRestoreRoute(api, s);
    if (!s.loaded && !s.loading && !s.error) loadConfig(api);
    for (const [k,v] of Object.entries({...s.limitDraft, ...s.autoDraft})) {
      const el = document.querySelector(".save-settings [" + k + "]");
      if (el) el[el.type === "checkbox" ? "checked" : "value"] = v;
    }
    document.querySelectorAll(".save-settings input,.save-settings button").forEach(el => el.disabled = !s.loaded || s.loading);
    const input = document.querySelector("[data-save-manual]");
    if (input && s.panel && s.panel.manualPath && input.value !== s.panel.manualPath) {
      input.value = s.panel.manualPath;
    }
  }

  window.HZSave = {
    render: render,
    cardButton: cardButton,
    modal: modal,
    bind: bind,
    _ns: ns,
    _debug: {
      bound: () => delegateBound,
      openPanel: openPanel,
      api: () => currentApi
    }
  };
})();
