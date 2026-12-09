import {selectAuthor} from './author-selection.js';
import {expect, test} from '@playwright/test';
import {readFileSync} from 'node:fs';

test.beforeEach(async ({page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.titleLookupCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  await page.goto('/?view=catalog');
  await page.getByRole('button', {name:'Submit a book', exact:true}).click();
  await page.getByRole('dialog').getByText('Search by title', {exact:true}).click();
});

test('members compare title matches, choose an edition and submit its editable metadata for review', async ({page}) => {
  const dialog = page.getByRole('dialog');
  const title = 'An Uncharted Sector';
  const author = 'Trek Fixture Author';
  const paperback = {title, authors:author, publisher:'Pocket Books', isbn:'9780000000200',
    publicationYear:'1998', suggestedFormat:0, metadataSource:'Open Library'};
  const ebook = {...paperback, isbn:'9780000000217', publicationYear:'2012', suggestedFormat:2};
  let search;
  await page.route('**/api/lookup/title?*', route => {
    search = new URL(route.request().url()).searchParams;
    return route.fulfill({json:{editions:[paperback, ebook], notice:null}});
  });
  await dialog.getByLabel('Book title to search').fill(title);
  await dialog.getByLabel('Author (optional)').fill(author);
  await dialog.getByRole('button', {name:'Find editions'}).click();
  const matches = dialog.locator('#title-results').getByRole('button');
  await expect(matches).toHaveCount(2);
  expect(search.get('title')).toBe(title);
  expect(search.get('author')).toBe(author);
  await expect(matches.filter({hasText:paperback.isbn})).toContainText('Paperback');
  const choice = matches.filter({hasText:ebook.isbn});
  await expect(choice).toContainText('E-book');
  const draftTitle = dialog.getByLabel('Title', {exact:true});
  await expect(draftTitle).toHaveValue('');
  await expect(dialog.getByLabel('ISBN', {exact:true})).toHaveValue('');
  await dialog.getByLabel('Edition description').fill('Checked against my copy');
  await choice.click();
  await expect(draftTitle).toHaveValue(title);
  await expect(dialog.getByLabel('ISBN', {exact:true})).toHaveValue(ebook.isbn);
  await expect(dialog.getByRole('combobox', {name:'Format', exact:true}).locator('option:checked')).toHaveText('E-book');
  await expect(dialog.getByText('Credit to match: ' + author)).toBeVisible();
  await selectAuthor(dialog, author);
  await expect(dialog.getByLabel('Publisher', {exact:true})).toHaveValue(ebook.publisher);
  await expect(dialog.getByLabel('Publication year')).toHaveValue(ebook.publicationYear);
  await expect(dialog.getByLabel('Publisher or license-holder page')).toHaveValue('');
  await dialog.getByLabel('Story / arc collection').selectOption('none');
  await draftTitle.fill('An Uncharted Sector, Book One');
  const [submission] = await Promise.all([
    page.waitForResponse(r => r.url().endsWith('/api/proposals') && r.request().method() === 'POST'),
    dialog.getByRole('button', {name:'Submit for review'}).click()
  ]);
  expect(submission.ok()).toBe(true);
  expect(submission.request().postDataJSON().metadata).toMatchObject({
    title:'An Uncharted Sector, Book One', isbn:ebook.isbn, format:2, authors:author, edition:'Checked against my copy'
  });
});

test('an empty or unavailable title search keeps manual entry available', async ({page}) => {
  const dialog = page.getByRole('dialog');
  const query = dialog.getByLabel('Book title to search');
  const draftTitle = dialog.getByLabel('Title', {exact:true});
  await page.route('**/api/lookup/title?*', route => {
    const title = new URL(route.request().url()).searchParams.get('title');
    return title === 'No matching title' ? route.fulfill({json:{editions:[], notice:null}})
      : route.fulfill({status:503, json:{error:'Title lookup unavailable. Try again.'}});
  });
  await draftTitle.fill('A manually transcribed title');
  const find = dialog.getByRole('button', {name:'Find editions'});
  await query.fill('No matching title');
  await find.click();
  await expect(dialog.getByRole('status')).toContainText(/no .*edition|no .*match/i);
  await query.fill('Unavailable title lookup');
  await find.click();
  await expect(dialog).toContainText(/unavailable/i);
  await expect(query).toHaveAccessibleDescription(/unavailable/i);
  await expect(query).not.toHaveAttribute('aria-invalid', 'true');
  await expect(dialog.locator('#title-results button')).toHaveCount(0);
  await expect(draftTitle).toHaveValue('A manually transcribed title');
  await dialog.getByLabel('Publisher', {exact:true}).fill('Pocket Books');
  await expect(dialog.getByLabel('Publisher', {exact:true})).toHaveValue('Pocket Books');
});

test('editing the query discards a late response and selecting sparse metadata preserves the draft', async ({page}) => {
  const dialog = page.getByRole('dialog');
  const find = dialog.getByRole('button', {name:'Find editions'});
  const query = dialog.getByLabel('Book title to search');
  const publisher = dialog.getByLabel('Publisher', {exact:true});
  const oldEdition = {title:'Earlier search result', authors:'Fixture Author', isbn:'9780000000200',
    publisher:'Earlier imprint', publicationYear:'1998', suggestedFormat:0, metadataSource:'Open Library'};
  const newEdition = {...oldEdition, title:'Revised search result', isbn:'', suggestedFormat:null};
  let holdRequest;
  const pendingRequest = new Promise(resolve => {holdRequest = resolve;});
  await page.route('**/api/lookup/title?*', route => {
    if (new URL(route.request().url()).searchParams.get('title') === 'Earlier search') {
      holdRequest(route);
      return;
    }
    return route.fulfill({json:{editions:[newEdition], notice:null}});
  });
  await query.fill('Earlier search');
  await find.click();
  const pending = await pendingRequest;
  await query.fill('Revised search');
  await pending.fulfill({json:{editions:[oldEdition], notice:null}});
  await expect(find).toBeEnabled();
  await expect(dialog.getByRole('button', {name:/Earlier search result/})).toHaveCount(0);
  await publisher.fill('Publisher printed in my copy');
  await find.click();
  await dialog.locator('#title-results').getByRole('button', {name:/Revised search result/}).click();
  await expect(dialog.getByLabel('Title', {exact:true})).toHaveValue(newEdition.title);
  await expect(dialog.getByLabel('ISBN', {exact:true})).toHaveValue('');
  await expect(dialog.getByRole('combobox', {name:'Format', exact:true})).toHaveValue('');
  await expect(publisher).toHaveValue('Publisher printed in my copy');
});

test('a matching ISBN already in the catalog opens the approved edition', async ({page}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  const {metadata} = await (await page.request.get('/api/catalog/' + fixture.editionId)).json();
  await page.route('**/api/lookup/title?*', route => route.fulfill({json:{
    editions:[{...metadata, suggestedFormat:metadata.format, metadataSource:'Open Library'}], notice:null
  }}));
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Book title to search').fill(metadata.title);
  await dialog.getByRole('button', {name:'Find editions'}).click();
  await dialog.getByRole('button', {name:/View in catalog/i}).click();
  await expect(dialog).toHaveAccessibleName(metadata.title);
  await expect(dialog.getByRole('button', {name:'Add owned copy'})).toBeVisible();
});

test('an ISBN suggestion for an incompatible series requires an explicit choice', async ({page}) => {
  const dialog = page.getByRole('dialog');
  const arc = dialog.getByLabel('Story / arc collection');
  const part = dialog.getByLabel('Part number');
  const series = dialog.getByRole('combobox', {name:'Series', exact:true});
  await arc.selectOption('dominion-war');
  await part.fill('1');
  const isbn = '9780000000217';
  await page.route('**/api/lookup/' + isbn, route => route.fulfill({json:{isbn, series:3}}));
  await dialog.getByLabel('ISBN', {exact:true}).fill(isbn);
  await dialog.getByRole('button', {name:'Look up ISBN'}).click();
  const use = dialog.getByRole('button', {name:'Use suggestion for Series', exact:true});
  await expect(use).toBeVisible();
  await expect(series).toHaveValue('7');
  await expect(arc).toHaveValue('dominion-war');
  await expect(part).toHaveValue('1');
  await use.click();
  await expect(series).toHaveValue('3');
  await expect(arc).toHaveValue('');
  await expect(part).toBeDisabled();
  await arc.selectOption('none');
  await expect(arc).toHaveValue('none');
});

test('ISBN autofill refreshes arcs and editing the ISBN preserves a manually selected arc', async ({page}) => {
  const dialog = page.getByRole('dialog');
  const series = dialog.getByRole('combobox', {name:'Series', exact:true});
  const arc = dialog.getByLabel('Story / arc collection');
  const part = dialog.getByLabel('Part number');
  const isbn = '9780000000217';
  await page.route('**/api/lookup/' + isbn, route => route.fulfill({json:{isbn, series:2}}));
  await dialog.getByLabel('ISBN', {exact:true}).fill(isbn);
  await dialog.getByRole('button', {name:'Look up ISBN'}).click();
  await expect(series).toHaveValue('2');
  await arc.selectOption('avatar');
  await part.fill('1');
  await dialog.getByLabel('ISBN', {exact:true}).fill('');
  await expect(series).toHaveValue('2');
  await expect(arc).toHaveValue('avatar');
  await expect(part).toHaveValue('1');
});
