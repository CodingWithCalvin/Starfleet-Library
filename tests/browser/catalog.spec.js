import {selectAuthor, mockAuthorChoices} from './author-selection.js';
import {test,expect} from '@playwright/test';
import {readFileSync} from 'node:fs';

test('library navigation and page headings use the same title-cased labels', async ({page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.scannerCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  await page.goto('/?view=collection');
  const nav = page.getByRole('navigation', {name:'Library', exact:true});
  for (const name of ['Buying Guide', 'Import Collection', 'Book Catalog', 'Incomplete Metadata', 'Review Submissions', 'My Submissions']) {
    const destination = nav.getByRole('button', {name, exact:true});
    await destination.click();
    await expect(destination).toHaveAttribute('aria-current', 'page');
    await expect(page.getByRole('heading', {name, level:1, exact:true})).toBeVisible();
  }
});

test('public catalog exposes approved definitions and preserves filters after details',async({page})=>{
  const errors=[];page.on('pageerror',error=>errors.push(error.message));
  await page.goto('/?view=catalog');
  await expect(page.getByRole('heading',{name:'Book Catalog',exact:true})).toBeVisible();
  await page.getByRole('combobox',{name:'Layout',exact:true}).selectOption('covers');
  await page.getByRole('searchbox').fill('Genesis');
  await expect(page.locator('.cover-tile').first()).toBeVisible();
  await page.locator('.cover-tile').first().click();
  await expect(page.getByRole('heading',{name:'Definition details'})).toBeVisible();
  await expect(page.getByRole('dialog').getByText('No story arc', {exact:true})).toBeVisible();
  await page.getByRole('button',{name:'Revision history'}).click();
  await expect(page.getByRole('heading',{name:'Definition revision history'})).toBeVisible();
  await expect(page.locator('.revision[open]').getByText('No story arc', {exact:true})).toBeVisible();
  await page.getByRole('button',{name:'Close and return to the list'}).click();
  await expect(page.getByRole('searchbox')).toHaveValue('Genesis');
  await page.getByRole('combobox',{name:'Layout',exact:true}).selectOption('table');
  const table=page.getByRole('table');
  const toggle=table.locator('[data-toggle-work]');
  const editions=table.locator('tbody [data-edition]:visible');
  await expect(table.locator('tbody tr:visible')).toHaveCount(1);
  await expect(toggle).toHaveAttribute('aria-expanded','false');
  await expect(editions).toHaveCount(0);
  await toggle.click();
  await expect(toggle).toHaveAttribute('aria-expanded','true');
  await expect(editions).toHaveCount(2);
  await expect(table.getByRole('cell',{name:'Paperback',exact:true})).toBeVisible();
  await expect(table.getByRole('cell',{name:'E-book',exact:true})).toBeVisible();
  await editions.first().click();
  await expect(page.getByRole('dialog').getByRole('heading',{name:'Definition details'})).toBeVisible();
  await page.getByRole('button',{name:'Close and return to the list'}).click();
  await expect(toggle).toHaveAttribute('aria-expanded','true');
  await toggle.click();
  await expect(editions).toHaveCount(0);
  await page.getByRole('combobox',{name:'Format',exact:true}).selectOption({label:'Paperback'});
  await expect(toggle).toHaveCount(0);
  await expect(editions).toHaveCount(1);
  await expect(table.getByRole('cell',{name:'Paperback',exact:true})).toBeVisible();
  expect(errors).toEqual([]);
});

test('edition details distinguish the Day of Honor companion from its numbered novels', async ({page}) => {
  const metadata = {title:'Day of Honor: The Television Episode', isbn:'9780671019815', series:3, storyArcId:'day-of-honor', storyArcPart:5, format:0, kind:0, publicationType:0};
  const edition = {id:'television', workId:'television', metadata, version:1};
  await page.route('**/api/catalog?skip=*', route => route.fulfill({json:{total:1, editions:[edition]}}));
  await page.goto('/?view=catalog');
  await page.getByRole('button', {name:metadata.title, exact:true}).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByText('Day of Honor · Television novelization', {exact:true})).toBeVisible();

  await page.route('**/api/public/collections/test-arc', route => route.fulfill({json:{
    displayName:'Reader', editions:[{...edition, count:1}]
  }}));
  await page.goto('/?public=test-arc');
  await page.locator('.cover-tile').click();
  await expect(dialog.getByText('Day of Honor · Television novelization', {exact:true})).toBeVisible();
});

