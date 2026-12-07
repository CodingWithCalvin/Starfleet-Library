import {expect, test} from '@playwright/test';
import {createServer} from 'node:http';
import {readFileSync} from 'node:fs';
import {once} from 'node:events';

test('catalog covers render on the library and cannot be embedded on another origin', async ({page, browser}) => {
  await page.goto('/?view=catalog');
  await page.getByRole('combobox', {name:'Layout', exact:true}).selectOption('covers');
  const fixture = JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url), 'utf8'));
  const cover = page.locator(`.cover-tile img[src="/api/covers/${fixture.coverId}"]`).first();
  await cover.scrollIntoViewIfNeeded();
  await expect.poll(() => cover.evaluate(image => image.complete && image.naturalWidth > 0)).toBe(true);
  const coverUrl = await cover.evaluate(image => image.currentSrc);

  const otherSite = createServer((request, response) => {
    const policy = request.url === '/no-referrer' ? 'no-referrer' : 'strict-origin-when-cross-origin';
    response.writeHead(200, {'Content-Type':'text/html', 'Referrer-Policy':policy});
    response.end(`<!doctype html><title>External test page</title><img src="${coverUrl}" alt="Book cover">`);
  });
  otherSite.listen(0, '127.0.0.1');
  await once(otherSite, 'listening');
  try {
    for (const path of ['/standard', '/no-referrer']) {
      const externalPage = await browser.newPage();
      try {
        const pageUrl = `http://127.0.0.1:${otherSite.address().port}${path}`;
        expect(new URL(pageUrl).origin).not.toBe(new URL(coverUrl).origin);
        const [request] = await Promise.all([
          externalPage.waitForRequest(req => req.url() === coverUrl && req.resourceType() === 'image'),
          externalPage.goto(pageUrl)
        ]);
        if (path === '/no-referrer') expect(await request.headerValue('referer') ?? '').toBe('');
        const image = externalPage.getByRole('img', {name:'Book cover'});
        await expect(image).toHaveJSProperty('complete', true);
        await expect(image).toHaveJSProperty('naturalWidth', 0);
      } finally {
        await externalPage.close();
      }
    }
  } finally {
    await new Promise(resolve => otherSite.close(resolve));
  }
});
