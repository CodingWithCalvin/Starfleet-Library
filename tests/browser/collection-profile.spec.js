import {expect, test} from '@playwright/test';
import {readFileSync} from 'node:fs';
import {fileURLToPath} from 'node:url';

test('the owner chooses the profile details that accompany their collection', async ({page, context, browser, browserName, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.collectionProfileCookies[browserName], url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  const visitor = await browser.newPage({baseURL, viewport:{width:390, height:844}});
  const myHeading = page.locator('#page-heading');
  const publicHeading = visitor.locator('#page-heading');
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
    await page.goto('/?view=collection');
    await expect(myHeading.getByRole('heading', {name:'Collection', exact:true})).toBeVisible();
    for (const text of ['Collection profile reader', bio, location, series]) await expect(myHeading).toContainText(text);
    await expect.poll(() => myHeading.locator('img').evaluate(img => img.naturalWidth)).toBeGreaterThan(0);
    await expect(page.locator('.cover-tile')).toHaveCount(1);

    await page.goto('/?view=friends');
    await page.getByRole('button', {name:'Make collection public'}).click();
    const link = page.getByLabel('Public collection link', {exact:true});
    await expect(link).toHaveValue(/public=/);
    const publicUrl = await link.inputValue();
    await visitor.goto(publicUrl);
    await expect(publicHeading.getByRole('heading', {name:'Collection profile reader’s collection'})).toBeVisible();
    await expect(publicHeading.locator('img')).toHaveCount(0);
    for (const text of [bio, location, series]) await expect(publicHeading).not.toContainText(text);

    await page.goto('/?view=profile');
    for (const name of ['Show bio','Show favorite series','Show profile picture']) await option(name).check();
    await save();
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

    await option('Show bio').uncheck();
    await option('Show profile picture').uncheck();
    await save();
    await visitor.goto(publicUrl);
    await expect(publicHeading).toContainText(series);
    await expect(publicHeading).not.toContainText(bio);
    await expect(publicHeading.locator('img')).toHaveCount(0);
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
  } finally {
    await visitor.close();
  }
});
