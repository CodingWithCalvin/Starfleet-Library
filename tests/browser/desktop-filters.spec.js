import {expect, test} from '@playwright/test';
import {readFileSync} from 'node:fs';

test('desktop library views expose filters directly', async ({page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url)));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.scannerCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  await page.goto('/?view=collection');
  const series = page.getByRole('combobox', {name:'Series', exact:true});
  await expect(series).toBeVisible();
  const nav = page.getByRole('navigation', {name:'Library', exact:true});
  await expect(nav.getByRole('button', {name:'Wishlist'})).toHaveCount(0);
  for (const title of ['Collection', 'Buying Guide', 'Book Catalog']) {
    await nav.getByRole('button', {name:title, exact:true}).click();
    await expect(page.getByRole('heading', {level:1, name:title, exact:true})).toBeVisible();
    await expect(nav.getByRole('button',{name:title, exact:true})).toHaveAttribute('aria-current','page');
    await expect(series).toBeVisible();
    await expect(page.getByRole('combobox', {name:'Format', exact:true})).toBeVisible();
    await expect(page.getByRole('button', {name:'Filters', exact:true})).toHaveCount(0);
    const config = page.locator('#shopping-tools');
    if (title === 'Buying Guide') {
      await expect(config.locator('summary')).toContainText('Configuration');
      await expect(config.getByLabel('Collection format')).toBeHidden();
      await config.locator('summary').click();
      await expect(config.getByLabel('Collection format')).toBeVisible();
      await expect(config.getByLabel('Numbered gaps')).toBeVisible();
      await expect(config.getByLabel('Numbering')).toBeVisible();
      await expect(page.locator('#filters input[type=checkbox]')).toHaveCount(0);
      await expect(page.locator('#format option:checked')).toHaveText('Use configuration');
    } else {
      await expect(config).toBeHidden();
      await expect(page.locator('#format option:checked')).toHaveText('All formats');
    }
  }
  await page.getByRole('button', {name:'Friends', exact:true}).click();
  await expect(series).toBeHidden();
});

test('a public collection shows its desktop filters', async ({page}) => {
  await page.route('**/api/public/collections/by-handle/desktop-filters', route =>
    route.fulfill({json:{displayName:'Test reader', editions:[]}}));
  await page.goto('/u/desktop-filters');
  await expect(page.getByRole('heading', {name:'Test reader’s collection'})).toBeVisible();
  await expect(page.getByRole('combobox', {name:'Format', exact:true})).toBeVisible();
  await expect(page.getByRole('combobox', {name:'Reading', exact:true})).toBeHidden();
  await expect(page.getByRole('button', {name:'Filters', exact:true})).toHaveCount(0);
  await page.getByRole('button', {name:'Buying Guide', exact:true}).click();
  await expect(page.getByRole('heading', {name:'Sign in to your library'})).toBeVisible();
  await expect(page.locator('#controls')).toBeHidden();
});

test('resizing preserves filter choices, compact disclosure state and keyboard focus', async ({page}) => {
  const compact = {width:850, height:960}, wide = {width:851, height:960};
  await page.setViewportSize(wide);
  await page.goto('/?view=catalog');
  await expect(page.getByRole('table')).toBeVisible();
  const format = page.locator('#format');
  const series = page.locator('#series');
  const toggle = page.locator('#filter-button');
  const search = page.getByRole('searchbox');
  const title = 'The Genesis Wave';
  await search.fill(title);
  await format.selectOption({label:'Paperback'});
  const formatValue = await format.inputValue();
  await format.focus();
  await page.setViewportSize(compact);
  await expect(toggle).toBeFocused();
  await expect(toggle).toHaveAttribute('aria-expanded','false');
  await expect(format).toBeHidden();
  await expect(search).toHaveValue(title);

  await toggle.press('Enter');
  await expect(toggle).toHaveAttribute('aria-expanded','true');
  await expect(format).toBeVisible();
  await expect(format).toHaveValue(formatValue);
  await page.setViewportSize(wide);
  await expect(toggle).toBeHidden();
  await expect(series).toBeFocused();
  await expect(search).toHaveValue(title);
  await page.setViewportSize(compact);
  await expect(toggle).toHaveAttribute('aria-expanded','true');
  await expect(series).toBeFocused();
  await expect(format).toHaveValue(formatValue);
  await toggle.click();
  await page.setViewportSize(wide);
  await expect(format).toBeVisible();
  await page.setViewportSize(compact);
  await expect(toggle).toHaveAttribute('aria-expanded','false');
  await expect(format).toBeHidden();
  await expect(search).toHaveValue(title);
});
