import {compareLabels, seriesNames} from '/shared/catalog.js';
import {displayAvatar} from './member-avatar.js';
import {clearFormError} from './form-errors.js';

const appearance = document.getElementById('appearance-settings');

export function clearCollectionProfile() {
  const heading = document.getElementById('page-heading');
  if (!heading.classList.contains('has-collector')) return;
  heading.classList.remove('has-collector');
  for (const id of ['collection-avatar', 'collection-profile']) {
    const element = document.getElementById(id);
    element.hidden = true;
    element.replaceChildren();
  }
  document.getElementById('page-description').textContent = '';
}

export function showCollectionProfile(profile, own = false) {
  const heading = document.getElementById('page-heading');
  const avatar = document.getElementById('collection-avatar');
  const info = document.getElementById('collection-profile');
  heading.classList.add('has-collector');
  displayAvatar(avatar, profile);
  avatar.hidden = false;
  if (own) document.getElementById('page-description').textContent = profile.displayName;
  info.replaceChildren();

  const facts = document.createElement('dl');
  for (const [label, value] of [['Location', profile.location], ['Favorite series', profile.favoriteSeries]]) {
    if (!value) continue;
    const pair = document.createElement('div');
    const term = document.createElement('dt');
    const description = document.createElement('dd');
    term.textContent = label;
    description.textContent = value;
    pair.append(term, description);
    facts.append(pair);
  }
  if (facts.childElementCount) info.append(facts);

  if (profile.bio) {
    const bio = document.createElement('p');
    bio.textContent = profile.bio;
    if (profile.bio.length > 90 || profile.bio.includes('\n')) {
      const disclosure = document.createElement('details');
      disclosure.innerHTML = '<summary><span class="bio-preview" aria-hidden="true"></span><span class="bio-more">Read full bio</span><span class="bio-less">Hide bio</span></summary>';
      disclosure.querySelector('.bio-preview').textContent = profile.bio;
      disclosure.append(bio);
      info.append(disclosure);
    } else {
      info.append(bio);
    }
  }
  info.hidden = !info.childElementCount;
}

export function accountMenu(signIn) {
  const button = document.getElementById('account-button');
  const menu = document.getElementById('account-menu');
  const items = [...menu.querySelectorAll('[role="menuitem"]')];
  function close(restoreFocus = false) {
    if (menu.hidden) return;
    menu.hidden = true;
    button.setAttribute('aria-expanded', 'false');
    if (restoreFocus) button.focus();
  }
  function open(last = false) {
    menu.hidden = false;
    button.setAttribute('aria-expanded', 'true');
    items[last ? items.length - 1 : 0].focus();
  }
  button.onclick = () => {
    if (!button.hasAttribute('aria-haspopup')) signIn();
    else if (menu.hidden) open();
    else close(true);
  };
  button.onkeydown = event => {
    if (button.hasAttribute('aria-haspopup') && ['ArrowDown','ArrowUp'].includes(event.key)) {
      event.preventDefault();
      open(event.key === 'ArrowUp');
    }
  };
  menu.onkeydown = event => {
    if (event.key === 'Escape') { event.preventDefault(); close(true); return; }
    if (event.key === 'Tab') { close(true); return; }
    const index = items.indexOf(document.activeElement);
    const positions = {ArrowDown:(index+1)%items.length, ArrowUp:(index+items.length-1)%items.length, Home:0, End:items.length-1};
    if (Object.hasOwn(positions, event.key)) { event.preventDefault(); items[positions[event.key]].focus(); }
  };
  menu.onclick = () => close(true);
  document.addEventListener('pointerdown', e => { if (!button.parentElement.contains(e.target)) close(); });
  button.parentElement.addEventListener('focusout', e => { if (!button.parentElement.contains(e.relatedTarget)) close(); });

  return {close, update(member) {
    close();
    document.getElementById('guest-preferences').hidden = !!member;
    if (!member) {
      for (const name of ['aria-expanded','aria-haspopup','aria-controls']) button.removeAttribute(name);
      button.textContent = 'Sign In';
      return;
    }
    button.setAttribute('aria-haspopup','menu');
    button.setAttribute('aria-expanded','false');
    button.setAttribute('aria-controls',menu.id);
    if (!button.querySelector('.avatar'))
      button.innerHTML = '<span class="avatar" aria-hidden="true"></span><span class="member-name"></span><span class="menu-chevron" aria-hidden="true"></span>';
    displayAvatar(button.querySelector('.avatar'), member);
    button.querySelector('.member-name').textContent = member.displayName;
  }};
}

