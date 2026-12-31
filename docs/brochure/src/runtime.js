// Fills in icons, screenshots, footers and contact details. Author: admin@nexroa.com - Copyright (c) 2026 NEXORA
(() => {
  const { edition, copyright, contact } = window.BROCHURE;
  // <i class="ic" data-i="Gold"></i>: icon of assets/icons.js
  for (const e of document.querySelectorAll('[data-i]')) { const icon = window.ICONS[e.dataset.i]; if (!icon) throw new Error(`Unknown icon ${e.dataset.i}`); e.innerHTML = `<svg viewBox="${icon[0]}"><path d="${icon[1]}"/></svg>`; }
  // <figure class="shot" data-s="stock" data-c="x,y,width,height">caption</figure>: part of screenshots/stock.jpg, in its own pixels
  const waits = [];
  for (const f of document.querySelectorAll('.shot')) {
    const caption = f.innerHTML.trim(); const img = new Image(); img.src = `../screenshots/${f.dataset.s}.jpg`; img.alt = f.dataset.alt ?? caption.replace(/<[^>]+>/g, '');
    f.innerHTML = `<div class="frame">${f.classList.contains('window') ? '<div class="bar"><b></b><b></b><b></b></div>' : ''}<div class="view"></div></div>${caption ? `<figcaption>${caption}</figcaption>` : ''}`;
    const view = f.querySelector('.view'); view.append(img);
    waits.push(img.decode().then(() => {
      const [x, y, w, h] = f.dataset.c ? f.dataset.c.split(',').map(Number) : [0, 0, img.naturalWidth, img.naturalHeight];
      if (x + w > img.naturalWidth || y + h > img.naturalHeight) throw new Error(`Crop of ${f.dataset.s} is outside the picture`);
      view.style.aspectRatio = `${w} / ${h}`;
      img.style.cssText = `width:${100 * img.naturalWidth / w}%;left:${-100 * x / w}%;top:${-100 * y / h}%`;
    }));
  }
  for (const p of document.querySelectorAll('.page:not(.bare)')) { const head = document.createElement('header'); head.append(...p.querySelectorAll(':scope > .kicker, :scope > h2, :scope > .lead')); p.prepend(head); }
  document.querySelectorAll('.page').forEach((p, i) => { if (!p.classList.contains('bare')) p.insertAdjacentHTML('beforeend', `<footer><img src="../assets/nexora-mark.svg" alt=""><b>NEXORA</b><span>${edition}</span><em>${String(i + 1).padStart(2, '0')}</em></footer>`); });
  document.querySelectorAll('[data-copyright]').forEach((e) => { e.textContent = copyright; });
  const kinds = [['email', 'Mail', 'Email', (v) => `mailto:${v}`], ['phone', 'Mobile', 'Phone', (v) => `tel:${v.replace(/\s/g, '')}`], ['website', 'Global', 'Website', (v) => (/^https?:/.test(v) ? v : `https://${v}`)], ['address', 'Shop', 'Address', null]];
  for (const box of document.querySelectorAll('[data-contact]')) box.innerHTML = kinds.filter(([k]) => contact[k]).map(([k, icon, label, link]) => `<div><span class="ic"><svg viewBox="${window.ICONS[icon][0]}"><path d="${window.ICONS[icon][1]}"/></svg></span><p><small>${label}</small>${link ? `<a href="${link(contact[k])}">${contact[k]}</a>` : contact[k]}</p></div>`).join('');
  window.READY = Promise.all([document.fonts.ready, ...waits]).then(() => {
    // Build check: nothing may run over the footer or out of a page.
    return [...document.querySelectorAll('.page')].flatMap((p, i) => { const b = p.getBoundingClientRect(); const limit = (p.querySelector('footer')?.getBoundingClientRect().top ?? b.bottom);
      const bottom = Math.max(0, ...[...p.children].filter((c) => c.tagName !== 'FOOTER' && !c.classList.contains('deco')).map((c) => c.getBoundingClientRect().bottom)); return [{ page: i + 1, freeMm: Math.round((limit - bottom) / 3.7795) }]; });
  });
})();
