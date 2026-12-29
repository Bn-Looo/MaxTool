(() => {
  "use strict";
  const CONNECTION = new Set(["disconnected", "enumerating", "attached", "unknown"]);
  const TARGET = new Set(["not-ready", "ambiguous", "ready"]);
  const PROFILE = new Set(["none", "desired", "applied-unverified", "verified", "stale"]);
  const AXIS = new Set(["not-requested", "unverified", "verified", "mismatch", "stale"]);
  const OBSERVED_PROFILE = new Set(["none", "partial", "matching", "discordant"]);
  const CURVE_EVIDENCE = "vf-plateau-estimate";
  const CURVE_ESTIMATE_TOLERANCE_MV = 15;
  const READOUTS = ["voltage", "core", "memory"];
  const finite = x => typeof x === "number" && Number.isFinite(x) ? x : null;
  const counter = x => Number.isSafeInteger(x) && x >= 0;
  function normalizeReadout(row, voltage = false) {
    if (!row || typeof row !== "object") return null;
    const requested = finite(row.requested), observed = finite(row.observed);
    let state = AXIS.has(row.state) ? row.state : "unverified";
    if (state === "verified" && (requested === null || observed === null)) state = "unverified";
    const match = row.evidenceMatchesRequested;
    const hasEstimate = voltage && row.evidence === CURVE_EVIDENCE && state !== "not-requested" && state !== "stale" &&
      requested > 0 && observed > 0 && row.toleranceMv === CURVE_ESTIMATE_TOLERANCE_MV &&
      typeof match === "boolean" && match === (Math.abs(observed - requested) <= CURVE_ESTIMATE_TOLERANCE_MV);
    return voltage ? { requested, observed, state, evidence: hasEstimate ? CURVE_EVIDENCE : "none",
      evidenceMatchesRequested: hasEstimate ? match : null } : { requested, observed, state };
  }
  function normalize(input) {
    if (!input || !CONNECTION.has(input.connection) || !TARGET.has(input.target) ||
      !counter(input.epoch) || !counter(input.revision) || typeof input.observedAtUtc !== "string") return null;
    const observedAt = Date.parse(input.observedAtUtc);
    if (!Number.isFinite(observedAt)) return null;
    return {
      connection: input.connection, target: input.target, epoch: input.epoch, revision: input.revision,
      observedAt, driverReady: input.driverReady === true, identityVerified: input.identityVerified === true,
      deviceName: typeof input.deviceName === "string" ? input.deviceName.trim().slice(0, 140) : "",
      profile: PROFILE.has(input.profile) ? input.profile : "none",
      observedProfile: OBSERVED_PROFILE.has(input.observedProfile) ? input.observedProfile : "none",
      autoRestoreEnabled: input.autoRestoreEnabled === true,
      autoRestore: typeof input.autoRestore === "string" ? input.autoRestore : input.autoRestore?.reasonCode || input.autoRestore?.state || "",
      voltage: normalizeReadout(input.voltage, true), core: normalizeReadout(input.core), memory: normalizeReadout(input.memory)
    };
  }
  function compare(a, b) {
    return a.epoch - b.epoch || a.revision - b.revision;
  }
  const fmt = (cn, en, english) => english ? en : cn;
  function view(raw, condition, english = false) {
    const l = (cn, en) => fmt(cn, en, english);
    let mark = "unknown", status = l("状态未确认", "Status unconfirmed");
    const state = condition || raw?.connection || "unknown";
    if (state === "probing" || state === "enumerating") {
      mark = "pending";
      status = raw?.connection === "attached" ? l("已接入 · 检测中", "Attached · checking") : l("检测中", "Checking");
    } else if (state === "disconnected") {
      mark = "disconnected"; status = l("未连接", "Disconnected");
    } else if (state === "error") {
      mark = "error";
      status = l("读取异常 · 连接未确认", "Read failed · connection unknown");
    } else if (state === "stale") {
      if (!raw || raw.connection === "disconnected" || raw.connection === "unknown") {
        mark = "unknown";
        status = l("状态过期 · 等待刷新", "Outdated · refreshing");
      } else {
        mark = "pending";
        status = l("已接入 · 状态待刷新", "Attached · refreshing");
      }
    } else if (state === "attached") {
      if (raw?.target === "ready" && raw.driverReady && raw.identityVerified) {
        mark = "connected"; status = l("已连接", "Connected");
      } else {
        mark = "pending";
        status = raw?.target === "ambiguous"
          ? l("已接入 · 目标不明确", "Attached · target ambiguous")
          : raw?.identityVerified && !raw.driverReady
            ? l("已接入 · 驱动未就绪", "Attached · driver not ready")
            : l("已接入 · 等待确认", "Attached · awaiting confirmation");
      }
    }
    const confirmed = mark === "connected";
    const deviceName = state === "attached" && raw?.identityVerified ? raw.deviceName : "";
    const target = confirmed ? l("当前外接显卡已核验", "Current external GPU verified")
      : state === "attached" && raw?.target === "ambiguous" ? l("检测到多个候选，目标未确认", "Multiple candidates; target unconfirmed")
      : l("未确认控制目标", "Control target unconfirmed");

    let profile = l("未确认有生效方案", "No profile confirmed");
    const rows = {};
    let verifiedProfile = false, matching = false;
    if (confirmed) {
      const requested = READOUTS.map(k => raw[k]).filter(x => x && x.requested !== null && x.state !== "not-requested");
      verifiedProfile = raw.profile === "verified" && requested.length > 0 &&
        requested.every(x => x.state === "verified" && x.observed !== null);
      if (verifiedProfile) profile = l("当前方案已核验", "Current profile verified");
      else if (raw.profile === "stale") profile = l("当前方案未核对", "Current profile is not verified");
      else if (raw.profile === "desired") profile = l("已保存目标 · 本次应用未核对", "Target saved · This application is unverified");
      else if (raw.profile === "applied-unverified" || raw.profile === "verified") profile = l("已请求应用 · 本次应用未核对", "Application requested · This application is unverified");

      // This combination reports observations, not permission, a completed write, or live voltage.
      if (!verifiedProfile && raw.voltage?.evidence === CURVE_EVIDENCE) {
        const offsets = [raw.core,raw.memory].filter(x => x && x.state !== "not-requested");
        const estimateAgrees = raw.voltage.evidenceMatchesRequested === true;
        const offsetsAgree = offsets.every(x => x.state === "verified" && x.observed !== null);
        const offsetDiffers = offsets.some(x => x.state === "mismatch");
        if (raw.observedProfile === "matching" && estimateAgrees && offsetsAgree)
          { matching = true; profile = l("当前参数吻合（电压为曲线估算）", "Settings match (voltage estimated)"); }
        else if (raw.observedProfile === "discordant" && (!estimateAgrees || offsetDiffers))
          profile = l("部分参数未吻合，请查看下方读回", "A current readback differs (voltage is a curve estimate)");
        else if (raw.observedProfile === "partial" && estimateAgrees)
          profile = l("有部分读回（电压为曲线估算）", "Partial readback (voltage is a curve estimate)");
      }
      if (raw.profile === "stale") profile = l("部分参数未吻合，请查看下方读回", "Some settings differ");
      for (const axis of READOUTS) {
        const row = raw[axis], unit = axis === "voltage" ? "mV" : "MHz";
        const show = n => n + " " + unit;
        if (!row || row.requested === null || row.state === "not-requested") {
          rows[axis] = { text: "—", verified: false }; continue;
        }
        const request = (axis === "voltage" && raw.profile !== "none" ? l("已保存目标", "Saved target") : l("请求", "Requested")) + " " + show(row.requested);
        if (axis === "voltage" && row.evidence === CURVE_EVIDENCE && row.state !== "verified") {
          const match = row.evidenceMatchesRequested
            ? l("吻合", "matches") : l("与目标不同", "differs from target");
          rows[axis] = { text: request + " / " + l("曲线估算约", "Curve estimate, about") + " " + show(row.observed)
            + l("（", " (") + match + l("）", ")"), verified: false };
        } else if (row.state === "verified" && row.observed !== null) {
          rows[axis] = { text: (axis !== "voltage" && row.observed > 0 ? "+" : "") + show(row.observed) + l(axis === "voltage" ? "（曲线已核对）" : " 已生效", " verified"), verified: true };
        } else if (row.state === "mismatch" && row.observed !== null) {
          rows[axis] = { text: request + " / " + l("读回不一致", "Readback differs") + " " + show(row.observed), verified: false };
        } else if (row.state === "stale") {
          rows[axis] = { text: request + " / " + l("读回已过期", "Readback expired"), verified: false };
        } else {
          rows[axis] = { text: request + " / " + (axis === "voltage"
            ? l("未读到可核对的曲线结果", "No verifiable curve readback") : l("未确认", "Unverified")), verified: false };
        }
      }
    } else if (state === "disconnected") {
      profile = raw?.profile === "desired" ? l("已保存 · 等待接入", "Saved · waiting for GPU") : l("未连接 · 无当前读回", "Disconnected · no current readback");
    } else if (state === "stale" || raw?.profile === "stale") {
      profile = l("旧方案，当前卡未确认", "Old profile; current card unverified");
    }
    const autoKnown = !!raw && !condition;
    const autoEnabled = autoKnown && raw.autoRestoreEnabled;
    const autoCodes = {
      "off": l("未启用同卡自动恢复", "Same-card auto restore is off"),
      "awaiting-opt-in": l("需要重新明确启用", "Explicit opt-in is required"),
      "needs-bound-profile": l("尚未核验原卡方案", "No verified profile bound to this card"),
      "game-deferred": l("游戏运行中，退出后再恢复","Waiting for game exit"),
      "custom-curve": l("自定义曲线已支持同卡自动恢复","Custom curve auto-restores on same GPU"),
      "checking": l("正在核对显卡与电压曲线","Checking GPU and curve"),
      "foreign-curve": l("当前曲线来源未确认，未覆盖，请核对后手动应用","Unknown tuning, not overwritten"),
      "reset-again": l("参数再次被重置，已停止重试","Repeated reset, stopped retrying"),
      "voltage-unverified": l("电压曲线未吻合，请核对方案","Voltage curve not verified"),
      "waiting-confirmation": l("等待读回确认同一张卡", "Waiting to verify the same GPU"),
      "already-matches": l("当前值已相同，没有再次写入", "Current values match; no further write"),
      "different-card": l("显卡不同，未套用原方案", "Different GPU; profile skipped"),
      "driver-timeout": l("驱动或读回未就绪，已停止重试", "Driver or readback not ready; retries stopped"),
      "blocked-competing-tuner": l("检测到其他调优工具，已暂缓", "Paused because another tuning tool was detected"),
      "unverified": l("自动恢复暂未确认", "Auto restore unverified"),
      "restored": verifiedProfile ? l("同一卡已读回确认", "Same GPU confirmed by readback") : l("自动恢复暂未确认", "Auto restore unverified")
    };
    if (confirmed && raw.autoRestore === "different-card") {
      matching = verifiedProfile = false;
      profile = l("非原显卡，未套用", "Different GPU; not applied");
      for (const axis of READOUTS) rows[axis] = {text:"—",verified:false};
    }
    const autoHint = autoEnabled && state === "disconnected" && raw.autoRestore !== "needs-bound-profile"
      ? l("等待独显接入", "Waiting for dGPU")
      : autoEnabled && (verifiedProfile || matching) && ["already-matches","waiting-confirmation","restored"].includes(raw.autoRestore)
        ? l("已开启，当前无需重复应用", "Enabled; no reapply needed")
      : autoKnown
      ? autoCodes[raw.autoRestore] || (autoEnabled ? l("已开启，仅限核验后的同一卡", "Enabled only for the verified same GPU") : autoCodes.off)
      : l("自动恢复状态未确认", "Auto restore status unconfirmed");
    // Presentation only. Never promote a curve estimate into verifiedProfile.
    const different = raw?.autoRestore === "different-card";
    const eligible = confirmed && !different && !["none","stale"].includes(raw.profile);
    const good = eligible && verifiedProfile && raw.observedProfile !== "discordant";
    const neutral = mark === "disconnected" ? "disconnected" : mark === "error" ? "error" : "pending";
    const targetTone = confirmed && !different ? "connected" : different ? "error" : neutral;
    const profileTone = good ? "connected" : different || (confirmed && raw.observedProfile === "discordant") ? "error" :
      confirmed && raw.profile === "none" ? "disconnected" : neutral;
    if (good) profile = l("已生效","Applied");
    for (const axis of READOUTS) {
      const item = rows[axis] ??= { text:"—", verified:false }, source = raw?.[axis];
      const applied = eligible && item.verified;
      item.tone = !confirmed ? neutral : different || source?.state === "mismatch" ? "error" :
        applied ? "connected" : item.text === "—" ? "disconnected" : "pending";
      if (applied && axis === "voltage") {
        item.text = source.observed + l(" mV 已生效"," mV applied");
        item.hint = "";
      } else if (item.verified && !eligible) {
        item.text = l("待核对","Pending");
      }
    }
    const caption = l("独显", "dGPU") + "：" + status;
    return { mark, status, caption, tooltip: caption + (deviceName ? " · " + deviceName : ""),
      deviceName, target, profile, targetTone, profileTone, verifiedProfile, ready: confirmed, rows, autoKnown, autoEnabled, autoHint };
  }

  function create({ wall = Date.now, clock = () => performance.now(), freshForMs = 16000 } = {}) {
    let latest = null, acceptedAt = 0, receivedAge = 0, condition = "unknown", receipt = 0;
    let newestRead = 0;
    // Age uses monotonic local elapsed time once accepted: a system wall-clock adjustment cannot extend a cached green.
    function remaining() {
      if (!latest || condition) return 0;
      return Math.max(0, freshForMs - receivedAge - Math.max(0, clock() - acceptedAt));
    }
    function read(english) {
      const state = condition || (remaining() > 0 ? "" : "stale");
      return view(latest, state, english);
    }
    function accept(input) {
      const next = normalize(input);
      if (!next) return false;
      if (latest) {
        const order = compare(next, latest);
        if (order < 0) return false;
        if (order === 0) {
          // Allow a fresh heartbeat only when its actual projection is unchanged.
          const shape = ({ observedAt, ...projection }) => JSON.stringify(projection);
          if (next.observedAt <= latest.observedAt || shape(next) !== shape(latest)) return false;
        }
      }
      const ageMs = wall() - next.observedAt;
      // A recent authoritative epoch may itself be stale; record order but never light the green indicator.
      latest = next; acceptedAt = clock(); receivedAge = Math.max(0, ageMs);
      condition = ageMs < -5000 || ageMs >= freshForMs ? "stale" : "";
      receipt++;
      return true;
    }
    function begin() {
      const request = { id: ++newestRead, receipt };
      if (!latest && condition === "unknown") condition = "probing";
      return request;
    }
    function fail(request, reason = "error") {
      // A late timeout or older pending UI query must not erase a newer authoritative push.
      if (request?.id !== newestRead || request?.receipt !== receipt) return false;
      condition = reason === "unknown" ? "unknown" : "error";
      return true;
    }
    function identity() {
      return latest && !condition && remaining() > 0 ? { epoch: latest.epoch, revision: latest.revision,
        ready: read(false).ready, name: latest.deviceName } : null;
    }
    return { accept, begin, fail, read, remaining, identity, normalize };
  }
  window.MaxToolEgpuReadiness = { create };
})();