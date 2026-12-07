import {test, expect} from '@playwright/test';
import {readFileSync} from 'node:fs';

test('an administrator can download the template and re-import an unchanged catalog export', async ({page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  await page.goto('/?view=catalog');
  await page.getByText('Catalog workbook', {exact:true}).click();
  const download = async name => {
    const pending = page.waitForEvent('download');
    await page.getByRole('link', {name}).click();
    return await pending;
  };
  const template = await download('download the blank template (.xlsx)');
  expect(template.suggestedFilename()).toMatch(/template\.xlsx$/);
  expect(readFileSync(await template.path()).subarray(0, 2).toString()).toBe('PK');
  const catalog = await download('Export catalog (.xlsx)');
  await page.getByLabel('Catalog workbook (.xlsx)').setInputFiles({name:catalog.suggestedFilename(),
    mimeType:'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet', buffer:readFileSync(await catalog.path())});
  await page.getByRole('button', {name:'Import catalog workbook'}).click();
  const result = page.locator('#catalog-workbook-result');
  await expect(result).toContainText('New editions (0) · Corrections (0)');
  await expect(result).toContainText(/Unchanged rows \([1-9]\d*\) · Skipped rows \(0\)/);
});

test('only administrators can see the catalog workbook and its row-level import results', async ({page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  const signIn = cookie => context.addCookies([{name:'Starfleet.Session', value:cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  const panel = page.getByText('Catalog workbook', {exact:true});
  const managementRequests = [];
  page.on('request', request => {
    if (new URL(request.url()).pathname.startsWith('/api/admin/')) managementRequests.push(request.url());
  });
  for (const cookie of [null, fixture.scannerCookie]) {
    if (cookie) await signIn(cookie);
    await page.goto('/?view=admin');
    await expect(page).toHaveURL(/\?view=catalog$/);
    await expect(page.getByRole('heading', {name:'Book Catalog', exact:true})).toBeVisible();
    await page.getByRole('searchbox').fill('Genesis');
    await page.getByRole('combobox', {name:'Format', exact:true}).selectOption({label:'Paperback'});
    const edition = page.locator(`#content [data-edition="${fixture.editionId}"]`);
    await expect(edition).toBeVisible();
    await expect(panel).toHaveCount(0);
    await expect(page.getByRole('combobox', {name:'Catalog status'})).toHaveCount(0);
    await edition.click();
    const dialog = page.getByRole('dialog');
    await expect(dialog.getByRole('heading', {name:'Definition details'})).toBeVisible();
    await expect(dialog.getByRole('button', {name:'Withdraw definition'})).toHaveCount(0);
    await expect(dialog.getByRole('heading', {name:'Audit history'})).toHaveCount(0);
  }
  expect(managementRequests).toEqual([]);

  await signIn(fixture.cookie);
  await page.goto('/?view=catalog');
  await panel.click();
  await expect(page.getByRole('link', {name:'Export catalog (.xlsx)'})).toHaveAttribute('href', '/api/admin/catalog-workbook/export');
  await expect(page.getByRole('link', {name:'download the blank template (.xlsx)'})).toHaveAttribute('href', '/api/admin/catalog-workbook/template');
  const field = page.getByLabel('Catalog workbook (.xlsx)');
  const submit = page.getByRole('button', {name:'Import catalog workbook'});
  await field.setInputFiles({name:'unreadable.csv', mimeType:'text/csv', buffer:Buffer.from('Title')});
  await submit.click();
  await expect(field).toHaveAccessibleDescription(/Choose an Excel workbook with an .xlsx extension/);

  const file = {name:'catalog.xlsx', mimeType:'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
    buffer:Buffer.from(fixture.importWorkbook, 'base64')};
  let upload;
  await page.route('**/api/admin/catalog-workbook/import', async route => {
    upload = route.request();
    await route.fulfill({json:{added:2, revisions:3, unchanged:4, skipped:1, issues:[{row:7, message:'Missing publisher.'}]}});
  });
  await field.setInputFiles(file);
  await submit.click();
  const result = page.locator('#catalog-workbook-result');
  await expect(result).toContainText('Submitted for review · New editions (2) · Corrections (3)');
  await expect(result).toContainText('Unchanged rows (4) · Skipped rows (1)');
  await expect(result.getByRole('listitem')).toContainText('Row 7 · Missing publisher.');
  expect(upload.method()).toBe('POST');
  expect(upload.headers()['x-csrf-token']).toBeTruthy();
  expect(upload.postDataBuffer()).toEqual(file.buffer);
  await expect(field).toHaveValue('');
});
