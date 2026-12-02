export function sharedCollectionUrl(type, key) {
  const query = new URLSearchParams({view: 'shared', [type]: key});
  return '/?' + query;
}

export function sharedCollectionRoute(query) {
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

export async function showFriends({api, busy, escape, message, current}) {
  const {friendCode, publicToken, relationships} = await api('/api/sharing');
  if (!current()) return;
  const content = document.querySelector('#content');
  const requests = relationships.filter(person => person.status !== 'friends');
  const friends = relationships.filter(person => person.status === 'friends');
  const byName = (a, b) => a.displayName.localeCompare(b.displayName);

  function personRow(person) {
    const id = escape(person.id);
    const name = escape(person.displayName);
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
    return `<li><div><strong>${name}</strong>${status[person.status] ? '<small>' + status[person.status] + '</small>' : ''}</div><div class="sharing-actions">${actions}</div></li>`;
  }

  const link = publicToken ? new URL(sharedCollectionUrl('public', publicToken), location.origin).href : null;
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
    const code = new FormData(event.currentTarget).get('friendCode').trim();
    busy(event.submitter, async () => {
      try {
        await api('/api/sharing/requests', 'POST', {friendCode: code});
      } catch (error) {
        if (error.status !== 409) throw error;
        await refresh(error.message);
        return;
      }
      await refresh('Your list of friends and requests is up to date.');
    });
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
