import {memberIdentity} from './member-avatar.js';
import {clearFormError, showFormError} from './form-errors.js';

const handlePattern = /^[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*$/;
const handleHelp = 'Use 3–30 letters or digits, with single hyphens between groups. Letters are saved in lowercase.';

function validHandle(value) {
  return value.length >= 3 && value.length <= 30 && handlePattern.test(value);
}

function handlePath() {
  return /^\/u(?:\/|$)/i.test(location.pathname);
}

export function viewFromLocation(fallback) {
  if (handlePath()) return 'shared';
  const query = new URLSearchParams(location.search);
  if (query.get('view')) return query.get('view');
  return query.has('public') && !query.has('friend') ? 'shared' : fallback;
}

export function sharedCollectionUrl(type, key) {
  if (type === 'handle') return '/u/' + encodeURIComponent(key);
  const query = new URLSearchParams({view: 'shared', [type]: key});
  return '/?' + query;
}

export function sharedCollectionRoute() {
  if (handlePath()) {
    const segment = /^\/u\/([^/]+)\/?$/i.exec(location.pathname)?.[1];
    if (!segment) return null;
    let key;
    try { key = decodeURIComponent(segment); } catch { return null; }
    if (!validHandle(key)) return null;
    key = key.toLowerCase();
    return {type: 'handle', key, endpoint: '/api/public/collections/by-handle/' + encodeURIComponent(key)};
  }
  const query = new URLSearchParams(location.search);
  const friend = query.get('friend');
  const publicToken = query.get('public');
  if (friend && !publicToken) {
    return {type: 'friend', key: friend, endpoint: '/api/sharing/relationships/' + encodeURIComponent(friend) + '/collection'};
  }
  if (publicToken && !friend) {
    return {type: 'public', key: publicToken, endpoint: '/api/public/collections/' + encodeURIComponent(publicToken)};
  }
  return null;
}

export async function showPublicFriendship({element, route, contentLocation, signedIn, api, signIn, current, unavailable}) {
  // A handle can change owners while this page is open. Bind actions to the shelf the reader saw.
  const token = route.type === 'public' ? route.key : /^\/api\/public\/collections\/([0-9a-f]{32})$/i.exec(contentLocation ?? '')?.[1];
  if (!token) {
    display('Friend requests are unavailable for this link.');
    return;
  }
  const reference = {token};
  const statusUrl = '/api/sharing/public-friendship?' + new URLSearchParams(reference);

  function display(label, action, detail) {
    if (!current()) return;
    element.replaceChildren();
    element.hidden = !label;
    if (!label) return;
    if (detail) {
      const note = document.createElement('span');
      note.textContent = detail;
      element.append(note);
    }
    const control = document.createElement(action ? 'button' : 'strong');
    control.textContent = label;
    if (action) {
      control.type = 'button';
      control.onclick = async () => {
        if (!current()) return;
        control.disabled = true;
        try { await action(); } finally { control.disabled = false; }
      };
    }
    element.append(control);
  }

  async function change(path, body) {
    try {
      await api(path, 'POST', body);
    } catch (error) {
      if (!current()) return;
      if (error.status === 401) { display('Sign in to add friend', signIn); return; }
      // A simultaneous request, cancellation or change to sharing requires a fresh status.
      if (error.status !== 404 && error.status !== 409) {
        display('Retry friendship status', refresh, error.message);
        return;
      }
    }
    if (current()) await refresh();
  }

  async function refresh() {
    try {
      const {status, relationshipId} = await api(statusUrl);
      if (!current()) return;
      switch (status) {
        case 'self': display(null); break;
        case 'none': display('Add friend', () => change('/api/sharing/public-requests', reference)); break;
        case 'outgoing': display('Request sent'); break;
        case 'incoming':
          display('Accept request', () => change('/api/sharing/relationships/' + encodeURIComponent(relationshipId) + '/accept'),
            'You received a friend request.');
          break;
        case 'friends': display('Already friends'); break;
        default: display('Retry friendship status', refresh, 'Could not read your friendship status.');
      }
    } catch (error) {
      if (!current()) return;
      if (error.status === 404) { unavailable(); return; }
      if (error.status === 401) { display('Sign in to add friend', signIn); return; }
      display('Retry friendship status', refresh, error.message);
    }
  }

  if (signedIn) await refresh();
  else display('Sign in to add friend', signIn);
}

export async function showFriends({api, busy, escape, message, current}) {
  const {friendCode, publicToken, publicHandle, relationships} = await api('/api/sharing');
  if (!current()) return;
  const content = document.querySelector('#content');
  const requests = relationships.filter(person => person.status !== 'friends');
  const friends = relationships.filter(person => person.status === 'friends');
  const byName = (a, b) => a.displayName.localeCompare(b.displayName);

  function personRow(person) {
    const id = escape(person.id);
    let actions;
    if (person.status === 'friends') {
      const href = sharedCollectionUrl('friend', person.id);
      actions = `<a class="button" href="${escape(href)}">View collection</a><button data-remove="${id}">Remove friend</button>`;
    } else if (person.status === 'incoming') {
      actions = `<button class="primary" data-accept="${id}">Accept</button><button data-remove="${id}">Decline</button>`;
    } else {
      actions = `<button data-remove="${id}">Cancel request</button>`;
    }
    const status = {incoming: 'Wants to be friends', outgoing: 'Request sent'};
    return `<li><div><strong>${memberIdentity(person)}</strong>${status[person.status] ? '<small>' + status[person.status] + '</small>' : ''}</div><div class="sharing-actions">${actions}</div></li>`;
  }

  const link = publicToken ? new URL(publicHandle ? sharedCollectionUrl('handle', publicHandle) : sharedCollectionUrl('public', publicToken), location.origin).href : null;
  content.innerHTML = `<div class="sharing-dashboard">
    <section class="sharing-section"><h2>My friends</h2>
      ${friends.length ? '<ul class="people-list">' + friends.sort(byName).map(personRow).join('') + '</ul>' : '<p class="muted">When a friend accepts, you can browse each other’s collections here.</p>'}
    </section>
    ${requests.length ? '<section class="sharing-section"><h2>Friend requests</h2><ul class="people-list">' + requests.sort(byName).map(personRow).join('') + '</ul></section>' : ''}
    <section class="sharing-section"><h2>Add a friend</h2>
      <p>Give someone your code or enter theirs to send a friend request.</p>
      <div class="sharing-row"><label>Your friend code<input id="my-friend-code" class="friend-code" readonly value="${escape(friendCode)}"></label>
        <button type="button" data-copy-field="my-friend-code">Copy code</button></div>
      <form class="sharing-row" id="friend-request"><label>Friend code<input name="friendCode" required maxlength="64" autocomplete="off" autocapitalize="characters" spellcheck="false"></label>
        <button class="primary" type="submit">Send friend request</button></form>
    </section>
    <section class="sharing-section"><h2>Public collection</h2>
      <p>${link ? 'Anyone with this link can see the books you own. Turning off public sharing disables this link.' : 'Only accepted friends can see the books you own. Make your collection public to share it with anyone through a link.'}</p>
      <p class="muted">Your wishlist, notes, ratings and reading progress stay private.</p>
      <form id="public-handle-form" class="sharing-handle">
        <label for="public-handle">Public handle</label>
        <div class="sharing-row"><div class="handle-input"><span aria-hidden="true">/u/</span>
          <input id="public-handle" name="handle" maxlength="30" autocomplete="off" autocapitalize="none" spellcheck="false" value="${escape(publicHandle || '')}" aria-describedby="handle-help"></div>
          <button type="submit">Save handle</button>${publicHandle ? '<button type="button" id="clear-handle">Clear handle</button>' : ''}</div>
        <p id="handle-help" class="muted">${handleHelp} ${publicHandle ? 'Changing or clearing it removes your collection from the old address.' : 'A handle gives your public collection a personal address.'}</p>
        ${!link ? '<p class="muted">You can reserve a handle while your collection is private.</p>' : ''}
      </form>
      ${link ? `<div class="sharing-row"><label>Public collection link<input id="public-collection-link" type="url" readonly value="${escape(link)}"></label><button type="button" data-copy-field="public-collection-link">Copy link</button></div>
        <div class="sharing-actions"><a href="${escape(link)}" class="button">View public collection</a><button id="public-sharing">Turn off public sharing</button></div>`
        : '<button id="public-sharing">Make collection public</button>'}
    </section></div>`;

  async function refresh(notice) {
    if (!current()) return;
    await showFriends({api, busy, escape, message, current});
    if (current()) message(notice);
  }

  content.querySelector('#friend-request').onsubmit = event => {
    event.preventDefault();
    const field = event.currentTarget.elements.friendCode;
    const code = field.value.trim();
    busy(event.submitter, async () => {
      try {
        await api('/api/sharing/requests', 'POST', {friendCode: code});
      } catch (error) {
        if (error.status !== 409) throw error;
        if (!current() || field.value.trim() !== code) return;
        await refresh('');
        if (current()) {
          const refreshedField = content.querySelector('#friend-request').elements.friendCode;
          refreshedField.value = code;
          showFormError(refreshedField, error.message);
        }
        return;
      }
      await refresh('Your list of friends and requests is up to date.');
    }, field);
  };
  for (const button of content.querySelectorAll('[data-copy-field]')) {
    button.onclick = () => busy(button, async () => {
      const field = document.getElementById(button.dataset.copyField);
      try {
        await navigator.clipboard.writeText(field.value);
        if (current()) message(button.dataset.copyField === 'my-friend-code' ? 'Friend code copied.' : 'Public collection link copied.');
      } catch {
        if (!current()) return;
        field.focus();
        field.select();
        message('The text is selected. Use your device’s Copy command.');
      }
    });
  }
  content.querySelector('#public-sharing').onclick = event => busy(event.currentTarget, async () => {
    await api('/api/sharing/public', 'PUT', {enabled: !publicToken});
    await refresh(publicToken ? 'Public sharing is off.' : 'Your public collection link is ready.');
  });
  const form = content.querySelector('#public-handle-form');
  const field = form.elements.handle;
  let saving = false;
  async function saveHandle(value, button) {
    if (saving) return;
    clearFormError(field);
    if (value && !validHandle(value)) {
      showFormError(field, handleHelp, {invalid:true});
      return;
    }
    saving = true;
    const submitted = field.value;
    await busy(button, async () => {
      try {
        await api('/api/sharing/handle', 'PUT', {handle: value.toLowerCase() || null});
      } catch (error) {
        if (current() && form.isConnected && field.value === submitted) {
          const text = error.status === 409 ? 'That public handle is already taken. Choose another.' : error.message;
          showFormError(field, text, {invalid:error.status === 400 || error.status === 409});
        }
        return;
      }
      await refresh(value ? 'Public handle saved.' : 'Public handle cleared.');
      if (current()) content.querySelector('#public-handle')?.focus({preventScroll: true});
    });
    saving = false;
  }
  form.onsubmit = event => {
    event.preventDefault();
    saveHandle(field.value.trim(), event.submitter);
  };
  const clear = form.querySelector('#clear-handle');
  if (clear) clear.onclick = () => saveHandle('', clear);
  for (const button of content.querySelectorAll('[data-accept], [data-remove]')) {
    button.onclick = () => busy(button, async () => {
      const person = relationships.find(person => person.id === (button.dataset.accept || button.dataset.remove));
      const path = '/api/sharing/relationships/' + encodeURIComponent(person.id);
      if (button.dataset.accept) {
        await api(path + '/accept', 'POST');
        await refresh('Friend request accepted.');
        return;
      }
      if (person.status === 'friends' && !confirm('Remove ' + person.displayName + ' from your friends?')) return;
      await api(path, 'DELETE');
      const notices = {friends: 'Friend removed.', incoming: 'Friend request declined.', outgoing: 'Friend request canceled.'};
      await refresh(notices[person.status]);
    });
  }
}
