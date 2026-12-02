import {test, expect} from '@playwright/test';
import {readFileSync} from 'node:fs';

test('friends share owned books by consent and a member can revoke a public collection', async ({browser, page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  const friendContext = await browser.newContext({baseURL, viewport: {width:390, height:844}});
  const visitorContext = await browser.newContext({baseURL});
  async function signIn(target, cookie) {
    await target.addCookies([{name:'Starfleet.Session', value:cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  }
  try {
    await signIn(context, fixture.sharingOwnerCookie);
    await signIn(friendContext, fixture.sharingFriendCookie);
    const friend = await friendContext.newPage();
    const visitor = await visitorContext.newPage();

    await page.goto('/?view=collection');
    await page.getByRole('button', {name:'Friends', exact:true}).click();
    const friendCodeField = page.getByLabel('Your friend code', {exact:true});
    await expect(friendCodeField).toBeVisible();
    const code = await friendCodeField.inputValue();
    await friend.goto('/?view=friends');
    await friend.getByLabel('Friend code', {exact:true}).fill(code);
    await friend.getByRole('button', {name:'Send friend request'}).click();
    await expect(friend.getByRole('button', {name:'Cancel request'})).toBeVisible();
    await expect(friend.getByRole('link', {name:'View collection', exact:true})).toHaveCount(0);
    await page.reload();
    await page.getByRole('button', {name:'Accept', exact:true}).click();
    await expect(page.getByRole('button', {name:'Remove friend'})).toBeVisible();
    await friend.reload();
    await friend.getByRole('link', {name:'View collection', exact:true}).click();
    await expect(friend.getByRole('heading', {name:'Member 6’s collection', exact:true})).toBeVisible();
    const friendUrl = friend.url();
    await expect(friend.locator('.cover-tile')).toHaveCount(1);
    expect(await friend.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
    await friend.locator('.cover-tile').click();
    const dialog = friend.getByRole('dialog');
    await expect(dialog).toContainText('The Genesis Wave');
    await expect(dialog.getByLabel('Private notes')).toHaveCount(0);
    await expect(dialog.getByRole('button', {name:'Add owned copy'})).toHaveCount(0);
    await expect(dialog).not.toContainText('A personal book inscription');

    await page.getByRole('button', {name:'Make collection public'}).click();
    const publicLink = page.getByLabel('Public collection link');
    await expect(publicLink).toBeVisible();
    const url = await publicLink.inputValue();
    await visitor.goto(url);
    await expect(visitor.getByRole('heading', {name:'Member 6’s collection', exact:true})).toBeVisible();
    await expect(visitor.locator('.cover-tile')).toHaveCount(1);
    await expect(visitor.getByRole('dialog')).not.toBeVisible();
    await page.getByRole('button', {name:'Turn off public sharing'}).click();
    await expect(publicLink).toHaveCount(0);
    await visitor.reload();
    await expect(visitor.getByRole('heading', {name:'Collection unavailable'})).toBeVisible();
    await expect(visitor.locator('.cover-tile')).toHaveCount(0);
    await friend.goto(friendUrl);
    await expect(friend.locator('.cover-tile')).toHaveCount(1);

    page.once('dialog', prompt => prompt.accept());
    await page.getByRole('button', {name:'Remove friend'}).click();
    await expect(page.getByRole('link', {name:'View collection', exact:true})).toHaveCount(0);
    await friend.reload();
    await expect(friend.getByRole('heading', {name:'Collection unavailable'})).toBeVisible();
  } finally {
    await visitorContext.close();
    await friendContext.close();
  }
});
