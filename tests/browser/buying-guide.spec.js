import {expect, test} from '@playwright/test';
import {randomUUID} from 'node:crypto';

async function mockGuideSources(page, sources) {
  const guidePreferences = {numbering:'pocket',preferredPublisherOnly:false,completeSeries:[],
    includeNumberedGaps:false,includeStoryGaps:false,...sources};
  await page.route('**/api/account/profile', route => route.fulfill({json:{guidePreferences}}));
  await page.route('**/api/account/profile/guide', route => {
    Object.assign(guidePreferences,route.request().postDataJSON());
    return route.fulfill({json:guidePreferences});
  });
}

test('the checklist fits wide, tablet, phone and three-column printed pages', async ({page,browserName}, testInfo) => {
  const editions = Array.from({length:120}, (_, i) => {
    const sequence = String(i + 1).padStart(3,'0');
    const prefix = '978166000' + sequence;
    const sum = [...prefix].reduce((total,n,j) => total + Number(n) * (j%2 ? 3 : 1), 0);
    const title = 'Guide ' + sequence + (i===42 ? ' ' + 'LongTitle'.repeat(17) : ' · Starfleet Survey');
    return {id:sequence, workId:sequence, version:1, metadata:{title, isbn:prefix + (10-sum%10)%10, kind:0, format:i%2, series:1}};
  });
  const copies = editions.map(e => ({id:e.id,editionId:e.id,ownership:1}));
  await page.route('**/api/account', route => route.fulfill({json:{member:{id:'shopper',displayName:'Shopper',hasPassword:true}}}));
  await page.route('**/api/collection', route => route.fulfill({json:{editions,copies,withdrawn:[]}}));
  await page.goto('/?view=guide');
  const items = page.getByRole('article');
  await expect(items).toHaveCount(editions.length);
  await expect(items.locator('.tick')).toHaveCount(editions.length);
  await expect(items.nth(42)).toContainText(editions[42].metadata.isbn);

  async function checkGrid(width, count) {
    await page.setViewportSize({width,height:900});
    const geometry = await items.evaluateAll(cards => {
      const lefts = new Set(cards.map(card => Math.round(card.getBoundingClientRect().left)));
      const firstY = cards[0].getBoundingClientRect().top;
      return {
        columns:lefts.size,
        firstRow:cards.filter(card => Math.abs(card.getBoundingClientRect().top-firstY)<1).length,
        overflow:cards.some(card => card.scrollWidth > card.clientWidth+1),
        outside:document.documentElement.scrollWidth > window.innerWidth
      };
    });
    expect(geometry).toEqual({columns:count,firstRow:count,overflow:false,outside:false});
  }
  await checkGrid(1440,3);
  const detail = items.first().locator('.guide-book');
  const context = items.first().locator('.guide-context');
  const desktopDetails = await detail.boundingBox(), desktopReasons = await context.boundingBox();
  expect(desktopReasons.x).toBeGreaterThanOrEqual(desktopDetails.x + desktopDetails.width);
  expect(Math.abs(desktopReasons.y-desktopDetails.y)).toBeLessThan(2);
  await expect(context.getByRole('heading',{name:'Why is this here?'})).toBeVisible();
  await expect(items.first()).toHaveCSS('border-top-style','solid');
  await expect(items.first()).toHaveCSS('border-left-style','solid');
  await expect(items.first()).toHaveCSS('background-color',await page.locator('nav').evaluate(nav => getComputedStyle(nav).backgroundColor));
  await checkGrid(900,2);
  await checkGrid(390,1);
  const phoneDetails = await detail.boundingBox(), phoneReasons = await context.boundingBox();
  expect(phoneReasons.y).toBeGreaterThanOrEqual(phoneDetails.y + phoneDetails.height);
  await page.emulateMedia({media:'print',colorScheme:'dark'});
  await checkGrid(720,3);
  await expect(items.first().locator('.guide-identifiers')).toHaveCSS('color','rgb(17, 17, 17)');
  await expect(items.first().locator('.guide-reasons')).toHaveCSS('color','rgb(51, 51, 51)');
  await expect(items.first()).toHaveCSS('break-inside','avoid');
  await expect(items.first().locator('.tick')).toBeVisible();
  await expect(items.first().getByRole('listitem')).toHaveText('On your wishlist (Paperback)');
  if (browserName === 'chromium') {
    // Print preview can suppress page margins. The guide itself must reserve
    // half an inch (48 CSS pixels) on every side, including after a page break.
    const main = page.getByRole('main');
    for (const side of ['top','right','bottom','left']) await expect(main).toHaveCSS('padding-' + side, '48px');
    await expect(main).toHaveCSS('box-decoration-break', 'clone');
    for (const format of ['Letter','A4']) {
      const pdf = await page.pdf({format,path:testInfo.outputPath(format+'.pdf')});
      // Count actual pages in Chromium's PDF, including breaks beyond the first sheet.
      expect(pdf.toString('latin1').match(/\/Type\s*\/Page\b/g)?.length).toBeGreaterThan(1);
    }
  }
});

