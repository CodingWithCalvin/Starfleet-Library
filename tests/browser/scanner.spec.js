import {selectAuthor} from './author-selection.js';
import {test, expect} from '@playwright/test';
import {readFileSync} from 'node:fs';
import {drawBookBarcode} from './fixtures/book-barcode.js';

const isbn = '9780671047238';
const isbn10 = '0-671-04723-X';
test.use({viewport: {width: 390, height: 844}});

async function signIn(context, account, baseURL) {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url)));
  await context.addCookies([{name: 'Starfleet.Session', value: fixture[account], url: baseURL, httpOnly: true, sameSite: 'Lax'}]);
}

async function denyCamera(page) {
  await page.addInitScript(() => Object.defineProperty(navigator, 'mediaDevices', {
    configurable: true, value: {getUserMedia: async () => { throw new DOMException('Permission denied', 'NotAllowedError'); }}
  }));
}

async function openScanner(page, view = 'collection') {
  await page.goto('/?view=' + view);
  await page.getByRole('button', {name: 'Scan barcode', exact: true}).click();
  return page.getByRole('dialog');
}

async function checkCode(dialog, code) {
  await dialog.getByLabel('ISBN or barcode', {exact: true}).fill(code);
  await dialog.getByRole('button', {name: 'Check code', exact: true}).click();
}

test('a denied camera keeps manual ISBN lookup available and preserves the shopping view', async ({page, context, baseURL}) => {
  await signIn(context, 'sharingOwnerCookie', baseURL);
  await denyCamera(page);
  await page.goto('/?view=collection');
  const search = page.getByRole('searchbox', {name: 'Search titles, authors or ISBNs'});
  await search.fill('different shelf filter');
  await page.getByRole('button', {name: 'Scan barcode', exact: true}).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByRole('button', {name: 'Retry camera'})).toBeVisible();
  await checkCode(dialog, isbn10);
  await expect(dialog).toContainText('You own this edition');
  await expect(dialog).toContainText('The Genesis Wave');
  await expect(dialog).toContainText('Paperback');
  await expect(dialog).toContainText('Owned ×2');
  await expect(dialog.getByRole('listitem').filter({hasText: /E-book/i})).toContainText('Wishlist ×1');
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  await dialog.getByRole('button', {name: 'Close scanner'}).click();
  await expect(search).toHaveValue('different shelf filter');
});

test('a wished-for paperback is distinguished from the owned ebook of the same work', async ({page, context, baseURL}) => {
  await signIn(context, 'scannerCookie', baseURL);
  await denyCamera(page);
  const dialog = await openScanner(page, 'guide');
  await checkCode(dialog, isbn);
  await expect(dialog).toContainText('This edition is on your wishlist');
  await expect(dialog).toContainText('Paperback');
  await expect(dialog.getByRole('listitem').filter({hasText: /E-book/i})).toContainText('Owned ×1');
  await expect(dialog).not.toContainText('You own this edition');
  await dialog.getByRole('button', {name: 'View edition'}).first().click();
  await expect(dialog.getByRole('heading', {name: 'Definition details'})).toBeVisible();
  await dialog.getByRole('button', {name: 'Close and return to the list'}).click();
  await expect(page.getByRole('heading', {name: 'Buying Guide', exact: true})).toBeVisible();
});

test('unknown ISBNs and non-ISBN retail barcodes offer separate next steps', async ({page, context, baseURL}) => {
  await signIn(context, 'scannerCookie', baseURL);
  await denyCamera(page);
  const dialog = await openScanner(page, 'wishlist');
  await checkCode(dialog, '9781234567897');
  await expect(dialog).toContainText('No approved edition found');
  await dialog.getByRole('button', {name: 'Submit this edition'}).click();
  await expect(page.getByRole('dialog').getByLabel('ISBN', {exact:true})).toHaveValue('9781234567897');
  page.once('dialog', prompt => prompt.accept());
  await page.getByRole('button', {name: 'Close and return to the list'}).click();
  await page.getByRole('button', {name: 'Scan barcode', exact:true}).click();
  await checkCode(dialog, '036000291452');
  await expect(dialog).toContainText('Retail barcode');
  await dialog.getByRole('button', {name: 'Search by title'}).click();
  await expect(dialog).not.toBeVisible();
  await expect(page.getByRole('searchbox', {name: 'Search titles, authors or ISBNs'})).toBeFocused();
});

test('public catalog scanning offers sign-in before making a personal ownership claim', async ({page}) => {
  await denyCamera(page);
  const dialog = await openScanner(page, 'catalog');
  await checkCode(dialog, isbn);
  await expect(dialog).toContainText('Approved edition found');
  await expect(dialog).not.toContainText('You own this edition');
  await expect(dialog.getByRole('button', {name: /Sign in/i})).toBeVisible();
});

