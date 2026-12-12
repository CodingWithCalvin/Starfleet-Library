import {publicationLabel} from './shared/catalog.js';
import {scanBarcode} from './camera.js';
import {clearFormError, showFormError} from './form-errors.js';

export function bookScanner({api, escape, cover, formats, viewEdition, submitEdition, searchTitle, signIn}) {
  const dialog = document.querySelector('#book-scanner');
  const find = selector => dialog.querySelector(selector);
  const heading = find('#scan-heading');
  const inputs = find('#scan-inputs');
  const results = find('#scan-results');
  const preview = find('#scan-preview');
  const video = find('#scan-video');
  const status = find('#scan-status');
  const retry = find('#scan-retry');
  const form = find('#scan-form');
  const code = find('#scan-code');
  let camera;
  let request;
  let signInCode;
  let applyToDraft;

  function stopCamera() {
    camera?.abort();
    camera = null;
    preview.hidden = true;
  }
  function stopRequest() {
    request?.abort();
    request = null;
  }
  function reset() {
    stopCamera();
    stopRequest();
    inputs.hidden = false;
    results.hidden = true;
    results.replaceChildren();
    results.onclick = null;
    retry.hidden = true;
    form.reset();
    form.querySelector('button').disabled = false;
    clearFormError(code);
    status.textContent = '';
    heading.textContent = applyToDraft ? 'Scan book for catalog' : 'Scan barcode';
  }
  function close() {
    applyToDraft = null;
    reset();
    if (dialog.open) dialog.close();
  }
  async function startCamera() {
    stopCamera();
    clearFormError(code);
    const capture = new AbortController();
    camera = capture;
    retry.hidden = true;
    preview.hidden = false;
    status.textContent = 'Point the camera at the barcode, or enter the number below.';
    try {
      const scanned = await scanBarcode(video, capture.signal);
      if (camera === capture && dialog.open) await lookup(scanned);
    } catch (failure) {
      if (camera !== capture || !dialog.open) return;
      stopCamera();
      status.textContent = failure.name === 'AbortError' ? 'Camera paused. Retry when ready or enter the number below.' : failure.message;
      retry.hidden = false;
    }
  }
  function openScanner(onCode) {
    applyToDraft = onCode;
    reset();
    dialog.showModal();
    startCamera();
  }
  function submissionCode(data, scanned) {
    const value = data.kind === 'retail' && scanned.supplement ? data.code + ' ' + scanned.supplement : data.code;
    return {kind: data.kind, value};
  }
  function useScannedCode(data, scanned) {
    const apply = applyToDraft;
    close();
    apply(submissionCode(data, scanned));
  }
  async function lookup(scanned) {
    stopCamera();
    stopRequest();
    const pending = new AbortController();
    request = pending;
    code.value = scanned.value;
    retry.hidden = true;
    clearFormError(code);
    status.textContent = 'Checking the library…';
    const button = form.querySelector('button');
    button.disabled = true;
    try {
      const query = new URLSearchParams({code: scanned.value});
      if (scanned.format) query.set('format', scanned.format);
      if (scanned.supplement) query.set('supplement', scanned.supplement);
      const data = await api('/api/scan?' + query, 'GET', undefined, pending.signal);
      if (request !== pending || !dialog.open) return;
      if (applyToDraft && !data.matches.length) useScannedCode(data, scanned);
      else renderResult(data, scanned);
    } catch (failure) {
      if (request !== pending || !dialog.open) return;
      status.textContent = '';
      const message = failure.status != null ? failure.message : 'The library could not be reached. Check your connection and try again.';
      showFormError(code, message, {invalid:failure.status === 400});
      retry.hidden = false;
    } finally {
      if (request === pending) {
        request = null;
        button.disabled = false;
      }
    }
  }

  function verdict(match) {
    if (match.owned) return 'You own this edition';
    if (match.wishlist) return 'This edition is on your wishlist';
    if (match.related.some(row => row.owned)) return 'You own another edition';
    if (match.related.some(row => row.wishlist)) return 'Another edition is on your wishlist';
    return 'This edition is new to your library';
  }
  function quantity(row) {
    return [row.owned && 'Owned ×' + row.owned, row.wishlist && 'Wishlist ×' + row.wishlist].filter(Boolean).join(' · ');
  }
  function relatedRows(editions) {
    return '<ul class="scan-related">' + editions.map(row => {
      const book = row.edition.metadata;
      const id = book.isbn ? 'ISBN ' + book.isbn : book.publisherIdentifier;
      return `<li><strong>${escape(formats[book.format])}</strong> · ${escape(quantity(row))}
        <small>${escape([book.title, id].filter(Boolean).join(' · '))}</small></li>`;
    }).join('') + '</ul>';
  }
  function editionResult(match, index, signedIn) {
    const m = match.edition.metadata;
    const editionInfo = [formats[m.format], publicationLabel(m), m.edition, m.publisher, m.publicationYear].filter(Boolean);
    const identifier = m.isbn ? 'ISBN ' + m.isbn : m.publisherIdentifier;
    const related = signedIn && match.related.length ? '<h4>Other editions in your library</h4>' + relatedRows(match.related) : '';
    return `<article class="scan-edition"><div class="scan-book">
        ${cover(m, 'scan-cover')}<div><h3>${escape(m.title)}</h3>${m.authors ? '<p>' + escape(m.authors) + '</p>' : ''}
          <p class="muted">${escape(editionInfo.join(' · '))}</p><small>${escape(identifier)}</small></div></div>
      ${signedIn && quantity(match) ? '<p class="scan-quantity">' + escape(quantity(match)) + '</p>' : ''}
      ${related}<button type="button" data-scan-edition="${index}">View edition</button></article>`;
  }
  function renderResult(data, scanned) {
    const {matches, signedIn} = data;
    const retail = data.kind === 'retail';
    const found = matches.length > 0;
    let title;
    let help = '';
    if (retail) {
      title = found ? 'Check the issue and edition' : 'Retail barcode';
      help = found ? 'Retail codes can be shared. Compare the title, issue and format on your copy before using a match.'
        : 'This retail code has no approved catalog match. Look inside the front cover for a 978 or 979 ISBN, or search by title.';
    } else if (found) {
      title = applyToDraft ? 'Edition already in the catalog' : signedIn ? verdict(matches[0]) : 'Approved edition found';
    } else {
      title = 'No approved edition found';
      help = 'Search by title to check for other editions, or submit this ISBN for community review.';
    }
    const displayedCode = [data.code, scanned.supplement].filter(Boolean).join(' + ');
    inputs.hidden = true;
    results.innerHTML = `<h3 class="scan-verdict">${escape(title)}</h3><small>${retail ? 'Barcode' : 'ISBN'} ${escape(displayedCode)}</small>
      ${help ? '<p>' + escape(help) + '</p>' : ''}
      ${matches.map((match, index) => editionResult(match, index, signedIn && !applyToDraft)).join('')}
      ${!found && !retail && signedIn ? '<button type="button" id="scan-other-editions">Check other editions</button><section aria-live="polite" id="scan-suggestions"></section>' : ''}
      ${!signedIn ? '<p>Sign in to check your collection and wishlist.</p>' : ''}
      <div class="actions">
        <button type="button" class="primary" id="scan-another">Scan another</button>
        ${applyToDraft ? `<button type="button" id="scan-back">Back to draft</button>
          ${retail ? '<button type="button" id="scan-use-code">Use for a different issue</button>' : ''}`
          : `<button type="button" id="scan-search-title">Search by title</button>
          ${!found && signedIn ? '<button type="button" id="scan-submit">Submit this edition</button>' : ''}
          ${!signedIn ? '<button type="button" id="scan-signin">Sign in</button>' : ''}`}
      </div>`;
    results.hidden = false;
    heading.textContent = 'Scan result';
    heading.focus();
    results.onclick = event => {
      const button = event.target.closest('button');
      if (!button) return;
      if (button.id === 'scan-other-editions') {
        checkOtherEditions(button, data.code);
        return;
      }
      if (button.id === 'scan-another') {
        reset();
        heading.focus();
        startCamera();
        return;
      }
      if (button.id === 'scan-use-code') {
        useScannedCode(data, scanned);
        return;
      }
      close();
      if (button.dataset.scanEdition !== undefined) viewEdition(matches[Number(button.dataset.scanEdition)].edition);
      else if (button.id === 'scan-search-title') searchTitle();
      else if (button.id === 'scan-submit') submitEdition(submissionCode(data, scanned));
      else if (button.id === 'scan-signin') {
        signInCode = scanned;
        signIn();
      }
    };
  }
  async function checkOtherEditions(button, isbn) {
    const pending = new AbortController();
    request = pending;
    const suggestions = find('#scan-suggestions');
    suggestions.textContent = 'Looking up the title and author…';
    button.disabled = true;
    try {
      const data = await api('/api/scan/other-editions?code=' + encodeURIComponent(isbn), 'GET', undefined, pending.signal);
      if (request !== pending || !dialog.open) return;
      const bib = [data.title, data.authors].filter(Boolean).join(' · ');
      let details = '';
      if (data.related.length) {
        details = '<p>These copies share the lookup title and author. Check the edition against the book in hand.</p>' + relatedRows(data.related);
      } else {
        details = bib ? '<p>No editions in your library matched these details.</p>' : '<p>No title and author were found for this ISBN. Search by title to check your library.</p>';
      }
      suggestions.innerHTML = '<h4 tabindex="-1">Possible matches in your library</h4>' +
        (bib ? '<p>' + escape(bib) + '</p>' : '') + details;
      button.hidden = true;
      suggestions.querySelector('h4').focus();
    } catch (failure) {
      if (request !== pending || !dialog.open) return;
      suggestions.textContent = 'The edition lookup is unavailable. Try again or search by title.';
    } finally {
      if (request === pending) {
        request = null;
        button.disabled = false;
      }
    }
  }
  form.onsubmit = event => {
    event.preventDefault();
    lookup({value: code.value.trim()});
  };
  code.addEventListener('input', () => {
    if (!request) return;
    stopRequest();
    form.querySelector('button').disabled = false;
    status.textContent = '';
  });
  retry.onclick = startCamera;
  find('#scan-close').onclick = close;
  dialog.addEventListener('cancel', close);
  dialog.addEventListener('close', () => { if (!dialog.open) close(); });
  window.addEventListener('pagehide', close);
  function takeSignInCode() {
    const scanned = signInCode;
    signInCode = null;
    return scanned;
  }
  async function recheck(scanned) {
    applyToDraft = null;
    reset();
    dialog.showModal();
    await lookup(scanned);
  }
  return {open: () => openScanner(null), openForSubmission: openScanner, close, takeSignInCode, recheck};
}
