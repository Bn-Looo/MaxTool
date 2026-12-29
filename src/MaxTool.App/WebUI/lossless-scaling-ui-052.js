(() => {
  "use strict";
  const reasons = {
    "not-running": ["还不能确认这款游戏正在运行。先打开游戏，再回来重试。", "This game is not confirmed running. Open it and try again."],
    "disabled": ["这款游戏的联动已关闭。", "Integration is off for this game."],
    "game-restricted": ["无法在当前游戏中通过 MaxTool 打开小黄鸭。", "MaxTool cannot request Lossless Scaling for this game."],
    "already-open": ["检测到小黄鸭已打开。", "Lossless Scaling is already open."],
    "external-state-unknown": ["暂不能确认小黄鸭是否已打开，请先手动确认。", "Can't tell if Lossless Scaling is open. Check manually first."],
    "already-requested": ["已向 Steam 发过请求，请先查看小黄鸭。", "A request was sent to Steam. Check Lossless Scaling first."],
    "confirmation-expired": ["确认已失效，请再确认后重试。", "Confirmation expired. Confirm again before retrying."],
    "launch-error": ["Steam 未能完成打开请求。确认小黄鸭未打开且 Steam 可用后，可再次尝试。", "Steam couldn't complete the request. Check Steam and the app before retrying."],
    "save-error": ["开关未能保存，请重新检测后再试。", "Couldn't save the setting. Check again before retrying."],
    "invalid-game": ["找不到这款游戏的记录。", "This game is no longer in the library."],
    "game-not-running": ["还不能确认这款游戏正在运行。先打开游戏，再回来重试。", "This game is not confirmed running. Open it and try again."],
    "not-current-game": ["当前运行的游戏已改变，请确认后重试。", "The running game changed. Check it and try again."],
    "not-detected": ["没有检测到小黄鸭。请在 Steam 确认已安装，再重新检测。", "Lossless Scaling wasn't detected. Check its installation in Steam, then check again."],
    "running-unknown": ["暂不能确认小黄鸭是否已打开，请先手动确认。", "Can't tell whether Lossless Scaling is open. Check manually first."],
    "token-expired": ["确认已过期，请再确认后重试。", "Confirmation expired. Confirm again before retrying."],
    "invalid-token": ["确认已失效，请再确认后重试。", "Confirmation no longer applies. Confirm again before retrying."],
    "launch-failed": ["Steam 没有接收打开请求。确认 Steam 可用后可再试。", "Steam didn't accept the request. Check Steam before trying again."],
    "busy": ["正在处理这款游戏的请求，请稍等。", "A request for this game is already being processed."]
  };
  const strings = {
    title: ["小黄鸭联动", "Lossless Scaling"],
    empty: ["运行一款已收录的游戏后，这里会显示它的联动开关。", "Start a game from your library to see its setting here."],
    unknown: ["还没有确认联动状态。", "Integration status isn't confirmed yet."],
    off: ["本游戏的联动已关闭。", "Integration is off for this game."],
    on: ["本游戏的联动已开启。", "Integration is on for this game."],
    install: ["已检测到小黄鸭。", "Lossless Scaling detected."],
    missing: ["没有检测到小黄鸭。请在 Steam 确认安装。", "Lossless Scaling wasn't detected. Check its installation in Steam."],
    unknownRunning: ["暂不能确认小黄鸭是否已打开，请手动确认。", "Can't tell whether Lossless Scaling is open. Check manually."],
    notCurrent: ["本页只保存这款游戏的开关。它成为当前游戏后才能请求打开。", "This only saves the setting. You can request launch when this is the current game."],
    opened: ["检测到小黄鸭已打开，不会重复请求打开。", "Lossless Scaling is already open. No new request is needed."],
    requested: ["已通过 Steam 请求打开。是否已打开或补帧，请在小黄鸭内确认。", "Open requested via Steam. Check the app to confirm it opened; this doesn't confirm frame generation."],
    setup: ["倍率与按游戏自动缩放请在正版小黄鸭内设置。MaxTool 不会替你设置或关闭它。", "Set the scale factor and Auto Scale per game in Lossless Scaling. MaxTool doesn't configure or close it."],
    precaution: ["MaxTool 无法确认 OP（OptiScaler）或其他补帧是否在运行。先关闭它们，并确认当前游戏窗口正确，避免叠加。", "MaxTool cannot verify whether OptiScaler or other frame generation is active. Turn it off and verify the game window first."],
    confirm: ["我已确认，可以继续", "Confirmed, ready to continue"],
    confirmed: ["已确认 · 点此撤回", "Confirmed · Undo"],
    launch: ["通过 Steam 请求打开小黄鸭", "Request launch via Steam"],
    check: ["重新检测", "Check again"],
    reading: ["正在读取联动状态…", "Checking integration status…"],
    saving: ["正在保存游戏开关…", "Saving this game's setting…"],
    requesting: ["正在确认打开请求…", "Checking the launch request…"],
    readFailed: ["暂时无法读取联动状态，可重新检测。", "Couldn't check the integration. Check again."],
    saveFailed: ["联动开关未确认保存，请重新检测再试。", "The setting change wasn't confirmed. Check again before retrying."],
    launchFailed: ["未能确认打开结果。先查看小黄鸭是否已打开，再重新检测。", "Launch wasn't confirmed. Check whether Lossless Scaling opened before checking again."],
    recheck: ["状态已变化，请重新检测。", "Status changed. Check again."]
  };
  const say = (key, en) => (strings[key] || reasons[key] || strings.recheck)[en ? 1 : 0];
  function normalize(raw, gameId) {
    if (!raw || raw.ok !== true || raw.gameId !== gameId || typeof raw.enabled !== "boolean") return null;
    return {
      gameId, enabled: raw.enabled,
      availability: ["installed", "not-detected"].includes(raw.availability) ? raw.availability : "unknown",
      running: raw.running === true,
      externalRunning: typeof raw.externalRunning === "boolean" ? raw.externalRunning : null,
      reason: typeof raw.reasonCode === "string" ? raw.reasonCode : "",
      phase: ["disabled", "ready", "launch-requested", "already-open"].includes(raw.phase) ? raw.phase : "unknown",
      revision: Number.isSafeInteger(raw.revision) && raw.revision >= 0 ? raw.revision : null
    };
  }
  function create({ call, notify, readContext }) {
    let view = null;
    let value = null;
    let issue = "";
    let pending = null;
    let confirmed = false;
    let wantedRefresh = false;
    const hasGame = () => !!view?.id;
    function stable(x) {
      return !!view && !!x && x.id === view.id && x.current === view.current && x.scope === view.scope && x.session === view.session;
    }
    function live(op) { return op === pending && stable(readContext()); }
    function mightLaunch() {
      return !!view?.id && view.current === true && value?.enabled === true && value.availability === "installed" &&
        value.running === true && value.externalRunning !== true && value.phase === "ready" &&
        !["external-state-unknown", "game-restricted", "already-open", "already-requested"].includes(value.reason) && issue !== "external-state-unknown";
    }
    function paint() { notify(); }
    function stage(raw) {
      const next = normalize(raw, view?.id);
      if (!next) return false;
      if (next.revision !== null && value?.revision != null && next.revision < value.revision) return false;
      value = next;
      if (!mightLaunch()) confirmed = false;
      return true;
    }
    function abort() { view = null; value = null; issue = ""; pending = null; confirmed = false; wantedRefresh = false; }
    function update(ctx = readContext()) {
      if (!ctx) { if (view) abort(); return; }
      if (stable(ctx)) { view = ctx; return; }
      abort();
      view = ctx;
      if (hasGame()) void refresh();
      else paint();
    }
    function start(kind) {
      if (!hasGame() || pending || !stable(readContext())) return null;
      issue = "";
      pending = { kind };
      paint();
      return pending;
    }
    function end(op) {
      if (op !== pending) return;
      pending = null;
      if (wantedRefresh && stable(readContext())) {
        wantedRefresh = false;
        void refresh(true);
      } else {
        paint();
      }
    }
    async function refresh(keepIssue = false) {
      const previousIssue = issue;
      const op = start("reading");
      if (!op) return false;
      const gameId = view.id;
      try {
        const wire = await call("getLosslessScalingFallback", { gameId });
        if (!live(op)) return false;
        const next = normalize(wire, gameId);
        if (next?.revision != null && value?.revision != null && next.revision < value.revision) {
          issue = previousIssue;
          return false;
        }
        if (!stage(wire)) {
          value = null; confirmed = false;
          issue = wire?.reasonCode === "invalid-game" ? "invalid-game" : "readFailed";
          return false;
        }
        if (keepIssue) issue = previousIssue;
        return true;
      } catch {
        if (live(op)) { value = null; issue = "readFailed"; }
        return false;
      } finally { end(op); }
    }
    async function toggle() {
      if (!value || pending) return false;
      const enabled = !value.enabled;
      const op = start("saving");
      if (!op) return false;
      const gameId = view.id;
      confirmed = false;
      try {
        const wire = await call("setLosslessScalingFallback", { gameId, enabled });
        if (!live(op)) return false;
        if (stage(wire) && value.enabled === enabled) return true;
        value = null;
        issue = reasons[wire?.reasonCode] ? wire.reasonCode : "saveFailed";
        return false;
      } catch {
        if (live(op)) { value = null; issue = "saveFailed"; }
        return false;
      } finally { end(op); }
    }
    function confirm() {
      if (!pending && stable(readContext()) && mightLaunch()) { confirmed = !confirmed; paint(); }
    }
    async function launch() {
      if (!confirmed || !mightLaunch() || pending) return false;
      const op = start("requesting");
      if (!op) return false;
      confirmed = false;
      const gameId = view.id;
      try {
        const prep = await call("prepareLosslessScalingFallback", { gameId });
        if (!live(op)) return false;
        if (!stage(prep?.status)) { value = null; issue = "recheck"; return false; }
        if (!prep?.ok || typeof prep.token !== "string" || !prep.token || !mightLaunch()) {
          if (reasons[prep?.reasonCode]) issue = prep.reasonCode;
          else if (mightLaunch()) issue = "recheck";
          return false;
        }
        const reply = await call("launchLosslessScalingFallback", { gameId, token: prep.token });
        if (!live(op)) return false;
        if (!stage(reply?.status)) {
          value = null;
          issue = "launchFailed";
          return false;
        }
        if (!reply?.ok) issue = reasons[reply?.reasonCode] ? reply.reasonCode : "launchFailed";
        return reply?.ok === true;
      } catch {
        if (live(op)) { value = null; issue = "launchFailed"; }
        return false;
      } finally { end(op); }
    }
    function invalidate(gameId) {
      if (!hasGame() || !stable(readContext()) || (gameId && gameId !== view.id)) return;
      if (pending) { wantedRefresh = true; return; }
      void refresh();
    }
    function pause() { abort(); paint(); }
    function model(en) {
      const local = key => say(key, en);
      const availability = !value ? "unknown" : value.availability === "installed" ? "install" :
        value.availability === "not-detected" ? "missing" : "unknown";
      let status;
      if (!hasGame()) status = local("empty");
      else if (!value) status = local("unknown");
      else {
        status = local(value.enabled ? "on" : "off");
        if (value.phase === "already-open" || value.externalRunning === true) status += " " + local("opened");
        else if (view.current && value.phase === "launch-requested") status += " " + local("requested");
        else if (!view.current) status += " " + local("notCurrent");
        else if (value.enabled && (value.reason === "not-running" || !value.running)) status += " " + local("not-running");
        else if (value.reason === "game-restricted") status += " " + local("game-restricted");
        else if (value.enabled && value.reason === "external-state-unknown") status += " " + local("unknownRunning");
      }
      return { title: view?.title || "", hasGame: hasGame(), available: hasGame() && value ? local(availability) : "", status,
        detail: pending ? local(pending.kind) : issue ? local(issue) : "",
        locked: !!pending, hasValue: !!value, enabled: !!value?.enabled, canConfirm: mightLaunch(), confirmed,
        launchArmed: confirmed && mightLaunch() && !pending };
    }
    return { update, pause, invalidate, refresh, toggle, confirm, launch, model };
  }
  window.MaxToolLosslessScalingUi = { create, say };
})();