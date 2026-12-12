import {compareLabels, formats, seriesNames, publicationLabel} from './shared/catalog.js';
import {watchPopupForm} from './popup-edits.js';
import {escape} from './member-avatar.js';
import {coverChoices} from './featured-covers.js';

export function linkedEditionButton(id, count) {
  if (!Number.isInteger(count) || count < 2) return '';
  const label = count + ' linked editions';
  return `<button type="button" class="linked-edition-count" data-linked-editions="${escape(id)}" aria-label="${label}" title="${label}" aria-haspopup="dialog">
    <svg aria-hidden="true" width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"><path d="M10 13a4 4 0 0 0 6 1l4-4a4 4 0 0 0-6-6l-2 2m2 5a4 4 0 0 0-6-1l-4 4a4 4 0 0 0 6 6l2-2"/></svg>
    <span>${count}<span class="linked-edition-words"> linked editions</span></span></button>`;
}

export function linkedEditionList(editions, selectedId) {
  return `<ul class="linked-edition-list">${editions.map(({id, metadata:m}) => {
    const identifier = m.isbn ? 'ISBN ' + m.isbn : m.publisherIdentifier && 'Publisher ID ' + m.publisherIdentifier;
    const details = [formats[m.format], identifier, m.publisher, m.publicationYear].filter(Boolean).join(' · ');
    return `<li><button type="button" data-edition="${escape(id)}"><strong>${escape(m.title)}</strong><small>${escape(details)}</small>${id === selectedId ? '<small class="linked-edition-current">This edition</small>' : ''}</button></li>`;
  }).join('')}</ul>`;
}

export function editionLinkDescription(source, target, state = 0) {
  const first = formats[source.format]?.toLowerCase();
  const second = formats[target.format]?.toLowerCase();
  let editions;
  if (source.title === target.title) {
    const formatsLabel = first !== second && first && second ? 'the ' + first + ' and ' + second + ' editions'
      : first ? 'the two ' + first + ' editions' : 'the two editions';
    editions = formatsLabel + ' of “' + source.title + '”';
  } else {
    editions = '“' + source.title + '” and “' + target.title + '”';
  }
  const outcome = state === 1 ? 'Approval linked ' + editions
    : state === 0 ? 'Approval will link ' + editions : 'This proposal requested a link between ' + editions;
  const publication = source.kind === 1 ? 'comic' : 'book';
  return outcome + ' as one ' + publication + ' in Cover view and one expandable row in the catalog table. Each edition keeps its ISBN, and members keep their individual copies.';
}

export function editionComparison(source, target, hasExistingLinks = false) {
  const headings = [source, target].map((m, i) => {
    const format = formats[m.format] || 'Edition';
    if (source.format !== target.format) return format;
    const id = m.isbn || m.publisherIdentifier;
    const other = i === 0 ? target : source;
    return format + ' · ' + (id && id !== (other.isbn || other.publisherIdentifier) ? id : i + 1);
  });
  const groupNote = hasExistingLinks
    ? `<p>Only the <strong>${escape(headings[0])}</strong> edition will join the <strong>${escape(headings[1])}</strong> group. Its other linked editions will stay in their current group.</p>`
    : '';
  const rows = [
    ['Title', m => m.title], ['Author', m => m.authors],
    ['Publication type', publicationLabel], ['ISBN', m => m.isbn], ['Publisher identifier', m => m.publisherIdentifier],
    ['Series', m => [seriesNames.get(m.series), m.bookNumber && '#' + m.bookNumber].filter(Boolean).join(' · ')]
  ];
  const visible = rows.filter(([label, get]) => {
    if (label === 'Title') return true;
    if (label === 'ISBN' || label === 'Publisher identifier') return get(source) || get(target);
    return get(source) !== get(target);
  });
  return `<div class="table-wrap"><table class="edition-comparison" aria-label="Compare editions"><thead><tr><th scope="col">Detail</th><th scope="col">${escape(headings[0])}</th><th scope="col">${escape(headings[1])}</th></tr></thead>
    <tbody>${visible.map(([label, get]) => `<tr><th scope="row">${label}</th><td>${escape(get(source) || '—')}</td><td>${escape(get(target) || '—')}</td></tr>`).join('')}</tbody></table></div>${groupNote}`;
}

