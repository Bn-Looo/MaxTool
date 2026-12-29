(()=>{
  const nav=[...document.querySelectorAll("[data-tab],[data-page],.side-item,.nav-item,.sb-item")].map(e=>({cls:String(e.className).slice(0,30),tab:e.dataset.tab||e.dataset.page||"",txt:e.textContent.trim().slice(0,16)})).slice(0,50);
  const ids=[...document.querySelectorAll("[id]")].map(e=>e.id).filter(i=>/cpuFreq|hhCard|card-|page-/.test(i)).slice(0,40);
  return JSON.stringify({nav:nav,ids:ids,bodyClass:document.body.className});
})()
