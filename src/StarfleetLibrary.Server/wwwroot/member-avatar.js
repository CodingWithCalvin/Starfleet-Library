export function escape(value) {
  return String(value ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
}

function avatarUrl(value) {
  if (!value) return '';
  try {
    const url = new URL(value, location.origin);
    return url.origin === location.origin && ['https:', 'http:'].includes(url.protocol) ? url.href : '';
  } catch { return ''; }
}

function initials(name) {
  const words = name.trim().split(/\s+/u);
  return [words[0], ...(words.length > 1 ? words.slice(-1) : [])]
    .map(word => Array.from(word)[0]).join('').toLocaleUpperCase();
}

function avatarContent(letters, src) {
  return escape(letters) + (src ? `<img src="${escape(src)}" alt="" referrerpolicy="origin">` : '');
}

// Avatars start with initials, which remain visible if the image is unavailable.
document.addEventListener('error', event => {
  if (event.target instanceof HTMLImageElement && event.target.parentElement?.classList.contains('avatar'))
    event.target.remove();
}, true);

export function displayAvatar(container, member) {
  const letters = initials(member.displayName);
  const src = avatarUrl(member.avatarUrl);
  if (container.textContent !== letters || (container.querySelector('img')?.src ?? '') !== src)
    container.innerHTML = avatarContent(letters, src);
}

export function memberIdentity(member, label = member.displayName) {
  return `<span class="member-identity"><span class="avatar" aria-hidden="true">${avatarContent(initials(member.displayName), avatarUrl(member.avatarUrl))}</span><span>${escape(label)}</span></span>`;
}
