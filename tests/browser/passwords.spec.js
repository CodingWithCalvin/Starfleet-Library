import {test, expect} from '@playwright/test';
import {randomBytes} from 'node:crypto';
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

test('email sign-in returns to the requested buying guide and survives a reload', async ({page}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await page.goto('/?view=guide');
  await page.getByRole('main').getByRole('button', {name:'Sign in', exact:true}).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Email address').fill('unknown-credentials@example.test');
  await dialog.getByLabel('Password', {exact:true}).fill('incorrect credentials');
  await dialog.getByRole('button', {name:'Sign in', exact:true}).click();
  await expect(dialog.getByRole('button', {name:'Sign in', exact:true})).toHaveAccessibleDescription('Unable to sign in with those credentials.');
  await expect(dialog.locator('input[aria-invalid="true"]')).toHaveCount(0);
  await dialog.getByLabel('Email address').fill(fixture.loginEmail);
  await dialog.getByLabel('Password', {exact:true}).fill(fixture.loginPassword);
  await dialog.getByRole('button', {name:'Sign in', exact:true}).click();
  await expect(dialog).not.toBeVisible();
  await expect(page.getByRole('searchbox')).toBeVisible();
  await page.reload();
  await expect(page.getByRole('heading', {name:'Buying Guide', exact:true})).toBeVisible();
  await expect(page.getByRole('searchbox')).toBeVisible();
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
  await expect(page.locator('#page-title')).toHaveText('Buying Guide');
  await expect(page.getByRole('button',{name:'Wishlist',exact:true})).toHaveAttribute('aria-pressed','true');
  await page.getByRole('button', {name: 'Browser member'}).click();
  await page.getByRole('menuitem', {name:'Profile'}).click();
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
