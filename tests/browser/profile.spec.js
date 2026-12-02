import {expect, test} from '@playwright/test';
import {randomBytes} from 'node:crypto';
import {readFileSync} from 'node:fs';
import {fileURLToPath} from 'node:url';

test('a member manages their profile, avatar, appearance and account', async ({page, browserName}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  const email = `profile-${browserName}@example.test`;
  const password = randomBytes(24).toString('hex');
  const banner = page.getByRole('banner');
  const dialog = page.getByRole('dialog');
  const heading = page.getByRole('heading', {name:'Profile', level:1});
  const initialMenu = banner.getByRole('button', {name:'Test Reader', exact:true});
  const memberMenu = banner.getByRole('button', {name:'Voyager Reader', exact:true});
  const location = page.getByRole('textbox', {name:'Location'});
  const bio = page.getByRole('textbox', {name:'Bio'});
  const favorite = page.getByLabel('Favorite Star Trek series');
  const currentAccount = async () => (await page.request.get('/api/account')).json();
  const currentProfile = async () => (await page.request.get('/api/account/profile')).json();
  if (browserName === 'webkit') await page.setViewportSize({width:390, height:844});

  await test.step('open the member menu with the keyboard and save profile details', async () => {
    await page.goto('/?auth=verify#token=' + fixture.profileSignups[browserName]);
    await dialog.getByLabel('Display name (optional)').fill('Test Reader');
    await dialog.getByLabel('New password').fill(password);
    await dialog.getByRole('button', {name:'Verify email and sign in'}).click();
    await expect(dialog).toBeHidden();
    await initialMenu.focus();
    await initialMenu.press('Enter');
    const profileLink = page.getByRole('menuitem', {name:'Profile'});
    await expect(profileLink).toBeVisible();
    await expect(page.getByRole('menuitem', {name:'Sign out'})).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(profileLink).toBeHidden();
    await expect(initialMenu).toBeFocused();
    await initialMenu.click();
    await profileLink.click();
    await expect(heading).toBeVisible();
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
    await expect(page).toHaveURL(/view=profile/);
    await page.getByLabel('Display name', {exact:true}).fill('Voyager Reader');
    await location.fill('San Francisco');
    await bio.fill('I collect Voyager paperbacks.');
    await favorite.fill('Voyager');
    await page.getByRole('button', {name:'Save profile'}).click();
    await expect(memberMenu).toBeVisible();
    await page.reload();
    await expect(location).toHaveValue('San Francisco');
    await expect(bio).toHaveValue('I collect Voyager paperbacks.');
    await expect(favorite).toHaveValue('Voyager');
    await expect(page.getByLabel('Display name', {exact:true})).toHaveValue('Voyager Reader');
    await page.getByLabel('Appearance').selectOption('dark');
    await expect(page.locator('html')).toHaveAttribute('data-theme','dark');
    await page.goto('/?view=account');
    await expect(heading).toBeVisible();
    await expect(page.getByLabel('Appearance')).toHaveValue('dark');
  });

  await test.step('use a local avatar or an optional Gravatar and restore initials', async () => {
    const avatar = memberMenu.locator('img');
    await expect(avatar).toHaveCount(0);
    await page.getByRole('radio', {name:'Upload an image'}).check();
    await page.getByLabel('Avatar image').setInputFiles(fileURLToPath(new URL('../../src/StarfleetLibrary.Server/wwwroot/email/starfleet-library.png', import.meta.url)));
    await page.getByRole('button', {name:'Upload avatar'}).click();
    await expect(avatar).toBeVisible();
    await expect.poll(() => avatar.evaluate(image => image.naturalWidth)).toBeGreaterThan(0);
    const uploaded = await currentProfile();
    expect(uploaded.avatarSource).toBe('upload');

    await page.getByRole('radio', {name:'Gravatar'}).check();
    await page.route('**/api/account/profile/gravatar', route =>
      route.fulfill({status:404, json:{error:'No Gravatar image was found.'}}), {times:1});
    const useGravatar = page.getByRole('button', {name:'Use Gravatar'});
    await useGravatar.click();
    await expect(page.getByText('No Gravatar image was found.', {exact:true})).toBeVisible();
    expect((await currentProfile()).avatarUrl).toBe(uploaded.avatarUrl);
    await useGravatar.click();
    await expect.poll(async () => (await currentProfile()).avatarSource).toBe('gravatar');
    await page.reload();
    await expect.poll(() => avatar.evaluate(image => image.naturalWidth)).toBeGreaterThan(0);
    const src = await avatar.evaluate(image => image.currentSrc);
    expect(new URL(src).origin).toBe(new URL(page.url()).origin);
    await page.getByRole('radio', {name:'Initials'}).check();
    await page.getByRole('button', {name:'Use initials'}).click();
    await expect(avatar).toHaveCount(0);
    expect((await currentProfile()).avatarSource).toBe('initials');
  });

  await test.step('sign out using the menu and return to the same profile', async () => {
    await memberMenu.click();
    await page.getByRole('menuitem', {name:'Sign out'}).click();
    await banner.getByRole('button', {name:'Sign in'}).click();
    await dialog.getByLabel('Email address').fill(email);
    await dialog.getByLabel('Password', {exact:true}).fill(password);
    await dialog.getByRole('button', {name:'Sign in', exact:true}).click();
    await expect(dialog).toBeHidden();
    await memberMenu.click();
    await page.getByRole('menuitem', {name:'Profile'}).click();
    await expect(bio).toHaveValue('I collect Voyager paperbacks.');
  });

  await test.step('cancel deletion, recover from a wrong password and delete the disposable account', async () => {
    const open = page.getByRole('button', {name:'Delete account', exact:true});
    const remove = dialog.getByRole('button', {name:'Permanently delete account'});
    await open.click();
    await dialog.getByRole('button', {name:'Cancel'}).click();
    await expect(dialog).toBeHidden();
    expect((await currentAccount()).member.email).toBe(email);
    await open.click();
    const confirm = dialog.getByLabel('Type DELETE to confirm');
    const credential = dialog.getByLabel('Current password');
    await credential.fill('incorrect password for this test account');
    await confirm.fill('NO');
    await remove.click();
    await expect(confirm).toBeFocused();
    expect(await confirm.evaluate(field => field.validity.patternMismatch)).toBe(true);
    await confirm.fill('DELETE');
    await remove.click();
    await expect(dialog.getByRole('alert')).toBeVisible();
    expect((await currentAccount()).member.email).toBe(email);
    await credential.fill(password);
    await remove.click();
    await expect(dialog).toBeHidden();
    await expect(page.getByRole('heading', {level:1,name:'Book catalog'})).toBeVisible();
    await expect(banner.getByRole('button', {name:'Sign in'})).toBeVisible();
    expect((await currentAccount()).member).toBeNull();
    expect((await page.request.get('/api/collection')).status()).toBe(401);
  });
});
