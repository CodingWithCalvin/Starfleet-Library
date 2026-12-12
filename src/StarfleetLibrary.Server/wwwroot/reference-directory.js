import {compareLabels} from './shared/catalog.js';
import {escape} from './shared/html.js';
import {showFormError} from './form-errors.js';
import {watchPopupForm} from './popup-edits.js';

const byName = (a,b) => compareLabels(a.name,b.name);
const numeric = (a,b) => a-b;
const checkedIds = field => [...field.querySelectorAll('input:checked')].map(input => Number(input.value)).sort(numeric);

function seriesChecks(series, selected, inputName) {
  return [...series].sort(byName).map(item => '<label class="check"><input type="checkbox" name="' + inputName +
    '" value="' + escape(item.id) + '"' + (selected.includes(item.id) ? ' checked' : '') + '> ' + escape(item.name) + '</label>').join('');
}

function partFields(form, parts, series) {
  const parent = form.querySelector('#reference-series');
  const rows = form.querySelector('#reference-parts');
  function seriesChoices(row) {
    const field = row.querySelector('.part-series');
    const selected = checkedIds(field);
    const available = new Set([...checkedIds(parent), ...selected]);
    field.innerHTML = seriesChecks(series.filter(item => available.has(item.id)), selected, 'partSeries');
  }
  function add(part, focus) {
    const row = document.createElement('fieldset');
    row.className = 'reference-part';
    row.innerHTML = '<legend>Arc part</legend><div class="reference-part-fields">' +
      '<label>Part number<input type="number" name="partNumber" min="1" max="1000" required></label>' +
      '<label>Part title<input name="partTitle" maxlength="500" required></label></div>' +
      '<details><summary>Series for this part</summary><p class="muted">Leave all unchecked to include every series in this arc.</p>' +
      '<div class="reference-checks part-series"></div></details><button type="button" class="remove-part">Remove part</button>';
    const number = row.querySelector('[name=partNumber]');
    const title = row.querySelector('[name=partTitle]');
    number.value = part.number;
    number.readOnly = !focus;
    title.value = part.title;
    row.querySelector('.part-series').innerHTML = seriesChecks(series.filter(item => part.series?.includes(item.id)), part.series || [], 'partSeries');
    seriesChoices(row);
    if (part.series?.length) row.querySelector('details').open = true;
    row.querySelector('.remove-part').onclick = () => {
      row.remove();
      form.querySelector('#add-arc-part').focus();
    };
    rows.append(row);
    if (focus) title.focus();
  }
  for (const part of [...parts].sort((a,b) => a.number-b.number)) add(part,false);
  parent.addEventListener('change', () => { for (const row of rows.children) seriesChoices(row); });
  form.querySelector('#add-arc-part').onclick = () => {
    const used = new Set([...rows.querySelectorAll('[name=partNumber]')].map(input => Number(input.value)));
    let number = 1;
    while (used.has(number)) number++;
    if (number > 1000) return showFormError(form.querySelector('#add-arc-part'), 'An arc can have up to 1,000 parts.');
    add({number,title:''},true);
  };
  function values() {
    return [...rows.children].map(row => {
      const subset = checkedIds(row.querySelector('.part-series'));
      return {number:Number(row.querySelector('[name=partNumber]').value), title:row.querySelector('[name=partTitle]').value.trim(),
        series:subset.length ? subset : null};
    });
  }
  function valid() {
    const seen = new Set(), participating = new Set(checkedIds(parent));
    for (const row of rows.children) {
      const number = row.querySelector('[name=partNumber]');
      if (seen.has(Number(number.value))) {
        showFormError(number,'Each part needs a different number.',{invalid:true});
        return false;
      }
      seen.add(Number(number.value));
      const outside = [...row.querySelectorAll('.part-series input:checked')].find(input => !participating.has(Number(input.value)));
      if (outside) {
        showFormError(outside,'Include this series in the arc or uncheck it for this part.',{invalid:true});
        return false;
      }
    }
    return true;
  }
  return {values, valid};
}

