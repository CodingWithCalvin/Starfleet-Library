import {memberIdentity} from './member-avatar.js';
import {watchPopupForm} from './popup-edits.js';

export function adminSections(view, reportCount) {
  const section = (name, label) => view === name
    ? `<span aria-current="page">${label}</span>`
    : `<button type="button" data-go="${name}">${label}</button>`;
  return `<div class="admin-sections" role="navigation" aria-label="Administration sections">
    ${section('members', 'Members')}${section('references', 'Series &amp; Story Arcs')}${section('reports', `Reports (${reportCount})`)}
  </div>`;
}

export async function showMembers({api, member, sections, busy, escape, modal, closeModal, message, current}) {
  const content = document.querySelector('#content');
  content.innerHTML = `${sections}
    <form id="member-search" class="lookup-row">
      <label>Search by ${member.isOwner ? 'name or email' : 'name'}<input type="search" name="query" maxlength="254"></label>
      <button type="submit">Search members</button>
    </form>
    <div id="member-results"></div>`;
  const search = content.querySelector('#member-search');
  const results = content.querySelector('#member-results');
  let query = '', skip = 0, request = 0;

  async function load() {
    const version = ++request;
    const params = new URLSearchParams({q:query, skip:String(skip)});
    let page;
    try {
      page = await api('/api/admin/members?' + params);
    } catch (error) {
      if (current() && version === request) throw error;
      return;
    }
    if (!current() || version !== request) return;
    if (!page.items.length && skip > 0) {
      skip = 0;
      return load();
    }
    const {items, total} = page;
    if (!items.length) {
      results.innerHTML = '<p class="empty">No members found.</p>';
      return;
    }
    results.innerHTML = `<div class="table-wrap"><table aria-label="Members"><thead><tr>
      <th scope="col">Member</th><th scope="col">Role</th><th scope="col">Status</th>${member.isOwner ? '<th scope="col">Access</th>' : ''}
      </tr></thead><tbody>${items.map(m => `<tr>
      <th scope="row">${memberIdentity(m)}${member.isOwner && m.email ? `<small>${escape(m.email)}</small>` : ''}</th>
      <td>${m.isOwner ? 'Owner' : m.isAdmin ? 'Administrator' : 'Member'}</td><td>${m.suspended ? 'Suspended' : 'Active'}</td>
      ${member.isOwner ? `<td>${m.isOwner || m.id === member.id ? '' : `<button type="button" class="manage-member" value="${escape(m.id)}" aria-label="Manage ${escape(m.displayName)}">Manage</button>`}</td>` : ''}
      </tr>`).join('')}</tbody></table></div>
      <div class="actions member-pages"><span role="status">${skip + 1}–${skip + items.length} of ${total} ${total === 1 ? 'member' : 'members'}</span>
      ${skip > 0 ? '<button type="button" id="members-prev">Previous</button>' : ''}
      ${skip + items.length < total ? '<button type="button" id="members-next">Next</button>' : ''}</div>`;
    const prev = results.querySelector('#members-prev'), next = results.querySelector('#members-next');
    if (prev) prev.onclick = () => busy(prev, () => { skip = Math.max(0, skip - 50); return load(); });
    if (next) next.onclick = () => busy(next, () => { skip += items.length; return load(); });
    for (const button of results.querySelectorAll('.manage-member')) {
      button.onclick = () => editAccess(items.find(m => m.id === button.value));
    }
  }

  function editAccess(m) {
    modal('Manage ' + m.displayName, `<form id="member-access" class="auth-form">
      ${m.email ? `<p>${escape(m.email)}</p>` : ''}
      <label class="check"><input name="admin" type="checkbox" ${m.isAdmin ? 'checked' : ''}>Administrator</label>
      <label class="check"><input name="suspended" type="checkbox" ${m.suspended ? 'checked' : ''}>Suspend account</label>
      <label>Reason for access change<textarea name="reason" maxlength="2000" required></textarea></label>
      <button type="submit" class="primary">Save access</button>
      </form>${m.isAdmin ? '' : '<div class="member-delete"><button id="ask-delete" type="button" class="danger">Delete member…</button></div>'}`, m);
    const form = document.querySelector('#member-access');
    watchPopupForm(form);
    form.onsubmit = event => {
      event.preventDefault();
      busy(event.submitter, async () => {
        await api('/api/admin/members/' + m.id, 'POST', {
          isAdmin:form.elements.admin.checked, suspended:form.elements.suspended.checked, reason:form.elements.reason.value
        });
        if (!current()) return;
        closeModal();
        message('Access updated for ' + m.displayName + '.');
        await load();
      });
    };
    const ask = document.querySelector('#ask-delete');
    if (ask) ask.onclick = () => confirmDelete(m);
  }

  function confirmDelete(m) {
    const identity = m.email || m.displayName;
    modal('Delete ' + m.displayName + '?', `<form id="member-delete" class="auth-form">
      <p>This permanently deletes this member’s sign-in, collection, wishlist and friendships. Their votes on pending submissions are removed. Their catalog contributions and completed reviews are credited to “Deleted member”.</p>
      <label>Type <strong>${escape(identity)}</strong> to confirm<input name="confirmation" autocomplete="off" autocapitalize="none" spellcheck="false" required></label>
      <label>Reason for deletion<textarea name="reason" maxlength="2000" required></textarea></label>
      <div class="actions"><button type="button" id="keep-member">Cancel</button><button type="submit" class="danger" disabled>Delete member permanently</button></div>
      </form>`, m);
    const form = document.querySelector('#member-delete');
    watchPopupForm(form);
    const submit = form.querySelector('[type=submit]');
    const cancel = form.querySelector('#keep-member');
    let submitting = false;
    const valid = () => form.elements.confirmation.value === identity && !!form.elements.reason.value.trim();
    form.oninput = () => { submit.disabled = submitting || !valid(); };
    cancel.onclick = () => editAccess(m);
    form.onsubmit = event => {
      event.preventDefault();
      if (submitting || !valid()) return;
      submitting = true;
      submit.disabled = cancel.disabled = true;
      busy(null, async () => {
        try {
          await api('/api/admin/members/' + m.id, 'DELETE', {
            confirmation:form.elements.confirmation.value, reason:form.elements.reason.value
          });
          if (!current()) return;
          closeModal();
          message(m.displayName + ' was deleted.');
          await load();
        } finally {
          submitting = false;
          cancel.disabled = false;
          submit.disabled = !valid();
        }
      }, submit);
    };
  }

  search.onsubmit = event => {
    event.preventDefault();
    query = search.elements.query.value.trim();
    skip = 0;
    busy(event.submitter, load, search.elements.query);
  };
  await load();
}
