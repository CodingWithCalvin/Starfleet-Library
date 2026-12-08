import {expect, test} from '@playwright/test';
import {readFileSync} from 'node:fs';

test.use({
  hasTouch:true,
  isMobile:async ({browserName}, use) => use(browserName !== 'firefox')
});

async function expectPageToFit(page) {
  const width = page.viewportSize().width;
  const pageWidth = await page.evaluate(() => document.documentElement.scrollWidth);
  expect(pageWidth, 'The page must fit the device at its initial scale').toBeLessThanOrEqual(width + 1);
}

async function expectReadableInput(control) {
  await expect(control).toBeVisible();
  const size = await control.evaluate(element => parseFloat(getComputedStyle(element).fontSize));
  expect(size, 'Mobile form controls need at least 16px text to avoid automatic zoom on iPhone').toBeGreaterThanOrEqual(16);
}

test('a narrow phone can browse the catalog without zooming out', async ({page}) => {
  await page.setViewportSize({width:320, height:700});
  await page.goto('/?view=catalog');
  await expect(page.getByRole('table')).toBeVisible();
  const viewport = await page.locator('meta[name="viewport"]').getAttribute('content');
  expect(viewport).toMatch(/width\s*=\s*device-width/i);
  expect(viewport).not.toMatch(/user-scalable\s*=\s*(?:no|0)\b|maximum-scale\s*=\s*1(?:\.0*)?(?:\s*,|$)/i);

  await expectPageToFit(page);
  const tableRegion = page.locator('.table-wrap');
  const tableScroll = await tableRegion.evaluate(element => {
    element.scrollLeft = element.scrollWidth;
    return {local:element.scrollLeft, page:window.scrollX};
  });
  expect(tableScroll.local, 'The remaining table columns should be reachable inside the table').toBeGreaterThan(0);
  expect(tableScroll.page).toBe(0);

  const layout = page.getByRole('combobox', {name:'Layout', exact:true});
  await layout.selectOption('cards');
  const card = page.locator('.book-card').first();
  await expect(card).toBeVisible();
  const cardFitsGrid = await card.evaluate(element => {
    const cardBox = element.getBoundingClientRect();
    const gridBox = element.closest('.card-grid').getBoundingClientRect();
    return cardBox.left >= gridBox.left - 1 && cardBox.right <= gridBox.right + 1;
  });
  expect(cardFitsGrid, 'Cards should fit the content column including its right gutter').toBe(true);

  await expectReadableInput(page.getByRole('searchbox'));
  await page.getByRole('button', {name:'Filters', exact:true}).click();
  await expectReadableInput(page.getByRole('combobox', {name:'Series', exact:true}));
  await expectReadableInput(layout);
  await expectPageToFit(page);

  await page.locator('#account-button').click();
  const signIn = page.getByRole('dialog');
  await expectReadableInput(signIn.getByLabel('Email address'));
  await expectReadableInput(signIn.getByLabel('Password', {exact:true}));
  await expectPageToFit(page);
});

test('the book submission form fits a phone with readable editable fields', async ({page, context, baseURL}) => {
  await page.setViewportSize({width:390, height:844});
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.scannerCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  await page.goto('/?view=catalog');
  await expect(page.getByRole('table')).toBeVisible();
  await page.locator('#submit-book').click();
  const form = page.locator('#definition-form');
  await expectReadableInput(form.getByLabel('ISBN', {exact:true}));
  await expectReadableInput(form.getByRole('combobox', {name:'Format', exact:true}));
  await form.locator('#source-note-label').click();
  await expectReadableInput(form.locator('textarea[name="eligibilityNotes"]'));
  const overflow = await form.evaluate(element => {
    const dialog = element.closest('dialog');
    return dialog.scrollWidth - dialog.clientWidth;
  });
  expect(overflow, 'The form should scroll vertically on the phone').toBeLessThanOrEqual(1);
  await expectPageToFit(page);
});
