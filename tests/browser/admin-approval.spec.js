import {expect, test} from '@playwright/test';
import {readFileSync} from 'node:fs';

test('an administrator publishes their submission, adds it, and approves a correction from Administration', async ({page, context, browser, browserName, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  const reader = await browser.newPage({baseURL});
  await reader.context().addCookies([{name:'Starfleet.Session', value:fixture.scannerCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  const dialog = page.getByRole('dialog');
  const title = 'Zenith browser approval ' + browserName;
  const note = 'This edition is listed under the publisher’s reference guides.';
  const sourceUrl = 'https://www.simonandschuster.com/books/fixture';
  let copy;
  const uploadedPictures = [];
  async function verifyTitleOnly() {
    const table = dialog.locator('.metadata-comparison');
    await expect(table.getByRole('rowheader')).toHaveText(['Title']);
    await expect(table.getByRole('cell')).toHaveText([title,title+' revised']);
    await expect(dialog.getByText('View license evidence', {exact:true})).toBeVisible();
  }
  async function publish(note = '') {
    await dialog.getByRole('button', {name:'Approve as administrator', exact:true}).click();
    if (note) await verifyTitleOnly();
    else await expect(dialog.getByRole('link', {name:/publisher or license-holder page/i})).toHaveAttribute('href',sourceUrl);
    await dialog.getByRole('checkbox', {name:/officially licensed Star Trek/i}).check();
    const metadataCheck = dialog.getByRole('checkbox', {name:/edition, ISBN, format, artwork and metadata/i});
    await expect(metadataCheck).toHaveJSProperty('required', true);
    await metadataCheck.check();
    const approvalNote = dialog.getByLabel('Approval note (optional)');
    await expect(approvalNote).toHaveJSProperty('required', false);
    if (note) await approvalNote.fill(note);
    await dialog.getByRole('button', {name:'Publish revision', exact:true}).click();
    await expect(dialog).toContainText('Approved by administrator');
  }
  try {
    await page.goto('/?view=catalog');
    await page.getByRole('button', {name:'Submit a book', exact:true}).click();
    await dialog.getByLabel('Title', {exact:true}).fill(title);
    await dialog.getByRole('combobox', {name:'Format', exact:true}).selectOption({label:'Paperback'});
    await dialog.getByLabel('Authors', {exact:true}).fill('Trek Fixture Editor');
    await dialog.getByLabel('Publisher', {exact:true}).fill('Pocket Books');
    await dialog.getByLabel('Publisher / issue identifier').fill('LOCAL-APPROVAL-' + browserName);
    const publisherLink = dialog.getByLabel('Publisher or license-holder page (optional)', {exact:true});
    await expect(publisherLink).toHaveJSProperty('required', false);
    await expect(publisherLink).toHaveValue('');
    await expect(dialog.getByLabel('Source note (optional)')).toBeHidden();
    await publisherLink.fill(sourceUrl);
    await dialog.getByText('Source note (optional)', {exact:true}).click();
    await dialog.getByRole('textbox', {name:'Source note (optional)'}).fill(note);
    const [submission] = await Promise.all([
      page.waitForResponse(r => r.url().endsWith('/api/proposals') && r.request().method() === 'POST'),
      dialog.getByRole('button', {name:'Submit for review'}).click()
    ]);
    expect(submission.ok()).toBe(true);
    const proposal = await submission.json();
    await expect(page.getByRole('heading', {name:'My submissions', level:1})).toBeVisible();
    await page.locator(`[data-proposal="${proposal.id}"]`).click();
    await expect(dialog.getByRole('button', {name:'Approve this revision', exact:true})).toHaveCount(0);
    await expect(dialog).toContainText('0 / 3');
    await expect(dialog.getByRole('link', {name:/publisher or license-holder page/i})).toHaveCount(1);
    await expect(dialog.getByRole('link', {name:/publisher or license-holder page/i})).toHaveAttribute('href',sourceUrl);
    await expect(dialog.getByText(note,{exact:true})).toHaveCount(1);

    await reader.goto('/?view=reviews');
    await reader.locator(`[data-proposal="${proposal.id}"]`).click();
    await expect(reader.getByRole('dialog').getByRole('button', {name:'Approve this revision', exact:true})).toBeVisible();
    await expect(reader.getByRole('button', {name:'Approve as administrator', exact:true})).toHaveCount(0);

    const image = readFileSync(new URL('../../src/StarfleetLibrary.Server/wwwroot/email/starfleet-library.png', import.meta.url));
    for (const session of [reader, page]) {
      const {csrf} = await (await session.request.get('/api/account')).json();
      const upload = await session.request.put('/api/account/profile/avatar', {headers:{'X-CSRF-Token':csrf}, data:image});
      expect(upload.ok()).toBe(true);
      uploadedPictures.push({session, csrf});
    }
    const review = reader.getByRole('dialog');
    await review.getByRole('checkbox', {name:/officially licensed Star Trek/i}).check();
    await review.getByRole('checkbox', {name:/edition, ISBN, format, artwork and metadata/i}).check();
    await review.getByLabel('Review notes').fill('Checked the edition.');
    await review.getByRole('button', {name:'Approve this revision'}).click();
    await expect(review).toBeHidden();
    await reader.locator(`[data-proposal="${proposal.id}"]`).click();
    const ownReview = review.locator('.review-comment').filter({hasText:'Checked the edition.'});
    await expect.poll(() => ownReview.locator('img').evaluate(img => img.naturalWidth)).toBeGreaterThan(0);

    await publish();
    const privateReviewer = dialog.locator('.review-comment').filter({hasText:'Checked the edition.'});
    await expect(privateReviewer).toBeVisible();
    await expect(privateReviewer.locator('img')).toHaveCount(0);
    const [added] = await Promise.all([
      page.waitForResponse(r => r.url().endsWith('/api/collection') && r.request().method() === 'POST'),
      dialog.getByRole('button', {name:'Add to collection', exact:true}).click()
    ]);
    expect(added.ok()).toBe(true);
    copy = await added.json();
    expect(copy.editionId).toBe(proposal.editionId);

    await page.goto('/?view=admin');
    const row = page.locator('#admin-definitions').getByRole('row').filter({has:page.getByRole('button', {name:title, exact:true})});
    await row.getByRole('button', {name:'Propose correction'}).click();
    const corrected = title + ' revised';
    await dialog.getByLabel('Title', {exact:true}).fill(corrected);
    await dialog.getByRole('button', {name:'Submit for review'}).click();
    await expect(dialog).toBeHidden();
    await row.getByRole('button', {name:'Review pending revision'}).click();
    await verifyTitleOnly();
    await publish('Verified the updated edition title.');
    await page.goto('/?view=collection');
    await page.getByRole('searchbox').fill(corrected);
    await expect(page.locator('.cover-tile')).toHaveCount(1);
    await page.locator('.cover-tile').click();
    await expect(dialog.getByRole('heading', {name:corrected, exact:true})).toBeVisible();
    await expect(dialog.getByRole('heading', {name:'Your copies'})).toBeVisible();
    await expect(dialog.getByRole('link', {name:/publisher|license/i})).toHaveAttribute('href', sourceUrl);
    await expect(dialog.getByText(note, {exact:true})).toBeVisible();
    await dialog.getByRole('button', {name:'Revision history'}).click();
    await expect(dialog.getByText(/Approved by administrator/i)).toHaveCount(2);
    const currentRevision = dialog.locator('.revision[open]');
    await expect(currentRevision.getByText(note, {exact:true})).toBeVisible();
    const contributorPhotos = dialog.locator('.revision summary img');
    await expect(currentRevision.locator('a')).toHaveCount(1);
    await expect(currentRevision.locator('a')).toHaveAttribute('href', sourceUrl);
    await expect(contributorPhotos).toHaveCount(2);
    await expect.poll(() => contributorPhotos.evaluateAll(images => images.every(i => i.naturalWidth > 0))).toBe(true);
  } finally {
    for (const {session, csrf} of uploadedPictures) {
      const cleanup = await session.request.delete('/api/account/profile/avatar', {headers:{'X-CSRF-Token':csrf}});
      expect(cleanup.ok()).toBe(true);
    }
    if (copy) {
      const {csrf} = await (await page.request.get('/api/account')).json();
      const cleanup = await page.request.post('/api/collection', {headers:{'X-CSRF-Token':csrf}, data:{...copy, deleted:true}});
      expect(cleanup.ok()).toBe(true);
    }
    await reader.close();
  }
});
