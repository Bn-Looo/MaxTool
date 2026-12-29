(() => {
  "use strict";
  const themes = [
    {"id":"aurora","label":"极光蓝紫","shortLabel":"极光蓝紫","en":"Aurora Violet","tone":"dark","desc":"冰青到电光紫 · 科技渐变"},
    {"id":"nebula-violet","label":"赛博霓虹","shortLabel":"赛博霓虹","en":"Cyber Neon","tone":"dark","desc":"玫粉到幻影蓝紫 · 霓虹渐变"},
    {"id":"emerald-tactical","label":"森境极光","shortLabel":"森境极光","en":"Forest Aurora","tone":"dark","desc":"翡翠绿到极光钴蓝 · 清冷渐变"},
    {"id":"crimson-forge","label":"落日熔金","shortLabel":"落日熔金","en":"Sunset Gold","tone":"dark","desc":"晚霞紫罗兰到琥珀金 · 落日渐变"},
    {"id":"crimson-shadow","label":"赤焰黑金","shortLabel":"赤焰黑金","en":"Blaze Crimson","tone":"dark","desc":"绯红到熔岩琥珀金 · 性能渐变"},
    {"id":"frost","label":"冰川晴紫","shortLabel":"冰川晴紫","en":"Glacier Violet","tone":"light","desc":"晴空蓝到薰衣草紫 · 通透浅渐变"},
    {"id":"liquid-light","label":"薄荷海盐","shortLabel":"薄荷海盐","en":"Mint Sea Salt","tone":"light","desc":"薄荷翡翠到海盐钴蓝 · 清爽浅渐变"},
    {"id":"oat-honey","label":"日落桃粉","shortLabel":"日落桃粉","en":"Sunset Peach","tone":"light","desc":"珊瑚玫粉到暖橘蜜桃 · 柔暖浅渐变"},
  ];
  const aliases = {"sakura-gold":"oat-honey","cocoa-light":"oat-honey","cyber-cyan":"aurora","liquid-dark":"aurora","liquid":"aurora","glass":"aurora","glass-dark":"aurora","glass-light":"liquid-light"};
  const legacy = {"sakura-gold":"樱子粉","cocoa-light":"浅可可","cyber-cyan":"赛博霓青","liquid-dark":"澄澈深雾","liquid":"澄澈深雾","glass":"澄澈深雾","glass-dark":"澄澈深雾","glass-light":"澄澈浅雾"};
  const theme = (raw) => {const requested=String(raw||"aurora").trim().toLowerCase();const key=aliases[requested]||requested;return themes.find(x=>x.id===key)||themes[0];};
  const layouts = [
    {id:"bento",label:"标准双栏",shortLabel:"标准双栏",en:"Standard split",desc:"先操作。左边功耗与温控，右边悬浮窗与刷新率。"},
    {id:"cockpit",label:"监控优先",shortLabel:"监控优先",en:"Monitor first",desc:"先看状态。读数与温控图放前面，常用控制排在后面。"}
  ];
  const normalizeLayout = raw => raw==="cockpit"?"cockpit":"bento";
  const notices=[
    {id:"capsule",label:"流光胶囊",en:"Glow capsule",desc:"全圆角 · 微渐变"},
    {id:"glass",label:"通透半透明",en:"Glass",desc:"半透明底 · 实色字"},
    {id:"simple",label:"极简卡片",en:"Minimal card",desc:"小圆角 · 主题色条"},
    {id:"outline",label:"轻描边悬浮",en:"Light outline",desc:"轻透底 · 细亮边"},
    {id:"contrast",label:"高对比醒目",en:"High contrast",desc:"强反差 · 粗描边"}
  ];
  const normalizeNotice = raw=>{const id=String(raw||"").trim().toLowerCase();return notices.some(x=>x.id===id)?id:"capsule";};
  const noticeExamples={
    info:{title:"插电 · 80W",mark:"⚡",name:"功耗"},
    success:{title:"内存清理完成",mark:"🧹",name:"清理"},
    warn:{title:"电量 15% · 请接电源",mark:"🔋",name:"低电"},
    error:{title:"截图失败 · 无可用屏幕",mark:"📷",name:"失败"},
    danger:{title:"关闭《示例游戏》？",detail:"未保存的进度可能丢失。",mark:"!",name:"危险确认"}
  };
  const safeText=x=>String(x??"").replace(/[&<>"]/g,a=>({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;"}[a]));
  const selectedBadge=applied=>applied?'<span class="mt-look-current" data-i18n-en="Current">✓ 当前使用</span>':"";
  function renderThemeStudio(settings,look,hasWallpaper=false,compact=false) {
    const applied=theme(settings?.uiTheme), picked=theme(look.theme||applied.id);
    const usingWallpaper=look.wallpaper&&hasWallpaper;
    const oldLabel=legacy[String(settings?.uiTheme||"").trim().toLowerCase()];
    return `<section class="mt-look-studio ${compact?"mt-look-compact":""}" aria-label="主题配色">
      <header class="mt-look-header"><strong data-i18n-en="Theme palette">主题配色</strong><span class="mt-look-applied">当前：${applied.label}</span></header>
      ${oldLabel?`<p role="status" class="mt-look-note">原「${oldLabel}」归入相近的「${applied.label}」，未改成浅色。应用前不会写入偏好。</p>`:""}
      <div class="mt-look-palette">${["dark","light"].map(tone=>`<div class="mt-look-group">
        <span class="mt-look-group-title">${tone==="dark"?"深色 · 5 套":"浅色 · 3 套"}</span>
        <div class="mt-look-grid">${themes.filter(t=>t.tone===tone).map(t=>`<button type="button"
          class="mt-look-theme-option" data-look-theme="${t.id}" data-focusable="true"
          aria-pressed="${picked.id===t.id}" aria-label="${t.label}，${t.desc}${t.id===applied.id?"，当前使用":""}">
          <span class="mt-look-theme-sample" data-look-palette="${t.id}" aria-hidden="true">
            <i class="mt-look-mini-normal" data-i18n-en="Focus">焦点</i><i class="mt-look-mini-active" data-i18n-en="Selected">✓ 选中</i><i class="mt-look-mini-track"></i>
          </span><span class="mt-look-option-label">${t.label}${selectedBadge(t.id===applied.id)}</span>
          <small>${t.desc}</small>
        </button>`).join("")}</div>
      </div>`).join("")}</div>
      <div class="mt-look-preview ${usingWallpaper?"mt-look-see-wallpaper":""}" data-look-palette="${picked.id}" aria-label="当前预览">
        <header><strong>预览：${picked.label}</strong><span>只预览，不改变当前主题</span></header>
        <div class="mt-look-sample-surface"><span>刷新率</span><span class="mt-look-demo-control">60 Hz</span><span class="mt-look-demo-control mt-look-demo-selected">120 Hz ✓</span><span class="mt-look-sample-track" aria-hidden="true"></span></div>
      </div>
      <div class="mt-look-actions">
        ${hasWallpaper?`<button class="btn btn-sm" type="button" data-look-wallpaper="1" data-focusable="true" aria-pressed="${!!usingWallpaper}">${usingWallpaper?"对比中性底":"用我的壁纸对比"}</button>`:""}
        <button class="btn btn-sm" type="button" data-look-theme="aurora" data-look-default="theme" data-focusable="true">预览默认</button>
        <button class="btn btn-sm" type="button" data-look-reset="theme" data-focusable="true" ${picked.id===applied.id&&!usingWallpaper?"disabled":""}>取消预览</button>
        <button class="btn btn-primary" type="button" data-look-apply="theme" data-focusable="true" ${picked.id===applied.id&&!oldLabel?"disabled":""}>应用主题</button>
      </div>
    </section>`;
  }
  function renderLayoutStudio(settings,look,compact=false) {
    const applied=normalizeLayout(settings?.uiLayout), picked=normalizeLayout(look.layout||applied);
    return `<section class="mt-look-studio ${compact?"mt-look-compact":""}" aria-label="快捷总控布局">
      <header class="mt-look-header"><strong>快捷总控布局</strong><span>同一窗口、同一背景，只比较组件位置</span></header>
      <div class="mt-look-layout-grid">${layouts.map(l=>`<button type="button" class="mt-look-layout-option"
        data-look-layout="${l.id}" data-focusable="true" aria-pressed="${picked===l.id}">
        <span class="mt-look-map" data-layout-example="${l.id}" aria-hidden="true">
          <span class="mt-map-meter">状态</span><span class="mt-map-power">功耗</span><span class="mt-map-fan">温控</span><span class="mt-map-osd">悬浮窗</span><span class="mt-map-display">刷新率</span>
        </span><span class="mt-look-option-label">${l.label}${selectedBadge(applied===l.id)}</span><small>${l.desc}</small>
      </button>`).join("")}</div>
      <p class="mt-look-note">只改变「快捷总控」的排列，不改变任何参数。窄窗可以自然滚动。</p>
      <div class="mt-look-actions">
        <button class="btn btn-sm" type="button" data-look-layout="bento" data-look-default="layout" data-focusable="true">预览默认</button>
        <button class="btn btn-sm" type="button" data-look-reset="layout" data-focusable="true" ${picked===applied?"disabled":""}>取消预览</button>
        <button class="btn btn-primary" type="button" data-look-apply="layout" data-focusable="true" ${picked===applied?"disabled":""}>应用布局</button>
      </div>
    </section>`;
  }
  function renderNoticeStudio(settings,look,compact=false) {
    const applied=normalizeNotice(settings?.noticeStyle), picked=normalizeNotice(look.notice||applied);
    const kind=Object.hasOwn(noticeExamples,look.noticeExample)?look.noticeExample:"success", x=noticeExamples[kind];
    return `<section class="mt-look-studio ${compact?"mt-look-compact":""}" aria-label="弹窗样式">
      <header class="mt-look-header"><strong>弹窗样式</strong><span>当前：${notices.find(x=>x.id===applied).label}</span></header>
      <div class="mt-look-notice-options">${notices.map(t=>`<button class="btn mt-look-notice-choice" type="button" data-look-notice="${t.id}"
        data-focusable="true" aria-pressed="${t.id===picked}">${t.label}${selectedBadge(t.id===applied)}<small>${t.desc}</small></button>`).join("")}</div>
      <div class="mt-look-actions" role="group" aria-label="弹窗示例">${Object.entries(noticeExamples).map(([k,v])=>`<button class="btn btn-sm"
        type="button" data-look-notice-example="${k}" aria-pressed="${k===kind}" data-focusable="true">${v.name}</button>`).join("")}</div>
      <div class="mt-notice-example" data-notice-preview-style="${picked}" data-notice-kind="${kind}" aria-label="仅为样式预览">
        <span class="mt-notice-example-mark" aria-hidden="true">${x.mark}</span>
        <div><strong>${x.title}</strong>${x.detail?`<p>${x.detail}</p>`:""}${kind==="danger"?'<div class="mt-notice-demo-actions"><span>继续游戏</span><span>关闭游戏</span></div>':""}</div>
      </div>
      <p class="mt-look-note">这个示例不会执行操作。危险确认不会因通知静音而消失。</p>
      <div class="mt-look-actions">
        <button class="btn btn-sm" type="button" data-look-notice="capsule" data-look-default="notice" data-focusable="true">预览默认</button>
        <button class="btn btn-sm" type="button" data-look-reset="notice" data-focusable="true" ${picked===applied?"disabled":""}>取消预览</button>
        <button class="btn btn-primary" type="button" data-look-apply="notice" data-focusable="true" ${picked===applied?"disabled":""}>应用弹窗样式</button>
      </div>
    </section>`;
  }

  function normalizeCleanStatus(raw) {
    if(!raw||!["idle","running","cooldown"].includes(raw.phase)||!Number.isSafeInteger(raw.revision)||raw.revision<0)return null;
    return {phase:raw.phase,revision:raw.revision,runId:raw.runId??null,
      outcome:["completed","partial","failed","not-run"].includes(raw.outcome)?raw.outcome:null,
      reasonCode:typeof raw.reasonCode==="string"?raw.reasonCode:null,remainingMs:Math.max(0,Math.min(30000,Number(raw.remainingMs)||0)),
      summary:raw.summary&&typeof raw.summary==="object"?{gameProtected:raw.summary.gameProtected===true,
        protectedReason:typeof raw.summary.protectedReason==="string"?raw.summary.protectedReason:null,
        globalSucceeded:typeof raw.summary.globalSucceeded==="number"?raw.summary.globalSucceeded>0:raw.summary.globalSucceeded===true,
        detail:typeof raw.summary.detail==="string"?raw.summary.detail:null,
        standbyOnly:raw.summary.standbyOnly===true}:null};
  }
  function acceptCleanStatus(previous,raw,now) {
    const next=normalizeCleanStatus(raw);
    if(!next||(previous&&next.revision<previous.revision))return previous||null;
    const sameRevision=previous?.revision===next.revision;
    // A revision can be reread with less cooldown left; it cannot identify different work or a new phase.
    if(sameRevision&&(previous.phase!==next.phase||previous.runId!==next.runId||
      previous.outcome!==next.outcome||previous.reasonCode!==next.reasonCode||
      previous.summary?.gameProtected!==next.summary?.gameProtected||
      previous.summary?.protectedReason!==next.summary?.protectedReason||
      previous.summary?.globalSucceeded!==next.summary?.globalSucceeded||
      previous.summary?.detail!==next.summary?.detail))return previous;
    const end=now+next.remainingMs;
    return {...next,end:sameRevision?Math.min(previous.end,end):end};
  }
  function cleanOutcome(status) {
    if(!status)return "";
    switch(status.outcome){
      case "completed":return "内存清理完成。";
      case "partial":return status.summary?.gameProtected
        ? status.summary.globalSucceeded?"清理部分完成。游戏保护已限制后续操作。":"游戏运行中，仅完成了允许的清理。"
        :"清理部分完成，有些项目未能清理。";
      case "failed":return status.reasonCode==="not-confirmed"?"没能确认清理完成。":"内存清理未完成。";
      case "not-run":return status.reasonCode==="admin-required"?"未开始清理，需要管理员权限。"
        :status.reasonCode==="game-protected"?(status.summary?.protectedReason?`未开始清理：游戏保护已启用（${status.summary.protectedReason}）。`:"未开始清理：游戏保护已启用。"):"这次没有执行清理。";
      default:return "";
    }
  }
  function cleanPresentation(status,now,pending=false) {
    if(pending||status?.phase==="running")return {label:"正在清理…",detail:"正在清理内存",busy:true,locked:true};
    if(status?.phase==="cooldown"){
      const seconds=Math.max(0,Math.ceil((status.end-now)/1000));
      return {label:seconds?`${seconds} 秒后可再清理`:"正在确认状态…",detail:status?.summary?.detail||cleanOutcome(status),busy:false,locked:true};
    }
    return {label:"内存清理",detail:status?.summary?.detail||cleanOutcome(status),busy:false,locked:false};
  }
  window.MaxToolAppearanceStudio={themes,theme,layouts,normalizeLayout,notices,normalizeNotice,
    renderThemeStudio,renderLayoutStudio,renderNoticeStudio,normalizeCleanStatus,acceptCleanStatus,cleanOutcome,cleanPresentation};
})();
