import {expect, test} from '@playwright/test';
import {readFileSync} from 'node:fs';
import {fileURLToPath} from 'node:url';

test('the owner chooses the profile details that accompany their collection', async ({page, context, browser, browserName, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.collectionProfileCookies[browserName], url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  const visitor = await browser.newPage({baseURL, viewport:{width:390, height:844}});
  const member = await browser.newPage({baseURL});
  await member.context().addCookies([{name:'Starfleet.Session', value:fixture.cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  const myHeading = page.locator('#page-heading');
  const publicHeading = visitor.locator('#page-heading');
  const displayName = `Collection ${browserName} reader`;
  const sharedTitle = displayName + '’s collection';
  const bio = 'I collect the original paperback editions.';
  const location = 'Private shelf location';
  const series = 'Deep Space Nine';
  const visibility = page.getByRole('group', {name:'Shared collection details'});
  const option = name => visibility.getByRole('checkbox', {name, exact:true});
  async function save() {
    const [response] = await Promise.all([
      page.waitForResponse(r => r.url().endsWith('/api/account/profile') && r.request().method() === 'PUT'),
      page.getByRole('button', {name:'Save profile'}).click()
    ]);
    expect(response.ok()).toBe(true);
  }
  try {
    await page.goto('/?view=profile');
    await page.getByRole('textbox', {name:'Display name', exact:true}).fill(displayName);
    await page.getByRole('textbox', {name:'Bio', exact:true}).fill(bio);
    await page.getByRole('textbox', {name:'Location', exact:true}).fill(location);
    await page.getByLabel('Favorite Star Trek series', {exact:true}).fill(series);
    for (const name of ['Show bio','Show location','Show favorite series','Show profile picture'])
      await expect(option(name)).not.toBeChecked();
    await save();
    await page.getByRole('radio', {name:'Upload an image'}).check();
    await page.getByLabel('Avatar image').setInputFiles(fileURLToPath(new URL('../../src/StarfleetLibrary.Server/wwwroot/email/starfleet-library.png', import.meta.url)));
    await page.getByRole('button', {name:'Upload avatar'}).click();
    await expect(page.locator('#account-button img')).toBeVisible();
    await expect(page.getByText('Only you can see your picture.', {exact:true})).toBeVisible();
    await page.getByRole('link', {name:'Change picture visibility'}).click();
    await expect(option('Show profile picture')).toBeFocused();
    await page.goto('/?view=collection');
    await expect(myHeading.getByRole('heading', {name:'Collection', exact:true})).toBeVisible();
    for (const text of [displayName, bio, location, series]) await expect(myHeading).toContainText(text);
    await expect.poll(() => myHeading.locator('img').evaluate(img => img.naturalWidth)).toBeGreaterThan(0);
    await expect(page.locator('.cover-tile')).toHaveCount(1);

    await page.goto('/?view=friends');
    const friendCode = await page.getByLabel('Your friend code', {exact:true}).inputValue();
    await page.getByRole('button', {name:'Make collection public'}).click();
    const link = page.getByLabel('Public collection link', {exact:true});
    await expect(link).toHaveValue(/public=/);
    const publicUrl = await link.inputValue();
    await visitor.goto(publicUrl);
    await expect(publicHeading.getByRole('heading', {name:sharedTitle})).toBeVisible();
    await expect(publicHeading.locator('img')).toHaveCount(0);
    for (const text of [bio, location, series]) await expect(publicHeading).not.toContainText(text);

    await page.goto(publicUrl);
    await expect(myHeading.getByRole('heading', {name:sharedTitle})).toBeVisible();
    await expect.poll(() => myHeading.locator('img').evaluate(img => img.naturalWidth)).toBeGreaterThan(0);
    for (const text of [bio, location, series]) await expect(myHeading).not.toContainText(text);

    await page.goto('/?view=profile');
    for (const name of ['Show bio','Show favorite series','Show profile picture']) await option(name).check();
    await save();
    await expect(page.getByText('Your picture is shared with people who can see your collection.', {exact:true})).toBeVisible();
    await page.reload();
    await expect(option('Show bio')).toBeChecked();
    await expect(option('Show location')).not.toBeChecked();
    const shortLink = new URL(publicUrl);
    shortLink.searchParams.delete('view');
    await visitor.goto(shortLink.href);
    await expect(publicHeading).toContainText(bio);
    await expect(publicHeading).toContainText(series);
    await expect(publicHeading).not.toContainText(location);
    await expect.poll(() => publicHeading.locator('img').evaluate(img => img.naturalWidth)).toBeGreaterThan(0);
    expect(await visitor.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
    await visitor.getByRole('button', {name:'Book catalog', exact:true}).click();
    await expect(publicHeading.getByRole('heading', {name:'Book catalog'})).toBeVisible();
    await expect(publicHeading).not.toContainText(bio);
    await expect(publicHeading.locator('img')).toHaveCount(0);

    await member.goto('/?view=members');
    const directoryName = member.getByRole('rowheader').filter({hasText:displayName});
    await expect(directoryName).toBeVisible();
    await expect(directoryName.locator('img')).toHaveCount(0);
    await page.goto('/?view=friends');
    const handle = `collection-picture-${browserName}`;
    await page.getByLabel('Public handle', {exact:true}).fill(handle);
    await page.getByRole('button', {name:'Save handle'}).click();
    await expect(link).toHaveValue(new RegExp('/u/' + handle + '$'));
    await member.reload();
    await expect.poll(() => directoryName.locator('img').evaluate(img => img.naturalWidth)).toBeGreaterThan(0);
    await member.goto('/?view=friends');
    await member.getByLabel('Friend code', {exact:true}).fill(friendCode);
    await member.getByRole('button', {name:'Send friend request'}).click();
    const peer = member.getByRole('listitem').filter({hasText:displayName});
    await expect(peer.getByRole('button', {name:'Cancel request'})).toBeVisible();
    await expect.poll(() => peer.locator('img').evaluate(img => img.naturalWidth)).toBeGreaterThan(0);
    await page.goto('/?view=friends');
    await page.getByRole('button', {name:'Accept', exact:true}).click();
    await expect(page.getByRole('button', {name:'Remove friend'})).toBeVisible();
    await member.reload();
    await expect(peer.getByRole('link', {name:'View collection'})).toBeVisible();
    await expect.poll(() => peer.locator('img').evaluate(img => img.naturalWidth)).toBeGreaterThan(0);

    await page.goto('/?view=profile');
    await option('Show bio').uncheck();
    await option('Show profile picture').uncheck();
    await save();
    await visitor.goto(publicUrl);
    await expect(publicHeading).toContainText(series);
    await expect(publicHeading).not.toContainText(bio);
    await expect(publicHeading.locator('img')).toHaveCount(0);
    await member.reload();
    await expect(peer.getByRole('link', {name:'View collection'})).toBeVisible();
    await expect(peer.locator('img')).toHaveCount(0);
    member.once('dialog', confirmation => confirmation.accept());
    await peer.getByRole('button', {name:'Remove friend'}).click();
    await expect(peer).toHaveCount(0);
    await member.goto('/?view=members');
    await expect(directoryName).toBeVisible();
    await expect(directoryName.locator('img')).toHaveCount(0);
    await page.goto('/?view=friends');
    await page.getByRole('button', {name:'Turn off public sharing'}).click();
    await expect(link).toHaveCount(0);
    await visitor.reload();
    await expect(publicHeading.getByRole('heading', {name:'Collection unavailable'})).toBeVisible();
    await expect(publicHeading).not.toContainText(series);

    await page.route('**/api/account/profile', route => route.fulfill({status:503, json:{error:'Profile unavailable'}}));
    await page.goto('/?view=collection');
    await expect(myHeading.getByRole('heading', {name:'Collection', exact:true})).toBeVisible();
    await expect(page.locator('.cover-tile')).toHaveCount(1);
    await expect.poll(() => myHeading.locator('img').evaluate(img => img.naturalWidth)).toBeGreaterThan(0);
    await page.route('**/api/account/profile/avatar?*', route => route.fulfill({status:404}));
    const [failed] = await Promise.all([
      page.waitForResponse(response => response.url().includes('/api/account/profile/avatar?') && response.status() === 404),
      page.reload()
    ]);
    expect(failed.ok()).toBe(false);
    await expect(myHeading.locator('#collection-avatar')).toHaveText('CR');
    await expect(myHeading.locator('img')).toHaveCount(0);
  } finally {
    await member.close();
    await visitor.close();
  }
});
