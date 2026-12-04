import {test, expect} from '@playwright/test';
import {readFileSync} from 'node:fs';

test('friends share owned books by consent and a member can revoke a public collection', async ({browser, page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  const friendContext = await browser.newContext({baseURL, viewport: {width:390, height:844}});
  const visitorContext = await browser.newContext({baseURL});
  async function signIn(target, cookie) {
    await target.addCookies([{name:'Starfleet.Session', value:cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  }
  try {
    await signIn(context, fixture.sharingOwnerCookie);
    await signIn(friendContext, fixture.sharingFriendCookie);
    const friend = await friendContext.newPage();
    const visitor = await visitorContext.newPage();

    await page.goto('/?view=collection');
    await page.getByRole('button', {name:'Friends', exact:true}).click();
    const friendCodeField = page.getByLabel('Your friend code', {exact:true});
    await expect(friendCodeField).toBeVisible();
    const code = await friendCodeField.inputValue();
    await friend.goto('/?view=friends');
    await friend.getByLabel('Friend code', {exact:true}).fill(code);
    await friend.getByRole('button', {name:'Send friend request'}).click();
    await expect(friend.getByRole('button', {name:'Cancel request'})).toBeVisible();
    await expect(friend.getByRole('link', {name:'View collection', exact:true})).toHaveCount(0);
    await page.reload();
    await page.getByRole('button', {name:'Accept', exact:true}).click();
    await expect(page.getByRole('button', {name:'Remove friend'})).toBeVisible();
    await friend.reload();
    await friend.getByRole('link', {name:'View collection', exact:true}).click();
    await expect(friend.getByRole('heading', {name:'Member 6’s collection', exact:true})).toBeVisible();
    const friendUrl = friend.url();
    await expect(friend.locator('.cover-tile')).toHaveCount(1);
    expect(await friend.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
    await friend.locator('.cover-tile').click();
    const dialog = friend.getByRole('dialog');
    await expect(dialog).toContainText('The Genesis Wave');
    await expect(dialog.getByLabel('Private notes')).toHaveCount(0);
    await expect(dialog.getByRole('button', {name:'Add owned copy'})).toHaveCount(0);
    await expect(dialog).not.toContainText('A personal book inscription');

    await page.getByRole('button', {name:'Make collection public'}).click();
    const publicLink = page.getByLabel('Public collection link');
    await expect(publicLink).toBeVisible();
    const url = await publicLink.inputValue();
    await visitor.goto(url);
    await expect(visitor.getByRole('heading', {name:'Member 6’s collection', exact:true})).toBeVisible();
    const search = visitor.getByRole('searchbox');
    await search.fill('Genesis Wave — Book Twenty');
    await expect(visitor.locator('.cover-tile')).toHaveCount(0);
    await search.fill('Genesis Wave — Book One');
    await expect(visitor.locator('.cover-tile')).toHaveCount(1);
    await expect(visitor.getByRole('dialog')).not.toBeVisible();
    await expect(visitor.locator('.cover-tile')).toContainText('Paperback ×2');
    const sharedCover = visitor.locator('.cover-tile img');
    await sharedCover.scrollIntoViewIfNeeded();
    await expect.poll(() => sharedCover.evaluate(image => image.complete && image.naturalWidth > 0)).toBe(true);
    const layout = visitor.getByRole('combobox', {name:'Layout'});
    await layout.selectOption('cards');
    await expect(visitor.locator('.book-card')).toContainText('2 copies');
    await layout.selectOption('table');
    await expect(visitor.getByRole('columnheader', {name:'Copies'})).toBeVisible();
    await expect(visitor.getByRole('row').filter({hasText:'The Genesis Wave'}).getByRole('cell', {name:'2', exact:true})).toBeVisible();
    await layout.selectOption('covers');
    await page.getByRole('button', {name:'Turn off public sharing'}).click();
    await expect(publicLink).toHaveCount(0);
    await visitor.reload();
    await expect(visitor.getByRole('heading', {name:'Collection unavailable'})).toBeVisible();
    await expect(visitor.locator('.cover-tile')).toHaveCount(0);
    await friend.goto(friendUrl);
    await expect(friend.locator('.cover-tile')).toHaveCount(1);

    page.once('dialog', prompt => prompt.accept());
    await page.getByRole('button', {name:'Remove friend'}).click();
    await expect(page.getByRole('link', {name:'View collection', exact:true})).toHaveCount(0);
    await friend.reload();
    await expect(friend.getByRole('heading', {name:'Collection unavailable'})).toBeVisible();
  } finally {
    await visitorContext.close();
    await friendContext.close();
  }
});

test('public handles open a member’s collection directly and follow the owner’s sharing settings', async ({browser, page, context, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.scannerCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  const visitor = await browser.newPage({baseURL, viewport:{width:390,height:844}});
  const otherMember = await browser.newPage({baseURL});
  try {
    await page.goto('/?view=friends');
    const handle = page.getByLabel('Public handle', {exact:true});
    const save = page.getByRole('button', {name:'Save handle'});
    const link = page.getByLabel('Public collection link', {exact:true});
    await page.getByRole('button', {name:'Make collection public'}).click();
    await expect(link).toHaveValue(/public=/);
    const tokenLink = await link.inputValue();
    await handle.fill('bad--hyphens');
    await save.click();
    await expect(handle).toHaveAttribute('aria-invalid', 'true');
    await expect(handle).toHaveValue('bad--hyphens');
    await expect(link).toHaveValue(tokenLink);
    await handle.fill('Warp-Shelf-17');
    await save.click();
    const canonical = new URL('/u/warp-shelf-17', baseURL).href;
    await expect(link).toHaveValue(canonical);
    await otherMember.context().addCookies([{name:'Starfleet.Session', value:fixture.sharingFriendCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
    await otherMember.goto('/?view=friends');
    const duplicate = otherMember.getByLabel('Public handle', {exact:true});
    await duplicate.fill('WARP-SHELF-17');
    await otherMember.getByRole('button', {name:'Save handle'}).click();
    await expect(otherMember.getByRole('alert')).toContainText('already taken');
    await expect(duplicate).toHaveValue('WARP-SHELF-17');
    await visitor.goto(canonical);
    const title = visitor.getByRole('heading', {name:'Bookstore reader’s collection', exact:true});
    const unavailable = visitor.getByRole('heading', {name:'Collection unavailable', exact:true});
    await expect(title).toBeVisible();
    await expect(visitor.locator('.cover-tile')).toHaveCount(1);
    await visitor.reload();
    await expect(title).toBeVisible();
    await visitor.getByRole('button', {name:'Book catalog', exact:true}).click();
    await expect(visitor.getByRole('heading', {name:'Book catalog', exact:true})).toBeVisible();
    await visitor.goBack();
    await expect(title).toBeVisible();
    await expect(visitor).toHaveURL(canonical);
    await handle.fill('shuttle-bay');
    await save.click();
    const renamed = new URL('/u/shuttle-bay', baseURL).href;
    await expect(link).toHaveValue(renamed);
    await visitor.reload();
    await expect(unavailable).toBeVisible();
    await visitor.goto(tokenLink);
    await expect(title).toBeVisible();
    await visitor.goto(renamed);
    await expect(title).toBeVisible();
    await page.getByRole('button', {name:'Turn off public sharing'}).click();
    await expect(link).toHaveCount(0);
    await page.reload();
    await expect(handle).toHaveValue('shuttle-bay');
    await visitor.reload();
    await expect(unavailable).toBeVisible();
    await visitor.goto(tokenLink);
    await expect(unavailable).toBeVisible();
    await page.getByRole('button', {name:'Make collection public'}).click();
    await expect(link).toHaveValue(renamed);
    await visitor.goto(renamed);
    await expect(title).toBeVisible();
    await page.getByRole('button', {name:'Clear handle'}).click();
    await expect(link).toHaveValue(/public=/);
    await visitor.reload();
    await expect(unavailable).toBeVisible();
    await visitor.goto(await link.inputValue());
    await expect(title).toBeVisible();
  } finally {
    await visitor.close();
    await otherMember.close();
  }
});

test('a reader signs in on a public shelf, sends a request, and the other member accepts from the reader’s shelf', async ({browser, context, page, baseURL}) => {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.sharingOwnerCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  const reader = await browser.newPage({baseURL, viewport:{width:390,height:844}});
  const nextOwner = await browser.newPage({baseURL});
  await nextOwner.context().addCookies([{name:'Starfleet.Session', value:fixture.sharingFriendCookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  const sent = [];
  reader.on('request', request => {
    if (new URL(request.url()).pathname === '/api/sharing/public-requests' && request.method() === 'POST') sent.push(request.postDataJSON());
  });
  try {
    await page.goto('/?view=friends');
    await page.getByRole('button', {name:'Make collection public'}).click();
    const publicLink = page.getByLabel('Public collection link', {exact:true});
    await expect(publicLink).toHaveValue(/public=/);
    const tokenUrl = await publicLink.inputValue();
    await page.getByLabel('Public handle', {exact:true}).fill('friend-at-the-library');
    await page.getByRole('button', {name:'Save handle'}).click();
    await expect(publicLink).toHaveValue(/\/u\/friend-at-the-library$/);
    const handleUrl = await publicLink.inputValue();

    await reader.goto(handleUrl);
    await reader.getByRole('button', {name:'Sign in to add friend'}).click();
    const login = reader.getByRole('dialog');
    await login.getByLabel('Email address').fill(fixture.loginEmail);
    await login.getByLabel('Password', {exact:true}).fill(fixture.loginPassword);
    await login.getByRole('button', {name:'Sign in', exact:true}).click();
    const action = reader.locator('#public-friendship');
    const add = action.getByRole('button', {name:'Add friend', exact:true});
    await expect(add).toBeVisible();
    await expect(reader).toHaveURL(handleUrl);
    expect(sent).toHaveLength(0);
    await page.getByLabel('Public handle', {exact:true}).fill('renamed-friend-shelf');
    await page.getByRole('button', {name:'Save handle'}).click();
    await expect(publicLink).toHaveValue(/\/u\/renamed-friend-shelf$/);
    const renamedUrl = await publicLink.inputValue();
    await nextOwner.goto('/?view=friends');
    await nextOwner.getByLabel('Public handle', {exact:true}).fill('friend-at-the-library');
    await nextOwner.getByRole('button', {name:'Save handle'}).click();
    await nextOwner.getByRole('button', {name:'Make collection public'}).click();
    const reassignedLink = nextOwner.getByLabel('Public collection link', {exact:true});
    await expect(reassignedLink).toHaveValue(handleUrl);
    await add.click();
    await expect(action).toContainText('Request sent');
    expect(sent).toEqual([{token:new URL(tokenUrl).searchParams.get('public')}]);
    await reader.goto(tokenUrl);
    await expect(action).toContainText('Request sent');
    await expect(add).toHaveCount(0);

    await Promise.all([page.waitForResponse(response => new URL(response.url()).pathname === '/api/sharing/public-friendship'), page.goto(renamedUrl)]);
    await expect(page.locator('#public-friendship')).toBeHidden();
    await reader.goto('/?view=friends');
    await reader.getByRole('button', {name:'Make collection public'}).click();
    const readerLink = reader.getByLabel('Public collection link', {exact:true});
    await expect(readerLink).toHaveValue(/public=/);
    await page.goto(await readerLink.inputValue());
    await page.getByRole('button', {name:'Accept request', exact:true}).click();
    await expect(page.locator('#public-friendship')).toContainText('Already friends');
    await reader.goto(renamedUrl);
    await expect(action).toContainText('Already friends');
    await expect(add).toHaveCount(0);
    await page.goto('/?view=friends');
    await page.getByRole('button', {name:'Turn off public sharing'}).click();
    await expect(publicLink).toHaveCount(0);
    await reader.reload();
    await expect(reader.getByRole('heading', {name:'Collection unavailable'})).toBeVisible();
    await expect(action).toBeHidden();
    await reader.goto(handleUrl);
    await expect(add).toBeVisible();
    await nextOwner.getByRole('button', {name:'Turn off public sharing'}).click();
    await expect(reassignedLink).toHaveCount(0);
    await add.click();
    await expect(reader.getByRole('heading', {name:'Collection unavailable'})).toBeVisible();
    await expect(action).toBeHidden();
  } finally {
    await reader.close();
    await nextOwner.close();
  }
});
