let draft;

function snapshot(form, extraValues) {
  const values = {};
  for (const field of form.elements) {
    if (!field.name || !field.matches('input, select, textarea')) continue;
    if ((field.type === 'radio' || field.type === 'checkbox') && !field.checked) continue;
    if (field.type === 'file') {
      if (field.files.length) values[field.name] = Array.from(field.files, file => [file.name, file.size, file.lastModified]);
    } else if (field.value !== '') {
      values[field.name] = field.value;
    }
  }
  return Object.assign(values, extraValues?.());
}

function hasUnsavedEdits() {
  if (!draft?.form.isConnected || !draft.form.closest('dialog')?.open) return false;
  const current = snapshot(draft.form, draft.extraValues);
  return JSON.stringify(draft.normalize(current)) !== JSON.stringify(draft.normalize(draft.initial));
}

function beforeUnload(event) {
  if (hasUnsavedEdits()) {
    event.preventDefault();
    event.returnValue = true;
  }
}

export function watchPopupForm(form, extraValues, normalize = values => values) {
  draft = {form, extraValues, normalize, initial:snapshot(form, extraValues)};
  window.addEventListener('beforeunload', beforeUnload);
}

export function forgetPopupForm() {
  draft = undefined;
  window.removeEventListener('beforeunload', beforeUnload);
}

export function beginPopupSave(form, submitter) {
  if (!draft || draft.form !== form || !submitter?.matches('[type=submit], #request-correction')) return;
  const editor = draft;
  editor.submitting = true;
  return () => {
    editor.submitting = false;
    form.inert = false;
    editor.saveStatus?.remove();
    editor.saveStatus = null;
  };
}

// Keep validation interactive. Lock the editor only once a save is actually sent.
export function sendingPopupChanges() {
  if (!draft?.submitting || draft.saveStatus) return;
  const status = document.createElement('p');
  status.setAttribute('role', 'status');
  status.textContent = 'Saving changes…';
  draft.form.after(status);
  draft.form.inert = true;
  draft.saveStatus = status;
}

export function mayLeavePopup() {
  if (draft?.saveStatus) return false;
  return !hasUnsavedEdits() || window.confirm('Discard your unsaved changes?');
}