function edition(title, series, isbn, authors, fields = {}) {
  return {id:randomUUID(), workId:randomUUID(), version:1, metadata:{
    title, series, isbn, authors, publisher:'Pocket Books', format:0, kind:0, ...fields
  }};
}

test('numbered series sort follows the spine number across wishes, filters, reload and print', async ({page}) => {
  const wish = edition('A Rock and a Hard Place',1,'0671693646','Peter David',{bookNumber:'10'});
  const editions = [
    wish,
    edition('Immortal Coil',1,'0743449746','Jeffrey Lang'),
    edition('The Peacekeepers',1,'067166929X','Gene DeWeese'),
    edition('The Peacekeepers',1,'9781852860707','Gene DeWeese',{publisher:'Titan Books'}),
    edition('A Time to Be Born',1,'0743467655','John Vornholt',{storyArcId:'a-time-to',storyArcPart:1})
  ];
  const copies = [{id:randomUUID(),editionId:wish.id,ownership:1}];
  await page.route('**/api/account', route => route.fulfill({json:{member:{id:randomUUID(),displayName:'Shopper',hasPassword:true}}}));
  await mockGuideSources(page,{completeSeries:[1]});
  await page.route('**/api/catalog/shopping', route => route.fulfill({json:{editions}}));
  await page.route('**/api/collection', route => route.fulfill({json:{editions:[wish],copies,withdrawn:[]}}));
  await page.setViewportSize({width:320,height:840});
  await page.goto('/?view=guide');

  const sort = page.getByRole('combobox',{name:'Sort',exact:true});
  const group = page.locator('.guide-section');
  const cards = group.getByRole('article');
  const titles = cards.locator('h3');
  const alphabetical = ['A Rock and a Hard Place','A Time to Be Born','Immortal Coil','The Peacekeepers'];
  const numbered = ['The Peacekeepers','A Rock and a Hard Place','A Time to Be Born','Immortal Coil'];
  await expect(titles).toHaveText(alphabetical);
  await expect(sort.locator('option:checked')).toHaveText('Alphabetical');
  await sort.selectOption({label:'Numbered series'});
  await expect(group.locator('h2')).toHaveText(/The Next Generation\D*4 titles/);
  await expect(group).toContainText('Numbered series');
  await expect(group).toContainText('Other titles');
  await expect(titles).toHaveText(numbered);
  // An arc part alone does not identify a numbered novel.
  await expect(cards.locator('.guide-number')).toHaveText(['TNG #2','TNG #10','Part 1']);
  await expect(cards.nth(1)).toContainText('Wished For');
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
  await cards.first().getByRole('button',{name:'View 2 editions'}).click();
  await expect(page.getByRole('dialog').locator('.shopping-row strong')).toHaveText(['The Peacekeepers','The Peacekeepers']);
  await page.keyboard.press('Escape');

  await page.reload();
  await expect(sort.locator('option:checked')).toHaveText('Numbered series');
  await expect(titles).toHaveText(numbered);
  const search = page.getByRole('searchbox',{name:'Search titles, authors or ISBNs'});
  await search.fill('DeWeese');
  await expect(titles).toHaveText(['The Peacekeepers']);
  await expect(group.locator('h2')).toHaveText(/The Next Generation\D*1 title/);
  await search.fill('TNG #10');
  await expect(titles).toHaveText(['A Rock and a Hard Place']);
  await search.fill('');
  await expect(titles).toHaveText(numbered);
  await page.emulateMedia({media:'print'});
  await expect(sort).toBeHidden();
  await expect(cards.locator('.guide-number').first()).toBeVisible();
  await expect(titles).toHaveText(numbered);
  await page.emulateMedia({media:'screen'});
  await sort.selectOption({label:'Alphabetical'});
  await expect(titles).toHaveText(alphabetical);
});

