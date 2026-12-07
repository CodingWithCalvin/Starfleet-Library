import {test, expect} from '@playwright/test';
import {readFileSync} from 'node:fs';

test('administrators can inspect and resolve reports in a dedicated queue', async ({page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  const signIn = value => context.addCookies([{name:'Starfleet.Session', value, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  const navigation = page.getByRole('navigation', {name:'Administration sections'});
  const dialog = page.getByRole('dialog');
  const close = dialog.getByRole('button', {name:'Close and return to the list'});
  const editionReason = 'Please verify this edition’s publisher information.';
  const proposalReason = 'Please verify the licensing reference for this submission.';

  async function report(reason) {
    await dialog.getByRole('button', {name:'Report a problem'}).click();
    await dialog.getByLabel('Reason').fill(reason);
    await dialog.getByRole('button', {name:'Save decision'}).click();
    await expect(dialog.getByRole('heading', {name:'Report submitted'})).toBeVisible();
    await close.click();
  }

  async function resolve(reportCard, decision) {
    await reportCard.getByRole('button', {name:'Resolve report'}).click();
    await dialog.getByLabel('Reason').fill(decision);
    await dialog.getByRole('button', {name:'Save decision'}).click();
    await expect(dialog).toBeHidden();
    await expect(reportCard).toHaveCount(0);
  }

  await signIn(fixture.scannerCookie);
  await page.goto('/?view=reports');
  await expect(page.getByText('Administrator access is required.')).toBeVisible();
  await expect(navigation).toHaveCount(0);
  expect((await page.request.get('/api/admin/reports')).status()).toBe(403);

  await page.goto('/?view=catalog&definition=' + fixture.editionId);
  await report(editionReason);
  await page.getByRole('button', {name:'Review submissions', exact:true}).click();
  await page.locator(`[data-proposal="${fixture.proposalId}"]`).click();
  const proposalTitle = await dialog.getByRole('heading', {level:2}).innerText();
  await report(proposalReason);

  await signIn(fixture.cookie);
  await page.goto('/?view=catalog');
  await page.getByRole('navigation', {name:'Library', exact:true}).getByRole('button', {name:'Administration'}).click();
  await expect(page).toHaveURL(/\?view=members$/);
  await expect(navigation.locator('[aria-current="page"]')).toHaveText('Members');
  await expect(navigation.locator(':scope > *').first()).toHaveText('Members');
  await expect(navigation.getByRole('button', {name:'Book definitions'})).toHaveCount(0);
  const overview = await page.request.get('/api/admin/overview');
  expect(overview.ok()).toBe(true);
  const {reports:count} = await overview.json();
  expect(count).toBeGreaterThanOrEqual(2);
  const reportsTab = navigation.getByRole('button', {name:/^Reports\b/});
  await expect(reportsTab).toBeInViewport();
  await expect(reportsTab).toContainText(new RegExp(`\\b${count}\\b`));
  await expect(page.getByText(editionReason, {exact:true})).toHaveCount(0);
  await reportsTab.click();
  await expect(page).toHaveURL(/\?view=reports$/);
  await page.reload();
  const selectedTab = navigation.locator('[aria-current="page"]');
  await expect(selectedTab).toContainText('Reports');
  const editionReport = page.getByRole('article').filter({hasText:editionReason});
  const proposalReport = page.getByRole('article').filter({hasText:proposalReason});
  await editionReport.getByRole('button', {name:'Inspect book definition'}).click();
  await expect(dialog.getByRole('heading', {name:'Audit history'})).toBeVisible();
  await close.click();
  await proposalReport.getByRole('button', {name:'Inspect submission'}).click();
  await expect(dialog).toHaveAccessibleName(proposalTitle);
  await close.click();
  await resolve(editionReport, 'Verified the publisher against the edition.');
  await expect(proposalReport).toBeVisible();
  await expect(page).toHaveURL(/\?view=reports$/);
  await expect(selectedTab).toContainText(new RegExp(`\\b${count - 1}\\b`));
  await page.reload();
  await expect(proposalReport).toBeVisible();
  await expect(editionReport).toHaveCount(0);
  await resolve(proposalReport, 'Verified the publisher’s license reference.');
});