export function showPreferences(content) {
  content.replaceChildren(appearance);
  appearance.hidden = false;
}

export function showProfile({content, member, profile, api, busy, modal, closeModal, message, saved, deleted, current}) {
  content.innerHTML = `<div class="profile-page">
    <section class="profile-card"><h2>Profile details</h2>
      <p class="muted">Your display name appears on your shared collection and catalog contributions.</p>
      <form id="profile-details" class="form-grid">
        <label>Display name<input name="displayName" autocomplete="nickname" maxlength="120" required></label>
        <label>Location<input name="location" maxlength="120"></label>
        <label class="full">Bio<textarea name="bio" rows="3" maxlength="1000"></textarea></label>
        <label>Favorite Star Trek series<input name="favoriteSeries" list="trek-series" maxlength="120"></label>
        <datalist id="trek-series"></datalist>
        <fieldset class="collection-visibility full" aria-describedby="visibility-help">
          <legend>Shared collection details</legend>
          <p id="visibility-help">Choose which details to show on your shared collection. Sharing your picture also shows it beside your name to friends, and to other readers if you have a public collection with a public handle. You can always see your own picture.</p>
          <div>
            <label><input type="checkbox" id="share-profile-picture" value="avatar">Show profile picture</label>
            <label><input type="checkbox" value="bio">Show bio</label>
            <label><input type="checkbox" value="location">Show location</label>
            <label><input type="checkbox" value="favoriteSeries">Show favorite series</label>
          </div>
        </fieldset>
        <div class="actions full"><button type="submit" class="primary">Save profile</button></div>
      </form>
    </section>
    <section class="profile-card"><h2>Profile picture</h2>
      <p class="muted"><span id="picture-visibility-status"></span> <a href="#share-profile-picture" id="picture-visibility-link">Change picture visibility</a></p>
      <form id="profile-avatar"><div class="avatar-options">
        <span class="avatar profile-avatar" aria-hidden="true"></span>
        <fieldset><legend>Picture source</legend>
          <label><input type="radio" name="source" value="initials">Initials</label>
          <label><input type="radio" name="source" value="upload">Upload an image</label>
          <label><input type="radio" name="source" value="gravatar">Gravatar</label>
        </fieldset>
      </div>
      <div id="avatar-upload" hidden><label>Avatar image<input type="file" name="image" accept="image/jpeg,image/png,image/webp" aria-describedby="upload-types"></label>
        <small id="upload-types">JPEG, PNG, or WebP, up to 5 MB.</small></div>
      <p id="avatar-gravatar" class="muted" hidden>Choosing Use Gravatar sends a hash of your account email address to Gravatar to look up your picture.</p>
      <div class="actions"><button type="submit"></button></div></form>
    </section>
    <section class="profile-card"><h2>Buying Guide</h2>
      <p class="muted">Use Complete Series to track every missing catalog title in your favorite series. Numbering and publisher settings apply to numbered runs. Titan Books covers The Original Series and The Next Generation.</p>
      <div id="profile-guide" class="form-grid"></div>
      <small class="muted">Changes save automatically.</small>
    </section>
    <section class="profile-card" id="profile-security"><h2>Sign-in and security</h2>
      <p class="member-email"></p>
      <div class="actions">${member.hasPassword ? '<button data-action="forgot-password">Reset password</button>' : '<button data-action="enroll">Set up email sign-in</button>'}
        <button data-action="revoke">Sign out everywhere</button></div>
    </section>
    <section class="profile-card"><h2>Library and sharing</h2><div class="actions">
      <button data-go="import">Import Collection</button><button data-action="export">Export my library</button>
      <button data-go="friends">Friends</button></div></section>
    <section class="profile-card delete-account"><h2>Delete account</h2>
      <p>Permanently delete your account and personal library, including your wishlist and notes. This cannot be undone. Your contributed book definitions stay in the shared catalog, and other members keep their copies.</p>
      ${member.hasPassword ? '' : '<p id="delete-password-help">Set up email sign-in under Sign-in and security first. Your current password is required to confirm deletion.</p>'}
      <button type="button" class="danger" id="delete-account" ${member.hasPassword ? '' : 'disabled aria-describedby="delete-password-help"'}>Delete account</button>
    </section></div>`;
  content.querySelector('#profile-security').before(appearance);
  appearance.hidden = false;
  content.querySelector('.member-email').textContent = member.email || 'Verify your email address and choose a password.';
  const details = content.querySelector('#profile-details');
  const avatar = content.querySelector('#profile-avatar');
  const picture = avatar.querySelector('.profile-avatar');
  for (const value of [...seriesNames.values()].sort(compareLabels)) content.querySelector('datalist').append(new Option(value));
  for (const name of ['displayName','bio','location','favoriteSeries']) details.elements[name].value = profile[name] ?? '';
  const visibilityInputs = [...details.querySelectorAll('.collection-visibility input')];
  for (const input of visibilityInputs) input.checked = profile.collectionVisibility?.[input.value] === true;
  function updatePicture() {
    displayAvatar(picture, profile);
    const shared = profile.collectionVisibility?.avatar === true;
    content.querySelector('#picture-visibility-status').textContent = shared
      ? 'Your picture is shared with people who can see your collection.'
      : 'Only you can see your picture.';
  }
  content.querySelector('#picture-visibility-link').onclick = event => {
    event.preventDefault();
    content.querySelector('#share-profile-picture').focus();
  };
  updatePicture();
  // A picture-sharing change and a picture upload can both replace the avatar URL.
  const saveButtons = [details, avatar].map(form => form.querySelector('[type="submit"]'));
  async function save(button, action, anchor = button) {
    if (saveButtons.some(button => button.disabled)) return;
    for (const button of saveButtons) button.disabled = true;
    try { await busy(button, action, anchor); }
    finally { for (const button of saveButtons) button.disabled = false; }
  }
  function changed(values, text) {
    Object.assign(profile, values);
    saved(profile);
    if (current()) { updatePicture(); message(text); }
  }
  details.onsubmit = event => {
    event.preventDefault();
    const values = Object.fromEntries(new FormData(details));
    values.collectionVisibility = Object.fromEntries(visibilityInputs.map(input => [input.value, input.checked]));
    save(event.submitter, async () => {
      const updated = await api('/api/account/profile','PUT',values);
      changed(updated, 'Profile saved.');
    });
  };
  function selectSource() {
    const source = avatar.elements.source.value;
    clearFormError(avatar.querySelector('[type="submit"]'));
    clearFormError(avatar.elements.image);
    content.querySelector('#avatar-upload').hidden = source !== 'upload';
    content.querySelector('#avatar-gravatar').hidden = source !== 'gravatar';
    avatar.elements.image.required = source === 'upload';
    avatar.querySelector('[type="submit"]').textContent = {initials:'Use initials', upload:'Upload avatar', gravatar:'Use Gravatar'}[source];
  }
  avatar.elements.source.value = profile.avatarSource || 'initials';
  avatar.onchange = selectSource;
  selectSource();
  avatar.onsubmit = event => {
    event.preventDefault();
    const source = avatar.elements.source.value;
    const file = avatar.elements.image.files[0];
    save(event.submitter, async () => {
      if (source === 'upload' && file.size > 5 * 1024 * 1024)
        throw Object.assign(new Error('Choose an image no larger than 5 MB.'), {field:'image'});
      const result = source === 'gravatar' ? await api('/api/account/profile/gravatar','POST') :
        await api('/api/account/profile/avatar', source === 'upload' ? 'PUT' : 'DELETE', source === 'upload' ? file : undefined);
      changed({avatarSource:result.avatarSource, avatarUrl:result.avatarUrl}, 'Profile picture updated.');
      if (current()) avatar.elements.image.value = '';
    }, source === 'upload' ? avatar.elements.image : event.submitter);
  };
  document.getElementById('delete-account').onclick = () => {
    modal('Delete account', `<form class="auth-form" id="confirm-account-deletion">
      <p>This permanently deletes your account and personal library. You cannot recover them afterward. Your contributed book definitions stay in the shared catalog, and other members keep their copies.</p>
      <label>Current password<input type="password" name="password" autocomplete="current-password" required></label>
      <label>Type DELETE to confirm<input name="confirmation" pattern="DELETE" required autocomplete="off" spellcheck="false" autocapitalize="characters"></label>
      <div class="actions"><button type="button" id="cancel-deletion">Cancel</button><button type="submit" class="danger">Permanently delete account</button></div>
    </form>`);
    document.getElementById('cancel-deletion').onclick = closeModal;
    const form = document.getElementById('confirm-account-deletion');
    form.elements.password.focus();
    form.onsubmit = event => {
      event.preventDefault();
      const values = Object.fromEntries(new FormData(form));
      busy(event.submitter, async () => {
        await api('/api/account', 'DELETE', values);
        closeModal();
        await deleted();
      });
    };
  };
}