test('collection, wishlist and catalog remember independent layouts on later visits', async ({page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.scannerCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  await page.goto('/?view=collection');
  const layout = page.getByRole('combobox', {name:'Layout', exact:true});
  await expect(page.locator('.cover-tile').first()).toBeVisible();
  await layout.selectOption('table');
  await expect(page.getByRole('table')).toBeVisible();
  await page.getByRole('button', {name:'Buying Guide', exact:true}).click();
  await page.getByRole('button', {name:'Wishlist', exact:true}).click();
  await expect(layout).toHaveValue('covers');
  await layout.selectOption('cards');
  await page.getByRole('button', {name:'Book Catalog', exact:true}).click();
  await expect(layout).toHaveValue('table');
  await layout.selectOption('covers');
  const search = page.getByRole('searchbox');
  await search.fill('Genesis');
  await page.getByRole('button', {name:'Reset filters', exact:true}).click();
  await expect(search).toHaveValue('');
  await expect(layout).toHaveValue('covers');
  await page.reload();
  await expect(page.locator('.cover-tile').first()).toBeVisible();

  const nextVisit = await context.newPage();
  await nextVisit.goto('/?view=catalog');
  await expect(nextVisit.locator('.cover-tile').first()).toBeVisible();
  await nextVisit.getByRole('button', {name:'Buying Guide', exact:true}).click();
  await nextVisit.getByRole('button', {name:'Wishlist', exact:true}).click();
  await expect(nextVisit.locator('.book-card').first()).toBeVisible();
  await nextVisit.getByRole('button', {name:'Collection', exact:true}).click();
  await expect(nextVisit.getByRole('table')).toBeVisible();
});

test('physical condition belongs to individual owned copies', async ({page}) => {
  const editions = [
    {id:'paper', workId:'comic', metadata:{title:'Print comic', format:0, kind:1, series:1}},
    {id:'digital', workId:'digital', metadata:{title:'Digital book', format:2, kind:0, series:1}}
  ];
  const copies = [
    {id:'first', editionId:'paper', condition:5}, {id:'second', editionId:'paper'}, {id:'ebook', editionId:'digital'}
  ].map(copy => ({...copy, ownership:0, readingStatus:0, currentPage:0, rating:0, notes:''}));
  await page.route('**/api/account', route => route.fulfill({json:{member:{id:'reader',displayName:'Reader',hasPassword:true}}}));
  await page.route('**/api/collection', async route => {
    if (route.request().method() === 'POST') {
      const changed = route.request().postDataJSON();
      Object.assign(copies.find(copy => copy.id === changed.id), changed);
      return route.fulfill({json:changed});
    }
    return route.fulfill({json:{copies, editions, withdrawn:[]}});
  });
  await page.goto('/?view=collection');
  const layout = page.getByRole('combobox', {name:'Layout', exact:true});
  const comic = page.getByRole('button',{name:'Print comic; 2 copies'});
  await expect(comic).toBeVisible();
  await expect(comic).not.toContainText('Mint');
  await comic.click();
  await expect(page.locator('[data-edit-copy="first"]')).toContainText('Mint');
  await page.locator('[data-edit-copy="second"]').click();
  const grade = page.getByLabel('Physical condition');
  await expect(grade).toHaveValue('');
  await expect(grade.locator('option')).toHaveText(['Not graded','Fair','Good','Mint','Near Mint','Poor','Very Good']);
  await grade.selectOption({label:'Poor'});
  const save = page.getByRole('button', {name:'Save copy'});
  await save.click();
  await expect(page.getByRole('dialog')).toBeHidden();
  expect(copies[1].condition).toBe(0);
  await layout.selectOption('table');
  await expect(page.getByRole('columnheader',{name:'Condition'})).toBeVisible();
  const poor = page.getByRole('row').filter({has:page.getByRole('cell',{name:'Poor',exact:true})});
  await expect(poor).toContainText('Print comic');
  await expect(page.getByRole('row').filter({has:page.getByRole('cell',{name:'Mint',exact:true})})).toContainText('Print comic');
  await page.getByRole('button',{name:'Digital book'}).click();
  await expect(grade).toHaveCount(0);
  await page.getByRole('button',{name:'Close and return to the list'}).click();
  await poor.getByRole('button').click();
  await expect(grade).toHaveValue('0');
  await page.getByLabel('In my library').selectOption({label:'Wishlist'});
  await expect(grade).toBeHidden();
  await save.click();
  await expect(page.getByRole('dialog')).toBeHidden();
  expect(copies[1].condition).toBeNull();
  await layout.selectOption('cards');
  await expect(page.locator('.book-card').filter({hasText:'Print comic'})).toContainText('Mint');
});

test('alternate title separators find the same book on both shelves, in the catalog and in the buying guide', async ({page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.scannerCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  for (const view of ['collection', 'wishlist', 'catalog', 'guide']) {
    await page.goto('/?view=' + view);
    const search = page.getByRole('searchbox');
    const books = view === 'guide' ? page.locator('.guide-item h3') : page.locator('tbody [data-edition]:visible');
    if (view !== 'guide') await page.getByRole('combobox', {name:'Layout', exact:true}).selectOption('table');
    for (const query of ['genesis wave book one', 'Genesis Wave — Book One']) {
      await search.fill(query);
      if (view === 'catalog') {
        const group = page.locator('[data-toggle-work]');
        await expect(group).toBeVisible();
        if (await group.getAttribute('aria-expanded') === 'false') await group.click();
      }
      await expect(books).toHaveCount(view === 'catalog' ? 2 : 1);
      await expect(books.first()).toContainText('The Genesis Wave');
    }
    await search.fill('Genesis Wave — Book Twenty');
    await expect(books).toHaveCount(0);
  }
});

test('owner reviews underlying catalog data and adds approved copies without exposing administration publicly',async({page,context})=>{
  const fixture=JSON.parse(readFileSync(new URL('../../work/browser-fixture.json',import.meta.url),'utf8'));
  await context.addCookies([{name:'Starfleet.Session',value:fixture.cookie,domain:'localhost',path:'/',httpOnly:true,sameSite:'Lax'}]);
  await page.goto('/?view=admin&definition=' + fixture.editionId);
  await expect(page).toHaveURL(url=>url.searchParams.get('view')==='catalog'&&url.searchParams.get('definition')===fixture.editionId);
  await expect(page.getByRole('dialog').getByRole('heading',{name:'Audit history'})).toBeVisible();
  await page.getByRole('button',{name:'Close and return to the list'}).click();
  await expect(page.getByRole('heading',{name:'Book Catalog',exact:true})).toBeVisible();
  const status=page.getByRole('combobox',{name:'Catalog status'});
  await expect(status.locator('option:checked')).toHaveText('All statuses');
  await page.goto('/?view=catalog');
  await expect(status.locator('option:checked')).toHaveText('Approved');
  const content=page.locator('#content');
  const layout=page.getByRole('combobox',{name:'Layout'});
  const dialog=page.getByRole('dialog');
  const search=page.getByRole('searchbox');
  const selector=`[data-edition="${fixture.editionId}"]`;
  const edition=content.locator(selector);
  const approved=await page.request.get('/api/catalog/'+fixture.editionId);
  expect(approved.ok()).toBe(true);
  const {metadata}=await approved.json();
  await search.fill(metadata.isbn);
  for(const view of ['cards','covers','table']){
    await layout.selectOption(view);
    await edition.click();
    await expect(dialog.getByRole('heading',{name:'Catalog management'})).toBeVisible();
    await expect(dialog.getByRole('heading',{name:'Audit history'})).toBeVisible();
    await expect(dialog.getByRole('button',{name:'Withdraw definition'})).toBeVisible();
    await expect(dialog.getByRole('button',{name:'Add owned copy'})).toBeVisible();
    if(view!=='table')await dialog.getByRole('button',{name:'Close and return to the list'}).click();
  }
  await page.getByRole('button',{name:'Add owned copy',exact:true}).click();
  await expect(page.getByRole('heading',{name:'Your copies',exact:true})).toBeVisible();
  await page.locator('[data-edit-copy]').click();
  await page.getByLabel('Private notes').fill('Browser check: my own copy');
  await page.getByRole('button',{name:'Save copy',exact:true}).click();
  await expect(page.getByRole('dialog')).not.toBeVisible();
  await page.getByRole('button',{name:'Collection',exact:true}).click();
  await expect(page.locator('.cover-tile')).toHaveCount(1);
  await page.getByRole('button',{name:'Review Submissions',exact:true}).click();
  await page.locator(`[data-proposal="${fixture.proposalId}"]`).click();
  await expect(page.getByRole('dialog').getByText('Catalog title standard', {exact:true})).toBeVisible();
  await expect(dialog.getByRole('button',{name:'Approve as administrator',exact:true})).toBeVisible();
  await expect(dialog.getByRole('checkbox',{name:/officially licensed/})).toBeHidden();
  await dialog.getByText('Community review',{exact:true}).click();
  await expect(page.getByRole('button',{name:'Approve this revision'})).toBeVisible();
  await page.getByRole('button',{name:'Approve this revision'}).click();
  await expect(page.getByRole('alert')).toContainText('Verify the official Star Trek');
});

test('moderators see unpublished and withdrawn editions separately from the approved work',async({page,context,baseURL})=>{
  const fixture=JSON.parse(readFileSync(new URL('../../work/browser-fixture.json',import.meta.url),'utf8'));
  await context.addCookies([{name:'Starfleet.Session',value:fixture.cookie,url:baseURL,httpOnly:true,sameSite:'Lax'}]);
  const items=[
    {id:'first',version:1,format:0},
    {id:'second',version:2,format:2},
    {id:'draft',version:0,format:1,pendingProposalId:'pending'},
    {id:'retired',version:1,format:0,withdrawn:true}
  ].map(({format,...edition})=>({...edition,workId:'test-work',linkedEditionCount:2,
    metadata:{title:'An edition of the same story',authors:'A. Writer',kind:0,series:1,format}}));
  await page.route('**/api/admin/definitions?*',route=>route.fulfill({json:{total:items.length,items}}));
  await page.goto('/?view=catalog');
  const status=page.getByRole('combobox',{name:'Catalog status'});
  const table=page.getByRole('table');
  const toggle=table.locator('[data-toggle-work]');
  const draft=table.locator('[data-edition="draft"]');
  const withdrawn=table.locator('[data-edition="retired"]');
  await expect(table.locator('tbody tr:visible')).toHaveCount(1);
  await expect(toggle).toHaveAttribute('aria-expanded','false');
  await status.selectOption({label:'All statuses'});
  await expect(table.locator('tbody tr:visible')).toHaveCount(3);
  await expect(draft).toBeVisible();
  await expect(withdrawn).toBeVisible();
  await toggle.click();
  await expect(table.locator('tr[data-work-edition="test-work"]:visible')).toHaveCount(2);
  await status.selectOption({label:'Unpublished'});
  await expect(draft).toBeVisible();
  await expect(withdrawn).toHaveCount(0);
  await expect(toggle).toHaveCount(0);
  await status.selectOption({label:'Withdrawn'});
  await expect(withdrawn).toBeVisible();
  await expect(draft).toHaveCount(0);
  await expect(toggle).toHaveCount(0);
});

test('administrators can propose a correction from a filtered catalog or its edition details',async({page,context})=>{
  const fixture=JSON.parse(readFileSync(new URL('../../work/browser-fixture.json',import.meta.url),'utf8'));
  await context.addCookies([{name:'Starfleet.Session',value:fixture.cookie,domain:'localhost',path:'/',httpOnly:true,sameSite:'Lax'}]);
  await page.goto('/?view=catalog');
  const list=page.locator('#content');
  const selector=`[data-edition="${fixture.editionId}"]`;
  const details=list.locator(selector);
  const row=list.getByRole('row').filter({has:page.locator(selector)});
  const approved=await page.request.get('/api/catalog/'+fixture.editionId);
  expect(approved.ok()).toBe(true);
  const {metadata:{title,isbn}}=await approved.json();
  const search=page.getByRole('searchbox');
  await search.fill('Genesis Wave — Book Twenty');
  await expect(details).toHaveCount(0);
  await search.fill('Genesis Wave — Book One');
  const group=list.locator('[data-toggle-work]');
  await expect(group).toHaveAttribute('aria-expanded','false');
  await group.click();
  await expect(row.getByRole('button',{name:'Propose correction'})).toBeVisible();
  await expect(row.locator('[data-proposal]')).toBeVisible();
  await search.fill(isbn);
  await expect(group).toHaveCount(0);
  await expect(list.getByRole('row')).toHaveCount(2);
  await row.getByRole('button',{name:'Propose correction'}).click();
  const dialog=page.getByRole('dialog');
  await expect(dialog.getByLabel('Title',{exact:true})).toHaveValue(title);
  await expect(dialog.getByLabel('Title',{exact:true})).toHaveAccessibleDescription(/distinctive title/i);
  await expect(dialog.getByLabel('ISBN',{exact:true})).toHaveValue(/\S/);
  await expect(dialog.getByRole('combobox',{name:'Format',exact:true})).toBeDisabled();
  const format=dialog.getByRole('combobox',{name:'Format',exact:true});
  const storedFormat=await format.inputValue();
  const source=dialog.getByRole('textbox', {name:'Publisher or license-holder page (optional)', exact:true});
  const storedSource=await source.inputValue();
  await page.route('**/api/lookup/*',route=>route.fulfill({json:{
    isbn,title,suggestedFormat:storedFormat==='1'?2:1, metadataSource:'Penguin Random House',
    officialSourceUrl:'https://www.penguinrandomhouse.com/books/test/'
  }}));
  await dialog.getByRole('button',{name:'Look up ISBN'}).click();
  await expect(dialog.getByRole('status')).toContainText('Penguin Random House');
  await expect(format).toHaveValue(storedFormat);
  await expect(source).toHaveValue(storedSource);
  await dialog.getByRole('button',{name:'Back to definition'}).click();
  await expect(dialog.getByRole('heading',{name:'Audit history'})).toBeVisible();
  await dialog.getByRole('button',{name:'Propose correction'}).click();
  await dialog.getByLabel('Title',{exact:true}).fill(title+' (correction)');
  const [response]=await Promise.all([
    page.waitForResponse(r=>r.url().endsWith('/api/proposals')&&r.request().method()==='POST'),
    dialog.getByRole('button',{name:'Submit for review'}).click()
  ]);
  expect(response.ok()).toBe(true);
  const proposal=await response.json();
  expect(proposal.editionId).toBe(fixture.editionId);
  expect(response.request().postDataJSON().baseVersion).toBeGreaterThan(0);
  await expect(dialog).toBeHidden();
  await expect(page.locator('#notice')).toHaveText('Submitted for approval.');
  await expect(search).toHaveValue(isbn);
  await expect(list.getByRole('row')).toHaveCount(2);
  await expect(details).toHaveText(title);
  await details.click();
  await expect(dialog.locator(`[data-proposal="${proposal.id}"]`)).toContainText('Review pending revision');
});

test('phone layout keeps filters collapsed and changes theme immediately',async({page})=>{
  await page.setViewportSize({width:390,height:844});
  await page.goto('/?view=catalog');
  await expect(page.getByRole('table')).toBeVisible();
  await expect(page.locator('#filters')).toBeHidden();
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=window.innerWidth)).toBe(true);
  await page.getByRole('banner').getByRole('button',{name:'Preferences'}).click();
  await page.getByLabel('Appearance').selectOption('dark');
  await expect(page.locator('html')).toHaveAttribute('data-theme','dark');
  await page.goBack();
  await page.getByRole('button',{name:'Filters',exact:true}).click();
  await expect(page.getByRole('combobox',{name:'Format',exact:true})).toBeVisible();
  const colors=await page.getByRole('combobox',{name:'Format',exact:true}).evaluate(el=>({text:getComputedStyle(el).color,background:getComputedStyle(el).backgroundColor}));
  expect(colors.text).not.toEqual(colors.background);
  await page.screenshot({path:'../../work/browser-phone.png',fullPage:true});
});

