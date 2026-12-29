(() => {
  "use strict";
  let data=null, pending=false, feedback="", generation=0;
  const esc=s=>String(s??"").replace(/[&<>"']/g,c=>({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[c]));
  function markup(){
    const busy=pending?"disabled":"",rows=Array.isArray(data?.rows)?data.rows:[],owned=Array.isArray(data?.pending)?data.pending:[];
    return `<section class="hh-card mt-sleep-card" data-wake-device-panel>
      <header class="hh-card-head"><span class="hh-card-title">防误醒设备</span><span class="pill-badge">${owned.length?"有还原记录":"手动管理"}</span></header>
      <div class="cw-group" style="overflow-wrap:anywhere">
        <div class="cw-row mt-sleep-row"><div class="cw-row-copy"><strong>Windows 设备唤醒权限</strong><span class="cw-row-sub">默认保留系统设置。只处理能唯一确认的鼠标、网卡；键盘和电源键不动。现代待机（S0）实际效果待设备验证。</span></div></div>
        <div class="cw-row mt-sleep-row"><button type="button" class="pill-btn small" data-wake-list data-focusable="true" ${busy}>${pending?"处理中…":"读取可管理设备"}</button></div>
        ${feedback?`<p class="cw-row-sub" role="status" style="padding:0 12px">${esc(feedback)}</p>`:""}
        ${rows.filter(d=>d.enabled===true&&!d.managed).map(d=>`<div class="cw-row mt-sleep-row"><div class="cw-row-copy"><strong>${esc(d.label)}</strong><span class="cw-row-sub">${esc(d.deviceId)}</span></div><button type="button" class="pill-btn small" data-wake-off="${esc(d.token)}" data-focusable="true" ${busy}>关闭此设备唤醒</button></div>`).join("")}
        ${owned.map(d=>`<div class="cw-row mt-sleep-row"><div class="cw-row-copy"><strong>${esc(d.label)}</strong><span class="cw-row-sub">原值：允许唤醒 · ${esc(d.deviceId)}</span>${d.stage!=="verified"?'<span class="cw-row-sub">上次写入未核验，不会自动还原。</span>':""}</div><button type="button" class="pill-btn small" data-wake-restore="${esc(d.id)}" data-focusable="true" ${busy}>还原原设置</button></div>`).join("")}
        ${data?.history?.length?`<details style="padding:5px 12px"><summary data-focusable="true">最近还原记录</summary>${data.history.map(e=>`<p class="cw-row-sub">${esc(new Date(e.at).toLocaleString())} · ${esc(e.device)} · ${esc(e.status)}</p>`).join("")}</details>`:""}
      </div></section>`;
  }
  function render(){return markup()}
  function bind(api){
    const panel=document.querySelector("[data-wake-device-panel]");if(!panel||panel.dataset.bound)return;panel.dataset.bound="1";
    const run=async(method,payload={})=>{
      if(pending)return;pending=true;const mine=++generation;feedback="";api.render();
      try{
        const r=await api.rpc(method,payload);if(mine!==generation)return;
        if(method==="listWakeDevices"){data=r;feedback=r?.message||"未能确认设备列表。";}
        else {data=null;feedback=r?.message||"未收到设备读回。";try{const next=await api.rpc("listWakeDevices",{});if(mine===generation)data=next;}catch{}}
      }catch{if(mine===generation){data=null;feedback="未收到结果。请重新读取；不要重复写入。";}}
      finally{if(mine===generation){pending=false;api.render();}}
    };
    panel.querySelector("[data-wake-list]")?.addEventListener("click",()=>run("listWakeDevices"));
    panel.querySelectorAll("[data-wake-off]").forEach(b=>b.addEventListener("click",()=>{
      const d=data?.rows?.find(x=>x.token===b.dataset.wakeOff);if(!d||pending)return;
      api.review("关闭此设备唤醒？",d.label+"。仅修改这个设备的 Windows 唤醒许可；保留原值，可在这里还原。",()=>run("disableDeviceWake",{token:d.token,confirmed:true}));
    }));
    panel.querySelectorAll("[data-wake-restore]").forEach(b=>b.addEventListener("click",()=>{
      const d=data?.pending?.find(x=>x.id===b.dataset.wakeRestore);if(!d||pending)return;
      const uncertain=d.stage!=="verified";
      api.review(uncertain?"确认覆盖这台设备当前的唤醒设置？":"还原原唤醒许可？",d.label+(uncertain?"。上次写入未核验。如果你后来手动关闭了唤醒，本操作会重新允许它唤醒电脑。":"。将仅还原该设备并读回核验。"),()=>run("restoreDeviceWake",{id:d.id,confirmed:true,...(uncertain?{acknowledgeUnverified:true}:{})}));
    }));
  }
  window.MaxToolWakeDevices={render,bind,invalidate(){generation++;data=null;pending=false;feedback="";}};
})();
