import {expect, test} from '@playwright/test';
import {readFileSync} from 'node:fs';

const compare = new Intl.Collator(undefined, {numeric:true, sensitivity:'base'}).compare;

async function expectOrdered(control, prompt) {
  const labels = await control.locator('option').evaluateAll(options => options.map(option => option.label));
  if (prompt) expect(labels.shift()).toBe(prompt);
  expect(labels.length).toBeGreaterThan(0);
  expect(labels).toEqual([...labels].sort(compare));
}

test.beforeEach(async ({context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url)));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.scannerCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
});

test('library choices sort by label and keep their defaults and saved copy values', async ({page}) => {
  await page.goto('/?view=collection');
  await expect(page.locator('.cover-tile').first()).toBeVisible();
  await expectOrdered(page.locator('#layout'));
  await expectOrdered(page.locator('#sort'));
  await expect(page.locator('#layout')).toHaveValue('covers');
  await expect(page.locator('#sort')).toHaveValue('title');
  for (const [id, prompt] of [['series','All series'], ['arc','All story / arc collections'], ['format','All formats'],
    ['kind','All types'], ['classification','All classifications'], ['reading','All reading states']]) {
    await expectOrdered(page.locator('#' + id), prompt);
    await expect(page.locator('#' + id)).toHaveValue('');
  }
  await page.locator('#layout').selectOption('table');
  await page.locator('#content [data-copy]').first().click();
  const copy = page.locator('#copy-form');
  await expect(copy).toBeVisible();
  for (const name of ['ownership','readingStatus','rating']) await expectOrdered(copy.locator('select[name="' + name + '"]'));
  await expect(copy.locator('[name="readingStatus"] option[value="0"]')).toHaveText('Unread');
  await expect(copy.locator('[name="rating"] option[value="0"]')).toHaveText('Not rated');
  await page.getByRole('button', {name:'Close and return to the list'}).click();
  await page.locator('#account-button').click();
  await page.getByRole('menuitem', {name:'Profile'}).click();
  await expect(page.getByRole('heading', {name:'Profile details'})).toBeVisible();
  await expectOrdered(page.locator('#theme'));
  await expect(page.locator('#theme')).toHaveValue('system');
  await expectOrdered(page.locator('#trek-series'));
});

test('definition choices and matching works are alphabetical without changing their identifiers', async ({page}) => {
  await page.goto('/?view=catalog');
  await page.getByRole('button', {name:'Submit a book', exact:true}).click();
  const form = page.locator('#definition-form');
  await expectOrdered(form.locator('[name="format"]'), 'Choose the format');
  for (const name of ['publicationType','series']) await expectOrdered(form.locator('select[name="' + name + '"]'));
  const arc = form.getByLabel('Story / arc collection');
  const part = form.getByLabel('Part number');
  await expectOrdered(arc, 'Choose a story arc');
  await expect(arc).toHaveValue('');
  await expect(arc).toHaveJSProperty('required', true);
  expect(await arc.evaluate(field => field.validity.valueMissing)).toBe(true);
  await expect(part).toBeDisabled();
  const series = form.getByRole('combobox', {name:'Series', exact:true});
  await expect(series.locator('option:checked')).toHaveText('Other / Crossover');
  await expect(arc.locator('option[value="the-left-hand-of-destiny"]')).toHaveCount(0);
  await series.selectOption({label:'Deep Space Nine'});
  await expectOrdered(arc, 'Choose a story arc');
  await arc.selectOption({label:'The Left Hand of Destiny'});
  await expect(part).toBeEnabled();
  await part.fill('1');
  await series.selectOption({label:'Voyager'});
  await expect(arc).toHaveValue('');
  await expect(arc).toHaveAccessibleDescription(/The Left Hand of Destiny does not belong/);
  await expect(part).toBeDisabled();
  expect(await arc.evaluate(field => field.validity.valueMissing)).toBe(true);
  await series.selectOption({label:'Deep Space Nine'});
  await expect(arc).toHaveValue('the-left-hand-of-destiny');
  await expect(part).toHaveValue('1');
  await arc.selectOption({label:'Destiny'});
  await expect(part).toHaveValue('');
  await part.fill('2');
  await series.selectOption({label:'The Next Generation'});
  await expect(arc).toHaveValue('destiny');
  await expect(part).toHaveValue('2');
  await arc.selectOption({label:'No story arc'});
  await expect(part).toBeDisabled();
  await expect(part).toHaveValue('');
  await expect(form.locator('[name="format"]')).toHaveValue('');
  await expect(form.locator('[name="publicationType"] option:checked')).toHaveText('Novel');
  const works = form.locator('[name="workId"]');
  await page.route('**/api/catalog?q=Order*', route => route.fulfill({json:{editions: [
    {workId:'ten', metadata:{title:'Order 10', authors:'A', kind:0}},
    {workId:'two-b', metadata:{title:'Order 2', authors:'B', kind:0}},
    {workId:'two-a', metadata:{title:'Order 2', authors:'A', kind:0}}
  ]}}));
  await page.getByLabel("Find by title, author or ISBN").fill('Order');
  await page.getByRole('button', {name:'Find matching books'}).click();
  await expect(works.locator('option')).toHaveCount(4);
  await expectOrdered(works, 'Create a separate work');
  await works.selectOption({label:'Order 2 — B'});
  await Promise.all([
    page.waitForResponse('**/api/catalog?q=Order*'),
    page.getByRole('button', {name:'Find matching books'}).click()
  ]);
  await expect(page.getByRole('button', {name:'Find matching books'})).toBeEnabled();
  await expect(works).toHaveValue('two-b');
});
