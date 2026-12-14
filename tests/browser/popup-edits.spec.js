import {expect, test} from '@playwright/test';
import {readFileSync} from 'node:fs';

async function signIn(context, baseURL) {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  return fixture;
}

async function discardPrompt(page, action, discard) {
  const handled = page.waitForEvent('dialog').then(async prompt => {
    expect(prompt.type()).toBe('confirm');
    expect(prompt.message()).toBe('Discard your unsaved changes?');
    await (discard ? prompt.accept() : prompt.dismiss());
  });
  await Promise.all([handled, action()]);
}

test('a changed definition can be kept, reverted or discarded', async ({page, context, baseURL}) => {
  await signIn(context,baseURL);
  await page.goto('/?view=catalog');
  const submit = page.getByRole('button',{name:'Submit a book', exact:true});
  await submit.click();
  const form = page.locator('#definition-form');
  const title = form.getByLabel('Title',{exact:true});
  const close = page.getByRole('button',{name:'Close and return to the list'});
  await title.fill('Keep this draft');
  await discardPrompt(page,()=>close.click(),false);
  await expect(title).toHaveValue('Keep this draft');
  await discardPrompt(page,()=>page.keyboard.press('Escape'),false);
  await expect(title).toHaveValue('Keep this draft');
  await title.fill('');
  await close.click();
  await expect(form).toBeHidden();
  await submit.click();
  await title.fill('Discard this draft');
  await discardPrompt(page,()=>page.keyboard.press('Escape'),true);
  await expect(form).toBeHidden();
  await submit.click();
  await expect(title).toHaveValue('');
});

test('browser Back preserves the draft when staying and navigates when discarding', async ({page, context, baseURL}) => {
  await signIn(context,baseURL);
  await page.goto('/?view=catalog');
  await page.getByRole('button',{name:'Buying Guide',exact:true}).click();
  await page.getByRole('button',{name:'Wishlist',exact:true}).click();
  await page.getByRole('button',{name:'Submit a book',exact:true}).click();
  const title = page.locator('#definition-form').getByLabel('Title',{exact:true});
  await title.fill('Still editing');
  await discardPrompt(page,()=>page.evaluate(()=>history.back()),false);
  await expect(page).toHaveURL(/view=wishlist/);
  await expect(title).toHaveValue('Still editing');
  await discardPrompt(page,()=>page.evaluate(()=>history.back()),true);
  await expect(page).toHaveURL(/view=guide/);
  await expect(page.getByRole('button',{name:'Shopping List',exact:true})).toHaveAttribute('aria-pressed','true');
  await expect(title).toBeHidden();
  await page.goForward();
  await expect(page.getByRole('button',{name:'Wishlist',exact:true})).toHaveAttribute('aria-pressed','true');
});

test('report validation and failed saves retain edits, successful save closes cleanly', async ({page, context, baseURL}) => {
  const {editionId}=await signIn(context,baseURL);
  await page.goto('/?view=catalog&definition='+editionId);
  const dialog=page.getByRole('dialog');
  await dialog.getByRole('button',{name:'Report a problem'}).click();
  const reason=dialog.getByLabel('Reason');
  await reason.fill('Please check the numbering.');
  let finishRequest;
  const pending = new Promise(resolve=>{ finishRequest = resolve; });
  await page.route('**/api/reports',async route=>{
    await pending;
    await route.fulfill({status:422,json:{field:'reason',error:'Please provide more detail.'}});
  });
  await dialog.getByRole('button',{name:'Save decision'}).click();
  await expect(dialog.getByRole('status')).toHaveText('Saving changes…');
  await page.keyboard.press('Escape');
  await expect(dialog).toBeVisible();
  finishRequest();
  await expect(dialog.getByText('Please provide more detail.')).toBeVisible();
  await expect(reason).toBeFocused();
  await discardPrompt(page,()=>page.keyboard.press('Escape'),false);
  await expect(reason).toHaveValue('Please check the numbering.');
  await page.route('**/api/reports',route=>route.fulfill({status:204}));
  await dialog.getByRole('button',{name:'Save decision'}).click();
  await expect(dialog.getByRole('heading',{name:'Report submitted'})).toBeVisible();
  await dialog.getByRole('button',{name:'Close and return to the list'}).click();
  await expect(dialog).toBeHidden();
});

test('removing existing cover artwork protects the revision on Back to definition and refresh', async ({page, context, baseURL}) => {
  const {editionId} = await signIn(context, baseURL);
  await page.route('**/api/catalog/'+editionId, async route=>{
    const response = await route.fetch();
    const edition = await response.json();
    edition.metadata.coverAssetId = 'a'.repeat(64);
    await route.fulfill({json:edition});
  });
  await page.goto('/?view=catalog&definition='+editionId);
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('button',{name:'Propose correction'}).click();
  const wouldUnload = () => page.evaluate(()=>window.dispatchEvent(new Event('beforeunload',{cancelable:true})));
  expect(await wouldUnload()).toBe(true);
  await dialog.getByRole('button',{name:'Remove cover'}).click();
  expect(await wouldUnload()).toBe(false);
  const back = dialog.getByRole('button',{name:'Back to definition'});
  await discardPrompt(page,()=>back.click(),false);
  await expect(dialog.getByRole('heading',{name:'Propose a definition revision'})).toBeVisible();
  await discardPrompt(page,()=>back.click(),true);
  await expect(dialog.getByRole('heading',{name:'Definition details'})).toBeVisible();
  expect(await wouldUnload()).toBe(true);
});
