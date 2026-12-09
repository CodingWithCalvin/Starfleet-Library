import {expect, test} from '@playwright/test';
import {readFileSync} from 'node:fs';

const first = {id:'c2255318-5867-41cd-baef-47db8fa54be2', name:'First Writer'};
const second = {id:'ae589f0b-363c-411c-8e8a-17843219f8ce', name:'Second Writer'};
const third = {id:'95a33912-237a-4d18-a53a-16f953fed521', name:'Another Writer'};

test('book definitions use existing or explicitly created authors and preserve printed order', async ({page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.scannerCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  const creates = [];
  const similar = Array.from({length:15}, (_,i) => ({id:'other-'+i, name:'A. ' + i + ' First Writer'}));
  await page.route('**/api/catalog/authors', route => {
    if (route.request().method() === 'GET') return route.fulfill({json:{authors:[...similar,first,second]}});
    creates.push(route.request().postDataJSON());
    return route.fulfill({json:third});
  });
  await page.route('**/api/proposals', route => route.fulfill({json:{id:'new-proposal'}}));
  await page.goto('/?view=catalog');
  await page.getByRole('button',{name:'Submit a book',exact:true}).click();
  const dialog = page.getByRole('dialog');
  const input = dialog.getByLabel('Authors',{exact:true});
  await dialog.getByLabel('Title',{exact:true}).fill('Author directory fixture');
  await dialog.getByRole('combobox',{name:'Format',exact:true}).selectOption('0');
  await dialog.getByLabel('Story / arc collection').selectOption('none');
  await dialog.getByLabel('Publisher',{exact:true}).fill('Pocket Books');
  await dialog.getByLabel('Publisher / issue identifier').fill('BROWSER-AUTHOR-DIRECTORY');
  const submit = dialog.getByRole('button',{name:'Submit for review'});
  await input.fill('First Writer');
  await expect(dialog.getByRole('button',{name:'Select First Writer',exact:true})).toBeVisible();
  await expect(dialog.getByRole('button',{name:/Add new author/})).toHaveCount(0);
  await submit.click();
  await expect(input).toHaveAccessibleDescription(/select an existing author/i);
  await dialog.getByRole('button',{name:'Select First Writer'}).click();
  await input.fill('second');
  await dialog.getByRole('button',{name:'Select Second Writer'}).click();
  await input.fill(third.name);
  await dialog.getByRole('button',{name:'Add new author “Another Writer”'}).click();
  expect(creates).toEqual([{name:third.name}]);
  await dialog.getByRole('button',{name:'Move Another Writer earlier'}).click();
  await dialog.getByRole('button',{name:'Remove Second Writer'}).click();
  await input.fill('another writer');
  await expect(dialog.getByRole('button',{name:'Select Another Writer'})).toBeDisabled();
  await expect(dialog.getByRole('button',{name:/Add new author/})).toHaveCount(0);
  await input.fill('');
  const sent = page.waitForRequest(req => req.method()==='POST' && req.url().endsWith('/api/proposals'));
  await submit.click();
  expect((await sent).postDataJSON().metadata).toMatchObject({authors:'First Writer, Another Writer', authorIds:[first.id,third.id]});
});

test('clicking a credited coauthor selects that exact person on the current catalog page', async ({page}) => {
  const editions = [
    {id:'both', workId:'both', version:1, metadata:{title:'Written Together', authors:'First Writer, Second Writer', authorIds:[first.id,second.id], kind:0, format:0, series:1}},
    {id:'solo', workId:'solo', version:1, metadata:{title:'A Solo Book', authors:'First Writer', authorIds:[first.id], kind:0, format:0, series:1}},
    {id:'unlinked', workId:'unlinked', version:1, metadata:{title:'Similar Credit', authors:'Second Writer Jr.', kind:0, format:0, series:1}}
  ];
  await page.route('**/api/catalog/authors', route=>route.fulfill({json:{authors:[first,second]}}));
  await page.route('**/api/catalog?skip=*', route=>route.fulfill({json:{total:3,editions}}));
  await page.goto('/?view=catalog');
  await page.getByRole('button',{name:'Second Writer',exact:true}).click();
  await expect(page.getByRole('combobox',{name:'Author',exact:true})).toHaveValue(second.id);
  await expect(page.getByRole('button',{name:'Written Together'})).toBeVisible();
  await expect(page.getByRole('button',{name:'A Solo Book'})).toHaveCount(0);
  await expect(page.getByRole('button',{name:'Similar Credit'})).toHaveCount(0);
  await page.getByRole('button',{name:'Reset filters'}).click();
  await expect(page.getByRole('button',{name:'A Solo Book'})).toBeVisible();
});
