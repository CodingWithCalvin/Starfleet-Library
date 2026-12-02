import {expect, test} from '@playwright/test';
import {randomUUID} from 'node:crypto';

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
  const why = row.getByRole('list',{name:'Why this title is listed'});
  await expect(why).toContainText('On your wishlist (Paperback)');
  await expect(why).toContainText('Missing TNG #56');
  await expect(why).toContainText(/Missing Double Helix.*part 6 of 6/i);
  await expect(row).toContainText(/ISBN 978\d{10}/);
  const reference = page.getByRole('article').filter({has:page.getByRole('heading',{name:/Double or Nothing/})});
  await expect(reference).toContainText(/Reference ISBN 978\d{10}/);
  await expect(row).toContainText('Already owned as E-book');
  await expect(digitalWish).toHaveCount(0);
  await page.emulateMedia({media:'print'});
  await expect(why).toBeVisible();
  await expect(format).toBeHidden();
  await page.emulateMedia({media:'screen'});

  await printOnly.uncheck();
  await expect(row).toHaveCount(1);
  await expect(digitalWish).toBeVisible();
  await expect(page.locator('#page-description')).toContainText('Print gaps stay on the list');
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
