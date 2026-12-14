import {expect, test} from '@playwright/test';
import {randomUUID} from 'node:crypto';

async function mockGuidePreferences(page, sources = {}) {
  const guidePreferences = {numbering:'pocket',preferredPublisherOnly:false,completeSeries:[],collectionFormat:'print',
    includeNumberedGaps:false,includeStoryGaps:false,...sources};
  await page.route('**/api/account/profile', route=>route.fulfill({json:{guidePreferences}}));
  await page.route('**/api/account/profile/guide', route=>{
    Object.assign(guidePreferences,route.request().postDataJSON());
    return route.fulfill({json:guidePreferences});
  });
  return guidePreferences;
}

async function catalog(page) {
  const workId=randomUUID();
  const edition = (format,isbn,cover) => ({
    id:randomUUID(), version:2, workId, metadata:{
      title:'The Test Run', authors:'Jo Rivera', isbn, format, publisher:'Pocket Books',
      publicationYear:'2026', series:1, bookNumber:'2', kind:0, publicationType:10, coverAssetId:cover
    }
  });
  // Keep the fictional editions distinct from ISBNs in the Pocket Books reference.
  const paperback=edition(0,'9780306406157','paper'), hardback=edition(1,'9780306406164','hard'), ebook=edition(2,'9780743421218','digital');
  const editions=[paperback,hardback,ebook];
  const copies=[{id:randomUUID(),editionId:ebook.id,ownership:0,notes:''}];
  await mockCatalog(page,editions,copies);
  return {paperback,hardback,ebook,copies};
}

async function mockCatalog(page,editions,copies) {
  await page.route('**/api/account',route=>route.fulfill({json:{member:{id:randomUUID(),displayName:'Shopper',hasPassword:true}}}));
  await page.route('**/api/collection', async route=>{
    if (route.request().method()==='POST') {
      const copy=route.request().postDataJSON();
      const existing = copies.find(c => c.id === copy.id);
      if (existing) Object.assign(existing,copy);
      else copies.push(copy);
      await route.fulfill({json:copy});
    } else await route.fulfill({json:{copies,editions:editions.filter(e=>copies.some(c=>c.editionId===e.id)),withdrawn:[]}});
  });
  await page.route('**/api/catalog/shopping',route=>route.fulfill({json:{editions}}));
  await page.route('**/api/catalog?*',route=>{
    const query=new URL(route.request().url()).searchParams.get('q');
    const matches=editions.filter(e=>!query||e.metadata.isbn===query||e.metadata.authors===query);
    return route.fulfill({json:{editions:matches,total:matches.length}});
  });
  for (const e of editions) await page.route('**/api/catalog/'+e.id,route=>route.fulfill({json:e}));
  await page.route('**/api/covers/*',route=>route.fulfill({contentType:'image/svg+xml',
    body:'<svg xmlns="http://www.w3.org/2000/svg" width="120" height="180"><rect width="120" height="180" fill="#184676"/><text x="12" y="45" fill="white">The Test Run</text></svg>'}));
}

