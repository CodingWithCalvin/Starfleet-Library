import {selectAuthor} from './author-selection.js';
import {expect, test} from '@playwright/test';
import {readFileSync} from 'node:fs';

test('an administrator approves from proposal details and the review queue with a single click', async ({page, context, browser, browserName, baseURL}) => {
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
  try {
    await page.goto('/?view=catalog');
    await page.getByRole('button', {name:'Submit a book', exact:true}).click();
    await dialog.getByLabel('Title', {exact:true}).fill(title);
    await dialog.getByRole('combobox', {name:'Format', exact:true}).selectOption({label:'Paperback'});
    await dialog.getByLabel('Story / arc collection').selectOption('none');
    await selectAuthor(dialog, 'Trek Fixture Editor');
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
    await expect(page.getByRole('heading', {name:'My Submissions', level:1})).toBeVisible();
    await expect(page.locator(`[data-admin-approval="${proposal.id}"]`)).toHaveAccessibleName('Approve as administrator');
    await page.locator(`[data-proposal="${proposal.id}"]`).click();
    await expect(dialog.getByRole('button', {name:'Approve this revision', exact:true})).toHaveCount(0);
    await expect(dialog).toContainText('0 / 3');
    await expect(dialog.getByRole('link', {name:/publisher or license-holder page/i})).toHaveCount(1);
    await expect(dialog.getByRole('link', {name:/publisher or license-holder page/i})).toHaveAttribute('href',sourceUrl);
    await expect(dialog.getByText(note,{exact:true})).toHaveCount(1);

    const moderation = await context.newPage();
    await moderation.goto('/?view=catalog');
    const status = moderation.getByRole('combobox', {name:'Catalog status'});
    const pendingEdition = moderation.locator('#content tbody tr').filter({hasText:title});
    await moderation.getByRole('searchbox').fill(title);
    await expect(moderation.locator('#result-count')).toHaveText('0 editions');
    await status.selectOption({label:'Awaiting review'});
    await expect(pendingEdition).toBeVisible();
    await expect(pendingEdition.getByRole('button', {name:'Propose correction'})).toHaveCount(0);
    await pendingEdition.getByRole('button', {name:title, exact:true}).click();
    const catalogDetail = moderation.getByRole('dialog');
    await expect(catalogDetail.locator(`[data-proposal="${proposal.id}"]`)).toBeVisible();
    await expect(catalogDetail.getByRole('button', {name:'Add owned copy'})).toHaveCount(0);
    await moderation.close();

    await reader.goto('/?view=catalog');
    const readerSearch = reader.getByRole('searchbox');
    await readerSearch.fill(title);
    await expect(reader.getByRole('heading', {name:'No matching books'})).toBeVisible();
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

    const [approval] = await Promise.all([
      page.waitForResponse(r => r.url().endsWith('/api/admin/proposals/'+proposal.id+'/approve') && r.request().method()==='POST'),
      dialog.getByRole('button', {name:'Approve as administrator', exact:true}).click()
    ]);
    expect(approval.ok()).toBe(true);
    expect(approval.request().postDataJSON()).toEqual({});
    await expect(dialog).toContainText('Approved by administrator');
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

    await page.goto('/?view=catalog');
    await page.getByRole('searchbox').fill(title);
    const row = page.locator('#content').getByRole('row').filter({has:page.getByRole('button', {name:title, exact:true})});
    await row.getByRole('button', {name:'Propose correction'}).click();
    const corrected = title + ' revised';
    await dialog.getByLabel('Title', {exact:true}).fill(corrected);
    await dialog.getByRole('button', {name:'Submit for review'}).click();
    await expect(dialog).toBeHidden();
    await row.getByRole('button', {name:'Review pending revision'}).click();
    await verifyTitleOnly();
    await dialog.getByRole('button', {name:'Close and return to the list'}).click();
    await page.goto('/?view=reviews');
    const entry = page.locator('[data-proposal]').filter({hasText:corrected});
    const correctionId = await entry.getAttribute('data-proposal');
    const endpoint = '/api/admin/proposals/'+correctionId+'/approve';
    const approve = page.locator(`[data-admin-approval="${correctionId}"]`);
    await expect(approve).toHaveAccessibleName('Approve as administrator');
    // Hold the first request so a second click and a retry can be tested independently.
    let finishAttempt;
    const pending = new Promise(resolve => { finishAttempt = resolve; });
    const attempts = [];
    page.on('request', request => {
      if (request.method()==='POST' && request.url().endsWith(endpoint)) attempts.push(request.postDataJSON());
    });
    await page.route('**'+endpoint, async route => {
      await pending;
      await route.fulfill({status:503, json:{error:'Approval service temporarily unavailable.'}});
    }, {times:1});
    try {
      await approve.evaluate(button => { button.click(); button.click(); });
      await expect.poll(() => attempts.length).toBe(1);
      await expect(approve).toBeDisabled();
      await expect(dialog).toBeHidden();
    } finally {
      finishAttempt();
    }
    await expect(page.getByText('Approval service temporarily unavailable.', {exact:true})).toBeVisible();
    await expect(approve).toBeEnabled();
    const [retry] = await Promise.all([
      page.waitForResponse(r => r.url().endsWith(endpoint) && r.request().method()==='POST'),
      approve.click()
    ]);
    expect(retry.ok()).toBe(true);
    expect(attempts).toEqual([{},{}]);
    await expect(entry).toHaveCount(0);
    await expect(dialog).toBeHidden();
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

    await page.goto('/?view=catalog&definition=' + proposal.editionId);
    await dialog.getByRole('button', {name:'Withdraw definition'}).click();
    await dialog.getByLabel('Reason').fill('Checking visibility of this browser test edition.');
    await dialog.getByRole('button', {name:'Save decision'}).click();
    await expect(dialog.getByRole('button', {name:'Restore approved definition'})).toBeVisible();
    await dialog.getByRole('button', {name:'Close and return to the list'}).click();
    await page.getByRole('searchbox').fill(corrected);
    await expect(page.locator('#result-count')).toHaveText('0 editions');
    await page.getByRole('combobox', {name:'Catalog status'}).selectOption({label:'Withdrawn'});
    await page.locator('#content').getByRole('button', {name:corrected, exact:true}).click();
    await expect(dialog.getByRole('button', {name:'Add owned copy'})).toHaveCount(0);
    await reader.goto('/?view=catalog');
    await readerSearch.fill(corrected);
    await expect(reader.getByRole('heading', {name:'No matching books'})).toBeVisible();
    await dialog.getByRole('button', {name:'Restore approved definition'}).click();
    await dialog.getByLabel('Reason').fill('Finished checking the browser test edition.');
    await dialog.getByRole('button', {name:'Save decision'}).click();
    await expect(dialog.getByRole('button', {name:'Withdraw definition'})).toBeVisible();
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

test('a slow refresh cannot restore a pending action after a second approval', async ({page,context,baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.cookie, url:baseURL}]);
  const approved = new Set();
  let releaseRefresh, refreshStarted;
  const waitForRelease = new Promise(resolve => { releaseRefresh = resolve; });
  const firstRefresh = new Promise(resolve => { refreshStarted = resolve; });
  await page.route('**/api/proposals?mine=true', async route => {
    const rows = ['first','second'].map(id => ({
      id, state:approved.has(id) ? 1 : 0, approvalSource:approved.has(id) ? 'administrator' : null,
      metadata:{title:id+' edition',format:0}, approvals:0, requiredApprovals:3
    }));
    if (approved.size===1) {
      refreshStarted();
      await waitForRelease;
    }
    await route.fulfill({json:rows});
  });
  await page.route('**/api/admin/proposals/*/approve', async route => {
    approved.add(new URL(route.request().url()).pathname.split('/').at(-2));
    await route.fulfill({status:204});
  });
  await page.goto('/?view=submissions');
  const completed = page.locator('.review-item .review-votes').filter({hasText:'Approved by administrator'});
  try {
    await page.locator('[data-admin-approval="first"]').click();
    await firstRefresh;
    await page.locator('[data-admin-approval="second"]').click();
    await expect(completed).toHaveCount(2);
  } finally {
    releaseRefresh();
  }
  await page.waitForLoadState('networkidle');
  await expect(completed).toHaveCount(2);
  await expect(page.locator('[data-admin-approval]')).toHaveCount(0);
});

for (const [view, width] of [['submissions',1280], ['reviews',320]]) {
  test(`the approval action stays inside its submission card at ${width}px`, async ({page, context, baseURL}) => {
    await page.setViewportSize({width,height:850});
    const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
    await context.addCookies([{name:'Starfleet.Session',value:fixture.cookie,url:baseURL}]);
    const title = 'A Fury Scorned';
    const proposal = {id:'card-layout',targetEditionId:'second-edition',coverEditionId:'print-edition',
      metadata:{title,format:0,isbn:'9780671527037'},approvals:0,requiredApprovals:3,state:0};
    let published = false, finishRefresh;
    const refreshGate = new Promise(resolve => { finishRefresh = resolve; });
    await page.route('**/api/proposals?mine='+(view==='submissions'), async route => {
      if (published) await refreshGate;
      const rows = published && view==='reviews' ? [] : [proposal];
      await route.fulfill({json:rows});
    });
    await page.route('**/api/admin/proposals/card-layout/approve', async route => {
      published = true;
      Object.assign(proposal, {state:1,approvalSource:'administrator'});
      await route.fulfill({status:204});
    });
    await page.goto('/?view='+view);
    const card = page.getByRole('group', {name:title,exact:true});
    const details = card.locator('button[data-proposal]');
    const approve = card.getByRole('button', {name:'Approve edition link and featured cover as administrator'});
    await expect(approve).toBeVisible();

    const frame = await card.boundingBox();
    const content = await card.evaluate(element => {
      const css = getComputedStyle(element);
      return {
        bordered:parseFloat(css.borderLeftWidth)>0 && css.borderLeftStyle!=='none',
        width:element.clientWidth-parseFloat(css.paddingLeft)-parseFloat(css.paddingRight)
      };
    });
    const before = await details.boundingBox();
    const action = await approve.boundingBox();
    expect(content.bordered, 'The container around both controls should have the card border').toBe(true);
    expect(Math.abs(before.width-content.width), 'Details should use the full card content width').toBeLessThanOrEqual(1);
    expect(action.y).toBeGreaterThanOrEqual(before.y+before.height-1);
    expect(action.x).toBeGreaterThan(frame.x);
    expect(action.x+action.width).toBeLessThan(frame.x+frame.width);
    expect(action.y+action.height).toBeLessThan(frame.y+frame.height);
    expect(frame.x+frame.width).toBeLessThanOrEqual(width);

    try {
      await approve.click();
      await expect(card.getByRole('status')).toHaveText('Approved by administrator.');
      await expect(page.getByRole('dialog')).toBeHidden();
      const during = await details.boundingBox();
      const updatedFrame = await card.boundingBox();
      expect(Math.abs(updatedFrame.height-frame.height), 'The confirmation should keep the action’s space').toBeLessThanOrEqual(1);
      expect(Math.abs(during.x-before.x)).toBeLessThanOrEqual(1);
      expect(Math.abs(during.width-before.width)).toBeLessThanOrEqual(1);
    } finally {
      finishRefresh();
    }
    if (view==='reviews') {
      await expect(card).toHaveCount(0);
    } else {
      const approvedDetails = page.locator('.review-item[data-proposal="card-layout"]');
      await expect(approvedDetails.locator('.review-votes')).toHaveText('Approved by administrator');
      const completedWidth = await approvedDetails.evaluate(button => (button.closest('.admin-review-row') || button).getBoundingClientRect().width);
      expect(Math.abs(completedWidth-frame.width)).toBeLessThanOrEqual(1);
    }
  });
}
