import {test,expect} from '@playwright/test';
import {readFileSync} from 'node:fs';

test('public catalog exposes approved definitions and preserves filters after details',async({page})=>{
  const errors=[];page.on('pageerror',error=>errors.push(error.message));
  await page.goto('/?view=catalog');
  await expect(page.getByRole('heading',{name:'Book catalog',exact:true})).toBeVisible();
  await page.getByRole('searchbox').fill('Genesis');
  await expect(page.locator('.cover-tile').first()).toBeVisible();
  await page.locator('.cover-tile').first().click();
  await expect(page.getByRole('heading',{name:'Definition details'})).toBeVisible();
  await page.getByRole('button',{name:'Revision history'}).click();
  await expect(page.getByRole('heading',{name:'Definition revision history'})).toBeVisible();
  await page.getByRole('button',{name:'Close and return to the list'}).click();
  await expect(page.getByRole('searchbox')).toHaveValue('Genesis');
  await page.getByRole('combobox',{name:'Layout',exact:true}).selectOption('table');
  await expect(page.locator('tbody tr')).toHaveCount(2);
  expect(errors).toEqual([]);
});

test('owner reviews underlying catalog data and adds approved copies without exposing administration publicly',async({page,context})=>{
  const fixture=JSON.parse(readFileSync(new URL('../../work/browser-fixture.json',import.meta.url),'utf8'));
  await context.addCookies([{name:'Starfleet.Session',value:fixture.cookie,domain:'localhost',path:'/',httpOnly:true,sameSite:'Lax'}]);
  await page.goto('/?view=admin');
  await expect(page.getByRole('heading',{name:'Administration',exact:true})).toBeVisible();
  await expect(page.getByRole('heading',{name:'Book definitions',exact:true})).toBeVisible();
  await expect(page.locator('#admin-definitions tbody tr')).toHaveCount(3);
  await page.locator('#admin-definitions button').first().click();
  await expect(page.getByRole('heading',{name:'Audit history'})).toBeVisible();
  await page.getByRole('button',{name:'Close and return to the list'}).click();
  await page.getByRole('button',{name:'Book catalog',exact:true}).click();
  await page.locator('.cover-tile').first().click();
  await page.getByRole('button',{name:'Add owned copy',exact:true}).click();
  await expect(page.getByRole('heading',{name:'Your copies',exact:true})).toBeVisible();
  await page.locator('[data-edit-copy]').click();
  await page.getByLabel('Private notes').fill('Browser check: my own copy');
  await page.getByRole('button',{name:'Save copy',exact:true}).click();
  await expect(page.getByRole('dialog')).not.toBeVisible();
  await page.getByRole('button',{name:'Collection',exact:true}).click();
  await expect(page.locator('.cover-tile')).toHaveCount(1);
  await page.getByRole('button',{name:'Review submissions',exact:true}).click();
  await page.locator(`[data-proposal="${fixture.proposalId}"]`).click();
  await expect(page.getByRole('button',{name:'Approve this revision'})).toBeVisible();
  await page.getByRole('button',{name:'Approve this revision'}).click();
  await expect(page.getByRole('alert')).toContainText('Verify the official Star Trek');
});

test('phone layout keeps filters collapsed and changes theme immediately',async({page})=>{
  await page.setViewportSize({width:390,height:844});
  await page.goto('/?view=catalog');
  await expect(page.locator('.cover-tile').first()).toBeVisible();
  await expect(page.locator('#filters')).toBeHidden();
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=window.innerWidth)).toBe(true);
  await page.getByLabel('Appearance').selectOption('dark');
  await expect(page.locator('html')).toHaveAttribute('data-theme','dark');
  await page.getByRole('button',{name:'Filters',exact:true}).click();
  await expect(page.getByRole('combobox',{name:'Format',exact:true})).toBeVisible();
  const colors=await page.getByRole('combobox',{name:'Format',exact:true}).evaluate(el=>({text:getComputedStyle(el).color,background:getComputedStyle(el).backgroundColor}));
  expect(colors.text).not.toEqual(colors.background);
  await page.screenshot({path:'../../work/browser-phone.png',fullPage:true});
});

test('native definition links open the matching approved book',async({page})=>{
  const fixture=JSON.parse(readFileSync(new URL('../../work/browser-fixture.json',import.meta.url),'utf8'));
  await page.goto('/?view=catalog&definition='+fixture.editionId);
  await expect(page.getByRole('heading',{name:'Definition details'})).toBeVisible();
  await expect(page.locator('#dialog-content')).toContainText('The Genesis Wave');
});

test('collection import previews format conflicts and adds only approved matches',async({page,context})=>{
  const fixture=JSON.parse(readFileSync(new URL('../../work/browser-fixture.json',import.meta.url),'utf8'));
  await context.addCookies([{name:'Starfleet.Session',value:fixture.cookie,domain:'localhost',path:'/',httpOnly:true,sameSite:'Lax'}]);
  await page.goto('/?view=import');
  await page.locator('#import-file').setInputFiles({name:'original-library.json',mimeType:'application/json',buffer:Buffer.from(fixture.importBackup)});
  await page.getByRole('button',{name:'Preview import',exact:true}).click();
  await expect(page.getByRole('button',{name:'Import 2 ready copies',exact:true})).toBeEnabled();
  await page.getByRole('button',{name:'Review match',exact:true}).click();
  await expect(page.locator('#dialog-content .notice')).toContainText('will not change its format');
  await page.getByRole('button',{name:'Close and return to the list'}).click();
  await page.getByRole('button',{name:'Import 2 ready copies',exact:true}).click();
  await expect(page.locator('#notice')).toContainText('Imported 2 copies. 1 still need');
  await expect(page.getByRole('button',{name:'Import 0 ready copies',exact:true})).toBeDisabled();
  await page.screenshot({path:'../../work/browser-import.png',fullPage:true});
});

test('new edition drafts can link formats to an approved work',async({page,context})=>{
  const fixture=JSON.parse(readFileSync(new URL('../../work/browser-fixture.json',import.meta.url),'utf8'));
  await context.addCookies([{name:'Starfleet.Session',value:fixture.cookie,domain:'localhost',path:'/',httpOnly:true,sameSite:'Lax'}]);
  await page.goto('/?view=catalog');
  await page.locator('#submit-book').click();
  await page.getByLabel("Find the book's title").fill('Genesis');
  await page.getByRole('button',{name:'Find matching books'}).click();
  const works=page.getByRole('combobox',{name:'Work / story'});
  await expect(works.locator('option')).toHaveCount(2);
  await works.selectOption({index:1});
  expect(await works.inputValue()).not.toEqual('');
  await expect(page.locator('#work-status')).toContainText('another format or ISBN');
});
