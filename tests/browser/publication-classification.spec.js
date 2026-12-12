import {expect,test} from '@playwright/test';
import {readFileSync} from 'node:fs';

test('the book form keeps audience independent and submits relaunch only for eligible types',async ({page,context,baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json',import.meta.url)));
  await context.addCookies([{name:'Starfleet.Session',value:fixture.scannerCookie,url:baseURL,httpOnly:true,sameSite:'Lax'}]);
  await page.route('**/api/proposals',route => route.fulfill({json:{id:'publication-fixture'}}));
  await page.goto('/?view=catalog');
  await page.getByRole('button',{name:'Submit a book',exact:true}).click();
  const form = page.locator('#definition-form');
  await form.getByLabel('Title',{exact:true}).fill('Publication classification fixture');
  await form.getByRole('combobox',{name:'Format',exact:true}).selectOption('0');
  await form.getByLabel('Story / arc collection').selectOption('none');
  await form.getByLabel('Publisher',{exact:true}).fill('Pocket Books');
  await form.getByLabel('Publisher / issue identifier').fill('CLASSIFICATION-BROWSER');
  const type = form.getByRole('combobox',{name:'Publication type',exact:true});
  const audience = form.getByLabel('Young adult audience');
  const relaunch = form.getByLabel('Relaunch');
  await type.selectOption({label:'Film novelization'});
  await audience.check();
  await relaunch.check();
  await type.selectOption({label:'Reference book'});
  await expect(audience).toBeChecked();
  await expect(relaunch).toBeDisabled();
  await expect(relaunch).not.toBeChecked();
  for (const label of ['Anthology','Novella','Short story collection','Short story']) {
    await type.selectOption({label});
    await expect(relaunch).toBeEnabled();
  }
  await expect(relaunch).toBeChecked();
  await type.selectOption({label:'Comic'});
  const posted = page.waitForRequest(request => request.url().endsWith('/api/proposals') && request.method()==='POST');
  await form.getByRole('button',{name:'Submit for review'}).click();
  expect((await posted).postDataJSON().metadata).toMatchObject({publicationType:1,kind:1,isYoungAdult:true,isRelaunch:false});
});

test('public shelves filter and identify young adult film novelizations, numbered novels and arc omnibuses',async ({page}) => {
  const metadata = [
    {title:'The Adaptation',publicationType:7,isYoungAdult:true},
    {title:'The Numbered Story',publicationType:10,bookNumber:'3',isRelaunch:true},
    {title:'The Collected Story',publicationType:0,storyArcId:'avatar',storyArcPart:0}
  ];
  await page.route('**/api/public/collections/publication-fixture',route => route.fulfill({json:{displayName:'Reader',
    editions:metadata.map((m,i) => ({id:'edition'+i,workId:'work'+i,count:1,metadata:{format:0,kind:0,series:2,...m}}))}}));
  await page.goto('/?public=publication-fixture');
  await page.getByRole('combobox',{name:'Layout',exact:true}).selectOption('table');
  const classification=page.getByRole('combobox',{name:'Publication classification',exact:true});
  for (const [filter,title] of [['Young adult','The Adaptation'],['Film novelization','The Adaptation'],
      ['Numbered novels','The Numbered Story'],['Relaunch','The Numbered Story'],['Omnibus','The Collected Story']]) {
    await classification.selectOption({label:filter});
    await expect(page.locator('#content tbody tr')).toHaveCount(1);
    await expect(page.locator('#content tbody tr')).toContainText(title);
  }
  await page.getByRole('button',{name:'The Collected Story',exact:true}).click();
  const dialog=page.getByRole('dialog');
  await expect(dialog.getByText('Avatar · Omnibus',{exact:true})).toBeVisible();
  await expect(dialog.getByText('Omnibus',{exact:true})).toBeVisible();
  await dialog.getByRole('button',{name:'Close and return to the list'}).click();
  await classification.selectOption('');
  await page.getByRole('searchbox').fill('YA film novelization');
  await expect(page.locator('#content tbody tr')).toHaveCount(1);
  await expect(page.locator('#content tbody tr')).toContainText('Young adult film novelization');
});

test('editing an approved definition preserves saved flags and sends an explicit false when one is cleared',async ({page,context,baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json',import.meta.url)));
  await context.addCookies([{name:'Starfleet.Session',value:fixture.scannerCookie,url:baseURL,httpOnly:true,sameSite:'Lax'}]);
  await page.route('**/api/catalog/' + fixture.editionId,async route => {
    const edition=await (await route.fetch()).json();
    Object.assign(edition.metadata,{publicationType:7,isYoungAdult:true,isRelaunch:true});
    await route.fulfill({json:edition});
  });
  await page.route('**/api/proposals',route => route.fulfill({json:{id:'revision-fixture'}}));
  await page.goto('/?view=catalog&definition='+fixture.editionId);
  const dialog=page.getByRole('dialog');
  await dialog.getByRole('button',{name:'Propose correction'}).click();
  await expect(dialog.getByRole('combobox',{name:'Publication type',exact:true})).toHaveValue('7');
  await expect(dialog.getByLabel('Young adult audience')).toBeChecked();
  await expect(dialog.getByLabel('Relaunch')).toBeChecked();
  await dialog.getByLabel('Relaunch').uncheck();
  const posted=page.waitForRequest(request => request.url().endsWith('/api/proposals') && request.method()==='POST');
  await dialog.getByRole('button',{name:'Submit for review'}).click();
  expect((await posted).postDataJSON().metadata).toMatchObject({publicationType:7,isYoungAdult:true,isRelaunch:false});
});
