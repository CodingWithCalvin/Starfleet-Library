const emailField = '<label>Email address<input name="email" type="email" autocomplete="username" autocapitalize="none" spellcheck="false" maxlength="254" required></label>';
const currentPassword = '<label>Password<input name="password" type="password" autocomplete="current-password" required></label>';
const newPassword = '<label>New password<input name="password" type="password" autocomplete="new-password" minlength="15" maxlength="128" aria-describedby="password-help" required></label><small id="password-help">Use at least 15 characters.</small>';

// Email links carry the token in the fragment so it does not enter request logs or referrers.
export function readPasswordLink() {
  const url = new URL(location.href);
  const action = url.searchParams.get('auth');
  if (action !== 'verify' && action !== 'reset') return null;
  const token = new URLSearchParams(url.hash.slice(1)).get('token');
  url.searchParams.delete('auth');
  history.replaceState(null, '', url.pathname + url.search);
  return {action, token};
}

export function passwordDialogs({api, modal, busy, finishSignIn, rememberDestination, refreshAccount}) {
  const content = document.querySelector('#dialog-content');

  function form({title, intro = '', fields, submitLabel, onSubmit, links = [], email = ''}) {
    modal(title, `<form class="auth-form" method="post">
        ${intro ? '<p class="muted"></p>' : ''}${fields}
        <button type="submit" class="primary"></button>
      </form><div class="auth-links"></div>`);
    const element = content.querySelector('form');
    if (intro) element.querySelector('p').textContent = intro;
    if (element.elements.email) element.elements.email.value = email;
    element.querySelector('[type=submit]').textContent = submitLabel;
    for (const [label, action] of links) {
      const button = document.createElement('button');
      button.type = 'button';
      button.textContent = label;
      button.onclick = () => action(element.elements.email?.value ?? '');
      content.querySelector('.auth-links').append(button);
    }
    element.onsubmit = event => {
      event.preventDefault();
      document.querySelector('#dialog-error').hidden = true;
      busy(event.submitter, () => onSubmit(new FormData(element)));
    };
    element.querySelector('input')?.focus();
  }

  function login(email = '', intro = '') {
    form({
      title: 'Sign in to Starfleet Library', intro, email, fields: emailField + currentPassword,
      submitLabel: 'Sign in',
      links: [['Create an account', address => requestEmail('register', address)],
              ['Forgot password?', address => requestEmail('forgot-password', address)]],
      onSubmit: async data => {
        await api('/api/account/login', 'POST', {email: data.get('email').trim(), password: data.get('password')});
        await finishSignIn();
      }
    });
  }

  const requests = {
    register: {title: 'Create your account', intro: 'We’ll email you a link to verify your address and set a password.', submit: 'Send verification link'},
    enroll: {title: 'Set up email sign-in', intro: 'Use an email address you can access. Open the verification link in this browser to keep your library and account permissions.', submit: 'Send verification link'},
    'forgot-password': {title: 'Reset your password', intro: 'Enter your library email address to request a password reset link.', submit: 'Send reset link'}
  };

  function requestEmail(kind, email = '') {
    const request = requests[kind];
    form({
      title: request.title, intro: request.intro, email, fields: emailField, submitLabel: request.submit,
      links: kind === 'enroll' ? [] : [['Back to sign in', address => login(address)]],
      onSubmit: async data => {
        const address = data.get('email').trim();
        await api('/api/account/' + kind, 'POST', {email: address});
        rememberDestination();
        const text = kind === 'forgot-password'
          ? 'If there’s an account for this address, we’ll email a password reset link.'
          : 'Check your inbox for instructions. After setting your password, you can return here to continue.';
        modal('Check your email', '<div class="auth-message"><p role="status"></p><button type="button" class="primary">Continue</button></div>');
        content.querySelector('p').textContent = text;
        const next = content.querySelector('button');
        next.onclick = () => busy(next, async () => { if (!await finishSignIn()) login(address); });
      }
    });
  }

  function fromLink({action, token}, member) {
    if (!token) {
      if (action === 'reset') requestEmail('forgot-password');
      else requestEmail(member && !member.hasPassword ? 'enroll' : 'register');
      document.querySelector('#dialog-error').textContent = 'The link is incomplete. Request a new link to continue.';
      document.querySelector('#dialog-error').hidden = false;
      return;
    }
    const verify = action === 'verify';
    const showName = verify && !member;
    form({
      title: verify ? 'Set your library password' : 'Choose a new password',
      fields: (showName ? '<label>Display name (optional)<input name="displayName" autocomplete="nickname" maxlength="120"></label>' : '') + newPassword,
      submitLabel: verify ? 'Verify email and sign in' : 'Save new password',
      links: [['Request another link', () => requestEmail(verify ? (member && !member.hasPassword ? 'enroll' : 'register') : 'forgot-password')]],
      onSubmit: async data => {
        const body = {token, password: data.get('password')};
        const name = data.get('displayName')?.trim();
        if (name) body.displayName = name;
        await api('/api/account/' + (verify ? 'verify' : 'reset-password'), 'POST', body);
        if (verify) await finishSignIn();
        else {
          await refreshAccount();
          login('', 'Your password has been reset. Sign in with your new password.');
        }
      }
    });
  }

  return {login, requestEmail, fromLink};
}
