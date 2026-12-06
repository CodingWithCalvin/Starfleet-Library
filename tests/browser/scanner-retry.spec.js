import {test, expect} from '@playwright/test';
import {readFileSync} from 'node:fs';

test('manual entry distinguishes an invalid ISBN, a connection failure, and an unlisted edition', async ({page}) => {
  await page.addInitScript(() => Object.defineProperty(navigator, 'mediaDevices', {
    configurable: true,
    value: {getUserMedia: async () => { throw new DOMException('No camera', 'NotFoundError'); }}
  }));
  await page.goto('/?view=catalog');
  await page.getByRole('button', {name:'Scan barcode'}).click();
  const dialog = page.getByRole('dialog');
  const input = dialog.getByLabel('ISBN or barcode');
  const check = dialog.getByRole('button', {name:'Check code'});
  await input.fill('9781234567890');
  await check.click();
  await expect(dialog.getByRole('alert')).toHaveText(/check the digits|invalid ISBN|valid ISBN/i);
  await expect(input).toHaveAccessibleDescription(/check the digits|invalid ISBN|valid ISBN/i);
  await expect(input).toHaveAttribute('aria-invalid', 'true');
  await expect(dialog.getByRole('heading', {name:'Scan barcode'})).toBeVisible();

  const validIsbn = '9781234567897';
  await input.fill(validIsbn);
  await expect(dialog.getByRole('alert')).toHaveCount(0);
  await page.route('**/api/scan?**', route => route.abort('failed'), {times:1});
  await check.click();
  await expect(dialog.getByRole('alert')).toContainText('Check your connection');
  await expect(input).not.toHaveAttribute('aria-invalid', 'true');
  await expect(input).toHaveValue(validIsbn);
  await check.click();
  await expect(dialog.getByRole('heading', {name:'No approved edition found'})).toBeVisible();
  await expect(dialog.getByRole('button', {name:'Check other editions'})).toHaveCount(0);
});

test('an unlisted ISBN can look for other editions explicitly and keeps approximate matches separate', async ({page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url)));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.scannerCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  await page.addInitScript(() => Object.defineProperty(navigator, 'mediaDevices', {configurable:true, value:undefined}));
  let lookups = 0;
  await page.route('**/api/scan/other-editions?**', async route => {
    lookups++;
    if (lookups === 1) await route.abort('failed');
    else await route.fulfill({json:{
      code:'9781234567897', title:'The Genesis Wave', authors:'John Vornholt',
      related:[{edition:{metadata:{title:'The Genesis Wave', isbn:'9780671047238', format:2}}, owned:1, wishlist:0}]
    }});
  });
  await page.goto('/?view=wishlist');
  await page.getByRole('button', {name:'Scan barcode'}).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('ISBN or barcode').fill('9781234567897');
  await dialog.getByRole('button', {name:'Check code'}).click();
  const compare = dialog.getByRole('button', {name:'Check other editions'});
  await expect(compare).toBeVisible();
  expect(lookups).toBe(0);
  await compare.click();
  await expect(dialog).toContainText('The edition lookup is unavailable');
  await expect(dialog.getByRole('button', {name:'Search by title'})).toBeVisible();
  await compare.click();
  await expect(dialog.getByRole('heading', {name:'Possible matches in your library'})).toBeVisible();
  await expect(dialog.getByRole('listitem')).toContainText('E-book · Owned ×1');
  await expect(dialog).toContainText('No approved edition found');
  await expect(dialog).not.toContainText('You own this edition');
  await expect(dialog).toContainText('9781234567897');
});