test('the Buying Guide combines editable wishes with automatic recommendations on one card', async ({page})=>{
  const {hardback,paperback,ebook,copies}=await catalog(page);
  const settings=await mockGuidePreferences(page);
  const button=name=>page.getByRole('button',{name,exact:true});
  const cards=page.getByRole('article');
  const choices=page.getByRole('dialog');
  const goals=page.getByRole('button',{name:/^Complete Series/});
  const numbered=page.getByRole('checkbox',{name:'Numbered gaps'});
  const stories=page.getByRole('checkbox',{name:'Story arc gaps'});
  await page.setViewportSize({width:320,height:810});
  await page.goto('/?view=guide');
  await expect(page.getByRole('heading',{name:'Start your Buying Guide'})).toBeVisible();
  const config = page.locator('#shopping-tools summary');
  await config.click();
  await expect(numbered).not.toBeChecked();
  await expect(stories).not.toBeChecked();
  await expect(button('Shopping List')).toHaveCount(0);
  await expect(button('Wishlist')).toHaveCount(0);
  await button('Add from catalog').click();
  await choices.locator('.shopping-row').filter({hasText:hardback.metadata.isbn}).getByText('Add to wishlist').click();
  await expect(choices.getByText('On your wishlist')).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(cards).toHaveCount(1);
  await expect(cards).toContainText(hardback.metadata.isbn);
  await expect(cards.getByText('Wished For',{exact:true})).toBeVisible();
  await goals.click();
  await choices.getByLabel('The Next Generation',{exact:true}).check();
  await button('Save choices').click();
  await expect(goals).toContainText('The Next Generation');
  await expect(cards).toHaveCount(1);
  await expect(cards).toContainText(hardback.metadata.isbn);
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBe(true);
  await expect(cards).toContainText('Complete Series');
  await expect(cards.getByText('Wished For',{exact:true})).toHaveCount(1);
  await cards.getByRole('button',{name:'Edit wish'}).click();
  await expect(choices.getByLabel('In my library')).toHaveValue('1');
  page.once('dialog', d => d.accept());
  await button('Remove this copy').click();
  await expect(cards).toHaveCount(1);
  await expect(cards).toContainText('Complete Series');
  await expect(cards).toContainText(paperback.metadata.isbn);
  await expect(cards).not.toContainText('On your wishlist');
  await expect(cards.getByText('Wished For',{exact:true})).toHaveCount(0);
  expect(copies.filter(c=>!c.deleted).map(c=>c.editionId)).toEqual([ebook.id]);
  await stories.check();
  await expect.poll(()=>settings.includeStoryGaps).toBe(true);
  await numbered.check();
  await expect.poll(()=>settings.includeNumberedGaps).toBe(true);
  await page.reload();
  await config.click();
  await expect(stories).toBeChecked();
  await expect(numbered).toBeChecked();
  await expect(goals).toContainText('The Next Generation');
  await page.route('**/api/account/profile/guide',r=>r.fulfill({status:400,json:{error:'Try again.'}}));
  // A fast rejection can restore the toggle before uncheck() verifies its transient state.
  const [failedSave] = await Promise.all([
    page.waitForResponse(r=>r.url().endsWith('/api/account/profile/guide') && r.request().method()==='PUT'),
    stories.click()
  ]);
  expect(failedSave.status()).toBe(400);
  expect(failedSave.request().postDataJSON()).toMatchObject({includeStoryGaps:false});
  await expect(stories).toHaveAccessibleDescription(/Try again/);
  await expect(stories).toBeChecked();
  await expect(numbered).toBeChecked();
  expect(settings.completeSeries).toEqual([1]);
});

test('a wishlist bookmark opens the combined guide and saves the chosen ISBN once', async ({page})=>{
  const {hardback,copies}=await catalog(page);
  await page.setViewportSize({width:360,height:840});
  await page.goto('/?view=wishlist');
  await page.getByRole('button',{name:'Add from catalog'}).click();
  const picker=page.getByRole('dialog');
  await expect(picker.getByText('In your collection')).toBeVisible();
  await picker.getByRole('searchbox').fill(hardback.metadata.isbn);
  await expect(picker.locator('.shopping-row')).toHaveCount(1);
  await expect(picker.getByRole('img')).toHaveAttribute('src','/api/covers/hard');
  await expect(picker).toContainText('Hardcover');
  expect(await picker.evaluate(d=>d.scrollWidth<=d.clientWidth+1)).toBeTruthy();
  await picker.getByRole('button',{name:'Add to wishlist'}).click();
  await expect(picker.getByText('On your wishlist')).toBeVisible();
  await expect(picker.getByRole('button',{name:'Add to wishlist'})).toHaveCount(0);
  expect(copies).toHaveLength(2);
  expect(copies[1]).toMatchObject({editionId:hardback.id,ownership:1});
  await page.keyboard.press('Escape');
  await expect(page).toHaveURL(/view=guide/);
  const row=page.getByRole('article').filter({hasText:hardback.metadata.isbn});
  await expect(row.getByText('Wished For',{exact:true})).toBeVisible();
  await expect(row.getByRole('img')).toHaveAttribute('src','/api/covers/hard');
});

