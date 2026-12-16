import {expect, test} from '@playwright/test';
import {readFileSync} from 'node:fs';

const endpoint = '**/api/proposals/review-count';
const reviewButton = page => page.getByRole('navigation').getByRole('button',{name:'Review Submissions', exact:true});
const refocus = page => page.evaluate(() => window.dispatchEvent(new Event('focus')));

async function signIn(context, baseURL, admin = false) {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:admin ? fixture.cookie : fixture.scannerCookie,
    url:baseURL, httpOnly:true, sameSite:'Lax'}]);
}

test('a slow review count leaves Collection usable and fits inside the mobile navigation button', async ({page, context, baseURL}) => {
  await signIn(context, baseURL);
  await page.setViewportSize({width:320,height:800});
  const fullLists = [];
  page.on('request', request => {
    const path = new URL(request.url()).pathname;
    if (['/api/proposals','/api/spreadsheet-imports/validation'].includes(path)) fullLists.push(path);
  });
  const pending = Promise.withResolvers();
  await page.route(endpoint, pending.resolve, {times:1});
  await page.goto('/?view=collection');
  const button = reviewButton(page);
  const badge = button.locator('#review-count');
  const route = await pending.promise;
  try {
    expect(route.request().method()).toBe('GET');
    await expect(page.locator('.cover-tile').first()).toBeVisible();
    await expect(page.locator('#account-button')).toBeEnabled();
    await expect(badge).toBeHidden();
  } finally {
    await route.fulfill({json:{count:127}});
  }
  await expect(badge).toHaveText('127');
  await expect(badge).toBeVisible();
  await expect(button).toHaveAccessibleDescription('127 items awaiting your review');
  expect(fullLists).toEqual([]);
  await button.scrollIntoViewIfNeeded();
  const outer = await button.boundingBox();
  const inner = await badge.boundingBox();
  expect(inner.x).toBeGreaterThanOrEqual(outer.x);
  expect(inner.y).toBeGreaterThanOrEqual(outer.y);
  expect(inner.x+inner.width).toBeLessThanOrEqual(outer.x+outer.width+1);
  expect(inner.y+inner.height).toBeLessThanOrEqual(outer.y+outer.height+1);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth+1)).toBe(true);
});

test('one-click approval updates the badge and leaves the spreadsheet entry to review', async ({page, context, baseURL}) => {
  await signIn(context, baseURL, true);
  const proposals = [{id:'pending', state:0, metadata:{title:'Pending edition',format:0}, approvals:0, requiredApprovals:3}];
  const validation = [{id:'row',status:'queued',title:'New spreadsheet edition',format:0}];
  await page.route(endpoint, route => route.fulfill({json:{count:proposals.length+validation.length}}));
  await page.route('**/api/proposals?mine=false', route => route.fulfill({json:proposals}));
  await page.route('**/api/spreadsheet-imports/validation', route => route.fulfill({json:validation}));
  await page.route('**/api/admin/proposals/pending/approve', route => {
    proposals.pop();
    return route.fulfill({status:204});
  });
  await page.goto('/?view=reviews');
  const button = reviewButton(page);
  const badge = button.locator('#review-count');
  await expect(badge).toHaveText('2');
  await page.getByRole('button',{name:'Approve as administrator',exact:true}).click();
  await expect(page.getByText('No submissions to show.')).toBeVisible();
  await expect(page.getByText('New spreadsheet edition')).toBeVisible();
  await expect(badge).toHaveText('1');
  await expect(button).toHaveAccessibleDescription('1 item awaiting your review');
});

test('failed and zero counts stay hidden until focus or a minute in the foreground refreshes them', async ({page, context, baseURL}) => {
  await page.clock.install();
  await signIn(context, baseURL);
  let response = {json:{count:3}};
  await page.route(endpoint, route => route.fulfill(response));
  await page.goto('/?view=collection');
  const badge = reviewButton(page).locator('#review-count');
  await expect(badge).toHaveText('3');
  await expect(page.locator('#account-button')).toBeEnabled();
  const notice = await page.locator('#notice').textContent();
  response = {status:503,json:{error:'Count unavailable'}};
  await refocus(page);
  await expect(badge).toBeHidden();
  await expect(page.locator('#notice')).toHaveText(notice);
  await expect(page.getByRole('heading',{name:'Collection',level:1})).toBeVisible();
  response = {json:{count:7}};
  await refocus(page);
  await expect(badge).toHaveText('7');
  await expect(badge).toBeVisible();
  response = {json:{count:0}};
  await refocus(page);
  await expect(badge).toBeHidden();

  response = {json:{count:12}};
  await page.clock.fastForward(60_000);
  await expect(badge).toHaveText('12');
  await expect(badge).toBeVisible();
  await expect(page).toHaveURL(/view=collection/);
});

test('signing out discards a late count and guest pages never request it', async ({page, context, baseURL}) => {
  await signIn(context, baseURL);
  const pending = Promise.withResolvers();
  // End just this browser context’s session. Other tests reuse the same fixture login.
  await page.route('**/api/account/signout', async route => {
    await context.clearCookies({name:'Starfleet.Session'});
    await route.fulfill({status:204});
  });
  let requests = 0;
  await page.route(endpoint, route => {
    requests++;
    if (requests === 2) return pending.resolve(route);
    return route.fulfill({json:{count:4}});
  });
  await page.goto('/?view=collection');
  const badge = page.locator('#review-count');
  await expect(badge).toHaveText('4');
  await refocus(page);
  const route = await pending.promise;
  try {
    await page.locator('#account-button').click();
    await page.getByRole('menuitem',{name:'Sign Out',exact:true}).click();
    await expect(page.locator('#account-button')).toHaveText('Sign In');
    await expect(badge).toBeHidden();
  } finally {
    await route.fulfill({json:{count:99}});
  }
  await page.waitForLoadState('networkidle');
  await expect(badge).toBeHidden();
  await page.reload();
  await expect(page.locator('#account-button')).toHaveText('Sign In');
  await refocus(page);
  await page.waitForLoadState('networkidle');
  await expect(badge).toBeHidden();
  expect(requests).toBe(2);
});
