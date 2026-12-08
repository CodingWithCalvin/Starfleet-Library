import {test, expect} from '@playwright/test';
import {readFileSync} from 'node:fs';

test('public cover view uses the featured artwork even when the contributing edition is outside the format filter', async ({page}) => {
  const edition = {id:'paper',workId:'work',count:2,featuredCoverAssetId:'chosen-artwork',metadata:{
    title:'Public hardcover',authors:'Writer',format:1,kind:0,series:1,coverAssetId:'edition-artwork'
  }};
  const image = readFileSync(new URL('../../src/StarfleetLibrary.Server/wwwroot/email/starfleet-library.png', import.meta.url));
  await page.route('**/api/covers/*-artwork', route => route.fulfill({contentType:'image/png',body:image}));
  await page.route('**/api/public/collections/featured-check', route => route.fulfill({json:{displayName:'Reader',editions:[edition]}}));
  await page.goto('/?public=featured-check');
  await page.getByRole('combobox', {name:'Format',exact:true}).selectOption({label:'Hardcover'});
  await expect(page.locator('.cover-tile img')).toHaveAttribute('src', '/api/covers/chosen-artwork');
  await expect(page.locator('.cover-tile')).toContainText('Hardcover ×2');
  await expect(page.locator('#content [data-linked-editions]')).toHaveCount(0);
  await page.getByRole('combobox', {name:'Layout',exact:true}).selectOption('cards');
  await expect(page.locator('.book-card img')).toHaveAttribute('src', '/api/covers/edition-artwork');
  edition.featuredCoverAssetId = 'missing-artwork';
  await page.route('**/api/covers/missing-artwork', route => route.fulfill({status:404}));
  await page.reload();
  await page.getByRole('combobox', {name:'Layout',exact:true}).selectOption('covers');
  await expect(page.locator('.cover-tile img')).toHaveAttribute('src', '/api/covers/edition-artwork');
});

test('matching formats use their identifiers and a past proposal describes the requested link', async ({page}) => {
  await page.goto('/');
  const {html, description} = await page.evaluate(async () => {
    const {editionComparison, editionLinkDescription} = await import('/edition-links.js');
    const first = {format:0, title:'A Fury Scorned', isbn:'9780671527037'};
    const second = {format:0, title:'Alternate printing', publisherIdentifier:'Pocket Books 2'};
    return {html:editionComparison(first,second), description:editionLinkDescription(first,second,2)};
  });
  await page.setContent(html);
  await expect(page.getByRole('columnheader', {name:'Paperback · 9780671527037'})).toBeVisible();
  await expect(page.getByRole('columnheader', {name:'Paperback · Pocket Books 2'})).toBeVisible();
  expect(description).toContain('requested a link between “A Fury Scorned” and “Alternate printing”');
});

