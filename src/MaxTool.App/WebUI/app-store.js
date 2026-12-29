(() => {
  "use strict";

  const CATEGORIES = [
    { id: "all", label: "全部" },
    { id: "drivers", label: "驱动硬件" },
    { id: "tools", label: "常用工具" },
    { id: "office", label: "办公效率" },
    { id: "social", label: "社交影音" },
    { id: "gaming", label: "游戏平台" },
    { id: "runtime", label: "运行库" },
    { id: "installed", label: "已安装" }
  ];

  const SOURCE_META = {
    winget: { label: "winget 官方", cls: "winget" },
    github: { label: "GitHub 镜像", cls: "github" },
    official: { label: "官网直链", cls: "official" }
  };

  const PRESETS = {
    fresh: ["7zip", "everything", "huorong", "wetype", "vc_redist", "vc_redist_x86"],
    office: ["wps", "wechat", "qq", "tencent_meeting", "baidu_netdisk"],
    drivers: ["amd_gpu", "amd_chipset", "ddu", "tbtool"],
    media: ["douyin", "bilibili", "potplayer", "netease", "qqmusic"],
    gaming: ["steam", "epic", "watttoolkit", "uu"]
  };

  const state = {
    loaded: false,
    loading: false,
    wingetAvailable: false,
    wingetVersion: "",
    downloadDir: "",
    apps: [],
    queue: [],
    category: "all",
    query: "",
    mode: "silent",
    selected: new Set(),
    drawerOpen: false,
    drawerCollapsed: false
  };

  let ctx = null;

  function esc(v) {
    return String(v ?? "").replace(/[&<>"']/g, (s) => ({
      "&": "&amp;", "<": "&lt;", ">": "&gt;", "\"": "&quot;", "'": "&#39;"
    }[s]));
  }

  function catLabel(id) {
    return CATEGORIES.find((c) => c.id === id)?.label || id;
  }

  function getFiltered() {
    const q = state.query.trim().toLowerCase();
    return state.apps.filter((a) => {
      if (state.category === "installed" && !a.installed) return false;
      if (state.category !== "all" && state.category !== "installed" && a.cat !== state.category) return false;
      if (q) {
        const hay = `${a.name} ${a.desc} ${a.source} ${a.id} ${a.wingetId || ""}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }

  function getCatCount(id) {
    if (id === "all") return state.apps.length;
    if (id === "installed") return state.apps.filter((a) => a.installed).length;
    return state.apps.filter((a) => a.cat === id).length;
  }

  function getTask(appId) {
    for (let i = state.queue.length - 1; i >= 0; i--) {
      if (state.queue[i].id === appId && state.queue[i].status !== "cancelled") return state.queue[i];
    }
    return null;
  }

  function notify(msg, kind = "info") {
    ctx?.toast?.(msg, kind);
  }

  function renderHtml() {
    const activeCnt = state.queue.filter((t) => t.status === "queued" || t.status === "downloading" || t.status === "installing").length;
    const doneCnt = state.queue.filter((t) => t.status === "done").length;
    const wingetText = state.wingetAvailable
      ? `winget ${state.wingetVersion || "就绪"} · 镜像加速已开`
      : "未检测到 winget · 将走直链/官网";
    const queueLabel = activeCnt > 0 ? `队列进行中 (${activeCnt})` : (doneCnt > 0 ? `已完成 ${doneCnt} 项` : "队列空闲");
    const dirShort = state.downloadDir || "默认下载目录";

    return `
      <div class="mt-store-wrap" id="mtStoreRoot">
        <div class="mt-store-head">
          <div class="mt-store-title">
            应用下载与自选安装
            <span class="mt-store-sub">优先直链 / GitHub 4 源镜像高速下载，失败自动切 winget 官方库兜底；驱动与工具箱自动拉起安装向导</span>
          </div>
          <div class="mt-store-meta">
            <span class="mt-store-pill ${state.wingetAvailable ? "is-ok" : ""}" id="storeWingetPill">
              <span class="mt-store-dot ${state.wingetAvailable ? "" : "warn"}"></span><span class="mt-store-winget-txt">${esc(wingetText)}</span>
            </span>
            <button type="button" class="mt-store-pill is-btn" id="storeQueuePill" data-focusable="true">${esc(queueLabel)}</button>
            <button type="button" class="mt-store-mini" id="storeRefreshBtn" data-focusable="true" title="重新扫描已安装状态">刷新</button>
          </div>
        </div>

        <section class="mt-store-toolbar">
          <div class="mt-store-row">
            <div class="mt-store-cats" id="storeCatGroup"></div>
            <div class="mt-store-search-tools">
              <div class="mt-store-search">
                <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><circle cx="11" cy="11" r="7"/><path d="m20 20-3.8-3.8"/></svg>
                <input id="storeSearchInput" type="text" placeholder="搜索软件名或用途，如 WPS、抖音、压缩、驱动" value="${esc(state.query)}" />
              </div>
              <div class="mt-store-seg" role="group" aria-label="安装模式">
                <button type="button" data-store-mode="silent" class="${state.mode === "silent" ? "is-active active" : ""}" data-focusable="true">静默一键装</button>
                <button type="button" data-store-mode="download" class="${state.mode === "download" ? "is-active active" : ""}" data-focusable="true">仅下安装包</button>
              </div>
            </div>
          </div>

          <div class="mt-store-div"></div>

          <div class="mt-store-row">
            <div class="mt-store-presets">
              <span style="font-size:11.5px;color:var(--mp-muted);">快捷勾选：</span>
              <button type="button" class="mt-store-mini" data-store-preset="fresh" data-focusable="true">装机必备 (6)</button>
              <button type="button" class="mt-store-mini" data-store-preset="office" data-focusable="true">办公全家桶 (5)</button>
              <button type="button" class="mt-store-mini" data-store-preset="drivers" data-focusable="true">驱动验机 (4)</button>
              <button type="button" class="mt-store-mini" data-store-preset="media" data-focusable="true">影音娱乐 (5)</button>
              <button type="button" class="mt-store-mini" data-store-preset="gaming" data-focusable="true">游戏平台 (4)</button>
              <button type="button" class="mt-store-mini" id="storeSelectVisible" data-focusable="true">全选当前</button>
              <button type="button" class="mt-store-mini" id="storeClearSel" data-focusable="true">清空勾选</button>
              <button type="button" class="mt-store-dir" id="storePickDir" data-focusable="true" title="点击修改下载目录">目录：<strong>${esc(dirShort)}</strong></button>
              <button type="button" class="mt-store-mini" id="storeOpenDir" data-focusable="true" title="打开下载目录">打开目录</button>
              <button type="button" class="mt-store-mini" id="storeAddCustom" data-focusable="true">+ 自定义添加</button>
            </div>
            <button type="button" class="btn-primary mt-store-install-all" id="storeInstallSelected" data-focusable="true" ${state.selected.size === 0 ? "disabled" : ""}>
              ${state.mode === "silent" ? `一键安装已选 (${state.selected.size})` : `一键下载已选 (${state.selected.size})`}
            </button>
          </div>
        </section>

        <div class="mt-store-grid" id="storeAppsGrid">
          ${state.loading && !state.loaded ? `<div class="mt-store-empty">正在读取软件清单与本机已安装状态...</div>` : ""}
        </div>
      </div>

      <aside class="mt-store-drawer ${state.drawerOpen && state.queue.length > 0 ? "" : "is-hidden"} ${state.drawerCollapsed ? "is-collapsed" : ""}" id="storeQueueDrawer">
        <div class="mt-store-drawer-head" id="storeQueueHead">
          <span id="storeQueueTitle">下载与安装队列</span>
          <div style="display:flex;gap:5px;">
            <button type="button" class="mt-store-mini" id="storeQueueClear" style="height:22px;padding:0 8px;">清已完成</button>
            <button type="button" class="mt-store-mini" id="storeQueueToggle" style="height:22px;padding:0 8px;">${state.drawerCollapsed ? "展开" : "收起"}</button>
          </div>
        </div>
        <div class="mt-store-drawer-list" id="storeQueueList"></div>
      </aside>

      <div class="mt-store-modal-bg is-hidden" id="storeAddModal">
        <div class="mt-store-modal" role="dialog" aria-modal="true" aria-labelledby="storeAddModalTitle">
          <div class="mt-store-modal-head">
            <strong id="storeAddModalTitle">自定义添加应用</strong>
            <button type="button" class="mt-store-mini" id="storeModalClose">关闭</button>
          </div>
          <div class="mt-store-modal-body">
            <label class="mt-store-field">软件名称 *<input id="storeNewName" type="text" placeholder="例如：Clash Verge、Telegram" /></label>
            <label class="mt-store-field">分类
              <select id="storeNewCat">
                <option value="tools">常用工具</option>
                <option value="office">办公效率</option>
                <option value="drivers">驱动硬件</option>
                <option value="social">社交影音</option>
                <option value="gaming">游戏平台</option>
                <option value="runtime">运行库</option>
              </select>
            </label>
            <label class="mt-store-field">来源
              <select id="storeNewSource">
                <option value="winget">winget 官方</option>
                <option value="github">GitHub 镜像</option>
                <option value="official">官网直链</option>
              </select>
            </label>
            <label class="mt-store-field">winget ID（可选）<input id="storeNewWingetId" type="text" placeholder="如：Valve.Steam" /></label>
            <label class="mt-store-field">直链或官网地址（可选）<input id="storeNewUrl" type="text" placeholder="https://..." /></label>
            <label class="mt-store-field">一句话说明<input id="storeNewDesc" type="text" placeholder="轻巧好用的常用工具" /></label>
          </div>
          <div class="mt-store-modal-foot">
            <button type="button" class="mt-store-mini" id="storeModalCancel">取消</button>
            <button type="button" class="btn-primary mt-store-act-btn" id="storeModalConfirm">添加到列表</button>
          </div>
        </div>
      </div>
    `;
  }

  function paintCategories(root) {
    const box = root.querySelector("#storeCatGroup");
    if (!box) return;
    box.innerHTML = CATEGORIES.map((c) => `
      <button type="button" class="mt-store-cat ${state.category === c.id ? "is-active active" : ""}" data-store-cat="${c.id}" data-focusable="true">
        ${c.label} <span class="mt-store-cat-cnt">${getCatCount(c.id)}</span>
      </button>
    `).join("");
    box.querySelectorAll("[data-store-cat]").forEach((btn) => {
      btn.addEventListener("click", () => {
        state.category = btn.dataset.storeCat;
        paintCategories(root);
        paintGrid(root);
      });
    });
  }

  function paintSelectedBtn(root) {
    const btn = root.querySelector("#storeInstallSelected");
    if (!btn) return;
    btn.disabled = state.selected.size === 0;
    btn.textContent = state.mode === "silent"
      ? `一键安装已选 (${state.selected.size})`
      : `一键下载已选 (${state.selected.size})`;
  }

  function paintGrid(root) {
    const grid = root.querySelector("#storeAppsGrid");
    if (!grid) return;
    if (!state.loaded && state.loading) {
      grid.innerHTML = `<div class="mt-store-empty">正在读取软件清单与本机已安装状态...</div>`;
      return;
    }
    const list = getFiltered();
    if (list.length === 0) {
      grid.innerHTML = `<div class="mt-store-empty">
        <div>没有找到匹配的软件</div>
        <button type="button" class="mt-store-mini" id="storeResetFilter">重置筛选</button>
      </div>`;
      grid.querySelector("#storeResetFilter")?.addEventListener("click", () => {
        state.query = "";
        state.category = "all";
        const inp = root.querySelector("#storeSearchInput");
        if (inp) inp.value = "";
        paintCategories(root);
        paintGrid(root);
      });
      return;
    }

    grid.innerHTML = list.map((app) => {
      const sel = state.selected.has(app.id);
      const task = getTask(app.id);
      const isRun = task && (task.status === "downloading" || task.status === "installing");
      const isQ = task && task.status === "queued";
      const isErr = task && task.status === "error";
      const src = SOURCE_META[app.source] || SOURCE_META.winget;

      let badge = "";
      if (isRun) badge = `<span class="mt-store-badge running">${task.status === "installing" ? "安装中" : "下载中"}</span>`;
      else if (isQ) badge = `<span class="mt-store-badge queued">排队中</span>`;
      else if (isErr) badge = `<span class="mt-store-badge error">失败</span>`;
      else if (app.installed) badge = `<span class="mt-store-badge installed">✓ 已安装</span>`;

      let prog = "";
      if (isRun || isQ || isErr) {
        const pct = task.progress || 0;
        const right = isQ ? "等待上一项完成" : (isErr ? "可重试" : `${pct}%${task.speed ? " · " + esc(task.speed) : ""}`);
        prog = `<div class="mt-store-prog-wrap">
          <div class="mt-store-prog-track"><div class="mt-store-prog-fill" style="width:${pct}%"></div></div>
          <div class="mt-store-prog-txt"><span>${esc(task.phaseText || "准备中")}</span><span>${right}</span></div>
        </div>`;
      }

      let actionBtn = "";
      if (task && task.status === "installing") {
        actionBtn = `<button type="button" class="mt-store-act-btn" disabled aria-disabled="true" title="正在安装中，为防损坏暂不支持中途强杀">安装中…</button>`;
      } else if (isRun || isQ) {
        actionBtn = `<button type="button" class="mt-store-act-btn" data-store-cancel="${esc(app.id)}" data-store-task="${esc(task.taskId)}">取消</button>`;
      } else if (app.installed) {
        actionBtn = `<button type="button" class="mt-store-act-btn" data-store-run="${esc(app.id)}">${state.mode === "silent" ? (app.interactiveOnly ? "下载向导" : "重装/更新") : "重新下载"}</button>`;
      } else {
        actionBtn = `<button type="button" class="btn-primary mt-store-act-btn" data-store-run="${esc(app.id)}">${state.mode === "silent" ? (app.interactiveOnly ? "下载并安装" : "安装") : "下载"}</button>`;
      }

      const delBtn = app.isCustom
        ? `<button type="button" class="mt-store-ico-btn" title="删除自定义应用" data-store-del="${esc(app.id)}">×</button>`
        : "";
      const linkBtn = app.url
        ? `<button type="button" class="mt-store-ico-btn" title="打开官网" data-store-url="${esc(app.url)}">↗</button>`
        : "";

      return `<article class="mt-store-card ${sel ? "is-selected" : ""}">
        <div class="mt-store-card-top">
          <input class="mt-store-check" type="checkbox" data-store-check="${esc(app.id)}" ${sel ? "checked" : ""} aria-label="勾选 ${esc(app.name)}" />
          <div class="mt-store-icon" style="background:${esc(app.color)}">${esc(app.abbr)}</div>
          <div class="mt-store-head-info">
            <div class="mt-store-name-row">
              <span class="mt-store-name">${esc(app.name)}</span>
              ${badge}
            </div>
            <div class="mt-store-card-meta">
              <span class="mt-store-src ${src.cls}">${src.label}</span>
              <span>${esc(app.version)}</span>
              <span>· ${esc(app.size)}</span>
            </div>
          </div>
        </div>
        <p class="mt-store-desc">${esc(app.desc)}</p>
        ${prog}
        <div class="mt-store-card-foot">
          <span class="mt-store-cat-lbl">${esc(catLabel(app.cat))}</span>
          <div class="mt-store-card-btns">
            ${delBtn}
            ${linkBtn}
            ${actionBtn}
          </div>
        </div>
      </article>`;
    }).join("");

    grid.querySelectorAll("[data-store-check]").forEach((cb) => {
      cb.addEventListener("change", () => {
        const id = cb.dataset.storeCheck;
        if (cb.checked) state.selected.add(id);
        else state.selected.delete(id);
        cb.closest(".mt-store-card")?.classList.toggle("is-selected", cb.checked);
        paintSelectedBtn(root);
      });
    });
    grid.querySelectorAll("[data-store-run]").forEach((btn) => {
      btn.addEventListener("click", () => enqueue([btn.dataset.storeRun]));
    });
    grid.querySelectorAll("[data-store-cancel]").forEach((btn) => {
      btn.addEventListener("click", () => cancelTask(btn.dataset.storeCancel, btn.dataset.storeTask));
    });
    grid.querySelectorAll("[data-store-del]").forEach((btn) => {
      btn.addEventListener("click", () => removeCustom(btn.dataset.storeDel));
    });
    grid.querySelectorAll("[data-store-url]").forEach((btn) => {
      btn.addEventListener("click", () => {
        const url = btn.dataset.storeUrl;
        if (url) ctx?.rpc?.("openExternalUrl", { url }).catch(() => window.open(url, "_blank"));
      });
    });
  }

  function paintQueue() {
    const root = document.getElementById("mtStoreRoot")?.parentElement;
    if (!root) return;
    const pill = root.querySelector("#storeQueuePill");
    const drawer = root.querySelector("#storeQueueDrawer");
    const title = root.querySelector("#storeQueueTitle");
    const listEl = root.querySelector("#storeQueueList");
    const activeCnt = state.queue.filter((t) => t.status === "queued" || t.status === "downloading" || t.status === "installing").length;
    const doneCnt = state.queue.filter((t) => t.status === "done").length;

    if (pill) {
      pill.textContent = activeCnt > 0 ? `队列进行中 (${activeCnt})` : (doneCnt > 0 ? `已完成 ${doneCnt} 项` : "队列空闲");
    }
    if (drawer) {
      drawer.classList.toggle("is-hidden", !state.drawerOpen || state.queue.length === 0);
      drawer.classList.toggle("is-collapsed", state.drawerCollapsed);
    }
    if (title) {
      title.textContent = activeCnt > 0
        ? `下载与安装队列 · 剩余 ${activeCnt} 项`
        : `下载与安装队列 · 已完成 ${doneCnt} 项`;
    }
    if (listEl) {
      listEl.innerHTML = state.queue.slice().reverse().map((t) => {
        const right = t.status === "manual" ? "待手动处理" : t.status === "done" ? (t.installedByTask ? "安装程序已结束" : "已下载")
          : t.status === "cancelled" ? "已取消" : t.status === "error" ? "失败" : String(t.progress || 0) + "%";
        return `<div class="mt-store-qitem">
          <div class="mt-store-qtop"><strong>${esc(t.name)}</strong><span>${esc(right)}</span></div>
          <div class="mt-store-prog-track"><div class="mt-store-prog-fill" style="width:${t.progress || 0}%"></div></div>
          <div class="mt-store-prog-txt"><span>${esc(t.phaseText || "")}</span><span>${t.status === "manual" ? "请手动继续" : t.mode === "silent" ? "安装任务" : "仅下载"}</span></div>
        </div>`;
      }).join("");
    }
  }

  let lastQueueRevision = 0, changeCount = 0, pendingRefresh = 0, catalogRead = 0, dirGeneration = 0;
  const seenInstalledTaskIds = new Set();
  function isInstallCompletedItem(t) {
    if (!t || t.status !== "done") return false;
    if (typeof t.installedByTask === "boolean") return t.installedByTask;
    return t.mode === "silent" && !String(t.speed || "").includes("下载");
  }
  function countInstallCompletedByApp(list) {
    const counts = new Map();
    if (!Array.isArray(list)) return counts;
    for (const item of list) {
      if (!item?.taskId && isInstallCompletedItem(item)) {
        const key = String(item.id || "");
        counts.set(key, (counts.get(key) || 0) + 1);
      }
    }
    return counts;
  }
  function acceptQueue(data, since = changeCount) {
    if (!Array.isArray(data?.queue)) return false;
    const rev = Number(data.queueRevision);
    if (Number.isFinite(rev) ? rev <= lastQueueRevision : since !== changeCount) return false;
    if (Number.isFinite(rev)) lastQueueRevision = rev;
    const prevCounts = countInstallCompletedByApp(state.queue);
    const nextCounts = countInstallCompletedByApp(data.queue);
    let finished = false;
    for (const item of data.queue) {
      if (!isInstallCompletedItem(item)) continue;
      if (item.taskId) {
        const tk = String(item.taskId);
        if (!seenInstalledTaskIds.has(tk)) {
          seenInstalledTaskIds.add(tk);
          finished = true;
        }
      }
    }
    for (const [appId, nextCnt] of nextCounts.entries()) {
      if (nextCnt > (prevCounts.get(appId) || 0)) finished = true;
    }
    state.queue = data.queue;
    changeCount++;
    if (finished) {
      clearTimeout(pendingRefresh);
      pendingRefresh = setTimeout(() => void refresh(true), 450);
    }
    return true;
  }
  async function refresh(force = false) {
    const ticket = ++catalogRead, since = changeCount, dirAtRequest = dirGeneration;
    if (!ctx?.rpc) return;
    state.loading = true;
    try {
      const res = await ctx.rpc("appStoreGetStatus", { force });
      if (ticket !== catalogRead) return;
      if (res?.ok) {
        state.wingetAvailable = !!res.wingetAvailable;
        state.wingetVersion = res.wingetVersion || "";
        if (dirAtRequest === dirGeneration && res.downloadDir) {
          state.downloadDir = res.downloadDir;
        }
        state.apps = Array.isArray(res.apps) ? res.apps : [];
        acceptQueue(res, since);
        state.loaded = true;
      }
    } catch (e) {
      notify("读取应用列表失败：" + (e?.message || e), "error");
    } finally {
      if (catalogRead === ticket) state.loading = false;
      const root = document.getElementById("mtStoreRoot")?.parentElement;
      if (root) {
        const wingetPill = root.querySelector("#storeWingetPill");
        if (wingetPill) {
          const wingetText = state.wingetAvailable
            ? `winget ${state.wingetVersion || "就绪"} · 镜像加速已开`
            : "未检测到 winget · 将走直链/官网";
          wingetPill.classList.toggle("is-ok", state.wingetAvailable);
          const dot = wingetPill.querySelector(".mt-store-dot");
          if (dot) dot.classList.toggle("warn", !state.wingetAvailable);
          const txt = wingetPill.querySelector(".mt-store-winget-txt");
          if (txt) txt.textContent = wingetText;
        }
        const dirEl = root.querySelector("#storePickDir strong");
        if (dirEl && state.downloadDir) dirEl.textContent = state.downloadDir;
        paintCategories(root);
        paintGrid(root);
        paintSelectedBtn(root);
        paintQueue();
      }
    }
  }

  async function enqueue(ids, batch = false) {
    if (!ctx?.rpc || !ids.length) return;
    try {
      const res = await ctx.rpc("appStoreEnqueue", { ids, mode: state.mode });
      if (!res?.ok) throw new Error(res?.message || "未收到确认");
      if (res.ok) {
        acceptQueue(res);
        const added = res.added ?? ids.length;
        if (batch) for (const id of res.addedIds ?? (added === ids.length ? ids : [])) state.selected.delete(id);
        state.drawerOpen = true;
        state.drawerCollapsed = false;
        notify(added ? "已加入队列（" + added + " 项）" : "已在队列中，未重复添加");
        const root = document.getElementById("mtStoreRoot")?.parentElement;
        if (root) { paintGrid(root); paintSelectedBtn(root); }
        paintQueue();
      }
    } catch (e) {
      notify("加入队列失败：" + (e?.message || e), "error");
    }
  }

  async function cancelTask(id, taskId) {
    if (!ctx?.rpc) return;
    try {
      const res = await ctx.rpc("appStoreCancel", { id, taskId });
      acceptQueue(res);
      if (res?.ok === false && res?.message) {
        notify(res.message, "warn");
      }
      const root = document.getElementById("mtStoreRoot")?.parentElement;
      if (root) paintGrid(root);
      paintQueue();
    } catch (e) {
      notify("取消失败：" + (e?.message || e), "error");
    }
  }

  async function removeCustom(id) {
    if (!ctx?.rpc) return;
    try {
      const res = await ctx.rpc("appStoreRemoveCustom", { id });
      if (res?.ok && Array.isArray(res.apps)) {
        state.apps = res.apps;
        state.selected.delete(id);
        const root = document.getElementById("mtStoreRoot")?.parentElement;
        if (root) { paintCategories(root); paintGrid(root); paintSelectedBtn(root); }
        notify("已移除自定义应用");
      }
    } catch (e) {
      notify("删除失败：" + (e?.message || e), "error");
    }
  }

  function bind(host, options) {
    ctx = options || ctx;
    if (!host) return;
    const root = host;
    if (!root.querySelector("#mtStoreRoot")) return;

    paintCategories(root);
    paintGrid(root);
    paintSelectedBtn(root);
    paintQueue();

    root.querySelector("#storeRefreshBtn")?.addEventListener("click", () => refresh(true));
    root.querySelector("#storeSearchInput")?.addEventListener("input", (e) => {
      state.query = e.target.value || "";
      paintGrid(root);
    });
    root.querySelectorAll("[data-store-mode]").forEach((btn) => {
      btn.addEventListener("click", () => {
        state.mode = btn.dataset.storeMode === "download" ? "download" : "silent";
        root.querySelectorAll("[data-store-mode]").forEach((b) => {
          const on = b.dataset.storeMode === state.mode;
          b.classList.toggle("is-active", on);
          b.classList.toggle("active", on);
        });
        paintSelectedBtn(root);
        paintGrid(root);
      });
    });
    root.querySelectorAll("[data-store-preset]").forEach((btn) => {
      btn.addEventListener("click", () => {
        const ids = PRESETS[btn.dataset.storePreset] || [];
        state.selected.clear();
        ids.forEach((id) => { if (state.apps.some((a) => a.id === id)) state.selected.add(id); });
        paintSelectedBtn(root);
        paintGrid(root);
        notify(`已勾选 ${state.selected.size} 项`);
      });
    });
    root.querySelector("#storeSelectVisible")?.addEventListener("click", () => {
      getFiltered().forEach((a) => state.selected.add(a.id));
      paintSelectedBtn(root);
      paintGrid(root);
    });
    root.querySelector("#storeClearSel")?.addEventListener("click", () => {
      state.selected.clear();
      paintSelectedBtn(root);
      paintGrid(root);
    });
    root.querySelector("#storeInstallSelected")?.addEventListener("click", () => {
      const ids = Array.from(state.selected);
      if (!ids.length) return;
      void enqueue(ids, true);
    });
    root.querySelector("#storePickDir")?.addEventListener("click", async () => {
      const pickGen = ++dirGeneration;
      try {
        const res = await ctx?.rpc?.("appStorePickDir", {});
        if (res?.ok && res.downloadDir) {
          dirGeneration = Math.max(dirGeneration, pickGen + 1);
          state.downloadDir = res.downloadDir;
          const el = root.querySelector("#storePickDir strong");
          if (el) el.textContent = res.downloadDir;
          notify("已更新下载目录");
        } else if (res && res.cancelled !== true && res.ok === false) {
          notify("更改下载目录失败：" + (res.message || "目录无效或无权限"));
        }
      } catch (err) {
        notify("更改下载目录失败：" + (err?.message || "桌面连接异常"));
      }
    });
    root.querySelector("#storeOpenDir")?.addEventListener("click", async () => {
      try {
        const res = await ctx?.rpc?.("appStoreOpenDir", {});
        if (res?.ok === false) {
          notify("打开下载目录失败：" + (res.message || "无法打开资源管理器"));
        }
      } catch (err) {
        notify("打开下载目录失败：" + (err?.message || "桌面连接异常"));
      }
    });
    root.querySelector("#storeQueuePill")?.addEventListener("click", () => {
      if (!state.queue.length) { notify("当前队列为空"); return; }
      state.drawerOpen = !state.drawerOpen;
      paintQueue();
    });
    root.querySelector("#storeQueueHead")?.addEventListener("click", () => {
      state.drawerCollapsed = !state.drawerCollapsed;
      const btn = root.querySelector("#storeQueueToggle");
      if (btn) btn.textContent = state.drawerCollapsed ? "展开" : "收起";
      paintQueue();
    });
    root.querySelector("#storeQueueToggle")?.addEventListener("click", (e) => {
      e.stopPropagation();
      state.drawerCollapsed = !state.drawerCollapsed;
      e.target.textContent = state.drawerCollapsed ? "展开" : "收起";
      paintQueue();
    });
    root.querySelector("#storeQueueClear")?.addEventListener("click", async (e) => {
      e.stopPropagation();
      const res = await ctx?.rpc?.("appStoreClearFinished", {});
      acceptQueue(res);
      if (!state.queue.length) state.drawerOpen = false;
      paintQueue();
      paintGrid(root);
    });

    const modal = root.querySelector("#storeAddModal");
    const closeModal = () => modal?.classList.add("is-hidden");
    root.querySelector("#storeAddCustom")?.addEventListener("click", () => modal?.classList.remove("is-hidden"));
    root.querySelector("#storeModalClose")?.addEventListener("click", closeModal);
    root.querySelector("#storeModalCancel")?.addEventListener("click", closeModal);
    modal?.addEventListener("click", (e) => { if (e.target === modal) closeModal(); });
    root.querySelector("#storeModalConfirm")?.addEventListener("click", async () => {
      const name = root.querySelector("#storeNewName")?.value.trim() || "";
      if (!name) { notify("请先填写软件名称", "error"); return; }
      const requestedSource=root.querySelector("#storeNewSource")?.value || "winget";
      if(requestedSource==="winget" ? !root.querySelector("#storeNewWingetId")?.value.trim() : !root.querySelector("#storeNewUrl")?.value.trim()){
        notify("请填写有效的软件包 ID 或 HTTPS 下载地址","error");return;
      }
      const res = await ctx?.rpc?.("appStoreAddCustom", {
        name,
        cat: root.querySelector("#storeNewCat")?.value || "tools",
        source: root.querySelector("#storeNewSource")?.value || "winget",
        wingetId: root.querySelector("#storeNewWingetId")?.value.trim() || "",
        url: root.querySelector("#storeNewUrl")?.value.trim() || "",
        desc: root.querySelector("#storeNewDesc")?.value.trim() || ""
      });
      if (res?.ok && Array.isArray(res.apps)) {
        state.apps = res.apps;
        closeModal();
        root.querySelector("#storeNewName").value = "";
        root.querySelector("#storeNewWingetId").value = "";
        root.querySelector("#storeNewUrl").value = "";
        root.querySelector("#storeNewDesc").value = "";
        state.category = "all";
        paintCategories(root);
        paintGrid(root);
        notify(`已添加自定义应用：${name}`);
      } else {
        notify(res?.message || "添加失败", "error");
      }
    });

    if (!state.loaded && !state.loading) void refresh(false);
  }

  function onQueueUpdate(data) {
    if (acceptQueue(data)) {
      const root = document.getElementById("mtStoreRoot")?.parentElement;
      if (root) paintGrid(root);
      paintQueue();
    }
  }

  window.MaxToolAppStore = { renderHtml, bind, onQueueUpdate, refresh };
})();
