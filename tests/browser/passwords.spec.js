import {test, expect} from '@playwright/test';
import {createHash, randomBytes} from 'node:crypto';
import {readFileSync} from 'node:fs';

test('sign-in waits for startup and email links survive a temporary failure', async ({page}) => {
  let finishRequest;
  const pending = new Promise(resolve => { finishRequest = resolve; });
  await page.route('**/api/account', async route => {
    await pending;
    await route.fulfill({status: 503, contentType: 'application/json', body: '{}'});
  }, {times: 1});
  await page.goto('/?auth=reset#token=local-fixture', {waitUntil: 'domcontentloaded'});
  await expect(page.locator('#account-button')).toBeDisabled();
  finishRequest();
  await page.getByRole('button', {name: 'Try again'}).click();
  await expect(page.getByRole('dialog').getByRole('heading')).toHaveText('Choose a new password');
  await page.locator('#close-dialog').click();
  await page.locator('#account-button').click();
  await expect(page.getByRole('dialog').getByRole('heading')).toHaveText('Sign in to Starfleet Library');
});

test('library email signs in and returns to the requested iPhone connection', async ({page, request}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  const verifier = randomBytes(32).toString('base64url');
  const challenge = createHash('sha256').update(verifier).digest('base64url');
  const start = await request.post('/api/native/start', {data: {client: 'iphone', challenge}});
  expect(start.ok()).toBe(true);
  const {id, verificationPath} = await start.json();

  await page.goto(verificationPath);
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Email address').fill(fixture.loginEmail);
  await dialog.getByLabel('Password', {exact: true}).fill(fixture.loginPassword);
  await dialog.getByRole('button', {name: 'Sign in', exact: true}).click();
  await expect(dialog).toContainText(id.replaceAll('-', '').slice(0, 8).toUpperCase());
  await dialog.getByRole('button', {name: 'Connect this device'}).click();
  await expect(dialog).toContainText('You’re connected');
  const exchange = await request.post('/api/native/exchange', {data: {id, verifier}});
  expect(exchange.status()).toBe(200);
  const session = await exchange.json();
  expect(session.token).toHaveLength(43);
});

test('following the email verification link sets the password and restores the wishlist', async ({page}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  const password = randomBytes(24).toString('hex');
  await page.goto('/?view=wishlist');
  const dialog = page.getByRole('dialog');
  await page.getByRole('button', {name: 'Create an account'}).click();
  await dialog.getByLabel('Email address').fill('browser-verification@example.test');
  await dialog.getByRole('button', {name: 'Send verification link'}).click();
  await expect(dialog.getByRole('heading')).toHaveText('Check your email');
  await page.goto('/?auth=verify#token=' + fixture.signupToken);
  await dialog.getByLabel('Display name (optional)').fill('Browser member');
  await dialog.getByLabel('New password').fill(password);
  await dialog.getByRole('button', {name: 'Verify email and sign in'}).click();
  await expect(dialog).not.toBeVisible();
  await expect(page.locator('#page-title')).toHaveText('Wishlist');
  await page.getByRole('button', {name: 'Browser member'}).click();
  await expect(page.locator('#content')).toContainText('browser-verification@example.test');
});

test('password email requests, token links and protected views use the account forms', async ({page}) => {
  await page.goto('/?view=wishlist');
  await page.getByRole('button', {name: 'Create an account'}).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Email address').fill('browser-registration@example.test');
  await dialog.getByRole('button', {name: 'Send verification link'}).click();
  await expect(dialog.getByRole('heading')).toHaveText('Check your email');
  await dialog.getByRole('button', {name: 'Continue'}).click();
  await expect(dialog.getByLabel('Email address')).toHaveValue('browser-registration@example.test');
  await dialog.getByRole('button', {name: 'Forgot password?'}).click();
  await dialog.getByRole('button', {name: 'Send reset link'}).click();
  await expect(dialog.getByRole('heading')).toHaveText('Check your email');

  await page.goto('/?auth=reset#token=invalid-browser-test-link');
  await expect(dialog.getByRole('heading')).toHaveText('Choose a new password');
  expect(new URL(page.url()).hash).toBe('');
  await dialog.getByLabel('New password').fill('a long test passphrase');
  await dialog.getByRole('button', {name: 'Save new password'}).click();
  await expect(dialog.getByRole('alert')).toBeVisible();
  await dialog.getByRole('button', {name: 'Request another link'}).click();
  await expect(dialog.getByRole('heading')).toHaveText('Reset your password');
});
