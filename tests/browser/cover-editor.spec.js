import {test, expect} from '@playwright/test';
import {readFileSync} from 'node:fs';

async function catalog({page, context, baseURL}) {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await context.addCookies([{name:'Starfleet.Session', value:fixture.cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  await page.goto('/?view=catalog');
  return fixture;
}

// A two-color scan makes rotation, edge trims, and tonal adjustments independently observable.
async function upload(page) {
  const data = await page.evaluate(() => {
    const canvas = document.createElement('canvas');
    canvas.width = 120;
    canvas.height = 180;
    const ctx = canvas.getContext('2d');
    ctx.fillStyle = '#a03020';
    ctx.fillRect(0,0,120,90);
    ctx.fillStyle = '#2040c0';
    ctx.fillRect(0,90,120,90);
    return canvas.toDataURL().split(',')[1];
  });
  await page.locator('#cover-file').setInputFiles({name:'scan.png', mimeType:'image/png', buffer:Buffer.from(data,'base64')});
  await expect(page.locator('#cover-preview small')).toHaveText('120 × 180 px');
}

async function sample(locator, x, y) {
  await expect.poll(() => locator.evaluate(el => el instanceof HTMLCanvasElement || el.naturalWidth > 0)).toBe(true);
  return locator.evaluate((element, [x,y]) => {
    const ctx = document.createElement('canvas').getContext('2d');
    ctx.drawImage(element, -x, -y);
    return [...ctx.getImageData(0,0,1,1).data];
  }, [x,y]);
}

test('rotate and crop an upload, then apply to the draft without submitting the book', async ({page,context,baseURL}) => {
  await catalog({page,context,baseURL});
  await page.getByRole('button',{name:'Submit a book',exact:true}).click();
  await page.getByLabel('Title',{exact:true}).fill('My draft title');
  await upload(page);
  const preview = page.locator('#cover-preview img');
  const original = await preview.getAttribute('src');
  const posts = [];
  page.on('request', request => { if (request.method() === 'POST') posts.push(new URL(request.url()).pathname); });
  const editor = page.getByRole('dialog',{name:'Edit cover'});
  const edit = page.locator('#edit-cover');
  await edit.click();
  await editor.getByRole('button',{name:'Rotate left'}).click();
  await expect(editor).toContainText('180 × 120 px');
  await editor.getByRole('button',{name:'Crop'}).click();
  await editor.getByRole('slider',{name:'Top'}).press('ArrowRight');
  await expect(editor).toContainText('180 × 119 px');
  await editor.getByRole('button',{name:'Rotate right'}).click();
  await expect(editor).toContainText('119 × 180 px');
  await expect(editor.getByRole('slider',{name:'Right'})).toHaveValue('1');
  await editor.getByRole('button',{name:'Reset'}).click();
  await expect(editor).toContainText('120 × 180 px');
  await expect(editor.getByRole('button',{name:'Apply changes'})).toBeDisabled();
  await editor.getByRole('button',{name:'Cancel'}).click();
  await expect(preview).toHaveAttribute('src',original);
  await expect(page.getByLabel('Title',{exact:true})).toHaveValue('My draft title');
  expect(posts).toEqual([]);
  await edit.click();
  await editor.getByRole('button',{name:'Rotate right'}).click();
  await editor.getByRole('button',{name:'Crop'}).click();
  await editor.getByRole('slider',{name:'Left'}).press('ArrowRight');
  await editor.getByRole('button',{name:'Apply changes'}).click();
  await expect(editor).toHaveCount(0);
  await expect(preview).not.toHaveAttribute('src',original);
  await expect(page.locator('#cover-preview small')).toHaveText('Edited cover · 179 × 120 px');
  expect((await sample(preview,20,40))[2]).toBeGreaterThan(170);
  expect((await sample(preview,140,40))[0]).toBeGreaterThan(140);
  expect(posts).toEqual(['/api/covers']);
  await page.locator('#remove-cover').click();
  await expect(edit).toBeHidden();
});

test('mobile cover adjustments preview, survive a failed upload and save at full resolution', async ({page,context,baseURL}) => {
  await page.setViewportSize({width:375,height:740});
  await catalog({page,context,baseURL});
  await page.getByRole('button',{name:'Submit a book',exact:true}).click();
  await upload(page);
  const preview = page.locator('#cover-preview img');
  const original = await preview.getAttribute('src');
  await page.locator('#edit-cover').click();
  const editor = page.getByRole('dialog',{name:'Edit cover'});
  const canvas = editor.locator('canvas');
  await editor.getByRole('slider',{name:'Straighten'}).press('End');
  await expect(editor).toContainText('88 × 132 px');
  await expect.poll(() => sample(canvas,1,1)).toEqual([expect.any(Number),expect.any(Number),expect.any(Number),255]);
  await editor.getByRole('button',{name:'Reset'}).click();
  await editor.getByRole('slider',{name:'Saturation'}).press('Home');
  await editor.getByRole('slider',{name:'Brightness'}).press('End');
  await editor.getByRole('slider',{name:'Contrast'}).press('Home');
  await expect.poll(async () => (await sample(canvas,30,30))[0]).toBeGreaterThan(190);
  const expected = await sample(canvas,30,30);
  expect(expected[0]).toBe(expected[2]);
  expect(await editor.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true);
  await expect(editor.getByRole('button',{name:'Apply changes'})).toBeInViewport({ratio:1});
  const save = editor.getByRole('button',{name:'Apply changes'});
  await page.route('**/api/covers?editOf=*', route => route.fulfill({status:413,json:{error:'Choose a smaller cover.'}}),{times:1});
  await save.click();
  await expect(editor.getByRole('alert')).toHaveText('Choose a smaller cover.');
  await expect(preview).toHaveAttribute('src',original);
  await expect(editor.getByRole('slider',{name:'Brightness'})).toHaveValue('50');
  await save.click();
  await expect(editor).toHaveCount(0);
  await expect(page.locator('#cover-preview small')).toHaveText('Edited cover · 120 × 180 px');
  const actual = await sample(preview,30,30);
  expect(Math.abs(actual[0]-expected[0])).toBeLessThan(5);
  expect(Math.abs(actual[0]-actual[2])).toBeLessThan(3);
});

test('published artwork stays unchanged until the revised definition is reviewed', async ({page,context,baseURL}) => {
  const {editionId} = await catalog({page,context,baseURL});
  const current = async () => (await (await page.request.get('/api/catalog/'+editionId)).json()).metadata;
  const original = await current();
  await page.getByRole('searchbox').fill(original.isbn);
  await page.locator(`[data-edition="${editionId}"]`).click();
  const editor = page.getByRole('dialog',{name:'Edit cover'});
  await page.getByRole('button',{name:'Edit cover',exact:true}).click();
  await editor.getByRole('button',{name:'Rotate left'}).click();
  await page.keyboard.press('Escape');
  await expect(editor).toHaveCount(0);
  await expect(page.locator('#cover-preview img')).toHaveAttribute('src','/api/covers/'+original.coverAssetId);
  await page.locator('#edit-cover').click();
  await editor.getByRole('button',{name:'Rotate left'}).click();
  await editor.getByRole('button',{name:'Apply changes'}).click();
  await expect(editor).toHaveCount(0);
  const editedId = (await page.locator('#cover-preview img').getAttribute('src')).split('/').pop();
  expect(editedId).not.toBe(original.coverAssetId);
  let submitted;
  await page.route('**/api/proposals', route => {
    submitted = route.request().postDataJSON();
    return route.fulfill({status:204});
  });
  await page.getByRole('button',{name:'Submit for review'}).click();
  await expect.poll(() => submitted?.metadata.coverAssetId).toBe(editedId);
  expect(submitted.editionId).toBe(editionId);
  expect((await current()).coverAssetId).toBe(original.coverAssetId);
});
