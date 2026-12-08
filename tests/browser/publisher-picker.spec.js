import {test, expect} from '@playwright/test';
import {readFileSync} from 'node:fs';

test.beforeEach(async ({page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url),'utf8'));
  await context.addCookies([{name:'Starfleet.Session',value:fixture.cookie,url:baseURL,httpOnly:true,sameSite:'Lax'}]);
  await page.goto('/?view=catalog');
});

test('the publisher picker searches aliases and submits the canonical name behind the display label', async ({page}) => {
  await page.route('**/api/catalog/publishers', route => route.fulfill({json:{
    publishers:['Pocket Star','DK','Pocket Books'],aliases:{'Pocket Books/Star Trek':'Pocket Books','Dorling Kindersley':'DK'},
    labels:{DK:'DK (Dorling Kindersley)'}
  }}));
  await page.getByRole('button',{name:'Submit a book',exact:true}).click();
  const dialog = page.getByRole('dialog');
  const field = dialog.getByRole('combobox',{name:'Publisher',exact:true});
  await dialog.getByRole('button',{name:'Show publisher choices'}).click();
  const list = dialog.getByRole('listbox',{name:'Catalog publishers'});
  await expect(list.getByRole('option')).toHaveText(['DK (Dorling Kindersley)','Pocket Books','Pocket Star']);
  await field.fill('Star Trek');
  await expect(list.getByRole('option')).toHaveText(['Pocket Books']);
  await field.press('ArrowDown');
  await field.press('Enter');
  await expect(field).toHaveValue('Pocket Books');
  await field.fill('Dorling');
  await list.getByRole('option',{name:'DK (Dorling Kindersley)',exact:true}).click();
  await expect(field).toHaveValue('DK (Dorling Kindersley)');
  await expect(field).toHaveAttribute('aria-expanded','false');
  await dialog.getByLabel('Title',{exact:true}).fill('Publisher picker fixture');
  const authors = dialog.getByRole('textbox',{name:'Authors',exact:true});
  await expect(authors).toHaveAccessibleDescription('Separate multiple authors with commas.');
  await authors.fill('Author One, Jr.;  Author Two; Author Three');
  await authors.press('Tab');
  await expect(authors).toHaveValue('Author One, Jr., Author Two, Author Three');
  await dialog.getByRole('combobox',{name:'Format',exact:true}).selectOption('1');
  await dialog.getByLabel('Story / arc collection').selectOption('none');
  await dialog.getByLabel('Publisher / issue identifier').fill('PICKER-LABEL-FIXTURE');
  await page.route('**/api/proposals', route => route.fulfill({json:{id:'fixture'}}));
  const posted = page.waitForRequest(r => r.url().endsWith('/api/proposals') && r.method()==='POST');
  await dialog.getByRole('button',{name:'Submit for review'}).click();
  const metadata = (await posted).postDataJSON().metadata;
  expect(metadata.publisher).toBe('DK');
  expect(metadata.authors).toBe('Author One, Jr., Author Two, Author Three');
});

test('a proposed new publisher becomes a choice after its edition is approved', async ({page,browserName}) => {
  const name = 'Publisher picker press ' + browserName;
  const add = page.getByRole('button',{name:'Submit a book',exact:true});
  await add.click();
  const dialog = page.getByRole('dialog');
  const field = dialog.getByRole('combobox',{name:'Publisher',exact:true});
  await dialog.getByLabel('Title',{exact:true}).fill('Publisher picker approval ' + browserName);
  await dialog.getByRole('combobox',{name:'Format',exact:true}).selectOption('0');
  await dialog.getByLabel('Story / arc collection').selectOption('none');
  await dialog.getByLabel('Publisher / issue identifier').fill('PICKER-APPROVE-'+browserName);
  await field.fill(name);
  const submit = dialog.getByRole('button',{name:'Submit for review'});
  await submit.click();
  await expect(field).toHaveAccessibleDescription(/use Add a new publisher/);
  await dialog.getByRole('button',{name:'Add a new publisher'}).click();
  await expect(field).toHaveAccessibleDescription(/when this submission is approved/);
  const saved = page.waitForResponse(r => r.url().endsWith('/api/proposals') && r.request().method()==='POST');
  await submit.click();
  const proposal = await (await saved).json();
  const directory = async () => (await (await page.request.get('/api/catalog/publishers')).json()).publishers;
  expect(await directory()).not.toContain(name);
  await page.locator(`[data-proposal="${proposal.id}"]`).click();
  await expect(dialog.locator('#new-publisher')).toBeVisible();
  await dialog.getByRole('button',{name:'Approve as administrator'}).click();
  await expect(dialog).toContainText('Approved by administrator');
  expect(await directory()).toContain(name);
  await page.goto('/?view=catalog');
  await add.click();
  await field.fill(name.slice(0,-2));
  await expect(dialog.getByRole('option',{name,exact:true})).toBeVisible();
});

test('knowing an alias does not add an unapproved publisher to the list', async ({page}) => {
  await page.route('**/api/catalog/publishers', route => route.fulfill({json:{
    publishers:['Pocket Books'],aliases:{'Dorling Kindersley':'DK'},labels:{DK:'DK (Dorling Kindersley)'}
  }}));
  await page.getByRole('button',{name:'Submit a book',exact:true}).click();
  const dialog = page.getByRole('dialog');
  const field = dialog.getByRole('combobox',{name:'Publisher',exact:true});
  await dialog.getByLabel('Title',{exact:true}).fill('Publisher alias fixture');
  await dialog.getByRole('combobox',{name:'Format',exact:true}).selectOption('0');
  await dialog.getByLabel('Story / arc collection').selectOption('none');
  await dialog.getByLabel('Publisher / issue identifier').fill('NEW-PUBLISHER-ALIAS');
  await field.fill('Dorling Kindersley');
  await expect(dialog.getByRole('option',{name:'DK (Dorling Kindersley)'})).toHaveCount(0);
  const submit = dialog.getByRole('button',{name:'Submit for review'});
  await submit.click();
  await expect(field).toHaveAccessibleDescription(/use Add a new publisher/);
  await dialog.getByRole('button',{name:'Add a new publisher'}).click();
  await expect(field).toHaveValue('DK (Dorling Kindersley)');
  await page.route('**/api/proposals', route => route.fulfill({json:{id:'fixture'}}));
  const posted = page.waitForRequest(r => r.url().endsWith('/api/proposals') && r.method()==='POST');
  await submit.click();
  expect((await posted).postDataJSON().metadata.publisher).toBe('DK');
});

test('an existing edition opens for correction with its recognized imprint selected', async ({page}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url),'utf8'));
  await page.route('**/api/catalog/' + fixture.editionId, async route => {
    const response = await route.fetch();
    const edition = await response.json();
    edition.metadata.publisher = 'Pocket Books/Star Trek';
    await route.fulfill({json:edition});
  });
  await page.goto('/?view=catalog&definition=' + fixture.editionId);
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('button',{name:'Propose correction'}).click();
  const field = dialog.getByRole('combobox',{name:'Publisher',exact:true});
  await expect(field).toHaveValue('Pocket Books');
  await dialog.getByRole('button',{name:'Show publisher choices'}).click();
  await expect(dialog.getByRole('option',{name:'Pocket Books',exact:true})).toBeVisible();
  await field.press('Escape');
  await expect(dialog).toBeVisible();
  await expect(field).toHaveAttribute('aria-expanded','false');
});
