/* MaxTool 0.63 · 系统设置 → 关核与降压 独立界面（免重启软关核 + CPU 降压） */
(function () {
  "use strict";

  let powerSourceView = "ac";
  let perCoreOpen = false;
  let probing = false;
  const drafts = {
    coresAc: null,
    coresDc: null,
    pAc: null,
    eAc: null,
    pDc: null,
    eDc: null,
    amdCo: null,
    intelCore: null,
    intelCache: null,
    intelIgpu: null
  };

  function esc(v) {
    return String(v == null ? "" : v)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function renderCoreGrid(topo, schemeLabel) {
    const flags = Array.isArray(topo?.logicalParkedFlags) ? topo.logicalParkedFlags : [];
    const total = Number(topo?.totalLogicalProcessors || flags.length || 0);
    if (total <= 0) return "";
    const count = flags.length > 0 ? flags.length : total;
    const cells = [];
    for (let i = 0; i < count; i++) {
      const hasData = flags.length > 0;
      const parked = hasData ? flags[i] === true : false;
      const cls = !hasData ? "unknown" : (parked ? "parked" : "active");
      const label = !hasData ? "读取中" : (schemeLabel ? `${schemeLabel}${parked ? "将休眠" : "将活跃"}` : (parked ? "已休眠" : "活跃"));
      cells.push(`<span class="cpt-core-cell ${cls}" title="逻辑核 ${i}：${label}">${i}</span>`);
    }
    return `<div class="cpt-core-legend"><span class="is-active">● 活跃</span><span class="is-parked">○ 已休眠</span></div><div class="cpt-core-grid" aria-label="逻辑核心活跃状态分布">${cells.join("")}</div>`;
  }

  const validTopology = topo => topo?.topologyValid !== false && Number.isInteger(topo?.totalPhysicalCores) && topo.totalPhysicalCores > 0 &&
    (!topo.isHybrid || (Number.isInteger(topo.pCoreCount) && topo.pCoreCount > 0 && Number.isInteger(topo.eCoreCount) && topo.eCoreCount > 0 && topo.pCoreCount + topo.eCoreCount === topo.totalPhysicalCores));
  function allocateHybridPreset(targetTotal, pTotal, eTotal) {
    const safeP = Math.max(1, Number(pTotal) || 1);
    const safeE = Math.max(0, Number(eTotal) || 0);
    const total = safeP + safeE;
    const minTotal = total > 1 ? 2 : 1;
    const capped = Math.max(minTotal, Math.min(total, Number(targetTotal) || total));
    if (safeE === 0) return { maxCores: capped, maxPCores: capped, maxECores: 0 };
    const minP = Math.min(safeP, safeP >= 2 ? 2 : 1);
    const reserveE = Math.min(safeE, 2);
    let allocP = Math.min(safeP, Math.max(minP, capped - reserveE));
    const allocE = Math.min(safeE, Math.max(0, capped - allocP));
    if (allocP + allocE < capped) allocP = Math.min(safeP, capped - allocE);
    return { maxCores: allocP + allocE, maxPCores: allocP, maxECores: allocE };
  }
  function buildDisplayGridState(status) {
    const s = status || {};
    const topo = s.topology || {};
    const cp = s.coreParking || {};
    const totalPhys = Number(topo.totalPhysicalCores);
    if (!validTopology(topo)) return {gridHtml:"",summaryText:"等待处理器信息"};
    const totalLogical = Math.max(1, Number(topo.totalLogicalProcessors || totalPhys));
    const isHybrid = topo.isHybrid === true;
    const pTotal = Math.max(1, Number(topo.pCoreCount || totalPhys));
    const eTotal = Math.max(0, Number(topo.eCoreCount || 0));
    const activePowerSource = cp.activePowerSource;
    const isDc = powerSourceView === "dc";
    const isLiveView = powerSourceView === activePowerSource;
    if(activePowerSource==="unknown") return {isLiveView:false,gridHtml:"",summaryText:"供电状态未知，等待读取"};
    const hasParkingFlags = Array.isArray(topo.logicalParkedFlags) && topo.logicalParkedFlags.length === totalLogical;

    if (isLiveView) {
      const target = Number(cp[activePowerSource]?.maxCores);
      const parked = hasParkingFlags ? topo.logicalParkedFlags.filter(x=>x===true).length : 0;
      const active = totalLogical - parked;
      const over = totalPhys === totalLogical && target > 0 && active > target;
      return {
        isLiveView: true,
        summaryText: hasParkingFlags
          ? `${target>0 ? "目标 "+target+" 核 · " : ""}实测活跃 ${active} 线程 · 已休眠 ${parked} 线程${over ? " · 当前超过目标" : ""}`
          : "正在读取核心活跃状态…",
        gridHtml: hasParkingFlags ? renderCoreGrid(topo) : ""
      };
    }

    const curVals = isDc ? (cp.dc || {}) : (cp.ac || {});
    const effMaxCores = Number(curVals.maxCores || totalPhys);
    const label = isDc ? "电池方案" : "插电方案";
    return {
      isLiveView: false,
      summaryText: `${label}目标 ${effMaxCores} 核 · 非当前供电，非实测`,
      gridHtml: ""
    };
  }

  function render(status, settings, renderSwitch) {
    const s = status || {};
    const topo = s.topology || {};
    const cp = s.coreParking || {};
    if (!validTopology(topo)) return '<section class="hh-card cpt-card"><div class="hh-card-head">核心数 --</div><p role="status">尚未确认处理器信息，调节已暂停。</p><span>正在自动重新读取…</span></section>';
    const uv = s.undervolt || {};
    const guard = s.guard || {};

    const totalPhys = Number(topo.totalPhysicalCores);
    const isHybrid = topo.isHybrid === true;
    const pTotal = Math.max(1, Number(topo.pCoreCount || totalPhys));
    const eTotal = Math.max(0, Number(topo.eCoreCount || 0));
    const is358H = totalPhys===16 && topo.totalLogicalProcessors===16 && /\b358H\b/i.test(topo.cpuName||"");
    const clusterCount = Math.max(1, Number(topo.clusterCount || 1));
    const curVals = powerSourceView === "dc" ? (cp.dc || {}) : (cp.ac || {});
    const isDc = powerSourceView === "dc";
    const effMaxCores = Number(curVals.maxCores || totalPhys);
    const effMaxP = Number(curVals.maxPCores || pTotal);
    const effMaxE = Number(curVals.maxECores ?? eTotal);
    const curMaxCores = drafts[isDc ? "coresDc" : "coresAc"] ?? effMaxCores;
    const curMaxP = drafts[isDc ? "pDc" : "pAc"] ?? effMaxP;
    const curMaxE = drafts[isDc ? "eDc" : "eAc"] ?? effMaxE;
    const halfCores = Math.min(totalPhys, Math.max(2, Math.round(totalPhys / 2)));
    const hasParkingFlags = Array.isArray(topo.logicalParkedFlags) && topo.logicalParkedFlags.length > 0;
    const eco6Alloc = isHybrid ? allocateHybridPreset(6, pTotal, eTotal) : null;
    const bat4Alloc = isHybrid ? allocateHybridPreset(4, pTotal, eTotal) : null;
    const showEco6 = totalPhys > 6;
    const showBat4 = totalPhys > 4;
    const curPreset = !isHybrid
      ? (effMaxCores >= totalPhys ? "all" : effMaxCores === halfCores ? "single_ccd" : (showEco6 && effMaxCores === 6) ? "eco_6" : (showBat4 && effMaxCores === 4) ? "battery_4" : "custom")
      : (effMaxP >= pTotal && effMaxE >= eTotal ? "all" : effMaxP >= pTotal && effMaxE === 0 ? "p_only" : (showEco6 && eco6Alloc && effMaxP === eco6Alloc.maxPCores && effMaxE === eco6Alloc.maxECores) ? "eco_6" : (showBat4 && bat4Alloc && effMaxP === bat4Alloc.maxPCores && effMaxE === bat4Alloc.maxECores) ? "battery_4" : "custom");
    const rollbackAlert = cp.hasPendingRollback && Array.isArray(cp.unrestoredSlots) && cp.unrestoredSlots.length > 0
      ? `<div class="cpt-alert warn" role="alert">⚠️ 上次软关核自动恢复未完成（未恢复：${esc(cp.unrestoredSlots.join("、"))}），可点下方「恢复全核默认」重试恢复。</div>`
      : "";

    const backend = uv.backend || "none";
    const isAmd = backend === "amd-smu-co";
    const isIntel = backend === "intel-msr-150";
    const allowExt = uv.allowExtended === true || settings?.undervoltAllowExtendedRange === true;
    const amdMin = allowExt ? -50 : -30;
    const intelMin = allowExt ? -150 : -100;
    const amdAllCo = Math.max(amdMin, Math.min(0, Number(drafts.amdCo ?? uv.amdAllCoreCo ?? settings?.undervoltAmdAllCoreCo ?? 0)));
    const intelCore = Math.max(intelMin, Math.min(0, Number(drafts.intelCore ?? uv.intelCoreMv ?? settings?.undervoltIntelCoreMv ?? 0)));
    const intelCache = Math.max(intelMin, Math.min(0, Number(drafts.intelCache ?? uv.intelCacheMv ?? settings?.undervoltIntelCacheMv ?? 0)));
    const intelIgpu = Math.max(intelMin, Math.min(0, Number(drafts.intelIgpu ?? uv.intelIgpuMv ?? settings?.undervoltIntelIgpuMv ?? 0)));
    const perCoreList = Array.isArray(uv.amdPerCoreCo) ? uv.amdPerCoreCo : [];
    const applyOnBoot = uv.applyOnBoot === true || settings?.undervoltApplyOnBoot === true;

    const uvBadgeText = !uv.probed
      ? "未主动探测"
      : (uv.supported === true ? (isAmd ? "AMD 降压接口已放行" : "Intel 降压接口可用") : "BIOS 已锁定 / 不支持");
    const uvBadgeCls = !uv.probed ? "" : (uv.supported === true ? "live" : "warn");

    const guardBanner = guard.state === "parameters_changed"
      ? `<div class="cpt-alert warn" role="status">当前降压参数尚未点击「应用降压」确认；点一次应用后，开启自启即可在后续开机自动恢复生效。</div>`
      : guard.state === "tripped_rollback"
      ? `<div class="cpt-alert warn" role="alert">⚠️ ${esc(guard.bootNotice || guard.lastSummary || "上次降压触发防蓝屏熔断保护，已自动归零并跳过应用。")}</div>`
      : (guard.state === "pending_verify"
        ? `<div class="cpt-alert info" role="status">⏳ 正在执行 15 秒稳跑验证（若途中蓝屏重启，下次开机将自动归零恢复）。</div>`
        : (guard.state === "verified"
          ? `<div class="cpt-alert ok" role="status">✓ ${esc(guard.lastSummary || "当前降压已通过 15 秒稳跑验证。")}</div>`
          : ""));

    const gridState = buildDisplayGridState(s);
    const activePowerSource = cp.activePowerSource === "dc" ? "dc" : "ac";
    return `
      <div class="gi-split-grid cpt-grid">
        <!-- 左卡：软关核（免重启） -->
        <section class="hh-card cpt-card">
          <div class="hh-card-head">
            <div class="mt-inline-actions" style="gap:8px;flex-wrap:wrap;">
              <span class="hh-card-title">软关核（免重启）</span>
              <span class="hh-card-badge">${esc(is358H ? "358H · 4P + 8E + 4 LP-E" : isHybrid ? `${pTotal}P + ${eTotal}E 异构` : `${totalPhys} 核 · ${clusterCount} 组缓存域`)}</span>
            </div>
            <div class="seg-group compact" aria-label="电源场景切换">
              <button type="button" class="seg-btn${powerSourceView === "ac" ? " active" : ""}" data-cpt-pwr="ac" data-focusable="true">插电</button>
              <button type="button" class="seg-btn${powerSourceView === "dc" ? " active" : ""}" data-cpt-pwr="dc" data-focusable="true">电池</button>
            </div>
          </div>

          <div class="cpt-honest-tip">
            核心停泊不改变进程相关性，任务管理器仍可显示全部核心。请看当前供电下的实测状态。
          </div>

          ${rollbackAlert}

          <div class="cw-row">
            <div class="cw-row-copy">
              <span class="cw-row-title">快捷档位（${powerSourceView === "dc" ? "电池方案" : "插电方案"}）</span>
              <span class="cw-row-sub" id="cptLiveParkingSummary">${esc(gridState.summaryText)}</span>
            </div>
            <div class="mt-inline-actions" style="gap:6px;flex-wrap:wrap;">
              <button type="button" class="pill-btn small${curPreset === "all" ? " active" : ""}" data-cpt-preset="all" data-focusable="true">全核</button>
              ${isHybrid
                ? `<button type="button" class="pill-btn small${curPreset === "p_only" ? " active" : ""}" data-cpt-preset="p_only" data-focusable="true">仅大核</button>`
                : (totalPhys > 2 ? `<button type="button" class="pill-btn small${curPreset === "single_ccd" ? " active" : ""}" data-cpt-preset="single_ccd" data-focusable="true">${/Intel|358H/i.test(topo.cpuName || "") ? "半核" : "单 CCD"} (${halfCores}核)</button>` : "")}
              ${showEco6 ? `<button type="button" class="pill-btn small${curPreset === "eco_6" ? " active" : ""}" data-cpt-preset="eco_6" data-focusable="true">6 核省电</button>` : ""}
              ${showBat4 ? `<button type="button" class="pill-btn small${curPreset === "battery_4" ? " active" : ""}" data-cpt-preset="battery_4" data-focusable="true">4 核续航</button>` : ""}
            </div>
          </div>

          ${isHybrid ? `
            <div class="cw-row cpt-slider-row">
              <label class="cpt-slider-label">性能大核 (P-Core)：<b id="cptPVal">${curMaxP}</b> / ${pTotal} 核</label>
              <input type="range" id="cptPRange" min="${pTotal <= 1 ? 1 : 2}" max="${pTotal}" step="1" value="${curMaxP}" data-focusable="true">
            </div>
            <div class="cw-row cpt-slider-row">
              <label class="cpt-slider-label">能效小核 (E-Core)：<b id="cptEVal">${curMaxE}</b> / ${eTotal} 核</label>
              <input type="range" id="cptERange" min="0" max="${eTotal}" step="1" value="${curMaxE}" data-focusable="true">
            </div>
          ` : `
            <div class="cw-row cpt-slider-row">
              <label class="cpt-slider-label">最大活跃物理核数：<b id="cptCoresVal">${curMaxCores}</b> / ${totalPhys} 核（<span id="cptCoresPct">${curMaxCores >= totalPhys ? 100 : Math.max(1, Math.round(curMaxCores * 100 / totalPhys))}</span>%）</label>
              <input type="range" id="cptCoresRange" min="${totalPhys <= 1 ? 1 : 2}" max="${totalPhys}" step="1" value="${curMaxCores}" data-total-cores="${totalPhys}" data-focusable="true">
            </div>
          `}

          <div id="cptCoreGridWrap">${gridState.gridHtml}</div>

          <div class="cpt-actions-row">
            <button type="button" class="btn btn-sm primary" data-cpt-apply-parking="1" data-focusable="true">应用${powerSourceView === "dc" ? "电池" : "插电"}软关核</button>
            <button type="button" class="btn btn-sm" data-cpt-reset-parking="1" data-focusable="true">恢复全核默认</button>
          </div>
        </section>

        <!-- 右卡：CPU 降压（AMD SMU CO / Intel MSR 0x150） -->
        <section class="hh-card cpt-card">
          <div class="hh-card-head">
            <div class="mt-inline-actions" style="gap:8px;flex-wrap:wrap;">
              <span class="hh-card-title">CPU 降压（CO / 电压偏移）</span>
              <span class="hh-card-badge ${uvBadgeCls}">${esc(uvBadgeText)}</span>
            </div>
            <button type="button" class="pill-btn small" data-cpt-probe-uv="1" ${probing ? "disabled" : ""} data-focusable="true">${probing ? "探测中…" : "主动探测"}</button>
          </div>

          <div class="cpt-warn-box">
            <b>防覆盖提示：</b>软件降压默认关闭，且<b>启动时不主动写入降压参数</b>。已在 BIOS 设好降压的用户无需重复开启——软件降压会<b>覆盖</b> BIOS 设置（不叠加），重启后自动恢复 BIOS 原值。AMD 核显（如 8060S）电压由固件锁定，暂不支持软件降压。
          </div>

          ${guardBanner}

          <div class="cw-row">
            <div class="cw-row-copy">
              <span class="cw-row-title">当前硬件状态</span>
              <span class="cw-row-sub">${esc(uv.reason || "默认关闭，需手动点击「主动探测」或「应用降压」")}${uv.appliedSummary ? ` · 当前：${esc(uv.appliedSummary)}` : ""}</span>
            </div>
          </div>

          ${isAmd ? `
            <div class="cw-row cpt-slider-row">
              <label class="cpt-slider-label">全核曲线优化 (CO)：<b id="cptAmdCoVal">${amdAllCo}</b>（范围 ${amdMin} ~ 0，禁止正加压）</label>
              <input type="range" id="cptAmdCoRange" min="${amdMin}" max="0" step="1" value="${amdAllCo}" data-focusable="true">
            </div>
            <div class="cw-row">
              <span class="cw-row-sub">分核微调（可选，留空/展开后逐核设置）</span>
              <button type="button" class="pill-btn small" data-cpt-toggle-percore="1" data-focusable="true">${perCoreOpen ? "收起分核" : "展开分核"}</button>
            </div>
            ${perCoreOpen ? `
              <div class="cpt-percore-grid">
                ${Array.from({ length: totalPhys }).map((_, i) => {
                  const v = Math.max(amdMin, Math.min(0, Number(perCoreList[i] ?? amdAllCo)));
                  return `<label class="cpt-percore-item"><span>C${i}</span><input type="number" min="${amdMin}" max="0" value="${v}" data-cpt-percore="${i}" data-focusable="true"></label>`;
                }).join("")}
              </div>` : ""}
          ` : (isIntel ? `
            <div class="cw-row cpt-slider-row">
              <label class="cpt-slider-label">核心 (Core)：<b id="cptIntelCoreVal">${intelCore}</b> mV</label>
              <input type="range" id="cptIntelCoreRange" min="${intelMin}" max="0" step="5" value="${intelCore}" data-focusable="true">
            </div>
            <div class="cw-row cpt-slider-row">
              <label class="cpt-slider-label">缓存 (Cache / Ring)：<b id="cptIntelCacheVal">${intelCache}</b> mV</label>
              <input type="range" id="cptIntelCacheRange" min="${intelMin}" max="0" step="5" value="${intelCache}" data-focusable="true">
            </div>
            <div class="cw-row cpt-slider-row">
              <label class="cpt-slider-label">核显 (iGPU)：<b id="cptIntelIgpuVal">${intelIgpu}</b> mV</label>
              <input type="range" id="cptIntelIgpuRange" min="${intelMin}" max="0" step="5" value="${intelIgpu}" data-focusable="true">
            </div>
          ` : `
            <div class="cw-row">
              <span class="cw-row-sub">当前处理器或系统环境暂不支持 CPU 降压调节。</span>
            </div>
          `)}

          <div class="cw-row">
            <div class="cw-row-copy">
              <span class="cw-row-title">进阶范围解锁</span>
              <span class="cw-row-sub">${isAmd ? "解锁 -50 ~ 0（默认安全上限 -30）" : "解锁 -150 ~ 0 mV（默认安全上限 -100 mV）"}</span>
            </div>
            ${renderSwitch("swCptAllowExt", allowExt, "解锁进阶降压范围")}
          </div>

          <div class="cw-row">
            <div class="cw-row-copy">
              <span class="cw-row-title">允许稳跑验证后开机自启</span>
              <span class="cw-row-sub">应用一次降压并开启后，后续开机自动恢复当前设置（无需重复压力测试）；关闭时重启恢复默认。</span>
            </div>
            ${renderSwitch("swCptApplyBoot", applyOnBoot, "允许开机自动应用降压")}
          </div>

          <div class="cpt-actions-row">
            <button type="button" class="btn btn-sm primary" data-cpt-apply-uv="1" data-focusable="true">应用降压</button>
            <button type="button" class="btn btn-sm" data-cpt-reset-uv="1" data-focusable="true">一键归零</button>
          </div>
        </section>
      </div>`;
  }

  window.MaxToolCpuPowerTune = {
    render,
    renderCoreGrid,
    buildDisplayGridState,
    validTopology,
    allocateHybridPreset,
    getPowerSource: () => powerSourceView,
    setPowerSource: (src) => { powerSourceView = src === "dc" ? "dc" : "ac"; },
    togglePerCore: () => { perCoreOpen = !perCoreOpen; },
    isPerCoreOpen: () => perCoreOpen,
    setProbing: (v) => { probing = v === true; },
    setDraft: (k, v) => { if (k in drafts) drafts[k] = v; },
    clearDrafts: (group) => {
      if (group === "parking") {
        drafts.coresAc = drafts.coresDc = drafts.pAc = drafts.eAc = drafts.pDc = drafts.eDc = null;
      } else if (group === "undervolt") {
        drafts.amdCo = drafts.intelCore = drafts.intelCache = drafts.intelIgpu = null;
      } else {
        Object.keys(drafts).forEach(k => { drafts[k] = null; });
      }
    }
  };
})();
