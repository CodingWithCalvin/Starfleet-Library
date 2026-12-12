import {expect, test} from '@playwright/test';
import {readFileSync} from 'node:fs';

test('ISBN lookup preserves numbering while an approved correction moves a series number to the story arc part', async ({page, context, browserName, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  const {csrf} = await (await page.request.get('/api/account')).json();
  const headers = {'X-CSRF-Token':csrf};
  const title = 'Series number correction fixture ' + browserName;
  const isbn = {chromium:'9781000123418', firefox:'9781000123425', webkit:'9781000123432'}[browserName];
  const {authors} = await (await page.request.get('/api/catalog/authors?q=Trek%20Fixture%20Editor')).json();
  const author = authors.find(author => author.name === 'Trek Fixture Editor');
  const initial = await page.request.post('/api/proposals', {headers, data:{metadata:{
    title, authorIds:[author.id], publisher:'Pocket Books', isbn,
    series:7, bookNumber:'2', storyArcId:'day-of-honor', format:0, publicationType:0, kind:0
  }}});
  expect(initial.ok(), await initial.text()).toBe(true);
  const {id, editionId} = await initial.json();
  const firstApproval = await page.request.post('/api/admin/proposals/' + id + '/approve', {headers, data:{}});
  expect(firstApproval.ok(), await firstApproval.text()).toBe(true);

  let lookups = 0;
  await page.route('**/api/lookup/' + isbn, route => route.fulfill({json:{
    isbn, title:title + ' from ISBN', series:0, bookNumber:'99', metadataSource:'Test source ' + ++lookups
  }}));
  const dialog = page.getByRole('dialog');
  const series = dialog.getByRole('combobox', {name:'Series', exact:true});
  const number = dialog.getByLabel('Series number', {exact:true});
  const part = dialog.getByLabel('Part number (0 = omnibus)');
  async function lookup() {
    const next = lookups + 1;
    await dialog.getByRole('button', {name:'Look up ISBN'}).click();
    await expect.poll(() => lookups).toBe(next);
    await expect(dialog.getByRole('button', {name:'Look up ISBN'})).toBeEnabled();
  }
  await page.goto('/?view=catalog');
  await page.getByRole('searchbox').fill(title);
  const row = page.getByRole('row').filter({has:page.getByRole('button', {name:title, exact:true})});
  await row.getByRole('button', {name:'Propose correction'}).click();
  await lookup();
  await expect(series).toHaveValue('7');
  await expect(number).toHaveValue('2');
  await series.selectOption({label:'The Next Generation'});
  await number.fill('');
  await part.fill('2');
  await lookup();
  await expect(series).toHaveValue('1');
  await expect(number).toHaveValue('');
  await expect(part).toHaveValue('2');
  await dialog.getByRole('button', {name:'Submit for review'}).click();
  await expect(part).toHaveAccessibleDescription(/Part 2.*does not belong to The Next Generation/);
  await series.selectOption({label:'Deep Space Nine'});
  await expect(part).toHaveValue('2');
  const [submission] = await Promise.all([
    page.waitForResponse(response => response.url().endsWith('/api/proposals') && response.request().method() === 'POST'),
    dialog.getByRole('button', {name:'Submit for review'}).click()
  ]);
  expect(submission.ok(), await submission.text()).toBe(true);
  const correction = await submission.json();
  await expect(dialog).toBeHidden();

  await page.goto('/?view=reviews');
  await page.locator('[data-proposal="' + correction.id + '"]').click();
  const changes = dialog.getByRole('table');
  await expect(changes.getByRole('rowheader')).toHaveText(['Series', 'Series number', 'Part number']);
  for (const [label, before, after] of [
    ['Series', 'Other / Crossover', 'Deep Space Nine'],
    ['Series number', '#2', 'Removed'],
    ['Part number', 'Not set', 'Part 2']
  ]) {
    const change = changes.getByRole('row').filter({has:page.getByRole('rowheader', {name:label, exact:true})});
    await expect(change.getByRole('cell')).toHaveText([before, after]);
  }

  await dialog.getByRole('button', {name:'Approve as administrator', exact:true}).click();
  await expect(dialog.getByRole('heading', {name:'Approved changes'})).toBeVisible();
  const edition = await page.request.get('/api/catalog/' + editionId);
  expect(edition.ok()).toBe(true);
  expect((await edition.json()).metadata).toMatchObject({series:2, bookNumber:'', storyArcId:'day-of-honor', storyArcPart:2});

  await page.goto('/?view=catalog');
  await page.getByRole('searchbox').fill(title);
  await row.getByRole('button', {name:'Propose correction'}).click();
  await lookup();
  await expect(series).toHaveValue('2');
  await expect(number).toHaveValue('');
  await expect(part).toHaveValue('2');
  const titleInput = dialog.getByLabel('Title', {exact:true});
  await expect(titleInput).toHaveValue(title);
  await titleInput.fill(title + ' edited by hand');
  await lookup();
  await expect(titleInput).toHaveValue(title + ' edited by hand');
  const suggestions = dialog.getByRole('region', {name:'ISBN lookup suggestions'});
  const titleSuggestion = suggestions.getByRole('row').filter({has:page.getByRole('rowheader', {name:'Title', exact:true})});
  await expect(titleSuggestion).toContainText(title + ' from ISBN');
  await expect(titleSuggestion).toContainText(title + ' edited by hand');
  await titleSuggestion.getByRole('button', {name:'Use suggestion for Title', exact:true}).click();
  await expect(titleInput).toHaveValue(title + ' from ISBN');
});
