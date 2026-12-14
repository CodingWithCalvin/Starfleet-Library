import {catalogLabel, compareLabels, formats, seriesCodes, seriesNames} from '/shared/catalog.js';
import {escape} from './member-avatar.js';

const fields = {
  authors:'Author', cover:'Cover image', identifier:'ISBN or publisher identifier',
  pageCount:'Page count (print)', publicationYear:'Publication year', publisher:'Publisher', authorCredits:'Unlinked author credits'
};
const pageSize = 25;

export async function showIncompleteMetadata(content, count, api, current, filters) {
  const choices = [...seriesNames].map(([id, name]) => {
    const code = seriesCodes.get(id);
    return [id, code && code !== name ? `${name} (${code})` : name];
  }).sort((a,b) => compareLabels(a[1], b[1]));
  content.innerHTML = `<div class="metadata-review">
    <form class="controls metadata-filters" role="search" aria-label="Incomplete Metadata">
      <label>Search<input name="search" type="search" maxlength="200" placeholder="Title, author, ISBN or series…"></label>
      <label>Series<select name="series"><option value="">All series</option>${choices
        .map(([id, name]) => `<option value="${escape(id)}">${escape(name)}</option>`).join('')}</select></label>
      <label>Missing field<select name="reason"><option value="">All missing fields</option>${Object.entries(fields)
        .map(([key, label]) => `<option value="${key}">${label}</option>`).join('')}</select></label>
      <button type="button">Reset filters</button>
    </form>
    <div class="metadata-results"></div>
    <div class="actions metadata-pages" hidden><button type="button">Previous</button><button type="button">Next</button></div></div>`;
  const form = content.querySelector('form');
  const {search, series, reason} = form.elements;
  search.value = filters.search ?? '';
  series.value = filters.series ?? '';
  if (series.selectedIndex < 0) series.value = '';
  reason.value = filters.reason ?? '';
  const results = content.querySelector('.metadata-results');
  const pages = content.querySelector('.metadata-pages');
  const [previous, next] = pages.querySelectorAll('button');
  let timer, pending;

  async function load(offset) {
    if (!current()) return;
    clearTimeout(timer);
    pending?.abort();
    pending = new AbortController();
    const {signal} = pending;
    const query = new URLSearchParams({skip:offset, take:pageSize});
    for (const field of [search, series, reason]) {
      if (field.value.trim()) query.set(field.name, field.value.trim());
    }
    results.setAttribute('aria-busy','true');
    results.replaceChildren();
    count.textContent = 'Loading editions…';
    previous.disabled = next.disabled = true;
    const stillCurrent = () => current() && !signal.aborted;
    try {
      const {items, total} = await api('/api/catalog/incomplete?' + query, 'GET', undefined, signal);
      if (!stillCurrent()) return;
      if (!items.length && offset && total) return load(Math.floor((total - 1) / pageSize) * pageSize);
      filters.skip = offset;
      count.textContent = total ? `${offset + 1}–${offset + items.length} of ${total} ${total===1?'edition':'editions'}` : '0 editions';
      results.innerHTML = items.length ? items.map(({edition, reasons}) => {
        const m = edition.metadata;
        const details = [catalogLabel(m), m.authors, formats[m.format], m.isbn || m.publisherIdentifier].filter(Boolean);
        return `<article><div><h2>${escape(m.title)}</h2><p class="muted">${details.map(escape).join(' · ')}</p>
          <p><strong>Missing</strong> ${reasons.map(key => escape(fields[key] || key)).join(', ')}</p></div>
          <button type="button" data-correct="${escape(edition.id)}" aria-label="Propose a correction for ${escape(m.title)}">Propose a correction</button></article>`;
      }).join('') : `<p class="empty">${series.value || search.value.trim() ? 'No incomplete editions match these filters.' : reason.value ? 'No editions are missing this field.' : 'All approved editions have the metadata checked here.'}</p>`;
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
  function update(delay = 0) {
    clearTimeout(timer);
    pending?.abort();
    Object.assign(filters, {search:search.value, series:series.value, reason:reason.value, skip:0});
    if (delay) {
      previous.disabled = next.disabled = true;
      timer = setTimeout(() => load(0), delay);
    } else load(0);
  }
  search.oninput = () => update(250);
  series.onchange = reason.onchange = () => update();
  form.onsubmit = event => { event.preventDefault(); update(); };
  form.querySelector('button').onclick = () => { form.reset(); update(); };
  previous.onclick = () => load(Math.max(0,filters.skip-pageSize));
  next.onclick = () => load(filters.skip+pageSize);
  await load(filters.skip ?? 0);
}