test('a phone can read and operate the scanner in narrow portrait and short landscape', async ({page, context, baseURL}) => {
  await signIn(context, 'sharingOwnerCookie', baseURL);
  await page.addInitScript(() => Object.defineProperty(navigator, 'mediaDevices', {
    configurable: true, value: {getUserMedia: () => new Promise(() => {})}
  }));
  const portrait = {width:320, height:568};
  const landscape = {width:568, height:320};
  await page.setViewportSize(portrait);
  const dialog = await openScanner(page);
  const form = dialog.locator('form');
  await expect(dialog.locator('video')).toBeVisible();
  for (const size of [portrait, landscape]) {
    await page.setViewportSize(size);
    expect(await dialog.evaluate(element => {
      const box = element.getBoundingClientRect();
      return element.scrollWidth <= element.clientWidth + 1 &&
        box.left >= 0 && box.right <= innerWidth + 1 && box.top >= 0 && box.bottom <= innerHeight + 1;
    })).toBe(true);
    const input = await form.getByLabel('ISBN or barcode').boundingBox();
    const submit = await form.getByRole('button', {name:'Check code'}).boundingBox();
    expect(input.width).toBeGreaterThan(70);
    expect(input.x + input.width).toBeLessThanOrEqual(submit.x + 1);
    await form.getByRole('button', {name:'Check code'}).scrollIntoViewIfNeeded();
    await expect(form.getByRole('button', {name:'Check code'})).toBeInViewport();
  }
  await checkCode(dialog, isbn);
  await expect(dialog).toContainText('You own this edition');
  for (const size of [landscape, portrait]) {
    await page.setViewportSize(size);
    expect(await dialog.evaluate(element => element.scrollWidth <= element.clientWidth + 1)).toBe(true);
    const action = dialog.getByRole('button', {name:'Scan another'});
    await action.scrollIntoViewIfNeeded();
    await expect(action).toBeInViewport();
  }
  await dialog.getByRole('button', {name:'Close scanner'}).click();
  await expect(dialog).not.toBeVisible();
});

test('closing before camera permission arrives stops the eventual stream', async ({page}) => {
  await page.addInitScript(() => Object.defineProperty(navigator, 'mediaDevices', {
    configurable: true,
    value: {getUserMedia: () => new Promise(resolve => {
      window.grantTestCamera = () => resolve({getTracks: () => [{stop: () => { window.testCameraStopped = true; }}]});
    })}
  }));
  const dialog = await openScanner(page, 'catalog');
  await expect.poll(() => page.evaluate(() => typeof window.grantTestCamera)).toBe('function');
  await dialog.getByRole('button', {name: 'Close scanner'}).click();
  await page.evaluate(() => window.grantTestCamera());
  await expect.poll(() => page.evaluate(() => window.testCameraStopped)).toBe(true);
  await expect(dialog).not.toBeVisible();
});

test('the browser decodes comic barcode pixels and preserves the five-digit issue supplement', async ({page}) => {
  await page.addInitScript({content: 'window.drawTestBookBarcode = ' + drawBookBarcode.toString()});
  await page.goto('/?view=catalog');
  const result = await page.evaluate(async () => {
    const {decodeRetailFrame} = await import('/retail-decoder.js');
    const canvas = window.drawTestBookBarcode(document.createElement('canvas'), '012345000058', '00311');
    const frame = canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height);
    return decodeRetailFrame(frame);
  });
  expect(result).toEqual({value:'012345000058', format:'upc_a', supplement:'00311'});
});

async function useBarcodeCamera(page, code, supplement = '') {
  const canCapture = await page.evaluate(() => typeof HTMLCanvasElement.prototype.captureStream === 'function');
  test.skip(!canCapture, 'This WebKit port does not implement canvas video streams.');
  await page.addInitScript({content: 'window.drawTestBookBarcode = ' + drawBookBarcode.toString()});
  await page.addInitScript(({code, supplement}) => {
    Object.defineProperty(navigator, 'mediaDevices', {configurable: true, value: {
      getUserMedia: async () => {
        const barcode = window.drawTestBookBarcode(document.createElement('canvas'), code, supplement);
        const frame = document.createElement('canvas');
        frame.width = barcode.width;
        frame.height = barcode.height;
        const paint = frame.getContext('2d');
        const stream = frame.captureStream(12);
        const track = stream.getVideoTracks()[0];
        window.testBarcodeTrack = track;
        const timer = setInterval(() => {
          if (track.readyState === 'ended') clearInterval(timer);
          else paint.drawImage(barcode, 0, 0);
        }, 80);
        return stream;
      }
    }});
  }, {code, supplement});
}

test('a real video stream of barcode pixels finds the owned edition and releases the camera', async ({page, context, baseURL}) => {
  await signIn(context, 'sharingOwnerCookie', baseURL);
  await useBarcodeCamera(page, isbn);
  const dialog = await openScanner(page);
  await expect(dialog).toContainText('You own this edition', {timeout: 15000});
  await expect(dialog).toContainText('The Genesis Wave');
  await expect.poll(() => page.evaluate(() => window.testBarcodeTrack?.readyState)).toBe('ended');
});

