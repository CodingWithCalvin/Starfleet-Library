import {bookSearch, compareLabels} from './shared/catalog.js';
import {escape} from './shared/html.js';
import {clearFormError, showFormError} from './form-errors.js';

const endpoint = '/api/catalog/authors';
const names = new Map();
let request;
let loaded = false;

// Search can be broad; creating an author uses the directory's narrower identity rules.
function nameKey(value) {
  return value.normalize('NFC').replace(/’/g, "'").replace(/(?<![\p{L}\p{N}])(\p{L})\./gu,'$1 ')
    .trim().replace(/\s+/g, ' ').toUpperCase();
}

export function loadAuthors(api, refresh = false) {
  if (loaded && !refresh) return Promise.resolve();
  if (!request) request = api(endpoint).then(result => {
    for (const author of result.authors) names.set(author.id, author.name);
    loaded = true;
  }).finally(() => { request = undefined; });
  return request;
}

export function authorOptions(ids) {
  return [...ids].filter(id => names.has(id)).map(id => [id, names.get(id)]).sort((a,b) => compareLabels(a[1],b[1]));
}

export function authorLinks(metadata, showPrinted = false) {
  const ids = metadata.authorIds;
  if (!ids?.length || ids.some(id => !names.has(id))) return escape(metadata.authors);
  const links = ids.map(id => '<button type="button" class="link author-link" data-author="' + escape(id) + '">' +
    escape(names.get(id)) + '</button>').join(', ');
  const printed = metadata.authors || '';
  return showPrinted && printed && printed !== ids.map(id => names.get(id)).join(', ')
    ? links + '<small class="printed-credit">Printed credit: ' + escape(printed) + '</small>' : links;
}

export const authorField = '<div class="full author-picker">' +
  '<label for="credit-search">Authors</label><ol class="author-credits" aria-label="Selected authors"></ol>' +
  '<div class="unlinked-credit" hidden></div>' +
  '<input type="hidden" name="authors"><input id="credit-search" name="authorSearch" autocomplete="off" maxlength="200" ' +
  'placeholder="Find an author" aria-describedby="credit-hint" aria-controls="credit-choices">' +
  '<small id="credit-hint">Select each author in printed order.</small>' +
  '<div id="credit-choices" class="credit-choices"></div></div>';

function button(label, action, accessibleLabel) {
  const control = document.createElement('button');
  control.type = 'button';
  control.textContent = label;
  if (accessibleLabel) control.setAttribute('aria-label', accessibleLabel);
  control.addEventListener('click', action);
  return control;
}

