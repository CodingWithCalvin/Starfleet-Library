import {formats} from './shared/catalog.js';
import {watchPopupForm} from './popup-edits.js';
import {escape} from './member-avatar.js';

function thumbnail(assetId, alt) {
  return `<img referrerpolicy="origin" src="/api/covers/${encodeURIComponent(assetId)}" alt="${escape(alt)}">`;
}
function editionLabel(edition) {
  const m = edition.metadata;
  return [formats[m.format], m.isbn || m.publisherIdentifier].filter(Boolean).join(' · ');
}
export function coverChoices(editions, currentAssetId, optional = false) {
  const images = editions.filter(e => e.metadata.coverAssetId);
  if (!images.length) return optional ? '' : '<p class="muted">These editions have no approved cover artwork yet.</p>';
  return `<fieldset class="form-section"><legend>${optional?'Featured cover (optional)':'Featured cover'}</legend>
    ${optional?'<label class="check"><input type="radio" name="coverEditionId" value="" checked>Keep the current cover choice</label>':''}
    <div class="cover-options">${images.map(e => {
      const current = e.metadata.coverAssetId === currentAssetId;
      return `<label class="cover-choice"><input type="radio" name="coverEditionId" value="${escape(e.id)}" ${current?'disabled':''}>
        ${thumbnail(e.metadata.coverAssetId, '')}<span>${escape(e.metadata.title)}<small>${escape(editionLabel(e))}</small>${current?'<small>Current featured cover</small>':''}</span></label>`;
    }).join('')}</div></fieldset>`;
}
export function featuredComparison(workCover, approved = false) {
  const edition = workCover.edition;
  const priorLabel = approved ? 'Previous cover' : 'Current cover';
  return `<section class="form-section"><h3>Featured cover</h3><p>The shared cover appears when these editions are grouped together.</p>
    <div class="cover-comparison"><figure><figcaption>${priorLabel}</figcaption>${workCover.previousAssetId?thumbnail(workCover.previousAssetId,priorLabel):'<p>Automatic cover selection</p>'}</figure>
    <figure><figcaption>${approved?'Approved cover':'Proposed cover'}</figcaption>${thumbnail(edition.metadata.coverAssetId,'Cover of '+edition.metadata.title)}<p>${escape(edition.metadata.title)}<br>${escape(editionLabel(edition))}</p></figure></div>
    ${workCover.stale?'<p class="notice">The cover choices have changed since submission. Choose again in a new proposal.</p>':''}</section>`;
}
export function chooseFeaturedCover(source, options, {modal, api, busy, submitted}) {
  const editions = options.editions;
  modal('Choose featured cover', `<p>Choose the image to show for <strong>${escape(source.metadata.title)}</strong> in grouped cover views. The community reviews the choice.</p>
    <form id="featured-cover-form">${coverChoices(editions, options.featuredCoverAssetId)}<button class="primary" type="submit" disabled>Submit cover for review</button></form>`);
  const form = document.querySelector('#featured-cover-form');
  watchPopupForm(form);
  const submit = form.querySelector('button');
  const chosen = () => editions.find(e => e.id === new FormData(form).get('coverEditionId'));
  form.onchange = () => { submit.disabled = !chosen(); };
  form.onsubmit = event => {
    event.preventDefault();
    const edition = chosen();
    if (!edition) return;
    busy(event.submitter, async () => {
      const saved = await api('/api/catalog/' + encodeURIComponent(source.id) + '/cover-proposals', 'POST', {
        baseVersion:source.version, coverEditionId:edition.id, coverVersion:edition.version
      });
      if (form.isConnected) await submitted(saved);
    }, submit);
  };
}