async function openDraft(page, context, baseURL) {
  await signIn(context, 'scannerCookie', baseURL);
  await page.goto('/?view=catalog');
  await page.getByRole('button', {name:'Submit a book', exact:true}).click();
  return page.getByRole('dialog', {name:'Submit a book definition'});
}

test('scanning an ISBN fills the catalog draft and submits the chosen format for review', async ({page, context, baseURL}) => {
  const scanned = '9781234567880';
  await useBarcodeCamera(page, scanned);
  const draft = await openDraft(page, context, baseURL);
  await draft.getByLabel('Publisher', {exact:true}).fill('Pocket Books');
  await draft.getByRole('combobox', {name:'Format', exact:true}).selectOption({label:'Paperback'});
  await draft.getByRole('button', {name:'Scan barcode', exact:true}).click();
  await expect(draft.getByLabel('ISBN', {exact:true})).toHaveValue(scanned, {timeout:15000});
  await expect(draft.getByLabel('Title', {exact:true})).toHaveValue('Scanner digital');
  await expect(draft.getByText('Credit to match: Different author')).toBeVisible();
  await selectAuthor(draft, 'Different author');
  await expect.poll(() => page.evaluate(() => window.testBarcodeTrack?.readyState)).toBe('ended');
  await draft.getByLabel('Story / arc collection').selectOption('none');
  const [submitted] = await Promise.all([
    page.waitForResponse(r => r.url().endsWith('/api/proposals') && r.request().method() === 'POST'),
    draft.getByRole('button', {name:'Submit for review'}).click()
  ]);
  expect(submitted.ok()).toBe(true);
  expect(submitted.request().postDataJSON().metadata).toMatchObject({
    isbn:scanned, title:'Scanner digital', authors:'Different author', publisher:'Pocket Books', format:0
  });
});

test('an existing ISBN offers the approved edition and a return to the unfinished catalog draft', async ({page, context, baseURL}) => {
  await denyCamera(page);
  const draft = await openDraft(page, context, baseURL);
  const title = draft.getByLabel('Title', {exact:true});
  await title.fill('Unfinished catalog submission');
  const scan = draft.getByRole('button', {name:'Scan barcode', exact:true});
  const camera = page.locator('#book-scanner');
  await scan.click();
  await expect(camera.getByRole('button', {name:'Retry camera'})).toBeVisible();
  await camera.getByRole('button', {name:'Close scanner'}).click();
  await expect(scan).toBeFocused();
  await expect(title).toHaveValue('Unfinished catalog submission');
  await scan.click();
  await checkCode(camera, isbn10);
  await expect(camera).toContainText('The Genesis Wave');
  await expect(camera.getByRole('button', {name:'View edition'})).toBeVisible();
  await camera.getByRole('button', {name:'Back to draft'}).click();
  await expect(title).toHaveValue('Unfinished catalog submission');
  await expect(draft.getByLabel('ISBN', {exact:true})).toHaveValue('');
});

test('a scanned comic UPC and issue supplement populate the publisher identifier', async ({page, context, baseURL}) => {
  await useBarcodeCamera(page, '012345000058', '00311');
  const draft = await openDraft(page, context, baseURL);
  await draft.getByLabel('Title', {exact:true}).fill('Issue three');
  await draft.getByRole('button', {name:'Scan barcode', exact:true}).click();
  await expect(draft.getByLabel('Publisher / issue identifier')).toHaveValue('012345000058 00311', {timeout:15000});
  await expect(draft.getByLabel('ISBN', {exact:true})).toHaveValue('');
  await expect(draft.getByLabel('Title', {exact:true})).toHaveValue('Issue three');
});

test('a shared retail code can identify a different issue and a missing ISBN lookup leaves the draft editable', async ({page, context, baseURL}) => {
  await denyCamera(page);
  const draft = await openDraft(page, context, baseURL);
  const title = draft.getByLabel('Title', {exact:true});
  await title.fill('New issue in progress');
  const scan = draft.getByRole('button', {name:'Scan barcode', exact:true});
  const camera = page.locator('#book-scanner');
  await scan.click();
  await checkCode(camera, '012345678905');
  await expect(camera.getByRole('button', {name:'View edition'})).toHaveCount(2);
  await camera.getByRole('button', {name:'Use for a different issue'}).click();
  await expect(draft.getByLabel('Publisher / issue identifier')).toHaveValue('012345678905');
  await scan.click();
  await checkCode(camera, '9781234567866');
  await expect(draft.getByLabel('ISBN', {exact:true})).toHaveValue('9781234567866');
  await expect(draft.getByRole('alert')).toContainText(/no matching edition/i);
  await expect(title).toHaveValue('New issue in progress');
  await title.fill('Title from my copy');
  await expect(title).toHaveValue('Title from my copy');
});