export function authorPicker(form, api, metadata, approved, fixedByline) {
  const search = form.elements.authorSearch;
  const field = form.elements.authors;
  const list = form.querySelector('.author-credits');
  const choices = form.querySelector('#credit-choices');
  const notice = form.querySelector('.unlinked-credit');
  const original = metadata.authors || '';
  const initialIds = metadata.authorIds || [];
  let selected = [...initialIds];
  let preserving = !selected.length && !!original && approved?.authors === original;
  let suggestion = !selected.length && !preserving ? original : '';
  const initialSuggestion = suggestion;
  let ready = false;
  let creating = false;

  function currentIds() {
    return preserving ? undefined : [...selected];
  }
  function updateByline() {
    const unchanged = initialIds.length && initialIds.length === selected.length && initialIds.every((id,i) => selected[i] === id);
    field.value = preserving || unchanged || fixedByline ? original : selected.map(id => names.get(id)).join(', ');
  }
  function refreshNotice() {
    notice.replaceChildren();
    notice.hidden = !preserving && !suggestion;
    if (notice.hidden) return;
    const summary = document.createElement('p');
    summary.textContent = (preserving ? 'Saved credit: ' : 'Credit to match: ') + (preserving ? original : suggestion);
    notice.append(summary);
    if (preserving) {
      notice.append(button('Edit author credits', () => {
        preserving = false;
        suggestion = original;
        changed();
        search.focus();
      }));
    } else if (!fixedByline) {
      notice.append(button('Dismiss credit', () => { suggestion = ''; changed(); search.focus(); }));
    }
  }
  function refreshList() {
    list.replaceChildren();
    if (!ready) return;
    for (const [index,id] of selected.entries()) {
      const name = names.get(id) || 'Unavailable author';
      const item = document.createElement('li');
      const caption = document.createElement('span');
      caption.textContent = name;
      item.append(caption);
      const move = (offset) => {
        [selected[index], selected[index + offset]] = [selected[index + offset], selected[index]];
        changed();
        list.children[index + offset]?.querySelector('button:not(:disabled)')?.focus();
      };
      const up = button('↑', () => move(-1), 'Move ' + name + ' earlier');
      up.disabled = index === 0;
      const down = button('↓', () => move(1), 'Move ' + name + ' later');
      down.disabled = index === selected.length - 1;
      const remove = button('Remove', () => { selected.splice(index,1); changed(); search.focus(); }, 'Remove ' + name);
      item.append(up,down,remove);
      list.append(item);
    }
  }
  function choose(id) {
    if (!selected.includes(id)) selected.push(id);
    search.value = '';
    changed();
    search.focus();
  }
  function changed() {
    updateByline();
    clearFormError(search);
    refreshNotice();
    refreshList();
    refreshChoices();
    field.dispatchEvent(new Event('input',{bubbles:true}));
  }
  async function createAuthor(name) {
    if (creating) return;
    creating = true;
    search.readOnly = true;
    refreshChoices();
    try {
      const author = await api(endpoint, 'POST', {name});
      names.set(author.id, author.name);
      if (form.isConnected) choose(author.id);
    } catch (error) {
      showFormError(search,error.message);
    } finally {
      creating = false;
      search.readOnly = false;
      if (form.isConnected) refreshChoices();
    }
  }
  function refreshChoices() {
    choices.replaceChildren();
    search.hidden = preserving;
    form.querySelector('#credit-hint').hidden = preserving;
    if (!ready || preserving) return;
    const term = search.value.trim();
    if (!term) return;
    const matches = bookSearch(term);
    const results = authorOptions(names.keys()).filter(([,name]) => matches(name));
    const key = nameKey(term);
    const exact = results.find(([,name]) => nameKey(name) === key);
    const visible = exact ? [exact, ...results.filter(row => row !== exact)] : results;
    for (const [id,name] of visible.slice(0,12)) {
      const add = button(name, () => choose(id), 'Select ' + name);
      add.disabled = creating || selected.includes(id);
      choices.append(add);
    }
    if (!exact) {
      const create = button('Add new author “' + term + '”', () => createAuthor(term));
      create.disabled = creating;
      choices.append(create);
    }
  }
  function suggest(byline, editing = false) {
    if (preserving && !editing || fixedByline) return;
    if (editing && preserving) {
      preserving = false;
      changed();
    }
    suggestion = byline;
    refreshNotice();
  }
  function validate() {
    const message = creating ? 'Wait for the author to be added.' :
      search.value.trim() ? 'Select an existing author or add the new author before submitting.' :
      !preserving && suggestion && !selected.length ? 'Select the credited authors before submitting.' : '';
    if (message) showFormError(search, message, {invalid:true});
    return !message;
  }
  async function load() {
    try {
      await loadAuthors(api, true);
      ready = true;
      refreshList();
      refreshChoices();
    } catch (error) {
      choices.replaceChildren(button('Retry author search', load));
      showFormError(search, error.message, {reveal:false});
    }
  }
  search.addEventListener('input',refreshChoices);
  search.addEventListener('keydown', event => {
    if (event.key === 'Enter' && !event.isComposing) {
      event.preventDefault();
      choices.querySelector('button:not(:disabled)')?.focus();
    }
  });
  updateByline();
  refreshNotice();
  refreshChoices();
  void load();
  return {ids:currentIds, validate, suggest, resetSuggestion() { suggest(initialSuggestion); }};
}