test('Complete Series groups story parts and unnumbered titles after numbered novels', async ({page}) => {
  const editions = [
    edition('A Time to Harvest',1,'0743482980','Dayton Ward, Kevin Dilmore',{storyArcId:'a-time-to',storyArcPart:4}),
    edition('A Time to Sow',1,'0743482999','Dayton Ward, Kevin Dilmore',{storyArcId:'a-time-to',storyArcPart:3}),
    edition('The Body Electric',1,'9781451650747','David Mack',{storyArcId:'cold-equations'}),
    edition('Silent Weapons',1,'9781451650730','David Mack',{storyArcId:'cold-equations'}),
    edition('The Persistence of Memory',1,'9781451650723','David Mack',{storyArcId:'cold-equations',storyArcPart:1}),
    edition('Ghost Ship',1,'0671665790','Diane Carey',{bookNumber:'1'}),
    edition('Immortal Coil',1,'0743449746','Jeffrey Lang')
  ];
  await page.route('**/api/account', route => route.fulfill({json:{member:{id:randomUUID(),displayName:'Shopper',hasPassword:true}}}));
  await mockGuideSources(page,{completeSeries:[1]});
  await page.route('**/api/catalog/shopping', route => route.fulfill({json:{editions}}));
  await page.route('**/api/collection', route => route.fulfill({json:{editions:[],copies:[],withdrawn:[]}}));
  await page.goto('/?view=guide');

  const section = page.locator('.guide-section');
  const groups = section.getByRole('group');
  await expect(section.locator('article')).toHaveCount(7);
  await expect(groups).toHaveCount(0);
  await page.getByRole('combobox',{name:'Sort',exact:true}).selectOption({label:'Numbered series'});
  await expect(groups).toHaveCount(4);
  for (const [i, name] of ['Numbered series','A Time to...','Cold Equations','Other titles'].entries()) {
    await expect(groups.nth(i)).toHaveAccessibleName(name);
  }
  await expect(section.locator('article h3')).toHaveText(['Ghost Ship','A Time to Sow','A Time to Harvest',
    'The Persistence of Memory','Silent Weapons','The Body Electric','Immortal Coil']);
  // The two unnumbered Cold Equations entries stay alphabetical after numbered parts.
  await expect(section.locator('.guide-number')).toHaveText(['TNG #1','Part 3','Part 4','Part 1']);

  const search = page.getByRole('searchbox',{name:'Search titles, authors or ISBNs'});
  await search.fill('Cold Equations');
  await expect(groups).toHaveAccessibleName('Cold Equations');
  await expect(groups.locator('article')).toHaveCount(3);
  await search.fill('');
  await page.getByRole('combobox',{name:'Story / arc collection'}).selectOption('a-time-to');
  await expect(groups).toHaveCount(1);
  await expect(groups).toHaveAccessibleName('A Time to...');
  await page.emulateMedia({media:'print'});
  await expect(groups).toBeVisible();
  await expect(groups.locator('article h3')).toHaveText(['A Time to Sow','A Time to Harvest']);
  await expect(groups.locator('.guide-number')).toHaveText(['Part 3','Part 4']);
});

