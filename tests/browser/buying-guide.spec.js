import {expect, test} from '@playwright/test';
import {randomUUID} from 'node:crypto';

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
    for (const format of ['Letter','A4']) {
      const pdf = await page.pdf({format,path:testInfo.outputPath(format+'.pdf')});
      // Count actual pages in Chromium's PDF, including breaks beyond the first sheet.
      expect(pdf.toString('latin1').match(/\/Type\s*\/Page\b/g)?.length).toBeGreaterThan(1);
    }
  }
});

test('a Day of Honor paperback starts the crossover when shopping for DS9 books', async ({page}) => {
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

test('shopping list explains overlapping reasons, preserves print gaps and reconciles digital filters', async ({page}) => {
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
  const printOnly = page.getByRole('checkbox',{name:'Print editions only'});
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
  await expect(context).toContainText('Print editions only is on. You have no print copy.');
  await expect(digitalWish).toHaveCount(0);
  await page.emulateMedia({media:'print'});
  await expect(why).toBeVisible();
  await expect(format).toBeHidden();
  await page.emulateMedia({media:'screen'});

  await printOnly.uncheck();
  await expect(row).toHaveCount(1);
  await expect(digitalWish).toBeVisible();
  await expect(page.locator('#page-description')).toContainText('Print gaps stay on the list');
  await expect(context).toContainText('Missing a print copy for this run.');
  await expect(context).not.toContainText('Print editions only is on.');
  await format.selectOption({label:'Paperback'});
  await expect(context).toContainText('No paperback copy in your collection.');
  await expect(context).not.toContainText('Print editions only is on.');
  await printOnly.check();
  await format.selectOption({label:'E-book'});
  await expect(printOnly).not.toBeChecked();
  await expect(digitalWish).toBeVisible();
  await expect(row).toHaveCount(0);
  await format.selectOption({label:'Audiobook'});
  await printOnly.check();
  await expect(format).toHaveValue('');
  await expect(digitalWish).toHaveCount(0);
  await expect(row).toBeVisible();
});
