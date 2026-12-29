(()=>{
  const navBtns=[...document.querySelectorAll('.tab-btn[data-nav]')].map(b=>({nav:b.dataset.nav,txt:(b.textContent||'').trim().slice(0,10),cls:b.className.slice(0,40)}));
  const root=document.querySelector('#app')||document.body;
  const ids=[...document.querySelectorAll('[id]')].map(e=>e.id).filter(i=>/Freq|freq/.test(i));
  return JSON.stringify({navBtns:navBtns, freqIds:ids, bodyClass:document.body.className, rootChildren:root.children.length, htmlLen:document.documentElement.innerHTML.length});
})()
