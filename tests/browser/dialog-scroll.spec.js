import {expect, test} from '@playwright/test';
import {readFileSync} from 'node:fs';

async function openBookHalfwayDown(page, baseURL) {
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  await page.context().addCookies([{name:'Starfleet.Session', value:fixture.cookie, url:baseURL, httpOnly:true, sameSite:'Lax'}]);
  const editions = Array.from({length:100}, (_, index) => ({
    id:'edition-' + index, workId:'work-' + index, version:1,
    metadata:{title:'Survey ' + String(index).padStart(3,'0'), authors:'Trek Author', publisher:'Pocket Books', series:1, kind:0, publicationType:0, format:0}
  }));
  await page.route('**/api/catalog?*', route => route.fulfill({json:{editions, total:editions.length}}));
  await page.goto('/?view=catalog');
  await page.getByRole('combobox', {name:'Layout'}).selectOption('table');
  const book = page.getByRole('button', {name:'Survey 050', exact:true});
  await book.evaluate(el => el.scrollIntoView({block:'center'}));
  const before = await page.evaluate(() => scrollY);
  expect(before).toBeGreaterThan(500);
  const originalTop = await book.evaluate(el => el.getBoundingClientRect().top);
  await book.click();
  await expect(page.getByRole('dialog')).toHaveAccessibleName('Survey 050');
  return {before, originalTop, book};
}

async function settleScrolling(page) {
  // Input and scrolling run on different threads. Observe several paints after the gesture.
  await page.evaluate(() => new Promise(resolve => {
    let frames = 0;
    const next = () => ++frames >= 12 ? resolve() : requestAnimationFrame(next);
    requestAnimationFrame(next);
  }));
}

test('wheel and keyboard stay in the active dialog and closing restores the catalog position', async ({page, baseURL}) => {
  await page.setViewportSize({width:1200,height:700});
  const {before, originalTop, book} = await openBookHalfwayDown(page, baseURL);
  const position = () => book.evaluate(el => el.getBoundingClientRect().top);
  async function wheelOnBackdrop() {
    await page.mouse.move(5,5);
    await page.mouse.wheel(0,520);
    await settleScrolling(page);
    expect(await position()).toBeCloseTo(originalTop,0);
  }
  await wheelOnBackdrop();

  // This replaces the book details inside the same native dialog.
  await page.getByRole('button', {name:'Submit another format'}).click();
  const form = page.locator('#dialog');
  await expect(form.getByRole('button', {name:'Scan barcode'})).toBeVisible();
  await form.getByRole('button', {name:'Scan barcode'}).click();
  const scanner = page.getByRole('dialog', {name:'Scan book for catalog'});
  await expect(scanner).toBeVisible();
  await wheelOnBackdrop();
  await page.keyboard.press('PageDown');
  await settleScrolling(page);
  expect(await position()).toBeCloseTo(originalTop,0);
  await page.keyboard.press('Escape');
  await expect(scanner).toBeHidden();
  await expect(form).toBeVisible();
  await wheelOnBackdrop();

  const box = await form.boundingBox();
  const innerScroll = () => form.evaluate(el => el.scrollTop);
  await form.evaluate(el => { el.scrollTop = 0; });
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.wheel(0,350);
  await expect.poll(innerScroll).toBeGreaterThan(60);
  await form.evaluate(el => { el.scrollTop = el.scrollHeight; });
  await page.mouse.wheel(0,550);
  await settleScrolling(page);
  expect(await position()).toBeCloseTo(originalTop,0);
  await form.getByRole('button', {name:'Close and return to the list'}).click();
  await expect(form).toBeHidden();
  await expect.poll(() => page.evaluate(() => scrollY)).toBe(before);
  await page.mouse.move(5,5);
  await page.mouse.wheel(0,400);
  await expect.poll(() => page.evaluate(() => scrollY)).toBeGreaterThan(before + 50);
});

test.describe('phone touch scrolling', () => {
  test.use({
    viewport:{width:390,height:750}, hasTouch:true,
    isMobile: async ({browserName}, use) => use(browserName !== 'firefox')
  });

  test('tapping through the scanner keeps the draft and shelf positions', async ({page, baseURL}) => {
    const {before, originalTop, book} = await openBookHalfwayDown(page, baseURL);
    await page.getByRole('button', {name:'Submit another format'}).tap();
    const draft = page.locator('#dialog');
    const scan = draft.getByRole('button', {name:'Scan barcode'});
    await scan.tap();
    const scanner = page.getByRole('dialog', {name:'Scan book for catalog'});
    await scanner.getByRole('button', {name:'Close scanner'}).tap();
    await expect(scanner).toBeHidden();
    await expect(draft).toBeVisible();
    await draft.getByRole('button', {name:'Submit for review'}).focus();
    await expect.poll(() => draft.evaluate(el => el.scrollTop)).toBeGreaterThan(100);
    expect(await book.evaluate(el => el.getBoundingClientRect().top)).toBeCloseTo(originalTop,0);
    await draft.getByRole('button', {name:'Close and return to the list'}).tap();
    await expect(draft).toBeHidden();
    await expect.poll(() => page.evaluate(() => scrollY)).toBe(before);
  });

  test('a backdrop swipe leaves the shelf still and a swipe inside scrolls a long form', async ({page, context, browserName, baseURL}) => {
    test.skip(browserName !== 'chromium','Trusted swipe input is available through Chromium CDP.');
    const session = await context.newCDPSession(page);
    async function swipeUp(x,y) {
      await session.send('Input.dispatchTouchEvent',{type:'touchStart',touchPoints:[{x,y}]});
      for (let i=1; i<=10; i++) {
        await session.send('Input.dispatchTouchEvent',{type:'touchMove',touchPoints:[{x,y:y-i*14}]});
        await page.evaluate(() => new Promise(resolve => requestAnimationFrame(resolve)));
      }
      await session.send('Input.dispatchTouchEvent',{type:'touchEnd',touchPoints:[]});
      await settleScrolling(page);
    }
    const {before, originalTop, book} = await openBookHalfwayDown(page, baseURL);
    await page.getByRole('button', {name:'Submit another format'}).tap();
    const form = page.getByRole('dialog');
    const top = () => form.evaluate(el => el.scrollTop);
    await form.evaluate(el => { el.scrollTop = 0; });
    await swipeUp(4,450);
    expect(await book.evaluate(el => el.getBoundingClientRect().top)).toBeCloseTo(originalTop,0);
    await swipeUp(195,500);
    await expect.poll(top).toBeGreaterThan(50);
    await form.getByRole('button',{name:'Close and return to the list'}).tap();
    await expect(form).toBeHidden();
    await expect.poll(() => page.evaluate(() => scrollY)).toBe(before);
    await swipeUp(195,500);
    await expect.poll(() => page.evaluate(() => scrollY)).toBeGreaterThan(before + 50);
  });
});
