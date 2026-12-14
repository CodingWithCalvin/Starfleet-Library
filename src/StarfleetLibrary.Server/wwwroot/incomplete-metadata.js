import {catalogLabel, formats, publicationLabel, seriesCodes, seriesNames} from '/shared/catalog.js';
import {choiceOptions, classificationOptions, kindOptions} from './filter-options.js';
import {escape} from './shared/html.js';

const fields = {
  authors:'Author', cover:'Cover image', identifier:'ISBN or publisher identifier',
  pageCount:'Page count (print)', publicationYear:'Publication year', publisher:'Publisher', authorCredits:'Unlinked author credits'
};
const pageSize = 25;

function readFilters(key) {
  try { return JSON.parse(localStorage.getItem(key)) ?? {}; }
  catch { return {}; }
}

function saveFilters(key, values) {
  try {
    if (Object.values(values).some(value => value.trim())) localStorage.setItem(key, JSON.stringify(values));
    else localStorage.removeItem(key);
  } catch { /* Keep the filters in memory when browser storage is unavailable. */ }
}

export async function showIncompleteMetadata(content, count, api, current, filters, memberId) {
  const storageKey = 'starfleet.filters.incomplete.' + memberId;
  const choices = [...seriesNames].map(([id, name]) => {
    const code = seriesCodes.get(id);
    return [id, code && code !== name ? `${name} (${code})` : name];
  });
  content.innerHTML = `<div class="metadata-review">
    <form class="controls metadata-filters" role="search" aria-label="Incomplete Metadata">
      <label>Search<input name="search" type="search" maxlength="200" placeholder="Title, author, ISBN or series…"></label>
      <label>Series<select name="series">${choiceOptions(choices, 'All series')}</select></label>
      <label>Type<select name="kind">${kindOptions}</select></label>
      <label>Missing field<select name="reason">${choiceOptions(Object.entries(fields), 'All missing fields')}</select></label>
      <label>Publication classification<select name="classification">${classificationOptions}</select></label>
      <button type="button">Reset filters</button>
    </form>
    <div class="metadata-results"></div>
    <div class="actions metadata-pages" hidden><button type="button">Previous</button><button type="button">Next</button></div></div>`;
  const form = content.querySelector('form');
  const {search, series, reason, kind, classification} = form.elements;
  const saved = filters.values ?? readFilters(storageKey);
  if (typeof saved.search === 'string') search.value = saved.search.slice(0, search.maxLength);
  for (const select of form.querySelectorAll('select')) {
    if (typeof saved[select.name] === 'string') select.value = saved[select.name];
    if (select.selectedIndex < 0) select.value = '';
    select.onchange = () => update();
  }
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
    for (const [name, value] of new FormData(form)) {
      if (value.trim()) query.set(name, value.trim());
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
        const details = [catalogLabel(m), m.kind === 1 ? '' : publicationLabel(m), m.authors, formats[m.format], m.isbn || m.publisherIdentifier].filter(Boolean);
        return `<article><div><h2>${escape(m.title)}</h2><p class="muted">${details.map(escape).join(' · ')}</p>
          <p><strong>Missing</strong> ${reasons.map(key => escape(fields[key] || key)).join(', ')}</p></div>
          <button type="button" data-correct="${escape(edition.id)}" aria-label="Propose a correction for ${escape(m.title)}">Propose a correction</button></article>`;
      }).join('') : `<p class="empty">${series.value || kind.value || classification.value || search.value.trim() ? 'No incomplete editions match these filters.' : reason.value ? 'No editions are missing this field.' : 'All approved editions have the metadata checked here.'}</p>`;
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
    filters.skip = 0;
    filters.values = Object.fromEntries(new FormData(form));
    saveFilters(storageKey, filters.values);
    if (delay) {
      previous.disabled = next.disabled = true;
      timer = setTimeout(() => load(0), delay);
    } else load(0);
  }
  search.oninput = () => update(250);
  form.onsubmit = event => { event.preventDefault(); update(); };
  form.querySelector('button').onclick = () => { form.reset(); update(); };
  previous.onclick = () => load(Math.max(0,filters.skip-pageSize));
  next.onclick = () => load(filters.skip+pageSize);
  await load(filters.skip ?? 0);
}