test('a catalog link opens the matching approved book',async({page})=>{
  const fixture=JSON.parse(readFileSync(new URL('../../work/browser-fixture.json',import.meta.url),'utf8'));
  await page.goto('/?view=catalog&definition='+fixture.editionId);
  await expect(page.getByRole('heading',{name:'Definition details'})).toBeVisible();
  await expect(page.locator('#dialog-content')).toContainText('The Genesis Wave');
});

test('the wishlist and buying guide print their book lists without navigation or filters', async ({page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.scannerCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  await page.addInitScript(() => {
    window.printCalls = 0;
    window.print = () => { window.printCalls++; };
  });
  await page.goto('/?view=wishlist');
  const print = page.getByRole('button', {name:'Print this list'});
  const layout = page.getByRole('combobox', {name:'Layout', exact:true});
  await layout.selectOption('table');
  const wish = page.getByRole('row').filter({hasText:'The Genesis Wave'});
  await expect(wish).toBeVisible();
  await print.click();
  expect(await page.evaluate(() => window.printCalls)).toBe(1);
  await page.emulateMedia({media:'print'});
  await expect(wish).toBeVisible();
  await expect(page.locator('nav')).toBeHidden();
  await expect(page.locator('#shopping-tools')).toBeHidden();
  await expect(layout).toBeHidden();
  await expect(print).toBeHidden();
  await page.emulateMedia({media:'screen'});
  await page.getByRole('button', {name:'Buying Guide', exact:true}).click();
  const entry = page.getByRole('article').filter({hasText:'The Genesis Wave'});
  await expect(entry).toBeVisible();
  await print.click();
  expect(await page.evaluate(() => window.printCalls)).toBe(2);
  await page.emulateMedia({media:'print'});
  await expect(entry).toBeVisible();
  await expect(page.locator('nav')).toBeHidden();
  await expect(page.locator('#shopping-tools')).toBeHidden();
  await expect(print).toBeHidden();
});

test('Excel import adds approved matches, queues unknown editions and preserves their review history',async({page,context})=>{
  const fixture=JSON.parse(readFileSync(new URL('../../work/browser-fixture.json',import.meta.url),'utf8'));
  await context.addCookies([{name:'Starfleet.Session',value:fixture.cookie,domain:'localhost',path:'/',httpOnly:true,sameSite:'Lax'}]);
  await page.goto('/?view=import');
  await expect(page.getByRole('link',{name:'Download the Excel template'})).toHaveAttribute('href','/library-import-template.xlsx');
  const file={name:'collection.xlsx',mimeType:'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',buffer:Buffer.from(fixture.importWorkbook,'base64')};
  await page.locator('#import-file').setInputFiles(file);
  await page.getByRole('button',{name:'Import workbook'}).click();
  await expect(page.locator('#notice')).toContainText('1 added · 2 queued · 0 already imported');
  const imported=page.getByRole('row').filter({hasText:'Browser spreadsheet candidate'});
  await expect(imported).toContainText('Needs validation');
  await page.locator('#import-file').setInputFiles(file);
  await page.getByRole('button',{name:'Import workbook'}).click();
  await expect(page.locator('#notice')).toContainText('0 added · 0 queued · 3 already imported');
  await page.getByRole('button',{name:'Review Submissions',exact:true}).click();
  await page.getByRole('button',{name:/Browser spreadsheet candidate/}).click();
  await page.getByLabel('Search by title, author or ISBN').fill('Genesis Wave — Book One');
  await page.locator('#approved-match-search').getByRole('button',{name:'Search'}).click();
  await expect(page.getByRole('dialog').locator('[data-match-candidate]')).toHaveCount(2);
  await page.getByRole('button',{name:'Prepare a definition'}).click();
  const dialog=page.getByRole('dialog');
  await expect(dialog.getByLabel('Title',{exact:true})).toHaveValue('Browser spreadsheet candidate');
  await expect(dialog.getByLabel('Title',{exact:true})).not.toBeEditable();
  await expect(dialog.getByLabel('Title',{exact:true})).toHaveAccessibleDescription(/after approval/i);
  await selectAuthor(dialog, 'Fixture Author');
  await expect(dialog.getByRole('combobox',{name:'Format',exact:true})).toHaveValue('');
  await expect(dialog.getByRole('combobox',{name:'Publication type',exact:true})).toHaveValue('');
  await dialog.getByRole('combobox',{name:'Format',exact:true}).selectOption({label:'E-book'});
  await dialog.getByRole('combobox',{name:'Publication type',exact:true}).selectOption({label:'Comic'});
  await dialog.getByLabel('Publisher',{exact:true}).fill('Test publisher');
  await dialog.getByRole('button',{name:'Add a new publisher'}).click();
  await dialog.getByLabel('Story / arc collection').selectOption('none');
  await dialog.getByLabel('Publisher / issue identifier').fill('BROWSER-TEST-ISSUE');
  const sourceNote = 'The publisher imprint is on the comic’s credits page.';
  await dialog.getByText('Source note (optional)', {exact:true}).click();
  await dialog.getByRole('textbox', {name:'Source note (optional)'}).fill(sourceNote);
  await dialog.getByRole('button',{name:'Submit for review'}).click();
  await expect(dialog).not.toBeVisible();
  const candidate = page.getByRole('button',{name:/Browser spreadsheet candidate/});
  await expect(candidate).toContainText('0 / 3 community approvals');
  await candidate.click();
  await expect(dialog.getByText(sourceNote, {exact:true})).toBeVisible();
  await expect(dialog.getByRole('link', {name:/publisher|license/i})).toHaveCount(0);
  await dialog.getByRole('button', {name:'Close and return to the list'}).click();
  await page.getByRole('button',{name:'Import Collection',exact:true}).click();
  await expect(imported).toContainText('Awaiting approval');
  await page.getByRole('button',{name:'Review Submissions',exact:true}).click();
  await page.getByRole('button',{name:/Browser off-topic candidate/}).click();
  await page.getByRole('button',{name:'Decline entry'}).click();
  await dialog.getByLabel('Reason').fill('The publisher identifies this as an unrelated series.');
  await dialog.getByRole('button',{name:'Save decision'}).click();
  await expect(dialog).not.toBeVisible();
  await page.getByRole('button',{name:'Import Collection',exact:true}).click();
  const declined=page.getByRole('row').filter({hasText:'Browser off-topic candidate'});
  await expect(declined).toContainText('Declined');
  await expect(declined).toContainText('unrelated series');
});

test('ISBN lookup leaves a publisher title editable alongside the catalog naming guidance', async ({page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  const isbn = '9780743499446';
  const publisherTitle = 'Star Trek: The Next Generation: Time #2: A Time to Die';
  await page.route('**/api/lookup/' + isbn, route => route.fulfill({json:{
    isbn, title:publisherTitle, authors:'John Vornholt', publisher:'Pocket Books',
    publicationYear:'2004', pageCount:0, series:1, bookNumber:'', format:0, suggestedFormat:null,
    metadataSource:'Open Library'
  }}));
  await page.goto('/?view=catalog');
  await page.getByRole('button', {name:'Submit a book', exact:true}).click();
  const dialog = page.getByRole('dialog');
  const title = dialog.getByRole('textbox', {name:'Title', exact:true});
  await dialog.getByLabel('ISBN', {exact:true}).fill(isbn);
  await dialog.getByRole('button', {name:'Look up ISBN'}).click();
  await expect(title).toHaveValue(publisherTitle);
  await expect(dialog.getByRole('status')).toHaveText('Edition metadata from Open Library.');
  await expect(dialog.getByRole('combobox', {name:'Format', exact:true})).toHaveValue('');
  await expect(title).toHaveAccessibleDescription(/distinctive title/i);
  await dialog.getByText('Catalog title standard', {exact:true}).click();
  await expect(dialog.getByText('A Time to Die', {exact:true})).toBeVisible();
  await expect(dialog.getByText('The Genesis Wave, Book One', {exact:true})).toBeVisible();
  await title.fill('A Time to Die');
  await expect(dialog.getByLabel('ISBN', {exact:true})).toHaveValue(isbn);
});

test('Find Covers keeps the current artwork through searches, incomplete results and dismissed choices', async ({page, context, baseURL}) => {
  await mockAuthorChoices(page, ['Updated Author']);
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  await page.goto('/?view=catalog');
  const assetId = fixture.coverId;
  const coverUrl = '/api/covers/' + assetId;
  await page.getByRole('button', {name:'Submit a book', exact:true}).click();
  const dialog = page.getByRole('dialog');
  const isbn = dialog.getByLabel('ISBN', {exact:true});
  const artwork = dialog.getByRole('group', {name:'Cover artwork'});
  const lookup = artwork.getByRole('button', {name:'Find Covers', exact:true});
  await expect(artwork.locator('.cover-tools button:visible')).toHaveCount(2);
  await expect(artwork.locator('#edit-cover')).toBeHidden();
  await lookup.click();
  await expect(isbn).toHaveAccessibleDescription('Enter an ISBN or a title to find covers.');
  let captureRequest;
  await page.route('**/api/covers/choices', route => captureRequest(route));
  const search = async () => {
    const request = new Promise(resolve => { captureRequest = resolve; });
    await lookup.click();
    await expect(artwork.getByRole('status')).toHaveText('Finding covers…');
    return await request;
  };
  await isbn.fill('9780671002381');
  const first = await search();
  expect(first.request().method()).toBe('POST');
  expect(first.request().postDataJSON().isbn).toBe('9780671002381');
  await first.fulfill({status:503, json:{error:'Cover providers are temporarily unavailable.'}});
  await expect(lookup).toHaveAccessibleDescription(/temporarily unavailable/);
  await expect(artwork.getByRole('status')).toBeHidden();

  const retry = await search();
  const candidate = {id:assetId, source:'Open Library', matchType:'isbn', width:300, height:480};
  const preview = artwork.locator('#cover-preview img');
  const choices = artwork.getByRole('region', {name:'Cover choices', exact:true});
  await retry.fulfill({json:{covers:[candidate], incomplete:false}});
  await expect(choices.getByText('1 cover found. Choose a cover to use.')).toBeVisible();
  await expect(preview).toHaveCount(0);
  const exact = choices.getByRole('button', {name:/Open Library.*300 × 480 px/});
  await expect(exact.getByText('ISBN match', {exact:true})).toBeVisible();
  await exact.click();
  await expect(preview).toHaveAttribute('src', coverUrl);
  await expect(artwork.getByRole('button', {name:'Edit cover'})).toBeVisible();
  await expect.poll(() => preview.evaluate(img => img.naturalWidth)).toBeGreaterThan(0);
  await expect(artwork.getByRole('alert')).toHaveCount(0);

  const alternate = {...candidate, id:'04eee840-3303-4988-b728-8a5007fd1678', source:'Penguin Random House', width:600, height:960};
  await page.route('**/api/covers/' + alternate.id, route => route.fulfill({status:200, contentType:'image/png', body:Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aC5kAAAAASUVORK5CYII=', 'base64')}));
  const multiple = {covers:[candidate, alternate], incomplete:true};
  await (await search()).fulfill({json:multiple});
  await expect(choices.getByText(/2 covers found.*Some sources could not be reached/)).toBeVisible();
  await expect(choices.getByRole('img')).toHaveCount(2);
  await expect(preview).toHaveAttribute('src', coverUrl);
  await choices.getByRole('button', {name:'Dismiss choices'}).click();
  await expect(preview).toHaveAttribute('src', coverUrl);
  await expect(lookup).toBeFocused();
  await (await search()).fulfill({json:multiple});
  await choices.getByRole('button', {name:/Penguin Random House.*600 × 960 px/}).click();
  const alternateUrl = '/api/covers/' + alternate.id;
  await expect(preview).toHaveAttribute('src', alternateUrl);
  await (await search()).fulfill({status:404, json:{error:'No cover was found for this ISBN.'}});
  await expect(lookup).toHaveAccessibleDescription(/No cover was found/);
  await expect(preview).toHaveAttribute('src', alternateUrl);

  const stale = await search();
  await isbn.fill('9798217305872');
  await stale.fulfill({status:404, json:{error:'No cover for the previous ISBN.'}});
  await expect(lookup).toBeEnabled();
  await expect(artwork.getByRole('status')).toBeHidden();
  await expect(artwork.getByRole('alert')).toHaveCount(0);
  await expect(preview).toHaveAttribute('src', alternateUrl);

  const retitled = await search();
  await dialog.getByLabel('Title', {exact:true}).fill('Updated publisher search title');
  await retitled.fulfill({json:multiple});
  await expect(lookup).toBeEnabled();
  await expect(choices).toBeHidden();
  await (await search()).fulfill({json:multiple});
  await expect(choices).toBeVisible();
  await dialog.getByLabel('Publisher or license-holder page').fill('https://example.org/source');
  await expect(choices).toBeHidden();
  await expect(preview).toHaveAttribute('src', alternateUrl);

  const changedAuthors = await search();
  await selectAuthor(dialog, 'Updated Author');
  await changedAuthors.fulfill({json:multiple});
  await expect(lookup).toBeEnabled();
  await expect(choices).toBeHidden();
  await expect(preview).toHaveAttribute('src', alternateUrl);

  const closed = await search();
  page.once('dialog', prompt => prompt.accept());
  await dialog.getByRole('button', {name:'Close and return to the list'}).click();
  await page.getByRole('button', {name:'Submit a book', exact:true}).click();
  await closed.fulfill({json:multiple});
  await expect(isbn).toHaveValue('');
  await expect(artwork.getByRole('img')).toHaveCount(0);
  await expect(artwork.getByRole('status')).toBeHidden();
});

test('Find Covers searches by title without an ISBN and identifies broader candidates before selection', async ({page,context,baseURL}) => {
  await mockAuthorChoices(page, ['A. Reader','B. Writer']);
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  await page.goto('/?view=catalog');
  await page.getByRole('button', {name:'Submit a book',exact:true}).click();
  const dialog = page.getByRole('dialog');
  const title = 'The Missing Cover';
  const authors = 'A. Reader, B. Writer';
  const artwork = dialog.getByRole('group', {name:'Cover artwork'});
  const choices = artwork.getByRole('region', {name:'Cover choices',exact:true});
  const search = artwork.getByRole('button', {name:'Find Covers',exact:true});
  const tile = {id:fixture.coverId,source:'Open Library',width:300,height:480};
  const titleOnly = {...tile,matchType:'title',title:'The Missing Cover',authors:'Another Writer',year:2019};
  const both = {...tile,id:'author-match-cover',matchType:'titleAuthor',title:'The Missing Cover: A Story',authors,year:1991};
  const requests = [];
  await page.route('**/api/covers/choices', async route => {
    const request = route.request();
    const body = request.postDataJSON();
    requests.push({method:request.method(),...body});
    await route.fulfill({json:{covers:body.authors ? [both,titleOnly] : [titleOnly],incomplete:false}});
  });
  await page.route('**/api/covers/author-match-cover', route => route.fulfill({contentType:'image/png',
    body:readFileSync(new URL('../../src/StarfleetLibrary.Server/wwwroot/email/starfleet-library.png', import.meta.url))}));
  const isbnField = dialog.getByLabel('ISBN', {exact:true});
  await search.click();
  await expect(isbnField).toHaveAccessibleDescription('Enter an ISBN or a title to find covers.');
  await dialog.getByLabel('Title', {exact:true}).fill(title);
  await expect(isbnField).not.toHaveAttribute('aria-invalid','true');
  await search.click();
  const titleMatch = choices.getByRole('button').filter({has:page.getByText('Title match', {exact:true})});
  await expect(titleMatch).toContainText(titleOnly.authors);
  await expect(titleMatch).toContainText('First published '+titleOnly.year);
  await expect(titleMatch).toContainText(titleOnly.title);
  await expect(titleMatch).toHaveAccessibleName(/Open Library.*300 × 480 px/);
  expect(requests).toHaveLength(1);
  expect(requests[0]).toMatchObject({method:'POST',title});
  expect(requests[0].isbn||'').toBe('');
  expect(requests[0].authors||'').toBe('');
  await expect(artwork.locator('#cover-preview img')).toHaveCount(0);
  await selectAuthor(dialog, 'A. Reader');
  await selectAuthor(dialog, 'B. Writer');
  await expect(choices).toBeHidden();
  await search.click();
  const authorMatch = choices.getByRole('button').filter({has:page.getByText('Title and author match', {exact:true})});
  await expect(authorMatch).toContainText(both.title);
  await expect(authorMatch).toContainText(authors);
  await expect(authorMatch).toContainText('First published '+both.year);
  await expect(authorMatch).toHaveAccessibleName(/Open Library.*300 × 480 px/);
  await expect(titleMatch).toBeVisible();
  expect(requests).toHaveLength(2);
  expect(requests[1]).toMatchObject({method:'POST',title,authors});
  expect(requests[1].isbn||'').toBe('');
  await authorMatch.click();
  await expect(artwork.locator('#cover-preview img')).toHaveAttribute('src','/api/covers/author-match-cover');
});

test('Find Covers includes the official publisher image with its source and dimensions', async ({page, context, baseURL}) => {
  await mockAuthorChoices(page, ['David Mack']);
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  await page.goto('/?view=catalog');
  await page.getByRole('button', {name:'Submit a book', exact:true}).click();
  const dialog = page.getByRole('dialog');
  const isbn = '9780743499927';
  const title = 'A Time to Heal';
  await dialog.getByLabel('ISBN', {exact:true}).fill(isbn);
  await dialog.getByLabel('Title', {exact:true}).fill(title);
  const product = 'https://www.simonandschuster.com/books/A-Star-Trek-The-Next-Generation-Time-8-A-Time-to-Heal/David-Mack/Star-Trek-The-Next-Generation/' + isbn;
  const sourceField = dialog.getByLabel('Publisher or license-holder page');
  await sourceField.fill(product + '?campaign=private#details');
  await selectAuthor(dialog, 'David Mack');
  const artwork = dialog.getByRole('group', {name:'Cover artwork'});
  const search = () => Promise.all([
    page.waitForRequest(req => req.method() === 'POST' && new URL(req.url()).pathname === '/api/covers/choices'),
    artwork.getByRole('button', {name:'Find Covers', exact:true}).click()
  ]);
  const [request] = await search();
  expect(request.postDataJSON()).toMatchObject({isbn,title,authors:'David Mack',page:product});
  const choices = artwork.getByRole('region', {name:'Cover choices',exact:true});
  const publisher = choices.getByRole('button', {name:/Simon & Schuster.*600 × 900 px/});
  // Open Library returns the same image for this title and author as the official ISBN lookup.
  await expect(choices.getByRole('button', {name:/^Use cover /})).toHaveCount(1);
  await expect(publisher.getByText('ISBN match', {exact:true})).toBeVisible();
  const preview = artwork.locator('#cover-preview').getByRole('img', {name:'Cover of ' + title});
  await expect(preview).toHaveCount(0);
  await publisher.click();
  await expect(artwork.getByText('Simon & Schuster · 600 × 900 px', {exact:true})).toBeVisible();
  await expect.poll(() => preview.evaluate(image => [image.naturalWidth, image.naturalHeight])).toEqual([600, 900]);
  await artwork.getByRole('button', {name:'Edit cover'}).click();
  const editor = page.getByRole('dialog', {name:'Edit cover'});
  await editor.getByRole('button', {name:'Rotate right'}).click();
  await editor.getByRole('button', {name:'Apply changes'}).click();
  await expect(artwork.getByText('Edited cover · 900 × 600 px', {exact:true})).toBeVisible();
  await expect.poll(() => preview.evaluate(image => [image.naturalWidth, image.naturalHeight])).toEqual([900, 600]);
  await artwork.getByRole('button', {name:'Remove cover'}).click();
  await expect(preview).toHaveCount(0);
  await expect(artwork.getByText('Simon & Schuster · 600 × 900 px', {exact:true})).toHaveCount(0);

  await sourceField.fill('https://example.org/private-reading-notes');
  const [unrelated] = await search();
  expect(unrelated.postDataJSON().page||'').toBe('');
});

test('publisher fallback fills a new edition and preserves manual edits across ISBN lookups', async ({page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  const isbn = '9798217305872';
  const otherIsbn = '9780743499446';
  const publisherPage = 'https://www.penguinrandomhouse.com/books/test-edition/';
  let attempts = 0;
  await page.route('**/api/lookup/' + isbn, route => ++attempts === 1
    ? route.fulfill({status:503, json:{error:'Lookup providers are unavailable.'}})
    : route.fulfill({json:{isbn, title:'Star Trek Timelines', publisher:'DK',
      suggestedFormat:1, officialSourceUrl:publisherPage, metadataSource:'Penguin Random House'}}));
  await page.route('**/api/lookup/' + otherIsbn, route => route.fulfill({json:{
    isbn:otherIsbn, title:'A Time to Die', publisher:'Pocket Books', metadataSource:'Google Books'
  }}));
  await page.goto('/?view=catalog');
  await page.getByRole('button', {name:'Submit a book', exact:true}).click();
  const form = page.getByRole('dialog');
  const lookup = form.getByRole('button', {name:'Look up ISBN'});
  const input = form.getByLabel('ISBN', {exact:true});
  const format = form.getByRole('combobox', {name:'Format', exact:true});
  const source = form.getByRole('textbox', {name:'Publisher or license-holder page (optional)', exact:true});
  const edit = form.getByLabel('Edition description');
  await input.fill(isbn);
  await edit.fill('First printing');
  await lookup.click();
  await expect(form.getByRole('alert')).toContainText('unavailable');
  await expect(input).toHaveAccessibleDescription(/unavailable/i);
  await expect(input).not.toHaveAttribute('aria-invalid', 'true');
  await lookup.click();
  await expect(form.getByRole('status')).toHaveText('Edition metadata from Penguin Random House.');
  await expect(form.getByRole('alert')).toBeHidden();
  await expect(form.getByLabel('Title', {exact:true})).toHaveValue('Star Trek Timelines');
  await expect(form.getByLabel('Publisher', {exact:true})).toHaveValue('DK (Dorling Kindersley)');
  await expect(format.locator('option:checked')).toHaveText('Hardcover');
  await expect(source).toHaveValue(publisherPage);
  await expect(edit).toHaveValue('First printing');
  await expect(form.getByLabel('Source note (optional)')).toHaveValue('');

  await input.fill(otherIsbn);
  await lookup.click();
  await expect(form.getByRole('status')).toHaveText('Edition metadata from Google Books.');
  await expect(format).toHaveValue('');
  await expect(source).toHaveValue('');
  await format.selectOption({label:'E-book'});
  const manualSource='https://example.org/licensed-edition';
  await source.fill(manualSource);
  await input.fill(isbn);
  await lookup.click();
  await expect(form.getByRole('status')).toContainText('Penguin Random House');
  await expect(format.locator('option:checked')).toHaveText('E-book');
  await expect(source).toHaveValue(manualSource);
  const suggestions = form.getByRole('region', {name:'ISBN lookup suggestions'});
  await expect(suggestions.getByRole('row', {name:/Format E-book Hardcover/})).toBeVisible();
  await suggestions.getByRole('button', {name:'Dismiss suggestions'}).click();
  await expect(suggestions).toBeHidden();
  await expect(format).toHaveValue('2');
  await expect(source).toHaveValue(manualSource);
});

test('phone catalog errors appear beside the failing field and clear when it is edited', async ({page, context, baseURL}) => {
  await page.setViewportSize({width:390, height:667});
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  await page.goto('/?view=catalog');
  await page.getByRole('button', {name:'Submit a book', exact:true}).click();
  const dialog = page.getByRole('dialog');
  const isbn = dialog.getByLabel('ISBN', {exact:true});
  const lookup = dialog.getByRole('button', {name:'Look up ISBN'});
  const alert = dialog.getByRole('alert');

  await lookup.click();
  await expect(isbn).toBeFocused();
  await expect(isbn).toHaveAccessibleDescription(/enter an ISBN/i);
  await isbn.fill('9781234567890');
  await expect(alert).toHaveCount(0);
  await lookup.click();
  await expect(isbn).toHaveAccessibleDescription(/valid ISBN/i);
  await expect(isbn).toHaveAttribute('aria-invalid', 'true');
  await expect(isbn).toBeInViewport();
  await expect(alert).toBeInViewport();
  const inputBox = await isbn.boundingBox();
  const errorBox = await alert.boundingBox();
  expect(Math.abs(errorBox.y - (inputBox.y + inputBox.height))).toBeLessThan(36);

  await isbn.fill('9781234567866');
  await lookup.click();
  await expect(isbn).toHaveAccessibleDescription(/no matching edition/i);
  await expect(isbn).not.toHaveAttribute('aria-invalid', 'true');
  await isbn.fill('9780306406157');
  await dialog.getByLabel('Title', {exact:true}).fill('Phone field validation');
  await dialog.getByRole('combobox', {name:'Format', exact:true}).selectOption({label:'Paperback'});
  await dialog.getByLabel('Publisher', {exact:true}).fill('Pocket Books');
  await dialog.getByLabel('Story / arc collection').selectOption('none');
  const year = dialog.getByLabel('Publication year');
  await year.fill('19xx');
  await dialog.getByRole('button', {name:'Submit for review'}).click();
  await expect(year).toBeFocused();
  await expect(year).toHaveAccessibleDescription(/four-digit publication year/i);
  await expect(alert).toBeInViewport();
  await year.fill('1998');
  await expect(alert).toHaveCount(0);
  await expect(year).not.toHaveAttribute('aria-invalid', 'true');
});

test('new edition drafts can link formats to an approved work',async({page,context})=>{
  const fixture=JSON.parse(readFileSync(new URL('../../work/browser-fixture.json',import.meta.url),'utf8'));
  await context.addCookies([{name:'Starfleet.Session',value:fixture.cookie,domain:'localhost',path:'/',httpOnly:true,sameSite:'Lax'}]);
  await page.goto('/?view=catalog');
  await page.locator('#submit-book').click();
  await page.getByLabel("Find by title, author or ISBN").fill('Genesis Wave — Book One');
  await page.getByRole('button',{name:'Find matching books'}).click();
  const works=page.getByRole('combobox',{name:'Work / story'});
  await expect(works.locator('option')).toHaveCount(2);
  await works.selectOption({index:1});
  expect(await works.inputValue()).not.toEqual('');
  await expect(page.locator('#work-status')).toContainText('another format or ISBN');
});

test('an existing arc outside its series is visible and survives an unrelated correction', async ({page, context, baseURL}) => {
  const metadata = {title:'Legacy Arc Fixture', authors:'Fixture Author', publisher:'Pocket Books', format:0, kind:0, publicationType:0,
    series:3, storyArcId:'avatar', storyArcPart:1, isbn:'9780000000217'};
  const edition = {id:'legacy-arc', workId:'legacy-work', version:1, metadata};
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.scannerCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  await page.route('**/api/catalog?skip=*', route => route.fulfill({json:{editions:[edition], total:1}}));
  await page.route('**/api/catalog/publishers', route => route.fulfill({json:{publishers:['Pocket Books']}}));
  await page.route('**/api/catalog/legacy-arc', route => route.fulfill({json:edition}));
  await page.route('**/api/proposals', route => route.fulfill({json:{id:'correction'}}));
  await page.goto('/?view=catalog&definition=legacy-arc');
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('button', {name:'Propose correction', exact:true}).click();
  const arc = dialog.getByLabel('Story / arc collection');
  const series = dialog.getByRole('combobox', {name:'Series', exact:true});
  await expect(arc).toHaveValue('avatar');
  await expect(arc).toHaveAccessibleDescription(/saved arc outside its series/);
  await series.selectOption({label:'The Next Generation'});
  await expect(arc.locator('option[value="avatar"]')).toHaveCount(0);
  await expect(arc).toHaveValue('');
  await series.selectOption({label:'Voyager'});
  await expect(arc).toHaveValue('avatar');
  await expect(dialog.getByLabel('Part number')).toHaveValue('1');
  await dialog.getByLabel('Edition description').fill('First printing');
  const [request] = await Promise.all([
    page.waitForRequest(request => request.url().endsWith('/api/proposals') && request.method() === 'POST'),
    dialog.getByRole('button', {name:'Submit for review'}).click()
  ]);
  expect(request.postDataJSON().metadata).toMatchObject({authors:'Fixture Author', edition:'First printing', series:3, storyArcId:'avatar', storyArcPart:1});
});
