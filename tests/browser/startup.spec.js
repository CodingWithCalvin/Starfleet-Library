import {expect, test} from '@playwright/test';
import {readFileSync} from 'node:fs';

for (const [path, member, heading, pending] of [
  ['/', true, 'Collection', '/api/account'],
  ['/', false, 'Book Catalog', '/api/account'],
  ['/?view=guide', true, 'Buying Guide', '/api/catalog/references']
]) {
  test('startup shows only the intended page heading for ' + heading, async ({page, context, baseURL}) => {
    if (member) {
      const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
      await context.addCookies([{name:'Starfleet.Session', value:fixture.scannerCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
    }

    // Inspect both the initial HTML and the shell while the destination is unresolved.
    const app = Promise.withResolvers();
    const data = Promise.withResolvers();
    await page.route(url => url.pathname === '/app.js', app.resolve, {times:1});
    await page.route(url => url.pathname === pending, data.resolve, {times:1});
    await page.goto(path, {waitUntil:'commit'});
    await expect(page.locator('#content')).toBeAttached();
    const signIn = page.getByRole('banner').getByRole('button', {name:'Sign In', exact:true});
    for (const request of [app.promise, data.promise]) {
      const route = await request;
      try {
        await expect(page.getByRole('heading', {level:1, name:/\S/})).toBeHidden();
        await expect(page.locator('#submit-book')).toBeHidden();
        await expect(signIn).toBeHidden();
      } finally {
        await route.continue();
      }
    }

    await expect(page.getByRole('heading', {level:1, name:heading, exact:true})).toBeVisible();
    await expect(page.locator('nav [aria-current="page"]')).toHaveText(heading);
    await expect(page.locator('#submit-book')).toBeVisible();
    await expect(page.locator('#account-button')).toBeEnabled();
    await expect(signIn).toBeVisible({visible:!member});
  });
}
