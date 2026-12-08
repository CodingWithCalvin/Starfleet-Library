import {compareLabels} from './shared/catalog.js';
import {clearFormError, showFormError} from './form-errors.js';

export const publisherField = `<div class="publisher-picker">
  <label for="edition-publisher">Publisher</label>
  <div class="publisher-input"><input id="edition-publisher" name="publisher" required maxlength="300" autocomplete="off" role="combobox" aria-autocomplete="list" aria-expanded="false" aria-controls="publisher-options" aria-describedby="publisher-hint">
    <button type="button" id="publisher-browse" aria-label="Show publisher choices" aria-controls="publisher-options" aria-expanded="false">▾</button></div>
  <ul id="publisher-options" role="listbox" aria-label="Catalog publishers" hidden></ul>
  <small id="publisher-hint" aria-live="polite"></small>
  <button type="button" class="link" id="publisher-mode">Add a new publisher</button></div>`;

const key = text => text.trim().replace(/\s+/g, ' ').toLocaleLowerCase('en');

export function publisherDirectory(data) {
  const labels = new Map(Object.entries(data.labels || {}));
  const names = [...data.publishers].sort((a,b) => compareLabels(labels.get(a)||a, labels.get(b)||b));
  const aliases = Object.entries(data.aliases || {});
  const canonical = new Map(aliases.map(([alias,name]) => [key(alias),name]));
  for (const name of names) canonical.set(key(name),name);
  for (const [name,label] of labels) canonical.set(key(label),name);
  const resolve = value => canonical.get(key(value)) || value.trim();
  return {names, aliases, labels, resolve, includes:value => names.includes(resolve(value))};
}

export function publisherPicker(form, api) {
  const field = form.elements.publisher;
  const options = form.querySelector('#publisher-options');
  const browse = form.querySelector('#publisher-browse');
  const mode = form.querySelector('#publisher-mode');
  const hint = form.querySelector('#publisher-hint');
  let directory, active = -1, adding = false, unavailable = false;
  function close() {
    options.hidden = true;
    field.setAttribute('aria-expanded', 'false');
    browse.setAttribute('aria-expanded', 'false');
    field.removeAttribute('aria-activedescendant');
    active = -1;
  }
  function refresh() {
    const matched = directory?.resolve(field.value);
    if (matched) field.value = directory.labels.get(matched) || matched;
    hint.textContent = adding ? 'A new publisher joins the list when this submission is approved.' :
      unavailable ? 'The publisher list could not load. Choose Add a new publisher to propose the name printed in your edition.' :
      !directory ? 'Loading the publisher list…' :
      field.value.trim() && !directory.includes(field.value) ? 'This name is unlisted. Choose Add a new publisher to propose it with this edition.' : 'Search by publisher or imprint name.';
  }
  function open(all = false) {
    if (adding || !directory) return;
    const {names, aliases, labels} = directory;
    const query = all ? '' : key(field.value);
    options.replaceChildren();
    for (const name of names) {
      const label = labels.get(name) || name;
      const alias = query && aliases.find(([other, value]) => value === name && key(other).includes(query))?.[0];
      if (!key(label).includes(query) && !key(name).includes(query) && !alias) continue;
      const item = document.createElement('li');
      item.id = 'publisher-choice-' + options.children.length;
      item.setAttribute('role','option');
      item.setAttribute('aria-selected','false');
      item.dataset.name = name;
      item.textContent = label;
      options.append(item);
    }
    close();
    if (!options.children.length) {
      hint.textContent = 'No matching publishers. Choose Add a new publisher to propose this name.';
      return;
    }
    options.hidden = false;
    field.setAttribute('aria-expanded','true');
    browse.setAttribute('aria-expanded','true');
    hint.textContent = 'Search by publisher or imprint name.';
  }
  function choose(item) {
    field.value = item.dataset.name;
    field.dispatchEvent(new Event('input',{bubbles:true}));
    close();
    refresh();
  }
  field.addEventListener('focus', () => open(!field.value || directory?.includes(field.value)));
  field.addEventListener('input', () => open());
  field.addEventListener('blur', () => { close(); refresh(); });
  field.addEventListener('keydown', event => {
    if (event.isComposing || adding) return;
    if (event.key === 'Escape' && !options.hidden) {
      event.preventDefault(); event.stopPropagation(); close(); return;
    }
    if (event.key === 'Enter' && !options.hidden) {
      event.preventDefault();
      if (active >= 0) choose(options.children[active]);
      else close();
      return;
    }
    if (!['ArrowDown','ArrowUp'].includes(event.key)) return;
    if (options.hidden) open(true);
    if (options.hidden) return;
    event.preventDefault();
    if (active >= 0) options.children[active].setAttribute('aria-selected','false');
    const last = options.children.length - 1;
    active = event.key === 'ArrowDown' ? Math.min(active+1,last) : active<0 ? last : Math.max(0,active-1);
    const item = options.children[active];
    item.setAttribute('aria-selected','true');
    field.setAttribute('aria-activedescendant', item.id);
    item.scrollIntoView({block:'nearest'});
  });
  options.onmousedown = event => event.preventDefault();
  options.onclick = event => { const item = event.target.closest('[role=option]'); if (item) choose(item); };
  browse.onmousedown = event => event.preventDefault();
  browse.onclick = () => {
    const wasOpen = !options.hidden;
    field.focus();
    if (wasOpen) close(); else open(true);
  };
  mode.onclick = () => {
    adding = !adding;
    clearFormError(field);
    close();
    browse.hidden = adding;
    mode.textContent = adding ? 'Choose an existing publisher' : 'Add a new publisher';
    refresh();
    field.focus();
    if (adding) field.select(); else open(true);
  };
  const ready = api('/api/catalog/publishers').then(data => {
    if (!form.isConnected) return;
    directory = publisherDirectory(data);
    if (document.activeElement === field) open(); else refresh();
  }).catch(() => {
    unavailable = true;
    if (form.isConnected) refresh();
  });
  refresh();
  return {
    refresh,
    value: (text = field.value) => directory?.resolve(text) || text.trim(),
    async validate() {
      await ready;
      refresh();
      if (adding || directory?.includes(field.value)) return true;
      showFormError(field, 'Choose a listed publisher or use Add a new publisher to propose this name.', {invalid:true});
      return false;
    }
  };
}
