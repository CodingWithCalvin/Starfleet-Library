import {test, expect} from '@playwright/test';
import {readFileSync} from 'node:fs';

test('community metadata review filters editions and opens the existing correction form', async ({page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.cookie, url:baseURL}]);
  const catalog = await (await page.request.get(baseURL + '/api/catalog')).json();
  const edition = catalog.editions[0];
  const item = {edition, reasons:['cover','publicationYear']};
  await page.route('**/api/catalog/incomplete?*', route => {
    const params = new URL(route.request().url()).searchParams;
    if (params.get('reason') === 'publisher') return route.fulfill({json:{total:0,items:[]}});
    const more = !params.has('reason');
    const items = more && params.get('skip') === '0' ? Array(25).fill(item) : [item];
    return route.fulfill({json:{total:more ? 26 : 1,items}});
  });
  await page.goto('/?view=catalog');
  await page.getByRole('button',{name:'Incomplete metadata'}).click();
  await expect(page.getByRole('heading',{name:'Incomplete metadata'})).toBeVisible();
  await expect(page.getByText('1–25 of 26 editions')).toBeVisible();
  await page.getByRole('button',{name:'Next',exact:true}).click();
  await expect(page.getByText('26–26 of 26 editions')).toBeVisible();
  const field = page.getByRole('combobox',{name:'Missing field',exact:true});
  await field.selectOption('publisher');
  await expect(page.getByText('No editions are missing this field.')).toBeVisible();
  await field.selectOption('cover');
  await expect(page.getByText('1–1 of 1 edition')).toBeVisible();
  await expect(page.getByRole('article')).toContainText('Missing Cover image, Publication year');
  await page.getByRole('button',{name:'Propose a correction for '+edition.metadata.title,exact:true}).click();
  await expect(page.getByRole('dialog')).toContainText('Propose a definition revision');
  await expect(page.getByRole('dialog').getByLabel('Title',{exact:true})).toHaveValue(edition.metadata.title);
});