test('series headings count distinct titles, place wishes first and follow filtered crossover gaps', async ({page}) => {
  const editions = [
    edition('Ancient Blood',1,'9780671002381','Diane Carey',{storyArcId:'day-of-honor',storyArcPart:1}),
    edition('Her Klingon Soul',3,'9780671002404','Michael Jan Friedman',{storyArcId:'day-of-honor',storyArcPart:3}),
    edition('Ghost Ship',1,'0671665790','Diane Carey',{bookNumber:'1'}),
    edition('A Flag Full of Stars',0,'9780671739188','Brad Ferguson',{bookNumber:'54'}),
    edition('A Flag Full of Stars',0,'9781852863548','Brad Ferguson',{bookNumber:'46',publisher:'Titan Books'})
  ];
  // Only Ancient Blood is owned. The other editions are on the wishlist.
  const copies = editions.map(({id},index) => ({id:randomUUID(),editionId:id,ownership:index === 0 ? 0 : 1}));
  await page.route('**/api/account', route => route.fulfill({json:{member:{id:randomUUID(),displayName:'Shopper',hasPassword:true}}}));
  await mockGuideSources(page,{includeStoryGaps:true});
  await page.route('**/api/catalog/shopping', route => route.fulfill({json:{editions}}));
  await page.route('**/api/collection', route => route.fulfill({json:{editions,copies,withdrawn:[]}}));
  await page.goto('/?view=guide');

  const groups = page.locator('.guide-section');
  const headings = groups.locator('h2');
  const total = page.locator('#result-count');
  await expect(total).toHaveText('7 titles to look for');
  await expect(headings).toHaveText([/Deep Space Nine\D*2\b/,/The Next Generation\D*1\b/,/The Original Series\D*2\b/,/Voyager\D*2\b/]);
  await expect(groups.nth(0).locator('article h3')).toHaveText(['Armageddon Sky','Day of Honor: Honor Bound']);
  await expect(groups.nth(1).locator('article h3')).toHaveText(['Ghost Ship']);
  await expect(groups.nth(2).locator('article h3')).toHaveText(['A Flag Full of Stars',"Treaty's Law"]);
  await expect(groups.nth(3).locator('article h3')).toHaveText(['Her Klingon Soul','Day of Honor: The Television Episode']);
  const firstVoyager = groups.nth(3).getByRole('article').first();
  await expect(firstVoyager).toContainText('On your wishlist');
  await expect(firstVoyager).toContainText('Missing Day of Honor · Book 3 of 4');

  // After regrouping, the picker on a later section must still use the right card.
  await groups.nth(2).getByRole('button',{name:'View 2 editions'}).click();
  const picker = page.getByRole('dialog');
  await expect(picker).toContainText('9780671739188');
  await expect(picker).toContainText('9781852863548');
  await page.keyboard.press('Escape');

  await page.getByRole('combobox',{name:'Story / arc collection'}).selectOption({label:'Day of Honor'});
  await expect(total).toHaveText('5 titles to look for');
  await expect(headings).toHaveText([/Deep Space Nine\D*2\b/,/The Original Series\D*1\b/,/Voyager\D*2\b/]);
  const search = page.getByRole('searchbox',{name:'Search titles, authors or ISBNs'});
  await search.fill('Armageddon');
  await expect(total).toHaveText('1 title to look for');
  await expect(headings).toHaveText([/Deep Space Nine\D*1\b/]);
  for (const query of ['Deep Space Nine','DS9']) {
    await search.fill(query);
    await expect(headings).toHaveText([/Deep Space Nine\D*2\b/]);
    await expect(total).toHaveText('2 titles to look for');
  }
  await search.fill('no matching books');
  await expect(groups).toHaveCount(0);
  await expect(page.getByText('No titles match this selection.')).toBeVisible();
  await search.fill('');
  await expect(groups).toHaveCount(3);

  await page.setViewportSize({width:320,height:840});
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
  await page.emulateMedia({media:'print'});
  for (const heading of await headings.all()) await expect(heading).toBeVisible();
  await expect(groups.locator('article')).toHaveCount(5);
});

test('a Day of Honor paperback starts the crossover when shopping for DS9 books', async ({page}) => {
  await mockGuideSources(page,{includeStoryGaps:true});
  const id = randomUUID();
  const edition = {id, workId:randomUUID(), version:1, metadata:{title:'Ancient Blood', authors:'Diane Carey',
    isbn:'9780671002381', series:1, kind:0, format:0, bookNumber:'', storyArcId:'day-of-honor', storyArcPart:1}};
  await page.route('**/api/account', route=>route.fulfill({json:{member:{id:randomUUID(), displayName:'Shelf shopper', hasPassword:true}}}));
  await page.route('**/api/collection', route=>route.fulfill({json:{editions:[edition], copies:[{id:randomUUID(), editionId:id, ownership:0}], withdrawn:[]}}));
  await page.goto('/?view=guide');
  const arc = page.getByRole('combobox', {name:'Story / arc collection'});
  await page.getByRole('combobox', {name:'Series',exact:true}).selectOption('2');
  const armageddon = page.getByRole('article').filter({has:page.getByRole('heading', {name:'Armageddon Sky',exact:true})});
  await expect(armageddon).toContainText('Missing Day of Honor · Book 2 of 4');
  await arc.selectOption({label:'Day of Honor'});
  await expect(page.getByRole('article')).toHaveCount(2);
  await expect(page.getByRole('heading', {name:'Day of Honor: Honor Bound',exact:true})).toBeVisible();
  await expect(page.getByRole('heading', {name:'Her Klingon Soul',exact:true})).toHaveCount(0);
  await expect(arc.locator('option[value="double-helix"]')).toHaveCount(0);
  const series = page.getByRole('combobox', {name:'Series', exact:true});
  await series.selectOption({label:'The Next Generation'});
  await expect(arc).toHaveValue('day-of-honor');
  await expect(arc.locator('option[value="double-helix"]')).toHaveCount(1);
  await page.getByRole('button', {name:'Book Catalog', exact:true}).click();
  await expect(arc).toHaveValue('');
  await expect(arc.locator('option[value="avatar"]')).toHaveCount(1);
  await page.getByRole('button', {name:'Buying Guide', exact:true}).click();
  await expect(series).toHaveValue('1');
  await expect(arc).toHaveValue('day-of-honor');
  await series.selectOption({label:'Picard'});
  await expect(arc).toHaveValue('');
  await expect(arc.locator('option[value="day-of-honor"]')).toHaveCount(0);
  await series.selectOption({label:'All series'});
  await expect(arc.locator('option[value="day-of-honor"]')).toHaveCount(1);
});