export function linkEditions(source, {modal, api, busy, submitted}) {
  modal('Link editions', `<p>Find another edition of <strong>${escape(source.metadata.title)}</strong> to link with this one. Once approved, the editions share one expandable row in the catalog table and appear together in Cover view.</p>
    <form id="link-search" class="lookup-row"><label>Search the catalog by title, author or ISBN<input name="query" type="search" maxlength="200" value="${escape(source.metadata.title)}" required></label><button type="submit">Find editions</button></form>
    <p id="link-results" role="status"></p>
    <form id="link-proposal" hidden><label>Edition to link with<select name="targetEditionId" required></select></label><div id="link-comparison" class="form-section"></div>
      <button class="primary" type="submit" disabled>Submit link for review</button></form>`);
  const search = document.querySelector('#link-search');
  const query = search.elements.query;
  const status = document.querySelector('#link-results');
  const proposal = document.querySelector('#link-proposal');
  watchPopupForm(proposal);
  const select = proposal.elements.targetEditionId;
  const compare = proposal.querySelector('#link-comparison');
  const submit = proposal.querySelector('button');
  const matches = new Map();
  function resetSelection() {
    matches.clear();
    status.textContent = '';
    proposal.hidden = true;
    select.replaceChildren(new Option('Choose an edition', ''));
    compare.replaceChildren();
    submit.disabled = true;
  }
  query.oninput = resetSelection;
  search.onsubmit = event => {
    event.preventDefault();
    resetSelection();
    const terms = query.value.trim();
    if (!terms) { query.focus(); return; }
    busy(event.submitter, async () => {
      const result = await api('/api/catalog?q=' + encodeURIComponent(terms));
      if (!search.isConnected || query.value.trim() !== terms) return;
      const candidates = result.editions.filter(item => item.id !== source.id && item.workId !== source.workId && item.metadata.kind === source.metadata.kind);
      const labels = candidates.map(item => {
        const m = item.metadata;
        return [item, [m.title, m.authors, formats[m.format], m.isbn || m.publisherIdentifier].filter(Boolean).join(' · ')];
      }).sort((a, b) => compareLabels(a[1], b[1]));
      for (const [item, label] of labels) {
        matches.set(item.id, item);
        select.add(new Option(label, item.id));
      }
      proposal.hidden = !matches.size;
      status.textContent = matches.size ? 'Choose an edition to compare before proposing a link.' : 'No matching editions available to link. Try another title, author or ISBN.';
      if (result.total > result.editions.length) status.textContent += ' Use a more specific search to narrow the results.';
    }, query);
  };
  select.onchange = () => {
    const target = matches.get(select.value);
    compare.innerHTML = target ? editionComparison(source.metadata, target.metadata) +
      coverChoices([source, target], target.featuredCoverAssetId, true) : '';
    submit.disabled = !target;
  };
  proposal.onsubmit = event => {
    event.preventDefault();
    const target = matches.get(select.value);
    if (!target) return;
    const coverEditionId = new FormData(proposal).get('coverEditionId');
    busy(event.submitter, async () => {
      const find = search.querySelector('button');
      query.disabled = find.disabled = select.disabled = true;
      try {
        const saved = await api('/api/catalog/' + encodeURIComponent(source.id) + '/link-proposals', 'POST', {
          baseVersion:source.version, targetEditionId:target.id, targetVersion:target.version,
          ...(coverEditionId ? {coverEditionId} : {})
        });
        if (proposal.isConnected) await submitted(saved);
      } finally {
        query.disabled = find.disabled = select.disabled = false;
      }
    }, select);
  };
}
