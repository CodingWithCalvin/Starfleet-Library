import {compareLabels, formats, seriesCodes, publicationLabel} from './shared/catalog.js';
import {authorLinks} from './author-picker.js';
import {escape} from './shared/html.js';
import {linkedEditionButton} from './edition-links.js?v=unified-catalog';

function editionFormat(book) {
  return formats[book.format] ?? 'Unknown format';
}

function editionSeries(book) {
  return [seriesCodes.get(book.series), book.bookNumber && '#' + book.bookNumber].filter(Boolean).join(' ') || '—';
}

function editionRow({book, edition}, options, workId) {
  const id = escape(edition.id);
  const attributes = workId
    ? ` class="catalog-edition-row" id="catalog-edition-${id}" data-work-edition="${escape(workId)}" hidden`
    : '';
  const linked = workId ? '' : linkedEditionButton(edition.id, edition.linkedEditionCount);
  const actions = options.admin
    ? `<td>${escape(options.catalogStatus(edition))}</td><td><div class="catalog-row-actions">${options.pendingReviewAction(edition)}${options.approvedEdition(edition) ? `<button type="button" data-correct="${id}">Propose correction</button>` : ''}</div></td>`
    : '';
  return `<tr${attributes}>
    <td><button type="button" class="link" data-edition="${id}">${escape(book.title)}</button>${linked}<small class="list-classification">${escape(publicationLabel(book))}</small></td>
    <td>${authorLinks(book)}</td><td>${escape(editionSeries(book))}</td><td>${escape(editionFormat(book))}</td>
    <td>${escape(book.isbn || edition.isbn13)}</td>${actions}
  </tr>`;
}

function workRows(editions, options) {
  const {book, edition} = editions[0];
  const workId = escape(edition.workId);
  const controls = editions.map(row => 'catalog-edition-' + escape(row.edition.id)).join(' ');
  const values = field => [...new Set(editions.map(({book}) => field(book)).filter(Boolean))].sort(compareLabels).map(escape).join(' · ');
  const awaiting = editions.filter(({edition}) => edition.pendingProposalId).length;
  const status = awaiting ? `Approved · ${awaiting} awaiting review` : 'Approved';
  return `<tbody><tr class="catalog-work-summary" data-work-summary="${workId}">
    <td><button type="button" class="catalog-work-toggle" data-toggle-work="${workId}" aria-expanded="false" aria-controls="${controls}">
      <span aria-hidden="true" class="catalog-work-chevron">›</span><span class="catalog-work-title">${escape(book.title)}</span>
      <span class="catalog-work-count">${editions.length} linked editions</span></button><small class="list-classification">${values(publicationLabel)}</small></td>
    <td>${[...new Set(editions.map(row => authorLinks(row.book)).filter(Boolean))].join(' · ')}</td><td>${values(editionSeries)}</td><td>${values(editionFormat)}</td><td>—</td>
    ${options.admin ? `<td>${status}</td><td></td>` : ''}
  </tr>${editions.map(row => editionRow(row, options, edition.workId)).join('')}</tbody>`;
}

export function renderCatalogTable(rows, options) {
  const groups = new Map();
  for (const row of rows) {
    const {edition} = row;
    const key = edition.workId && options.approvedEdition(edition) ? 'work/' + edition.workId : 'edition/' + edition.id;
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push(row);
  }

  const headings = ['Title', 'Author', 'Series / #', 'Format', 'ISBN'];
  if (options.admin) headings.push('Status', 'Actions');
  const body = [...groups.values()].map(group => group.length > 1
    ? workRows(group, options)
    : `<tbody>${editionRow(group[0], options)}</tbody>`).join('');
  return `<div class="table-wrap"><table class="catalog-table"><thead><tr>${headings.map(label => `<th scope="col">${label}</th>`).join('')}</tr></thead>${body}</table></div>`;
}

export function toggleCatalogWork(button) {
  const expanded = button.getAttribute('aria-expanded') !== 'true';
  button.setAttribute('aria-expanded', String(expanded));
  for (const row of button.closest('tbody').querySelectorAll('[data-work-edition]')) row.hidden = !expanded;
}