test('members compare existing editions and explicitly review a link before the covers group', async ({page, browser, browserName, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  const signIn = (client, cookie) => client.context().addCookies([{name:'Starfleet.Session', value:cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  const title = 'A Fury Scorned — edition link fixture ' + browserName;
  function fixtureIsbn(sequence) {
    const prefix = '9781234567' + {chromium:'8',firefox:'7',webkit:'6'}[browserName] + sequence;
    const sum = [...prefix].reduce((total, digit, i) => total + Number(digit)*(i%2 ? 3 : 1), 0);
    return prefix + (10-sum%10)%10;
  }
  await signIn(page, fixture.cookie);
  const csrf = (await (await page.request.get('/api/account')).json()).csrf;
  async function uploadCover(color) {
    const encoded = await page.evaluate(fill => {
      const canvas = document.createElement('canvas');
      canvas.width = 40; canvas.height = 60;
      const context = canvas.getContext('2d');
      context.fillStyle = fill; context.fillRect(0, 0, 40, 60);
      return canvas.toDataURL('image/png').split(',')[1];
    }, color);
    const upload = await page.request.post('/api/covers', {headers:{'X-CSRF-Token':csrf}, data:Buffer.from(encoded,'base64')});
    expect(upload.ok()).toBe(true);
    return (await upload.json()).id;
  }
  const printCover = await uploadCover('#d2ae56'), digitalCover = await uploadCover('#194a85');
  async function publishEdition(format, isbn, workId, kind = 0) {
    const response = await page.request.post('/api/proposals', {headers:{'X-CSRF-Token':csrf}, data:{
      metadata:{title, authors:'Pamela Sargent and George Zebrowski', publisher:'Pocket Books', series:1, bookNumber:'43', format, isbn, kind, publicationType:kind,
        coverAssetId:format === 2 ? digitalCover : printCover}, workId
    }});
    expect(response.ok(), await response.text()).toBe(true);
    const created = await response.json();
    const approval = await page.request.post('/api/admin/proposals/' + created.id + '/approve', {
      headers:{'X-CSRF-Token':csrf}, data:{reason:'',confirmsLicense:true,confirmsMetadata:true}
    });
    expect(approval.ok(), await approval.text()).toBe(true);
    return await (await page.request.get('/api/catalog/' + created.editionId)).json();
  }
  const source = await publishEdition(0, fixtureIsbn(0));
  const target = await publishEdition(2, fixtureIsbn(1));
  const sibling = await publishEdition(1, fixtureIsbn(2), source.workId);
  await publishEdition(0, fixtureIsbn(3), undefined, 1);
  const reader = await browser.newPage({baseURL});
  try {
    await reader.goto('/?view=catalog&definition=' + source.id);
    await expect(reader.getByRole('dialog').getByRole('heading', {name:title, exact:true})).toBeVisible();
    await expect(reader.getByRole('button', {name:'Link editions', exact:true})).toHaveCount(0);
    await signIn(reader, fixture.scannerCookie);
    await page.goto('/?view=catalog&definition=' + source.id);
    const dialog = page.getByRole('dialog');
    await dialog.getByRole('button', {name:'Link editions', exact:true}).click();
    const query = dialog.getByRole('searchbox');
    const find = dialog.getByRole('button', {name:'Find editions'});
    const select = dialog.getByRole('combobox', {name:'Edition to link with'});
    const compare = dialog.getByRole('table', {name:'Compare editions'});
    const submit = dialog.getByRole('button', {name:'Submit link for review'});
    await expect(query).toHaveValue(title);
    await find.click();
    await expect(select.locator('option')).toHaveCount(2);
    await expect(select).toHaveValue('');
    await expect(submit).toBeDisabled();
    await select.selectOption(target.id);
    await page.setViewportSize({width:390,height:844});
    expect(await compare.evaluate(table => table.clientWidth <= table.parentElement.clientWidth)).toBe(true);
    await expect(compare.getByRole('row', {name:/ISBN/})).toContainText(source.metadata.isbn);
    await expect(compare.getByRole('row', {name:/ISBN/})).toContainText(target.metadata.isbn);
    await expect(compare.getByRole('columnheader', {name:'E-book',exact:true})).toBeVisible();
    await query.fill(target.metadata.isbn);
    await expect(submit).toBeHidden();
    await find.click();
    await expect(select).toHaveValue('');
    await select.selectOption(target.id);
    await expect(dialog.getByRole('radio', {name:'Keep the current cover choice'})).toBeChecked();
    await dialog.getByRole('radio', {name:/E-book/}).check();
    const posted = page.waitForResponse(r => r.url().endsWith('/link-proposals') && r.request().method() === 'POST');
    await submit.click();
    const submission = await posted;
    expect(submission.ok(), await submission.text()).toBe(true);
    const proposal = await submission.json();
    await expect(dialog.getByRole('heading', {name:'Link these editions', exact:true})).toBeVisible();
    await expect(compare.getByRole('columnheader', {name:'Paperback',exact:true})).toBeVisible();
    await expect(compare.getByRole('columnheader', {name:'E-book',exact:true})).toBeVisible();
    await expect(dialog).toContainText('Approval will link the paperback and e-book editions of');
    await expect(dialog).toContainText('Only the Paperback edition will join the E-book group.');
    await expect(dialog.getByRole('button', {name:'Approve edition link and featured cover as administrator',exact:true})).toBeVisible();
    await expect(dialog.getByRole('button', {name:'Revise submission'})).toHaveCount(0);

    await reader.goto('/?view=reviews');
    const queueEntry = reader.locator(`[data-proposal="${proposal.id}"]`);
    await expect(queueEntry).toContainText('Edition link');
    await expect(queueEntry).toContainText('Featured cover');
    await queueEntry.click();
    const review = reader.getByRole('dialog');
    await review.getByRole('checkbox', {name:/officially licensed/}).check();
    await review.getByRole('checkbox', {name:/edition, ISBN, format/}).check();
    await review.getByRole('button', {name:'Approve edition link'}).click();
    await expect(review.getByRole('checkbox', {name:/same book or comic/})).toBeFocused();
    await review.getByRole('checkbox', {name:/same book or comic/}).check();
    await review.getByRole('button', {name:'Approve edition link'}).click();
    await expect(review.getByRole('checkbox', {name:/featured cover/})).toBeFocused();
    await review.getByRole('checkbox', {name:/featured cover/}).check();
    const voted = reader.waitForResponse(r => r.url().endsWith('/review') && r.request().method() === 'POST');
    await review.getByRole('button', {name:'Approve edition link'}).click();
    expect((await voted).ok()).toBe(true);
    await page.goto('/?view=catalog');
    const catalogSearch = page.getByRole('searchbox');
    await catalogSearch.fill(title);
    const approvedWork = page.locator(`[data-toggle-work="${source.workId}"]`);
    await expect(approvedWork).toHaveAttribute('aria-expanded', 'false');
    // The ebook and comic have the same title but belong to different works.
    await expect(page.locator('#content tbody tr:visible')).toHaveCount(3);
    await expect(page.locator(`#content [data-edition="${target.id}"]`)).toBeVisible();
    await approvedWork.click();
    const linkedRows = page.locator(`tr[data-work-edition="${source.workId}"]:visible`);
    await expect(linkedRows).toHaveCount(2);
    await expect(linkedRows.filter({hasText:source.metadata.isbn})).toContainText('Review edition link and featured cover');
    await expect(linkedRows.filter({hasText:sibling.metadata.isbn})).not.toContainText('Review edition link and featured cover');
    await catalogSearch.fill(source.metadata.isbn);
    await expect(approvedWork).toHaveCount(0);
    const row = page.locator('#content tbody tr').filter({hasText:source.metadata.isbn});
    // Only the approved paperback/hardcover link is visible until the ebook link passes review.
    await row.getByRole('button', {name:'2 linked editions',exact:true}).click();
    await expect(dialog.getByRole('heading', {name:'Linked editions',exact:true})).toBeVisible();
    await expect(dialog).toContainText(source.metadata.isbn);
    await expect(dialog).toContainText(sibling.metadata.isbn);
    await expect(dialog).not.toContainText(target.metadata.isbn);
    await dialog.getByRole('button').filter({hasText:sibling.metadata.isbn}).click();
    await expect(dialog.locator(`[data-correct="${sibling.id}"]`)).toBeVisible();
    await page.locator('#close-dialog').click();
    await row.getByRole('button', {name:title,exact:true}).click();
    await expect(dialog.getByRole('button', {name:'2 linked editions',exact:true})).toBeVisible();
    await dialog.locator(`[data-proposal="${proposal.id}"]`).click();
    await expect(dialog.getByRole('heading', {name:'Link these editions',exact:true})).toBeVisible();
    await expect(dialog.getByRole('table', {name:'Compare editions'})).toContainText(target.metadata.isbn);
    await expect(dialog.locator('#review-form')).toHaveCount(0);
    await page.locator('#close-dialog').click();
    const fullProposal = page.waitForResponse(r => r.url().endsWith('/api/proposals/'+proposal.id) && r.request().method()==='GET');
    await row.getByRole('button', {name:'Review edition link and featured cover',exact:true}).click();
    expect((await (await fullProposal).json()).workLink.targetEdition.id).toBe(target.id);
    await expect(dialog.getByRole('heading', {name:'Approve edition link and featured cover',exact:true})).toBeVisible();
    await expect(compare).toBeVisible();
    await expect(dialog.getByRole('heading', {name:'Featured cover',exact:true})).toBeVisible();
    await expect(dialog.getByRole('checkbox', {name:/same book or comic/})).not.toBeChecked();
    await dialog.getByRole('checkbox', {name:/officially licensed/}).check();
    await dialog.getByRole('checkbox', {name:/edition, ISBN, format/}).check();
    const publish = dialog.getByRole('button', {name:'Link editions and set featured cover',exact:true});
    await publish.click();
    await expect(dialog.getByRole('checkbox', {name:/same book or comic/})).toBeFocused();
    await dialog.getByRole('checkbox', {name:/same book or comic/}).check();
    await publish.click();
    await expect(dialog.getByRole('checkbox', {name:/featured cover/})).toBeFocused();
    await dialog.getByRole('checkbox', {name:/featured cover/}).check();
    const published = page.waitForRequest(r => r.url().endsWith('/api/admin/proposals/'+proposal.id+'/approve'));
    await publish.click();
    expect((await published).postDataJSON()).toMatchObject({confirmsWorkLink:true,confirmsWorkCover:true});
    await expect(dialog).toContainText('Approved by administrator');
    await dialog.getByRole('button', {name:'Revision history'}).click();
    await expect(dialog.locator('summary').first()).toContainText('Edition link');
    await expect(dialog.locator('summary').first()).toContainText('Featured cover');
    await expect(dialog.getByRole('link', {name:'View the linked edition'})).toHaveAttribute('href', '/?view=catalog&definition=' + target.id);
    await dialog.getByRole('button', {name:'View reviewed changes'}).first().click();
    await expect(dialog.getByRole('heading', {name:'Editions linked',exact:true})).toBeVisible();
    await expect(dialog).toContainText('Approval linked the paperback and e-book editions');
    await expect(dialog.getByRole('heading', {name:'Featured cover',exact:true})).toBeVisible();
    await expect(dialog.getByRole('button', {name:'Approve as administrator'})).toHaveCount(0);

    await reader.context().clearCookies();
    await reader.goto('/?view=catalog');
    const catalog = reader.locator('#content');
    const layout = reader.getByRole('combobox', {name:'Layout',exact:true});
    const search = reader.getByRole('searchbox');
    const linkedEditions = catalog.getByRole('button', {name:'2 linked editions',exact:true});
    await search.fill(source.metadata.isbn);
    for (const view of ['table','cards','covers']) {
      await layout.selectOption(view);
      await expect(linkedEditions).toBeVisible();
    }
    await linkedEditions.click();
    await expect(review.getByRole('heading', {name:'Linked editions',exact:true})).toBeVisible();
    await expect(review).toContainText(source.metadata.isbn);
    await expect(review).toContainText('Paperback');
    await expect(review).toContainText('E-book');
    await expect(review).not.toContainText(sibling.metadata.isbn);
    const ebook = review.getByRole('button').filter({hasText:target.metadata.isbn});
    await expect(ebook).toContainText(title);
    await ebook.click();
    await expect(review.getByRole('heading', {name:title,exact:true})).toBeVisible();
    await expect(review).toContainText(target.metadata.isbn);
    await expect(review.getByRole('button', {name:'2 linked editions',exact:true})).toBeVisible();
    await reader.locator('#close-dialog').click();
    await expect(search).toHaveValue(source.metadata.isbn);
    await search.fill(sibling.metadata.isbn);
    await expect(catalog.locator('.cover-tile')).toContainText('Hardcover');
    await expect(catalog.locator('[data-linked-editions]')).toHaveCount(0);

    await page.goto('/?view=catalog');
    await page.getByRole('searchbox').fill(title);
    await page.getByRole('combobox', {name:'Layout'}).selectOption('covers');
    const linked = page.locator('.cover-tile[data-work="' + target.workId + '"]');
    await expect(linked).toContainText('Paperback');
    await expect(linked).toContainText('E-book');
    await expect(linked.getByRole('img')).toHaveAttribute('src', '/api/covers/' + digitalCover);
    await expect(page.locator('.cover-tile[data-work="' + sibling.workId + '"]')).toContainText('Hardcover');
    await page.goto('/?view=catalog&definition=' + source.id);
    await expect(dialog.locator('.detail-cover')).toHaveAttribute('src', '/api/covers/' + printCover);
    await dialog.getByRole('button', {name:'Choose featured cover'}).click();
    await expect(dialog.getByRole('radio', {name:/E-book/})).toBeDisabled();
    await expect(dialog.getByRole('button', {name:'Submit cover for review'})).toBeDisabled();
    await dialog.getByRole('radio', {name:/Paperback/}).check();
    await dialog.getByRole('button', {name:'Submit cover for review'}).click();
    const comparison = dialog.getByRole('heading', {name:'Featured cover', exact:true});
    await expect(comparison).toBeVisible();
    await expect(dialog.getByRole('img', {name:'Current cover', exact:true})).toHaveAttribute('src', '/api/covers/' + digitalCover);
    await expect(dialog.getByRole('button', {name:'Revise submission'})).toHaveCount(0);
    await dialog.getByRole('button', {name:'Approve as administrator'}).click();
    await expect(dialog.getByRole('checkbox', {name:/same book or comic/})).toHaveCount(0);
    await dialog.getByRole('checkbox', {name:/officially licensed/}).check();
    await dialog.getByRole('checkbox', {name:/edition, ISBN, format/}).check();
    await dialog.getByRole('checkbox', {name:/featured cover/}).check();
    await dialog.getByRole('button', {name:'Publish featured cover'}).click();
    await expect(dialog).toContainText('Approved by administrator');
    await page.goto('/?view=catalog');
    await expect(linked.getByRole('img')).toHaveAttribute('src', '/api/covers/' + printCover);
    await page.goto('/?view=catalog&definition=' + target.id);
    await expect(dialog.locator('.detail-cover')).toHaveAttribute('src', '/api/covers/' + digitalCover);
  } finally { await reader.close(); }
});