test('a combined card opens each saved format independently, even when already owned', async ({page}) => {
  const {copies,hardback,ebook}=await catalog(page);
  await mockGuidePreferences(page);
  const digital = {id:randomUUID(),editionId:ebook.id,ownership:1,notes:'Replace this edition'};
  copies.push({id:randomUUID(),editionId:hardback.id,ownership:1,notes:'Shop for this'},digital);
  await page.goto('/?view=guide');
  const card=page.getByRole('article');
  await expect(card).toHaveCount(1);
  await expect(card.getByText('Wished For',{exact:true})).toBeVisible();
  await expect(page.locator('#guide-format-summary')).toHaveText('Print only');
  await expect(card.locator('[data-edit-copy]')).toHaveCount(2);
  await card.getByRole('button',{name:/Edit wish · E-book/}).click();
  await expect(page.locator('#copy-form textarea')).toHaveValue(digital.notes);
  await page.keyboard.press('Escape');
  await card.getByRole('button',{name:/Edit wish · Hardcover/}).click();
  await expect(page.locator('#copy-form textarea')).toHaveValue('Shop for this');
  await page.getByLabel('In my library').selectOption('0');
  await page.getByRole('button',{name:'Save copy'}).click();
  await expect(card.locator('[data-edit-copy]')).toHaveCount(1);
  await expect(card.locator('[data-edit-copy]')).toHaveAttribute('data-edit-copy',digital.id);
  expect(copies.find(c=>c.editionId===hardback.id).ownership).toBe(0);
  expect(digital.ownership).toBe(1);
});

test('a print gap uses its catalog edition and offers other printings without substituting the owned ebook',async({page})=>{
  const {paperback,hardback,ebook,copies}=await catalog(page);
  await mockGuidePreferences(page,{includeNumberedGaps:true});
  await page.goto('/?view=guide');
  await page.getByRole('combobox',{name:'Series',exact:true}).selectOption('1');
  const search=page.getByRole('searchbox',{name:'Search titles, authors or ISBNs'});
  await expect(page.locator('.guide-thumbnail')).toHaveCount(1);
  await search.fill('Jo Rivera');
  const card=page.getByRole('article');
  await expect(card).toHaveCount(1);
  await expect(card).toContainText('Paperback · ISBN '+paperback.metadata.isbn);
  await expect(card).toContainText('Already owned as E-book');
  await expect(card).not.toContainText(ebook.metadata.isbn);
  await expect(card.getByRole('img')).toHaveAttribute('src','/api/covers/paper');
  await card.getByRole('button',{name:'The Test Run',exact:true}).click();
  const dialog=page.getByRole('dialog');
  await expect(dialog).toContainText(paperback.metadata.isbn);
  await page.keyboard.press('Escape');
  await card.getByRole('button',{name:'View 2 editions'}).click();
  await expect(dialog.locator('.shopping-row')).toHaveCount(2);
  await dialog.locator('.shopping-row').filter({hasText:hardback.metadata.isbn}).getByText('Add to wishlist').click();
  await expect(dialog.getByText('On your wishlist')).toBeVisible();
  expect(copies[1]).toMatchObject({editionId:hardback.id,ownership:1});
  await page.keyboard.press('Escape');
  await expect(card).toContainText('On your wishlist (Hardcover)');
  await expect(card.getByRole('img')).toHaveAttribute('src','/api/covers/hard');
  await expect(search).toHaveValue('Jo Rivera');
  for (const width of [1440,390,320]) {
    await page.setViewportSize({width,height:900});
    expect(await card.evaluate(c=>c.scrollWidth<=c.clientWidth+1&&document.documentElement.scrollWidth<=window.innerWidth)).toBeTruthy();
  }
  await page.emulateMedia({media:'print'});
  await expect(card.locator('.guide-thumbnail')).toBeHidden();
  await expect(card).toContainText(hardback.metadata.isbn);
});