export function showReferenceDirectory({content, sections, directory, api, busy, modal, closeModal, saved}) {
  const {series,arcs} = directory;
  const seriesById = new Map(series.map(item => [item.id,item]));
  const arcSeries = arc => arc.series.map(id => seriesById.get(id)?.name).filter(Boolean).sort(compareLabels).join(', ');
  function section(title, kind, items, details) {
    const singular = kind === 'arcs' ? 'story arc' : 'series';
    return '<section class="reference-section"><div class="reference-heading"><h2>' + title + '</h2>' +
      '<button type="button" data-new-reference="' + kind + '">Add ' + singular + '</button></div><ul class="reference-list">' +
      [...items].sort(byName).map(item => '<li><div><strong>' + escape(item.name) + '</strong><small>' +
        escape(details(item)) + '</small></div><button type="button" data-reference-kind="' + kind +
        '" data-edit-reference="' + escape(item.id) + '" aria-label="Edit ' + escape(item.name) +
        '">Edit</button></li>').join('') + '</ul></section>';
  }
  content.innerHTML = sections + '<div class="reference-directory">' +
    section('Series','series',series,item => item.code) +
    section('Story Arcs','arcs',arcs,item => arcSeries(item)) + '</div>';

  function edit(kind, record) {
    const isArc = kind === 'arcs';
    const label = isArc ? 'story arc' : 'series';
    modal((record ? 'Edit ' : 'Add ') + label,
      '<form id="reference-form"><div class="form-grid"><label class="full">' + (isArc ? 'Story arc name' : 'Series name') +
      '<input name="name" maxlength="150" required></label>' + (!isArc ?
      '<label>Short code<input name="code" maxlength="24" pattern="[A-Za-z0-9\\-]+" required></label>' :
      '<fieldset class="full reference-series" id="reference-series"><legend>Participating series</legend>' +
      '<div class="reference-checks">' + seriesChecks(series,record?.series || [],'series') + '</div></fieldset>' +
      '<div class="full"><h3>Numbered parts</h3><div id="reference-parts"></div><button type="button" id="add-arc-part">Add part</button></div>') +
      '</div><div class="actions"><button type="submit" class="primary">Save ' + label + '</button></div></form>');
    const form = document.querySelector('#reference-form');
    form.elements.namedItem('name').value = record?.name || '';
    const parts = isArc ? partFields(form,record?.parts || [],series) : null;
    const initialParts = JSON.stringify(parts?.values());
    if (!isArc) form.elements.code.value = record?.code || '';
    watchPopupForm(form, () => isArc ? {series:checkedIds(form.querySelector('#reference-series')),parts:parts.values()} : {});
    form.onsubmit = event => {
      event.preventDefault();
      const data = {name:form.elements.namedItem('name').value.trim()};
      if (isArc) {
        data.series = checkedIds(form.querySelector('#reference-series'));
        if (!data.series.length) return showFormError(form.querySelector('#reference-series input') || form.querySelector('#reference-series'),
          'Choose at least one series for this story arc.',{invalid:true});
        if (!parts.valid()) return;
        const values = parts.values();
        if (!record || JSON.stringify(values) !== initialParts) data.parts = values;
      } else data.code = form.elements.code.value.trim();
      if (record) data.version = record.version;
      busy(event.submitter,async () => {
        let updated;
        try {
          updated = await api('/api/admin/references/' + kind + (record ? '/' + encodeURIComponent(record.id) : ''),
            record ? 'PUT' : 'POST',data);
        } catch (error) {
          if (error.field !== 'parts') throw error;
          showFormError(form.querySelector('#add-arc-part'),error.message);
          return;
        }
        closeModal();
        saved(kind,updated);
      });
    };
  }
  content.querySelectorAll('[data-new-reference]').forEach(button => { button.onclick = () => edit(button.dataset.newReference); });
  content.querySelectorAll('[data-edit-reference]').forEach(button => {
    const kind = button.dataset.referenceKind;
    button.onclick = () => edit(kind,directory[kind].find(item => String(item.id) === button.dataset.editReference));
  });
}
