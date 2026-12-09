import {formats} from '/shared/catalog.js';
import {escape} from './member-avatar.js';

const fields = {
  authors:'Author', cover:'Cover image', identifier:'ISBN or publisher identifier',
  pageCount:'Page count (print)', publicationYear:'Publication year', publisher:'Publisher', authorCredits:'Unlinked author credits'
};
const pageSize = 25;

export async function showIncompleteMetadata(content, count, api, current) {
  content.innerHTML = `<div class="metadata-review">
    <label>Missing field<select><option value="">All missing fields</option>${Object.entries(fields)
      .map(([key, label]) => `<option value="${key}">${label}</option>`).join('')}</select></label>
    <div class="metadata-results"></div>
    <div class="actions metadata-pages" hidden><button type="button">Previous</button><button type="button">Next</button></div></div>`;
  const select = content.querySelector('select');
  const results = content.querySelector('.metadata-results');
  const pages = content.querySelector('.metadata-pages');
  const [previous, next] = pages.querySelectorAll('button');
  let skip = 0, requestNumber = 0;

  async function load(offset) {
    const request = ++requestNumber;
    const query = new URLSearchParams({skip:offset, take:pageSize});
    if (select.value) query.set('reason', select.value);
    results.setAttribute('aria-busy','true');
    results.replaceChildren();
    count.textContent = 'Loading editions…';
    previous.disabled = next.disabled = true;
    const stillCurrent = () => current() && request === requestNumber;
    try {
      const {items, total} = await api('/api/catalog/incomplete?' + query);
      if (!stillCurrent()) return;
      if (!items.length && offset && total) return load(Math.floor((total - 1) / pageSize) * pageSize);
      skip = offset;
      count.textContent = total ? `${offset + 1}–${offset + items.length} of ${total} ${total===1?'edition':'editions'}` : '0 editions';
      results.innerHTML = items.length ? items.map(({edition, reasons}) => {
        const m = edition.metadata;
        const details = [m.authors, formats[m.format], m.isbn || m.publisherIdentifier].filter(Boolean);
        return `<article><div><h2>${escape(m.title)}</h2><p class="muted">${details.map(escape).join(' · ')}</p>
          <p><strong>Missing</strong> ${reasons.map(key => escape(fields[key] || key)).join(', ')}</p></div>
          <button type="button" data-correct="${escape(edition.id)}" aria-label="Propose a correction for ${escape(m.title)}">Propose a correction</button></article>`;
      }).join('') : `<p class="empty">${select.value ? 'No editions are missing this field.' : 'All approved editions have the metadata checked here.'}</p>`;
      pages.hidden = total <= pageSize;
      previous.disabled = offset === 0;
      next.disabled = offset + items.length >= total;
    } catch (error) {
      if (!stillCurrent()) return;
      count.textContent = '';
      pages.hidden = true;
      results.innerHTML = '<p role="alert"></p><button type="button">Try again</button>';
      results.querySelector('p').textContent = error.message;
      results.querySelector('button').onclick = () => load(offset);
    } finally {
      if (stillCurrent()) results.removeAttribute('aria-busy');
    }
  }
  select.onchange = () => load(0);
  previous.onclick = () => load(Math.max(0,skip-pageSize));
  next.onclick = () => load(skip+pageSize);
  await load(0);
}
