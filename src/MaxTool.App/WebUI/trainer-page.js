/* ============================================================================
 * MaxTool · 风灵月影修改器页（FLiNG Trainer）
 * ----------------------------------------------------------------------------
 * 数据来源：flingtrainer.com 官网（后端 FlingTrainerService 抓取）
 * 只下载修改器 exe 并启动，不改游戏文件、不做内存注入。
 *
 * 对外接口（app.js 里调用）：
 *   window.HZTrainer.render(api, { game })  -> 页面 HTML（游戏配置与超分 → 风灵月影 子页签）
 *   window.HZTrainer.dockButton(api, game)  -> 动作区「一键注入风灵月影」按钮 HTML（控制台 + QAM 共用）
 *   window.HZTrainer.bind(api)              -> 每次重绘后绑定事件（内部去重）
 * ========================================================================= */
(function () {
  "use strict";

  const NS = "trainerPage";
  const PHASE_TEXT = {
    search: "搜索官网",
    resolve: "解析下载地址",
    download: "下载修改器",
    extract: "解压安装",
    launch: "启动修改器"
  };

  const BOLT_SVG = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><polygon points="13 2 3 14 12 14 11 22 21 10 12 10 13 2"/></svg>';

  let docBound = false;
  let currentApi = null;

  function ns(api) {
    if (!api || !api.state) return { installed: {}, hits: [], query: "", openPage: "", versions: {}, busy: null, dockBusy: null, error: "" };
    if (!api.state[NS]) {
      api.state[NS] = {
        installed: null,
        hits: [],
        query: "",
        searched: false,
        openPage: "",
        versions: {},
        busy: null,
        dockBusy: null,
        error: ""
      };
    }
    return api.state[NS];
  }

  function esc(api, value) {
    if (api && typeof api.esc === "function") return api.esc(value == null ? "" : String(value));
    return String(value == null ? "" : value).replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
  }

  // 给界面读数标序：较旧的窗口快照不能吞掉刚收到的同游戏安装／删除回执。
  function installedMap(api) {
    const t = ns(api), snap = api.state?.snapshot || {}, seq = snap.trainerReadSequence;
    if (snap.trainers && (Number.isSafeInteger(seq) ? seq >= (t.seenSeq ?? -1) : t.seenSeq == null)) {
      t.seenTrainers = snap.trainers;
      if (Number.isSafeInteger(seq)) t.seenSeq = seq;
    }
    const map = Object.assign(Object.create(null), t.seenTrainers || {});
    for (const [id, rec] of Object.entries(t.receipts || {})) {
      if (Number.isSafeInteger(rec.seq) && t.seenSeq > rec.seq) { delete t.receipts[id]; continue; }
      if (rec.value) map[id] = rec.value; else delete map[id];
    }
    return map;
  }
  function rememberReceipt(t, id, value, seq) {
    if (value && value.gameId !== id || !Number.isSafeInteger(seq)) return;
    const rec = (t.receipts ||= Object.create(null))[id];
    if (!rec || seq >= rec.seq) t.receipts[id] = {value, seq};
  }
  function sameView(api, gameId, epoch) {
    const t = ns(api);
    return (currentGame(api)?.id || "") === gameId && (t.pageEpoch || 0) === epoch;
  }
  function isConfirmedGame(game, api) {
    if (!game || typeof game.id !== "string" || !game.id) return false;
    const plat = String(game.platform || "").trim().toLowerCase();
    const lowId = game.id.toLowerCase();
    if (plat === "runningprocess" || lowId.startsWith("proc:") || lowId.startsWith("running:")) return false;
    const snap = api && api.state && api.state.snapshot;
    const games = Array.isArray(snap?.games) ? snap.games : [];
    if (games.some((g) => g && g.id === game.id && String(g.platform || "").trim().toLowerCase() !== "runningprocess" && !String(g.id || "").toLowerCase().startsWith("proc:"))) {
      return true;
    }
    const idState = snap?.runningGameIdentity;
    return idState?.state === "verified" && typeof idState.gameId === "string" && idState.gameId.toLowerCase() === lowId;
  }
  function gamesOf(api) {
    const snap = api && api.state && api.state.snapshot;
    if (snap && Array.isArray(snap.games)) return snap.games.filter((g) => isConfirmedGame(g, api));
    return [];
  }

  function hashHue(text) {
    const s = String(text || "");
    let h = 0;
    for (let i = 0; i < s.length; i++) h = (h * 31 + s.charCodeAt(i)) % 360;
    return h;
  }

  // 海报图：有 coverImageUrl 就画图，加载失败或无图就退回渐变字块，避免出现空洞。
  function posterMarkup(api, url, title, cls) {
    const hue = hashHue(title);
    const fallbackStyle = `background:linear-gradient(150deg,hsl(${hue},46%,28%),hsl(${(hue + 48) % 360},52%,16%))`;
    if (!url) {
      return `<div class="${cls} ${cls}-fallback" style="${fallbackStyle}"><span>${esc(api, title)}</span></div>`;
    }
    return `<img class="${cls}" src="${esc(api, url)}" alt="${esc(api, title)}" loading="lazy"
      onerror="this.style.display='none';var f=this.nextElementSibling;if(f)f.style.display='flex';" />
      <div class="${cls} ${cls}-fallback" style="display:none;${fallbackStyle}"><span>${esc(api, title)}</span></div>`;
  }

  function exeName(path) {
    const raw = String(path || "");
    const norm = raw.replace(/\\/g, "/");
    const idx = norm.lastIndexOf("/");
    return (idx >= 0 ? norm.slice(idx + 1) : norm).toLowerCase();
  }

  // 快捷侧栏/控制台拿到的可能是「运行中进程」的合成 id（running:xxxx），
  // 与 snapshot.games 里的条目 id 对不上，所以要按 id → 标题 → 主 exe 三级回退。
  function findGame(api, gameId, titleHint, exeHint) {
    const games = gamesOf(api);
    if (gameId) {
      const byId = games.find((g) => g && g.id === gameId);
      if (byId) return byId;
    }
    const wanted = String(titleHint || "").trim().toLowerCase();
    if (wanted) {
      const byTitle = games.find((g) => g && String(g.title || "").trim().toLowerCase() === wanted);
      if (byTitle) return byTitle;
    }
    const exe = String(exeHint || "").trim().toLowerCase();
    if (exe) {
      const byExe = games.find((g) => g && exeName(g.mainExecutablePath) === exe);
      if (byExe) return byExe;
    }
    return null;
  }

  function errText(err) {
    return (err && err.message) ? err.message : String(err || "操作失败");
  }

  function fmtPercent(v) {
    const n = Number(v);
    if (!isFinite(n) || n <= 0) return 0;
    return Math.min(100, Math.round(n * 10) / 10);
  }

  function phaseLabel(d) {
    const name = PHASE_TEXT[d.phase] || "处理中";
    if (d.phase === "download" && d.bytesTotal) {
      const mb = (n) => (n / 1048576).toFixed(1);
      return `${name} ${mb(d.bytesReceived || 0)} / ${mb(d.bytesTotal)} MB`;
    }
    return d.message ? `${name} · ${d.message}` : name;
  }

  // ------------------------------------------------------------------ render

  function renderProgressStrip(t) {
    const busy = t.busy?.gameId === t.pageGameId ? t.busy : null;
    const pct = busy ? fmtPercent(busy.percent) : 0;
    return `
      <div class="trn-progress-wrap" data-trn-progress-wrap ${busy ? "" : "hidden"}>
        <div class="trn-progress"><div class="trn-progress-fill" data-trn-progress-fill style="width:${pct}%"></div></div>
        <div class="trn-progress-text" data-trn-progress-text>${busy ? esc(null, phaseLabel(busy)) : ""}</div>
      </div>`;
  }

  function renderHitRows(api, t) {
    if (!t.searched) return "";
    if (!t.hits.length) {
      return `<div class="trn-empty trn-empty-search"><span class="trn-empty-title">没有搜到</span><span class="trn-empty-sub">换一个英文名，或去掉副标题再试</span></div>`;
    }
    return t.hits.map((hit, index) => {
      const open = t.openPage === hit.link;
      const versions = t.versions[hit.link] || [];
      const rows = open
        ? (versions.length
          ? versions.map((v, vi) => `
              <div class="cw-row trn-version-row">
                <div class="cw-row-copy">
                  <span class="cw-row-title">${esc(api, v.versionLabel || v.fileName)}</span>
                  <span class="cw-row-sub">${esc(api, v.dateAdded)} · ${esc(api, v.sizeText || "")}</span>
                </div>
                <button class="btn btn-sm" data-trn-dl="${vi}" data-trn-link="${esc(api, hit.link)}" ${t.busy ? "disabled" : ""}>下载此版本</button>
              </div>`).join("")
          : `<div class="cw-row"><div class="cw-row-copy"><span class="cw-row-sub">${t.resolving ? "正在解析版本…" : "没有可用版本，请收起后重试"}</span></div></div>`)
        : "";
      return `
        <div class="cw-row trn-hit-row">
          <div class="trn-hit">
            ${posterMarkup(api, "", hit.title, "trn-hit-thumb")}
            <div class="cw-row-copy">
              <span class="cw-row-title">${esc(api, hit.title)}</span>
              <span class="cw-row-sub">更新于 ${esc(api, hit.updated || "未知")}${open ? ` · ${versions.length} 个版本` : ""}</span>
            </div>
          </div>
          <button class="btn btn-sm" data-trn-hit="${esc(api, hit.link)}">${open ? "收起" : "查看版本"}</button>
        </div>
        ${rows}`;
    }).join("");
  }

  function render(api, opts) {
    const rawGame = (opts && opts.game) || null;
    const game = isConfirmedGame(rawGame, api) ? rawGame : null;
    const t = ns(api);
    const map = installedMap(api);
    const info = game ? map[game.id] : null;
    const id = game?.id || "";
    const busy = !!id && (t.busy?.gameId === id || t.launching === id || t.deleting === id);
    if (id !== t.pageGameId) {
      t.pageGameId = id;
      t.pageEpoch = (t.pageEpoch || 0) + 1;
      t.searchToken = t.versionToken = null;
      t.deletePrompt = null;
      Object.assign(t, {query:"", hits:[], searched:false, openPage:"", versions:{}, error:"", resolving:false});
    }

    const stateText = busy ? "处理中" : (info ? "本地已就绪" : "未下载");
    const stateClass = busy ? "busy" : (info ? "live" : "warn");

    const currentCard = game
      ? `
        <div class="trn-current">
          ${posterMarkup(api, game.coverImageUrl, game.title, "trn-cover")}
          <div class="trn-current-body">
            <div class="trn-current-copy">
              <span class="trn-current-title">${esc(api, game.title)}</span>
              <span class="trn-current-sub">${info ? `${esc(api, info.versionName)} · ${esc(api, info.trainerTitle)}` : "本地还没有这个游戏的修改器。下方主按钮会下载后尝试启动。"}</span>
            </div>
            <div class="trn-current-meta">
              ${game.mainExecutablePath ? `<span class="trn-chip">${esc(api, exeName(game.mainExecutablePath))}</span>` : ""}
              ${game.engine ? `<span class="trn-chip">${esc(api, game.engine)}</span>` : ""}
              ${info ? `<span class="trn-chip live">修改器已就绪</span>` : `<span class="trn-chip">修改器未下载</span>`}
            </div>
          </div>
        </div>
        <div class="trn-actions">
          <button class="btn btn-primary trn-primary" ${info ? "data-trn-launch" : "data-trn-oneclick"}="${esc(api, game.id)}" data-focusable="true" ${busy ? "disabled" : ""}>
            <span class="trn-primary-ico">${BOLT_SVG}</span><span>${t.launching === game.id ? "正在启动…" : info ? "启动修改器" : "下载并启动修改器"}</span>
          </button>
          <div class="trn-secondary">
            <button class="btn btn-sm" data-trn-folder="${esc(api, game.id)}" ${!info ? "disabled" : ""}>打开目录</button>
            <button class="btn btn-sm" data-trn-page="${esc(api, game.id)}" ${!info ? "disabled" : ""}>官网页面</button>
          </div>
          <button class="btn btn-sm btn-danger-soft trn-uninstall" data-trn-uninstall="${esc(api, game.id)}" ${!info || busy ? "disabled" : ""}>${t.deleting === game.id ? "正在删除…" : "删除本地文件"}</button>
        </div>
        ${renderProgressStrip(t)}`
      : `
        <div class="trn-empty">
          <span class="trn-empty-title">${api.state.snapshot?.libraryStatus === "loading" ? "正在读取游戏库" : "未选择游戏"}</span>
          <span class="trn-empty-sub">${esc(api, api.state.snapshot?.libraryStatus === "loading"
            ? "正在读取游戏库，也可以先用下方搜索框"
            : "先在「游戏海报库」选中一个游戏，或用下面的搜索框直接找")}</span>
        </div>
        ${renderProgressStrip(t)}`;

    const installed = installedMap(api);
    // 整排顺序固定（按游戏库原顺序），当前游戏也留在里面只加选中框，
    // 否则每点一张图，被点的消失、原目标插回前排，整排会跳。
    const libGames = gamesOf(api).filter((g) => g && g.id).slice(0, 12);
    const curId = game ? game.id : "";
    const libraryCard = libGames.length
      ? `
        <div class="hh-card trn-card">
          <div class="hh-card-head">
            <span class="hh-card-title">游戏库</span>
            <span class="trn-card-sub">点海报把目标换成那个游戏</span>
          </div>
          <div class="trn-lib">
            ${libGames.map((g) => {
              const isCur = g.id === curId;
              return `
              <button class="trn-lib-item ${isCur ? "is-current" : ""}" data-trn-pick="${esc(api, g.id)}" data-focusable="true" title="${esc(api, g.title)}"${isCur ? ' aria-current="true"' : ""}>
                ${posterMarkup(api, g.coverImageUrl, g.title, "trn-lib-cover")}
                <span class="trn-lib-title">${esc(api, g.title)}</span>
                ${installed[g.id] ? `<span class="trn-lib-dot" aria-label="已装修改器"></span>` : ""}
              </button>`;
            }).join("")}
          </div>
        </div>`
      : "";

    return `
      <div class="trn-page">
        <div class="hh-card trn-card">
          <div class="hh-card-head">
            <span class="hh-card-title">风灵月影修改器</span>
            <span class="trn-head-right">
              <span class="trn-source">flingtrainer.com</span>
              <span class="hh-card-badge trn-badge ${stateClass}">${stateText}</span>
            </span>
          </div>
          ${currentCard}
        </div>

        ${libraryCard}

        <div class="hh-card trn-card">
          <div class="hh-card-head">
            <span class="hh-card-title">搜索官网</span>
            <span class="trn-card-sub">按游戏英文名找修改器</span>
          </div>
          <div class="trn-search">
            <input class="trn-input" data-trn-query type="text" placeholder="${game ? esc(api, game.title) : "输入游戏英文名，例如 Cyberpunk 2077"}" value="${esc(api, t.query)}" />
            <button class="btn btn-primary trn-search-btn" data-trn-search="1" ${busy ? "disabled" : ""}>搜索</button>
          </div>
          ${t.error ? `<div class="trn-error-row"><span class="trn-error">${esc(api, t.error)}</span></div>` : ""}
          <div class="trn-results">${renderHitRows(api, t)}</div>
        </div>

        <div class="hh-card trn-card">
          <div class="hh-card-head">
            <span class="hh-card-title">使用说明</span>
          </div>
          <div class="trn-tips">
            <div class="trn-tip"><span class="trn-tip-dot"></span><span data-i18n-en="The main download button attempts to start the trainer after downloading.">主按钮「下载并启动修改器」下载完成后会尝试启动，不用再点一次。</span></div>
            <div class="trn-tip"><span class="trn-tip-dot"></span><span data-i18n-en="To download without starting, use “Download this version” in a search result.">只想下载、不启动：用搜索结果里的「下载此版本」。</span></div>
            <div class="trn-tip"><span class="trn-tip-dot"></span><span>「删除本地文件」只清理本机下载的修改器，不会动游戏本体和存档。</span></div>
          </div>
        </div>

        <div class="trn-note">
          修改器来自风灵月影官网（flingtrainer.com），只下载 exe 到本地并单独启动，不修改游戏文件、不做内存注入。
        </div>
        ${t.deletePrompt ? renderDeleteConfirm(api, t.deletePrompt, t.deleting) : ""}
      </div>`;
  }

  function renderDeleteConfirm(api, game, busy) {
    return `<div class="ac-modal-mask" data-dialog-key="trainer-delete">
      <div class="ac-modal-backdrop" data-trn-delete-cancel></div>
      <section class="ac-modal-box" role="dialog" aria-modal="true" aria-labelledby="trainerDeleteTitle">
        <div class="ac-modal-head"><span id="trainerDeleteTitle" data-i18n-en="Delete trainer files">删除本地修改器文件</span>
          <button class="ac-modal-x" type="button" data-trn-delete-cancel data-focusable="true" aria-label="取消">×</button></div>
        <p><strong>${esc(api, game.title || game.id)}</strong></p>
        <p data-i18n-en="This only removes the downloaded trainer files, not the game or saves.">只删除这款修改器的本地文件，不动游戏和存档。</p>
        <div class="mt-ux-actions">
          <button class="btn" type="button" data-dialog-default data-trn-delete-cancel data-focusable="true" data-i18n-en="Cancel">取消</button>
          <button class="btn btn-primary" type="button" data-trn-delete-commit data-focusable="true" data-i18n-en="Confirm delete" ${busy ? "disabled" : ""}>确认删除</button>
        </div>
      </section>
    </div>`;
  }

  function dockButton(api, game) {
    const t = ns(api);
    const map = installedMap(api);
    const candidate = game ? (findGame(api, game.id, game.title, exeName(game.mainExecutablePath)) || game) : null;
    const resolved = isConfirmedGame(candidate, api) ? candidate : null;
    const rid = resolved ? resolved.id : "";
    const info = rid ? map[rid] : null;
    const busy = !!(rid && (t.dockBusy?.gameId === rid || t.launching === rid || t.deleting === rid));
    const pct = busy ? Math.max(2, fmtPercent(t.dockBusy?.percent)) : 0;
    const label = busy
      ? (t.launching === rid ? "正在启动…" : t.deleting === rid ? "正在删除…" : phaseLabel(t.dockBusy))
      : (info ? "启动风灵月影修改器" : "下载并启动风灵月影修改器");
    return `
      <button id="btnTrainerOneClick" class="btn trn-dock ${busy ? "is-running" : ""}" data-focusable="true"
              data-trn-dock="${rid ? esc(api, rid) : ""}"
              data-trn-dock-title="${resolved ? esc(api, resolved.title || "") : ""}"
              data-trn-dock-exe="${resolved ? esc(api, exeName(resolved.mainExecutablePath)) : ""}" ${!resolved || busy ? "disabled" : ""}>
        <span class="trn-dock-ico">${BOLT_SVG}</span>
        <span class="trn-dock-label" data-trn-dock-label>${esc(api, label)}</span>
        <span class="trn-dock-bar" aria-hidden="true"><span class="trn-dock-fill" data-trn-dock-fill style="width:${pct}%"></span></span>
      </button>`;
  }

  // ------------------------------------------------------------- progress UI

  function paintProgress(data, onPage) {
    const fill = document.querySelector("[data-trn-progress-fill]");
    const text = document.querySelector("[data-trn-progress-text]");
    const wrap = document.querySelector("[data-trn-progress-wrap]");
    if (onPage && wrap) wrap.hidden = false;
    if (onPage && fill) fill.style.width = `${fmtPercent(data.percent)}%`;
    if (onPage && text) text.textContent = phaseLabel(data);

    const dockBtn = document.querySelector("[data-trn-dock]");
    if (dockBtn && data.gameId && dockBtn.getAttribute("data-trn-dock") !== data.gameId) return;
    const dockFill = document.querySelector("[data-trn-dock-fill]");
    const dockLabel = document.querySelector("[data-trn-dock-label]");
    if (dockFill) dockFill.style.width = `${Math.max(2, fmtPercent(data.percent))}%`;
    if (dockLabel) dockLabel.textContent = phaseLabel(data);
  }

  function endProgress(api, operationId) {
    const t = ns(api);
    if (t.busy?.operationId !== operationId) return;
    t.busy = null;
    t.dockBusy = null;
    if (api && typeof api.render === "function") api.render();
  }

  function ensureHostListener() {
    if (docBound) return;
    docBound = true;
    if (window.chrome && window.chrome.webview && typeof window.chrome.webview.addEventListener === "function") {
      window.chrome.webview.addEventListener("message", (event) => {
        const msg = event.data;
        if (!msg || msg.type !== "event" || msg.eventName !== "trainerProgress" || !msg.data) return;
        const data = msg.data;
        const api = currentApi;
        if (!api) return;
        const t = ns(api), busy = t.busy;
        if (!busy || !data.operationId || busy.operationId !== data.operationId || busy.gameId !== data.gameId) return;
        t.busy = t.dockBusy = Object.assign({}, busy, data);
        paintProgress(data, sameView(api, busy.gameId, busy.pageEpoch));
      });
    }
  }

  // ----------------------------------------------------------------- actions

  function setBusy(api, game, phase, message) {
    const t = ns(api);
    const operationId = window.crypto?.randomUUID?.() || (Date.now().toString(36) + "-" + Math.random().toString(36).slice(2));
    const payload = { operationId, pageEpoch:t.pageEpoch || 0, gameId: game ? game.id : "", phase: phase || "search", percent: 0, message: message || "" };
    t.busy = payload;
    t.dockBusy = payload;
    t.error = "";
    if (api && typeof api.render === "function") api.render();
    return payload;
  }

  function search(api, query) {
    const t = ns(api);
    const q = (query || t.query || "").trim();
    if (!q) {
      api.showToast("先输入游戏名", "info");
      return;
    }
    const token = t.searchToken = {};
    const gameId = t.pageGameId;
    const stale = () => token !== t.searchToken || gameId !== (currentGame(api)?.id || "");
    t.versionToken = null;
    t.hits = [];
    t.openPage = "";
    t.searched = false;
    t.query = q;
    t.error = "";
    api.render();
    api.rpc("trainerSearch", { query: q })
      .then((res) => {
        if (stale()) return;
        t.hits = (res && res.hits) || [];
        t.searched = true;
        t.openPage = "";
        api.render();
        if (!t.hits.length) api.showToast("官网没有搜到，换个英文名试试", "info");
      })
      .catch((err) => {
        if (stale()) return;
        t.searched = true;
        t.hits = [];
        t.error = errText(err);
        api.render();
        api.showToast(errText(err), "error");
      });
  }

  function openVersions(api, link) {
    const t = ns(api);
    const token = t.versionToken = {};
    if (t.openPage === link) {
      t.openPage = "";
      api.render();
      return;
    }
    t.openPage = link;
    t.resolving = true;
    t.versions[link] = [];
    api.render();
    api.rpc("trainerVersions", { pageUrl: link })
      .then((res) => {
        if (token !== t.versionToken) return;
        t.resolving = false;
        t.versions[link] = (res && res.versions) || [];
        api.render();
        if (!t.versions[link].length) api.showToast("这个页面没有解析到可下载版本", "error");
      })
      .catch((err) => {
        if (token !== t.versionToken) return;
        t.resolving = false;
        t.versions[link] = [];
        api.render();
        api.showToast(errText(err), "error");
      });
  }

  function installVersion(api, game, link, index) {
    const t = ns(api);
    if (t.busy || t.launching || t.deleting) {
      api.showToast("正在下载或处理中，请稍候", "info");
      return;
    }
    const version = (t.versions[link] || [])[index];
    if (!game || !version || game.id !== t.pageGameId || game.id !== currentGame(api)?.id || t.openPage !== link) {
      api.showToast("先选中游戏，再点下载", "info");
      return;
    }
    const job = setBusy(api, game, "resolve", version.fileName);
    return api.rpc("trainerInstall", { uiOperationId:job.operationId, gameId: game.id, pageUrl: link, fileName: version.fileName })
      .then((res) => {
        if (!res?.ok) throw new Error(res?.message || "没有确认下载完成");
        const info = res && res.info;
        if (info) rememberReceipt(t, game.id, info, res.trainerReceiptSequence);
        if (!sameView(api, game.id, job.pageEpoch)) return;
        api.showToast((res && res.message) || "已下载", "success");
      })
      .catch((err) => {
        if (!sameView(api, game.id, job.pageEpoch)) return;
        t.error = errText(err);
        api.showToast(errText(err), "error");
      })
      .then(() => endProgress(api, job.operationId));
  }

  function oneClick(api, game) {
    const t = ns(api);
    if (!isConfirmedGame(game, api)) {
      api.showToast("这个程序尚未确认为游戏，请先在「游戏海报库」里添加并选中游戏", "info");
      return;
    }
    if (t.busy || t.launching || t.deleting) return;
    const job = setBusy(api, game, "search", game.title);
    return api.rpc("trainerOneClick", { uiOperationId:job.operationId, gameId: game.id })
      .then((res) => {
        if (!res?.ok || res.launched === false) throw new Error(res?.message || "未确认修改器已启动");
        const info = res && res.info;
        if (info) rememberReceipt(t, game.id, info, res.trainerReceiptSequence);
        if (!sameView(api, game.id, job.pageEpoch)) return;
        api.showToast((res && res.message) || "已启动修改器", "success");
      })
      .catch((err) => {
        if (!sameView(api, game.id, job.pageEpoch)) return;
        t.error = errText(err);
        api.showToast(errText(err), "error");
      })
      .then(() => endProgress(api, job.operationId));
  }

  function pickGame(api, gameId) {
    if (!gameId) return;
    const cur = currentGame(api);
    if (cur && cur.id === gameId) return;
    const t = ns(api);
    t.searchToken = t.versionToken = null;
    api.rpc("selectRunningFallback", { gameId: gameId })
      .then(() => {
        t.query = "";
        t.hits = [];
        t.searched = false;
        t.openPage = "";
        t.versions = {};
        t.error = "";
        api.render();
      })
      .catch((err) => api.showToast(errText(err), "error"));
  }

  function launch(api, game) {
    const t = ns(api);
    if (!isConfirmedGame(game, api) || t.busy || t.launching || t.deleting) return;
    const pageEpoch = t.pageEpoch || 0;
    t.launching = game.id;
    api.render();
    return api.rpc("trainerLaunch", { gameId: game.id })
      .then((res) => {
        if (!res?.ok) throw new Error(res?.message || "未确认修改器已启动");
        if (sameView(api, game.id, pageEpoch)) api.showToast(res.message || "已启动", "success");
      })
      .catch((err) => { if (sameView(api, game.id, pageEpoch)) api.showToast(errText(err), "error"); })
      .finally(() => {
        t.launching = null;
        api.render();
      });
  }

  function openFolder(api, game) {
    if (!game) return;
    api.rpc("trainerOpenFolder", { gameId: game.id })
      .then((res) => api.showToast(`已打开 ${(res && res.path) || "目录"}`, "info"))
      .catch((err) => api.showToast(errText(err), "error"));
  }

  function openPage(api, game) {
    const t = ns(api);
    const info = game ? installedMap(api)[game.id] : null;
    const url = info && info.pageUrl;
    if (!url) {
      api.showToast("没有记录官网页面地址，请先下载一次", "info");
      return;
    }
    api.rpc("trainerOpenPage", { pageUrl: url })
      .catch((err) => api.showToast(errText(err), "error"));
  }

  async function uninstall(api) {
    const t = ns(api);
    const game = t.deletePrompt;
    if (!game || t.deleting || t.launching || t.busy) return;
    if (game.id !== currentGame(api)?.id || !installedMap(api)[game.id]) {
      t.deletePrompt = null;
      api.render();
      api.showToast("目标已变化，未删除任何文件", "warn");
      return;
    }
    const pageEpoch = t.pageEpoch;
    t.deleting = game.id;
    t.deletePrompt = null;
    api.render();
    try {
      const res = await api.rpc("trainerUninstall", { gameId: game.id });
      if (!res?.ok || res.success === false) throw new Error(res?.message || "没有确认本地文件已删除");
      rememberReceipt(t, game.id, null, res.trainerReceiptSequence);
      if (!sameView(api, game.id, pageEpoch)) return;
      api.showToast(res.message || "已删除", "success");
    } catch (err) {
      if (sameView(api, game.id, pageEpoch)) api.showToast(errText(err), "error");
    } finally {
      t.deleting = null;
      api.render();
    }
  }

  // -------------------------------------------------------------------- bind

  function onDocumentClick(event) {
    const api = currentApi;
    if (!api) return;
    const target = event.target;
    if (!target || typeof target.closest !== "function") return;

    const oneClickEl = target.closest("[data-trn-oneclick]");
    if (oneClickEl) {
      oneClick(api, findGame(api, oneClickEl.getAttribute("data-trn-oneclick")));
      return;
    }

    const pickEl = target.closest("[data-trn-pick]");
    if (pickEl) {
      pickGame(api, pickEl.getAttribute("data-trn-pick"));
      return;
    }

    const dockEl = target.closest("[data-trn-dock]");
    if (dockEl) {
      lastEvent = "dock";
      oneClick(api, findGame(
        api,
        dockEl.getAttribute("data-trn-dock"),
        dockEl.getAttribute("data-trn-dock-title"),
        dockEl.getAttribute("data-trn-dock-exe")
      ));
      return;
    }

    const searchEl = target.closest("[data-trn-search]");
    if (searchEl) {
      const input = document.querySelector("[data-trn-query]");
      search(api, input ? input.value : "");
      return;
    }

    const hitEl = target.closest("[data-trn-hit]");
    if (hitEl) {
      openVersions(api, hitEl.getAttribute("data-trn-hit"));
      return;
    }

    const dlEl = target.closest("[data-trn-dl]");
    if (dlEl) {
      const link = dlEl.getAttribute("data-trn-link");
      const game = findGame(api, ns(api).pageGameId || "") || currentGame(api);
      installVersion(api, game, link, Number(dlEl.getAttribute("data-trn-dl")));
      return;
    }

    const launchEl = target.closest("[data-trn-launch]");
    if (launchEl) {
      launch(api, findGame(api, launchEl.getAttribute("data-trn-launch")));
      return;
    }

    const folderEl = target.closest("[data-trn-folder]");
    if (folderEl) {
      openFolder(api, findGame(api, folderEl.getAttribute("data-trn-folder")));
      return;
    }

    const pageEl = target.closest("[data-trn-page]");
    if (pageEl) {
      openPage(api, findGame(api, pageEl.getAttribute("data-trn-page")));
      return;
    }

    if (target.closest("[data-trn-delete-cancel]")) {
      ns(api).deletePrompt = null;
      api.render();
      return;
    }
    if (target.closest("[data-trn-delete-commit]")) {
      void uninstall(api);
      return;
    }
    const unEl = target.closest("[data-trn-uninstall]");
    if (unEl) {
      const t = ns(api);
      const game = findGame(api, unEl.getAttribute("data-trn-uninstall"));
      if (!game || t.deleting || t.busy || t.launching || !installedMap(api)[game.id]) return;
      t.deletePrompt = { id: game.id, title: game.title };
      api.render();
      return;
    }
  }

  function currentGame(api) {
    const snap = api && api.state && api.state.snapshot;
    if (!snap) return null;
    if (snap.activeInspectGame) return snap.activeInspectGame;
    if (snap.runningGame && snap.runningGame.isCurrentlyRunning) return snap.runningGame;
    return (snap.games || [])[0] || null;
  }

  function onDocumentKeydown(event) {
    if (event.key !== "Enter") return;
    const target = event.target;
    if (!target || !target.hasAttribute || !target.hasAttribute("data-trn-query")) return;
    event.preventDefault();
    const api = currentApi;
    if (api) search(api, target.value);
  }

  function onDocumentInput(event) {
    const target = event.target;
    if (!target || !target.hasAttribute || !target.hasAttribute("data-trn-query")) return;
    const api = currentApi;
    // 实时把输入框的值同步进 t.query：1Hz 重绘重建 DOM 时 value 才会带最新文字，否则会退回旧值丢字
    if (api) ns(api).query = target.value;
  }

  function bind(api) {
    currentApi = api;
    ensureHostListener();
    if (!docBound2()) {
      markDocBound();
      document.addEventListener("click", onDocumentClick, true);
      document.addEventListener("keydown", onDocumentKeydown, true);
      document.addEventListener("input", onDocumentInput, true);
    }
    const t = ns(api);
    t.lastGameId = (currentGame(api) || {}).id || t.lastGameId || "";
    const input = document.querySelector("[data-trn-query]");
    if (input && t.query && input.value !== t.query) input.value = t.query;
  }

  // 事件委托只挂一次（与 ensureHostListener 的 docBound 分开，避免互相影响）
  let delegateBound = false;
  let lastEvent = "";
  function docBound2() { return delegateBound; }
  function markDocBound() { delegateBound = true; }

  function leave(api) {
    if (api.state[NS]) {
      const t = ns(api);
      if (t.pageGameId != null) { t.pageEpoch = (t.pageEpoch || 0) + 1; t.pageGameId = null; }
      t.deletePrompt = t.searchToken = t.versionToken = null;
    }
  }

  window.HZTrainer = {
    leave,
    render: render,
    dockButton: dockButton,
    bind: bind,
    _ns: ns,
    _debug: {
      bound: () => docBound2(),
      lastEvent: () => lastEvent,
      api: () => currentApi,
      findGame: findGame,
      oneClick: oneClick
    }
  };
})();
