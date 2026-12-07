const feedback = new WeakMap();
const edits = new WeakMap();
let editNumber = 0;
let nextId = 0;

export function lastEdit(element) {
  return edits.get(element) ?? 0;
}

export function clearFormError(anchor) {
  const entry = feedback.get(anchor);
  if (!entry) return;
  const descriptions = (anchor.getAttribute('aria-describedby') || '').split(/\s+/).filter(id => id && id !== entry.box.id);
  if (descriptions.length) anchor.setAttribute('aria-describedby', descriptions.join(' '));
  else anchor.removeAttribute('aria-describedby');
  if (entry.invalid) anchor.removeAttribute('aria-invalid');
  entry.box.remove();
  feedback.delete(anchor);
}

export function showFormError(anchor, message, {invalid = false, reveal = true} = {}) {
  if (!anchor?.isConnected) return;
  clearFormError(anchor);
  const box = document.createElement('p');
  box.className = 'form-error';
  box.id = 'form-error-' + ++nextId;
  box.setAttribute('role', 'alert');

  // Keep the error outside the label so it describes the field without changing its accessible name.
  const label = anchor.closest('label');
  const hadFocus = document.activeElement === anchor;
  if (label?.parentElement.matches('.form-grid, .lookup-row, .sharing-row, .actions, .auth-form')) {
    const group = document.createElement('div');
    group.className = label.classList.contains('full') ? 'field-feedback full' : 'field-feedback';
    label.before(group);
    group.append(label);
  }
  const row = anchor.closest('.lookup-row, .sharing-row, .actions, .sharing-actions');
  (label || row || anchor).after(box);
  box.textContent = message;
  const description = anchor.getAttribute('aria-describedby');
  anchor.setAttribute('aria-describedby', description ? description + ' ' + box.id : box.id);
  if (invalid) anchor.setAttribute('aria-invalid', 'true');
  feedback.set(anchor, {box, invalid});

  if (reveal) {
    for (let parent = anchor.parentElement; parent; parent = parent.parentElement) {
      if (parent.matches('details')) parent.open = true;
    }
    if ((invalid || hadFocus) && !anchor.disabled) anchor.focus({preventScroll:true});
    box.scrollIntoView({block:'nearest', inline:'nearest'});
  }
  return box;
}

function clearOnEdit(event) {
  const form = event.target.form;
  if (form) {
    edits.set(form, ++editNumber);
    edits.set(event.target, editNumber);
  }
  clearFormError(event.target);
  for (const action of form?.querySelectorAll('button[aria-describedby]') || []) {
    clearFormError(action);
  }
}
document.addEventListener('input', clearOnEdit, true);
document.addEventListener('change', clearOnEdit, true);