test('collection format changes numbered and arc gaps while preserving exact wishes', async ({page}) => {
  await mockGuideSources(page,{includeNumberedGaps:true,includeStoryGaps:true});
  const editions = [], copies = [];
  function add(title, isbn, format, ownership, bookNumber = '', storyArcPart = null) {
    const editionId = randomUUID();
    editions.push({id:editionId, workId:editionId, version:1, metadata:{title, isbn, format, kind:0, series:1,
      bookNumber, storyArcId:storyArcPart ? 'double-helix' : '', storyArcPart}});
    copies.push({id:randomUUID(), editionId, ownership});
  }
  add('Infection','0671032550',0,0,'51',1);
  add('The First Virtue','0671032585',0,1,'56',6);
  add('The First Virtue','',2,0,'56',6);
  add('Digital wishlist fixture','',2,1);
  await page.route('**/api/account', route=>route.fulfill({json:{member:{id:randomUUID(), displayName:'Shelf shopper', hasPassword:true}}}));
  await page.route('**/api/collection', route=>route.fulfill({json:{editions,copies,withdrawn:[]}}));
  await page.goto('/?view=guide');

  const format = page.getByRole('combobox',{name:'Format',exact:true});
  const goal = page.getByRole('combobox',{name:'Collection format'});
  const row = page.getByRole('article').filter({has:page.getByRole('heading',{name:/The First Virtue/})});
  const digitalWish = page.getByRole('heading',{name:'Digital wishlist fixture'});
  await page.getByRole('combobox',{name:'Series',exact:true}).selectOption('1');
  await page.getByLabel('First number').fill('51');
  await page.getByLabel('Last number').fill('56');
  await page.getByLabel('Last number').press('Tab');
  await expect(row).toHaveCount(1);
  const context = row.locator('.guide-context');
  const why = context.getByRole('list',{name:'Why is this here?'});
  await expect(why).toContainText('On your wishlist (Paperback)');
  await expect(why).toContainText('Missing TNG #56. You own other numbered TNG books.');
  await expect(why).toContainText(/Missing Double Helix.*part 6 of 6\. You started this arc\./i);
  await expect(row).toContainText(/ISBN 978\d{10}/);
  const reference = page.getByRole('article').filter({has:page.getByRole('heading',{name:/Double or Nothing/})});
  await expect(reference).toContainText(/Reference ISBN 978\d{10}/);
  await expect(context).toContainText('Already owned as E-book');
  await expect(context).toContainText('Your goal is a print copy.');
  await expect(digitalWish).toBeVisible();
  await page.emulateMedia({media:'print'});
  await expect(why).toBeVisible();
  await expect(format).toBeHidden();
  await page.emulateMedia({media:'screen'});

  await page.locator('#shopping-tools summary').click();
  await goal.selectOption('printOrEbook');
  await expect(row).toHaveCount(1);
  await expect(why.getByRole('listitem')).toHaveText(['On your wishlist (Paperback)']);
  await expect(digitalWish).toBeVisible();
  await expect(context).not.toContainText('Your goal is a print copy.');
  await format.selectOption({label:'Paperback'});
  await expect(context).toContainText('No paperback copy in your collection.');
  await expect(digitalWish).toHaveCount(0);
  await format.selectOption({label:'E-book'});
  await expect(goal).toHaveValue('printOrEbook');
  await expect(digitalWish).toBeVisible();
  await expect(row).toHaveCount(0);
  await format.selectOption({label:'Audiobook'});
  await goal.selectOption('print');
  await expect(page.locator('#guide-format-summary')).toHaveText('Print only');
  await expect(format).toHaveValue('3');
  await expect(digitalWish).toHaveCount(0);
  await format.selectOption('');
  await expect(context).toContainText('Your goal is a print copy.');
  await expect(digitalWish).toBeVisible();
});
