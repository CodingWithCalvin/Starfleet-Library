import {compareLabels, formats, seriesNames} from './shared/catalog.js';
import {escape} from './member-avatar.js';
import {coverChoices} from './featured-covers.js';

export function editionComparison(source, target) {
  const rows = [
    ['Title', m => m.title], ['Author', m => m.authors], ['Format', m => formats[m.format]],
    ['ISBN', m => m.isbn], ['Publisher identifier', m => m.publisherIdentifier],
    ['Series', m => [seriesNames[m.series], m.bookNumber && '#' + m.bookNumber].filter(Boolean).join(' · ')]
  ];
  const visible = rows.filter(([label, get]) => {
    if (label === 'Title' || label === 'Format') return true;
    if (label === 'ISBN' || label === 'Publisher identifier') return get(source) || get(target);
    return get(source) !== get(target);
  });
  return `<div class="table-wrap"><table class="edition-comparison" aria-label="Compare editions"><thead><tr><th scope="col">Detail</th><th scope="col">Edition to move</th><th scope="col">Edition to join</th></tr></thead>
    <tbody>${visible.map(([label, get]) => `<tr><th scope="row">${label}</th><td>${escape(get(source) || '—')}</td><td>${escape(get(target) || '—')}</td></tr>`).join('')}</tbody></table></div>`;
}

export function linkEditions(source, {modal, api, busy, submitted}) {
  modal('Link editions', `<p>Find another edition of <strong>${escape(source.metadata.title)}</strong>. If approved, this edition will join the selected edition’s work and share its cover group.</p>
    <form id="link-search" class="lookup-row"><label>Search the catalog by title or ISBN<input name="query" type="search" maxlength="200" value="${escape(source.metadata.title)}" required></label><button type="submit">Find editions</button></form>
    <p id="link-results" role="status"></p>
    <form id="link-proposal" hidden><label>Edition to join<select name="targetEditionId" required></select></label><div id="link-comparison" class="form-section"></div>
      <button class="primary" type="submit" disabled>Submit link for review</button></form>`);
  const search = document.querySelector('#link-search');
  const query = search.elements.query;
  const status = document.querySelector('#link-results');
  const proposal = document.querySelector('#link-proposal');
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
      status.textContent = matches.size ? 'Choose an edition to compare.' : 'No matching editions in another work. Try another title or ISBN.';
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
