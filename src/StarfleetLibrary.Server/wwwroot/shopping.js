import {escape} from './shared/html.js';
import {formats, mainSeries, seriesCodes} from './shared/catalog.js';

export function shoppingCover(edition, cover, css) {
  const m = edition.metadata;
  return cover({...m, coverAssetId:m.coverAssetId || edition.featuredCoverAssetId}, css, edition.featuredCoverAssetId);
}

export function guideCard(item, index, cover, saved = [], numberLabel = '') {
  const editions = item.editions;
  const match = editions[0];
  const m = match?.metadata;
  const art = match && (match.featuredCoverAssetId || m.coverAssetId)
    ? shoppingCover(match, cover, 'shopping-cover') : '';
  const title = match
    ? `<button class="guide-title" data-shop-edition="${escape(match.id)}">${escape(item.title)}</button>`
    : escape(item.title);
  const identifier = item.isbn ? (item.isbnIsReference ? 'Reference ISBN ' : 'ISBN ') + item.isbn : m?.publisherIdentifier;
  const choices = editions.length > 1
    ? `<button class="link guide-choices" data-choices="${index}">View ${editions.length} editions</button>` : '';
  const editWishes = saved.map(({copy,book}, i) => {
    const detail = saved.length > 1 ? ' · ' + [formats[book.format], book.isbn || book.publisherIdentifier || (i + 1)].join(' ') : '';
    return `<button class="guide-edit-wish" data-edit-copy="${escape(copy.id)}">Edit wish${escape(detail)}</button>`;
  }).join('');
  return `<article class="guide-item"><span class="tick" aria-hidden="true"></span>
    <div class="guide-card-body">
      <div class="guide-book">
        ${art ? `<button class="guide-thumbnail" data-shop-edition="${escape(match.id)}" aria-label="View ${escape(item.title)}">${art}</button>` : ''}
        <div class="guide-summary">
          ${numberLabel ? `<span class="guide-number">${escape(numberLabel)}</span>` : ''}
          ${item.onWishlist ? '<span class="guide-wished">Wished For</span>' : ''}
          <h3>${title}</h3>
          ${m?.authors ? `<p class="guide-author">${escape(m.authors)}</p>` : ''}
          ${item.numbering ? `<p class="guide-numbers">${escape(item.numbering)}</p>` : ''}
          <p class="guide-identifiers"><span>Look for: ${escape(item.formats.join(', '))}</span>
            ${item.numbering && m?.publisher ? `<span>${escape(m.publisher)}</span>` : ''}
            ${identifier ? `<span>${match && !item.isbnIsReference ? formats[m.format]+' · ' : ''}${escape(identifier)}</span>` : ''}
            ${item.preferredISBN ? `<span>${escape(item.preferredISBN)}</span>` : ''}
          </p>
          ${choices}${editWishes}
        </div>
      </div>
      <div class="guide-context"><h4 id="guide-why-${index}">Why is this here?</h4>
        <ul class="guide-reasons" aria-labelledby="guide-why-${index}">${item.reasons.map(reason=>`<li>${escape(reason)}</li>`).join('')}</ul>
        ${item.ownedFormats.length ? `<p class="guide-owned">Already owned as ${escape(item.ownedFormats.join(', '))}</p>` : ''}
        ${item.formatReason ? `<p>${escape(item.formatReason)}</p>` : ''}
      </div>
    </div></article>`;
}

// The same edition picker serves catalog searches and multi-format guide cards.
export function shoppingPicker({editions, api, modal, cover, copies, addWish, busy}) {
  modal(editions ? 'Choose an edition' : 'Add from catalog', `
    <section class="shopping-picker">
      ${editions ? '' : `<form class="lookup-row"><label>Title, author or ISBN
        <input type="search" maxlength="200" autocomplete="off" autofocus></label>
        <button type="submit">Search</button></form>`}
      <p role="status" class="muted"></p>
      <div class="shopping-results"></div>
      <button class="shopping-more" hidden>Show more</button>
    </section>`);
  const panel = document.querySelector('.shopping-picker');
  const results = panel.querySelector('.shopping-results');
  const status = panel.querySelector('[role=status]');
  const more = panel.querySelector('.shopping-more');
  const input = panel.querySelector('input');
  function renderRow(e) {
    const m = e.metadata;
    const existing = copies().filter(c => c.editionId === e.id);
    const wished = existing.some(c => c.ownership === 1);
    const owned = existing.some(c => c.ownership === 0);
    const details = [seriesCodes.get(mainSeries(m)), formats[m.format], m.publisher, m.publicationYear].filter(Boolean);
    const identifier = m.isbn ? 'ISBN '+m.isbn : m.publisherIdentifier;
    return `<div class="shopping-row">
      <button data-shop-edition="${escape(e.id)}">
        ${shoppingCover(e, cover, 'shopping-cover')}
        <span><strong>${escape(m.title)}</strong>${m.authors ? `<small>${escape(m.authors)}</small>` : ''}
          <small>${escape(details.join(' · '))}</small>${identifier ? `<small>${escape(identifier)}</small>` : ''}
          ${owned ? '<small>In your collection</small>' : ''}</span>
      </button>
      ${wished ? '<span class="shopping-saved">On your wishlist</span>' : `<button class="shopping-wish" value="${escape(e.id)}">Add to wishlist</button>`}
    </div>`;
  }
  results.addEventListener('click', event => {
    const add = event.target.closest('.shopping-wish');
    if (!add) return;
    busy(add, async () => {
      await addWish(add.value);
      if (add.isConnected) {
        add.outerHTML = '<span class="shopping-saved" role="status">On your wishlist</span>';
      }
    });
  });
  if (editions) {
    results.innerHTML = editions.map(renderRow).join('');
    return;
  }
  let timer, request, loaded = 0;
  async function search(append = false) {
    clearTimeout(timer);
    request?.abort();
    const current = request = new AbortController();
    if (!append) {
      results.replaceChildren();
      loaded = 0;
    }
    status.textContent = 'Searching the catalog…';
    more.hidden = true;
    try {
      const params = new URLSearchParams({q:input.value.trim(), skip:loaded});
      const page = await api('/api/catalog?' + params, 'GET', undefined, current.signal);
      if (!panel.isConnected || current.signal.aborted || current !== request) return;
      results.insertAdjacentHTML('beforeend', page.editions.filter(e => e.version > 0 && !e.withdrawn).map(renderRow).join(''));
      loaded += page.editions.length;
      more.hidden = loaded >= page.total || !page.editions.length;
      status.textContent = loaded ? `Showing ${loaded} of ${page.total} approved ${page.total === 1 ? 'edition' : 'editions'}` :
        'No approved editions found. Try another title, author or ISBN.';
    } catch (error) {
      if (current === request && !current.signal.aborted) status.textContent = error.message;
    }
  }
  panel.querySelector('form').onsubmit = event => { event.preventDefault(); search(); };
  input.oninput = () => {
    request?.abort();
    clearTimeout(timer);
    more.hidden = true;
    results.replaceChildren();
    status.textContent = 'Searching the catalog…';
    timer = setTimeout(() => { if (panel.isConnected) search(); }, 250);
  };
  more.onclick = () => search(true);
  input.focus();
  search();
}
