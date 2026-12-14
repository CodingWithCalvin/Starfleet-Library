import {test, expect} from '@playwright/test';
import {readFileSync} from 'node:fs';

async function reviewEdition(page, context, baseURL) {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.cookie, url:baseURL}]);
  return (await page.request.get(baseURL + '/api/catalog/' + fixture.editionId)).json();
}

test('community metadata review filters editions and opens the existing correction form', async ({page, context, baseURL}) => {
  const edition = await reviewEdition(page, context, baseURL);
  const item = {edition, reasons:['cover','publicationYear']};
  await page.route('**/api/catalog/incomplete?*', route => {
    const params = new URL(route.request().url()).searchParams;
    if (params.get('reason') === 'publisher') return route.fulfill({json:{total:0,items:[]}});
    const more = !params.has('reason');
    const items = more && params.get('skip') === '0' ? Array(25).fill(item) : [item];
    return route.fulfill({json:{total:more ? 26 : 1,items}});
  });
  await page.goto('/?view=catalog');
  await page.getByRole('button',{name:'Incomplete Metadata'}).click();
  await expect(page.getByRole('heading',{name:'Incomplete Metadata'})).toBeVisible();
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

test('TNG metadata filters apply across pages and survive a correction on a phone', async ({page, context, baseURL}) => {
  await page.setViewportSize({width:320,height:800});
  const edition = await reviewEdition(page, context, baseURL);
  const item = {edition, reasons:['publicationYear']};
  let query;
  await page.route('**/api/catalog/incomplete?*', route => {
    query = Object.fromEntries(new URL(route.request().url()).searchParams);
    const total = !query.series ? 44 : !query.reason ? 36 : !query.search ? 30 : 26;
    const length = Math.min(Number(query.take), total - Number(query.skip));
    return route.fulfill({json:{total,items:Array(length).fill(item)}});
  });
  await page.goto('/?view=incomplete');
  const review = page.locator('.metadata-review');
  const search = review.getByRole('searchbox');
  const series = review.getByRole('combobox',{name:'Series',exact:true});
  const missing = review.getByRole('combobox',{name:'Missing field',exact:true});
  const kind = review.getByRole('combobox',{name:'Type',exact:true});
  const classification = review.getByRole('combobox',{name:'Publication classification',exact:true});
  const next = review.getByRole('button',{name:'Next',exact:true});
  const count = page.locator('#result-count');

  await expect(count).toHaveText('1–25 of 44 editions');
  await series.selectOption('1');
  await expect(count).toHaveText('1–25 of 36 editions');
  await kind.selectOption({label:'Books'});
  await classification.selectOption({label:'All novels'});
  await missing.selectOption('publicationYear');
  await expect(count).toHaveText('1–25 of 30 editions');
  await next.click();
  await expect(count).toHaveText('26–30 of 30 editions');
  await search.fill('Genesis Wave');
  await expect(count).toHaveText('1–25 of 26 editions');
  await next.click();
  await expect(count).toHaveText('26–26 of 26 editions');
  expect(query).toMatchObject({series:'1',kind:'0',classification:'novels',reason:'publicationYear',search:'Genesis Wave',skip:'25',take:'25'});
  await expect(review.getByRole('article')).toHaveCount(1);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1)).toBe(true);

  await review.getByRole('button',{name:'Propose a correction for '+edition.metadata.title}).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('button',{name:'Close and return to the list'}).click();
  await expect(dialog).toBeHidden();
  await expect(search).toHaveValue('Genesis Wave');
  await expect(series).toHaveValue('1');
  await expect(missing).toHaveValue('publicationYear');
  await expect(kind).toHaveValue('0');
  await expect(classification).toHaveValue('novels');
  await expect(count).toHaveText('26–26 of 26 editions');

  await review.getByRole('button',{name:'Reset filters'}).click();
  await expect(count).toHaveText('1–25 of 44 editions');
  await expect(search).toHaveValue('');
  await expect(series).toHaveValue('');
  await expect(missing).toHaveValue('');
  await expect(kind).toHaveValue('');
  await expect(classification).toHaveValue('');
  expect(query).toEqual({skip:'0',take:'25'});
});

test('metadata filters remember each reader’s choices on this browser until reset', async ({page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  const signIn = value => context.addCookies([{name:'Starfleet.Session', value, url:baseURL}]);
  const review = page.locator('.metadata-review');
  const controls = {
    series: review.getByRole('combobox',{name:'Series',exact:true}),
    reason: review.getByRole('combobox',{name:'Missing field',exact:true}),
    kind: review.getByRole('combobox',{name:'Type',exact:true}),
    classification: review.getByRole('combobox',{name:'Publication classification',exact:true}),
    search: review.getByRole('searchbox')
  };
  const filters = {series:'1', reason:'cover', kind:'1', classification:'1', search:'Q Space'};
  let query;
  await page.route('**/api/catalog/incomplete?*', route => {
    query = Object.fromEntries(new URL(route.request().url()).searchParams);
    return route.fulfill({json:{total:0,items:[]}});
  });
  async function reloadAs(cookie, expected) {
    await signIn(cookie);
    query = undefined;
    await page.reload();
    await expect(page.locator('#result-count')).toHaveText('0 editions');
    for (const [key,control] of Object.entries(controls)) await expect(control).toHaveValue(expected[key] ?? '');
    expect(query).toEqual({skip:'0',take:'25',...expected});
  }

  await signIn(fixture.cookie);
  await page.goto('/?view=incomplete');
  await expect(controls.kind).toBeVisible();
  // The catalog already tests alphabetical order. Match its prompts, labels and stable filter values.
  const options = control => control.locator('option').evaluateAll(rows => rows.map(o => [o.value,o.label]));
  for (const key of ['kind','classification'])
    expect(await options(controls[key])).toEqual(await options(page.locator('#'+key)));

  await controls.series.selectOption('1');
  await controls.reason.selectOption('cover');
  await controls.kind.selectOption({label:'Comics'});
  await controls.classification.selectOption({label:'Comic'});
  await controls.search.fill(filters.search);
  await expect.poll(() => query).toMatchObject(filters);
  await reloadAs(fixture.cookie, filters);
  await reloadAs(fixture.scannerCookie, {});
  await reloadAs(fixture.cookie, filters);
  await review.getByRole('button',{name:'Reset filters'}).click();
  await expect.poll(() => query).toEqual({skip:'0',take:'25'});
  await reloadAs(fixture.cookie, {});
});