test('Titan #46 is a printing of Pocket #54 and never replaces Pocket #46',async({page})=>{
  // Independent catalog records, including artwork only on the UK reprint.
  const paperback = (title,authors,publisher,bookNumber,isbn,coverAssetId=null) => ({
    id:randomUUID(),workId:randomUUID(),version:1,
    metadata:{title,authors,publisher,bookNumber,isbn,coverAssetId,series:0,kind:0,publicationType:10,format:0}
  });
  const title='A Flag Full of Stars';
  const titan=paperback(title,'Brad Ferguson','Titan Books','46','9781852863548','titan');
  const pocket=paperback(title,'Brad Ferguson','Pocket Books','54','9780671739188');
  const cry=paperback('The Cry of the Onlies','Judy Klass','Pocket Books','46','9780671681678');
  const copies=[];
  await mockCatalog(page,[titan,pocket,cry],copies);
  await mockGuidePreferences(page,{includeNumberedGaps:true});
  await page.goto('/?view=guide');
  await page.getByRole('combobox',{name:'Series',exact:true}).selectOption('0');
  const cards=page.getByRole('article');
  const flag=cards.filter({hasText:title});
  await expect(page.locator('#page-description')).toContainText('Pocket Books numbering');
  const number46=cards.filter({hasText:/TOS #46\b/});
  await expect(number46).toContainText(cry.metadata.title);
  await expect(number46).toContainText(cry.metadata.isbn);
  await expect(number46.getByRole('button',{name:'View 2 editions'})).toHaveCount(0);
  await expect(flag).toHaveCount(1);
  await expect(flag).toContainText('TOS #54');
  await expect(flag).toContainText(pocket.metadata.isbn);
  await flag.getByRole('button',{name:'View 2 editions'}).click();
  const choices=page.getByRole('dialog').locator('.shopping-row');
  await expect(choices).toHaveCount(2);
  for (const {metadata} of [pocket,titan]) {
    await expect(choices.filter({hasText:metadata.isbn})).toContainText(metadata.publisher);
  }
  await page.keyboard.press('Escape');

  copies.push({id:randomUUID(),editionId:titan.id,ownership:0,notes:''});
  await page.reload();
  await expect(number46).toContainText(cry.metadata.isbn);
  await expect(cards.filter({hasText:/TOS #54\b/})).toHaveCount(0);
  await expect(flag).toHaveCount(0);
  const configuration=page.locator('#shopping-tools summary');
  await configuration.click();
  const numbering=page.getByRole('combobox',{name:'Numbering',exact:true});
  const matching=page.getByRole('combobox',{name:'Count copies from'});
  await matching.selectOption('preferred');
  await expect(flag).toContainText('Only Pocket Books editions count');
  await expect(flag).toContainText('Pocket Books #54 · Titan Books #46');
  await expect(flag).toContainText(pocket.metadata.isbn);
  await expect(flag).not.toContainText(titan.metadata.isbn);
  await numbering.selectOption('titan');
  await expect(flag).toHaveCount(0);
  await expect(cards).toHaveCount(61);
  const cryCard=cards.filter({hasText:cry.metadata.title});
  await expect(cryCard).toContainText('Missing TOS #28');
  await expect(cryCard).toContainText('Reference ISBN 9781852862107');
  await expect(cryCard).not.toContainText(cry.metadata.isbn);
  copies.length=0;
  await page.reload();
  await page.getByRole('combobox',{name:'Series',exact:true}).selectOption('0');
  await expect(flag).toContainText('Titan Books #46 · Pocket Books #54');
  await expect(flag).toContainText(titan.metadata.isbn);
  await expect(flag).not.toContainText(pocket.metadata.isbn);
  await configuration.click();
  await matching.selectOption('any');
  await expect(flag.getByRole('button',{name:'View 2 editions'})).toBeVisible();
  await expect(flag).toContainText(titan.metadata.isbn);
  await expect(cryCard).toContainText('Titan Books ISBN 9781852862107');
  await expect(cryCard).toContainText(cry.metadata.isbn);
  await page.route('**/api/account/profile/guide',route=>route.fulfill({status:400,json:{error:'Please retry.'}}));
  await numbering.selectOption('pocket');
  await expect(numbering).toHaveValue('titan');
  await expect(numbering).toHaveAccessibleDescription(/Could not save Buying Guide settings/);
  await expect(flag).toContainText('Missing TOS #46');
  await page.setViewportSize({width:320,height:840});
  await page.getByRole('button',{name:'Filters',exact:true}).click();
  await expect(numbering).toBeVisible();
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBeTruthy();
  await page.emulateMedia({media:'print'});
  await expect(flag).toContainText('Titan Books #46 · Pocket Books #54');
});

test('Complete Series saves multiple goals, uses the catalog and keeps wishes intact',async({page})=>{
  const book=(title,series,extra={})=>({id:randomUUID(),workId:randomUUID(),version:1,metadata:{
    title,series,format:0,kind:0,authors:'Jo Rivera',publicationType:10,...extra}});
  const paperback=book('Standalone',1,{isRelaunch:true});
  const other=book('Other release',3,{isYoungAdult:true});
  const wish=book('Saved wish',1);
  const owned=book('In print',1);
  const copies=[{id:randomUUID(),editionId:wish.id,ownership:1},{id:randomUUID(),editionId:owned.id,ownership:0}];
  await mockCatalog(page,[paperback,other,wish,owned,book('Digital exclusive',1,{format:2})],copies);
  const guidePreferences=await mockGuidePreferences(page);
  await page.setViewportSize({width:375,height:770});
  await page.goto('/?view=guide');
  const cards=page.getByRole('article');
  await expect(cards).toHaveCount(1);
  const goals=page.getByRole('button',{name:/^Complete Series/});
  const dialog=page.getByRole('dialog');
  const tng=dialog.getByRole('checkbox',{name:'The Next Generation',exact:true});
  const voy=dialog.getByRole('checkbox',{name:'Voyager',exact:true});
  const save=dialog.getByRole('button',{name:'Save choices'});
  const configuration=page.locator('#shopping-tools summary');
  await configuration.click();
  await goals.click();
  expect(await dialog.evaluate(d=>d.scrollWidth<=d.clientWidth+1)).toBeTruthy();
  await tng.check();
  await voy.check();
  await save.click();
  await expect(dialog).toBeHidden();
  expect(guidePreferences.completeSeries).toEqual([1,3]);
  await expect(goals).toContainText('TNG, VOY');
  await expect(cards).toHaveCount(3);
  await expect(cards.filter({hasText:'Standalone'})).toContainText('Complete Series. You’re collecting every title in The Next Generation.');
  await expect(cards.filter({hasText:'Saved wish'})).toHaveCount(1);
  await expect(cards.filter({hasText:'In print'})).toHaveCount(0);
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBeTruthy();
  await page.reload();
  await expect(cards).toHaveCount(3);
  await page.getByRole('button',{name:'Filters',exact:true}).click();
  await page.getByRole('combobox',{name:'Publication classification'}).selectOption('relaunch');
  await expect(cards).toHaveCount(1);
  await expect(cards).toContainText('Standalone');
  await page.getByRole('button',{name:'Reset filters'}).click();
  await expect(cards).toHaveCount(3);
  await configuration.click();
  await goals.click();
  await expect(tng).toBeChecked();
  // A format saved on another device must survive a series-only change.
  guidePreferences.collectionFormat = 'any';
  await tng.uncheck();
  await voy.uncheck();
  await save.click();
  await expect(cards).toHaveCount(1);
  await expect(cards).toContainText('Saved wish');
  expect(copies).toHaveLength(2);
  expect(guidePreferences.completeSeries).toEqual([]);
  await expect(page.getByLabel('Collection format')).toHaveValue('any');
});

test('comic suggestions default on and can be excluded without losing saved comic wishes', async ({page})=>{
  const edition=(title,kind)=>({id:randomUUID(),workId:randomUUID(),version:1,metadata:{
    title,kind,publicationType:kind===1?1:10,series:1,format:0,authors:'Jo Rivera'
  }});
  const novel=edition('Standalone novel',0), automatic=edition('Suggested graphic novel',1), wish=edition('Saved comic',1);
  const copies=[{id:randomUUID(),editionId:wish.id,ownership:1}];
  await mockCatalog(page,[novel,automatic,wish],copies);
  // Saved settings from before this option existed omit includeComics.
  const settings=await mockGuidePreferences(page,{completeSeries:[1]});
  await page.goto('/?view=guide');
  const config=page.locator('#shopping-tools summary');
  const comics=page.getByRole('checkbox',{name:'Include comics and graphic novels',exact:true});
  const cards=page.getByRole('article');
  const suggestion=cards.filter({hasText:automatic.metadata.title});
  const saved=cards.filter({hasText:wish.metadata.title});
  await config.click();
  await expect(comics).toBeChecked();
  await expect(cards).toHaveCount(3);
  await expect(suggestion).toContainText('Complete Series');

  await comics.uncheck();
  await expect.poll(()=>settings.includeComics).toBe(false);
  await expect(cards).toHaveCount(2);
  await expect(suggestion).toHaveCount(0);
  await expect(saved).toContainText('Wished For');
  await expect(saved.getByRole('button',{name:'Edit wish'})).toBeVisible();
  await page.reload();
  await config.click();
  await expect(comics).not.toBeChecked();
  await expect(cards).toHaveCount(2);
  await page.emulateMedia({media:'print'});
  await expect(suggestion).toHaveCount(0);
  await expect(saved.getByText('Wished For',{exact:true})).toBeVisible();
  await expect(cards.filter({hasText:novel.metadata.title})).toBeVisible();
  await page.emulateMedia({media:'screen'});

  await comics.check();
  await expect.poll(()=>settings.includeComics).toBe(true);
  await expect(suggestion).toBeVisible();
  await expect(cards).toHaveCount(3);
  expect(copies).toHaveLength(1);
  expect(copies[0]).toMatchObject({editionId:wish.id,ownership:1});
});

test('configuration saves an edition goal independently of mobile filters and recovers from failed saves',async({page})=>{
  const {copies}=await catalog(page);
  const settings=await mockGuidePreferences(page,{completeSeries:[1]});
  await page.setViewportSize({width:320,height:800});
  await page.goto('/?view=guide');
  const config=page.locator('#shopping-tools summary');
  const goal=page.getByRole('combobox',{name:'Collection format'});
  const filters=page.getByRole('button',{name:'Filters',exact:true});
  const format=page.getByRole('combobox',{name:'Format',exact:true});
  const card=page.getByRole('article');
  await expect(card).toContainText('Your goal is a print copy.');
  await expect(config).toContainText('Print only');
  await expect(goal).toBeHidden();
  await config.click();
  await expect(format).toBeHidden();
  await expect(goal.locator('option')).toHaveText(['Any format','Print only','Print or e-book']);
  await goal.selectOption('printOrEbook');
  await expect(config).toContainText('Print or e-book');
  await expect(card).toHaveCount(0);
  await expect(goal).toHaveAccessibleDescription(/Audiobooks don’t count/);
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBe(true);
  await config.click();
  await filters.click();
  await format.selectOption({label:'Paperback'});
  await expect(card).toContainText('No paperback copy in your collection.');
  expect(settings.collectionFormat).toBe('printOrEbook');
  await page.getByRole('button',{name:'Reset filters'}).click();
  await expect(card).toHaveCount(0);
  await page.reload();
  await expect(config).toContainText('Print or e-book');
  await expect(card).toHaveCount(0);
  await config.click();
  await expect(goal).toHaveValue('printOrEbook');
  await page.route('**/api/account/profile/guide',route=>route.fulfill({status:400,json:{error:'Try again.'}}));
  await goal.selectOption('print');
  await expect(goal).toHaveAccessibleDescription(/Try again/);
  await expect(goal).toHaveValue('printOrEbook');
  await expect(card).toHaveCount(0);
  await expect(page.getByRole('button',{name:/^Complete Series/})).toContainText('The Next Generation');
  expect(copies).toHaveLength(1);
  await page.emulateMedia({media:'print'});
  await expect(config).toBeHidden();
  await expect(goal).toBeHidden();
});

test('a catalog outage leaves the shelf and reference gaps usable',async({page})=>{
  const {copies,hardback}=await catalog(page);
  await mockGuidePreferences(page,{includeNumberedGaps:true});
  copies.push({id:randomUUID(),editionId:hardback.id,ownership:1,notes:''});
  await page.route('**/api/catalog/shopping',route=>route.fulfill({status:503,json:{}}));
  await page.goto('/?view=guide');
  await expect(page.getByText(/Catalog matches are unavailable/)).toBeVisible();
  await expect(page.getByText('On your wishlist (Hardcover)')).toBeVisible();
  await page.getByRole('combobox',{name:'Series',exact:true}).selectOption('1');
  await expect(page.getByText(/Missing TNG #3\./)).toBeVisible();
});
