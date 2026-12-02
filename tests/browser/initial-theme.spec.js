import {expect, test} from '@playwright/test';

const palette = {
  light: {background: 'rgb(245, 245, 242)', surface: 'rgb(255, 255, 255)', chrome: '#f5f5f2'},
  dark: {background: 'rgb(13, 21, 34)', surface: 'rgb(21, 33, 52)', chrome: '#0d1522'}
};

async function expectThemeBeforeApp(page, navigate, scheme) {
  let holdApp;
  const intercepted = new Promise(resolve => { holdApp = resolve; });
  await page.route(url => url.pathname === '/app.js', holdApp, {times: 1});
  await navigate();
  const appRequest = await intercepted;
  try {
    const {background, surface, chrome} = palette[scheme];
    await expect(page.locator('html')).toHaveCSS('background-color', background);
    await expect(page.locator('body')).toHaveCSS('background-color', background);
    await expect(page.getByRole('banner')).toHaveCSS('background-color', surface);
    await expect(page.getByRole('navigation')).toHaveCSS('background-color', surface);
    await expect(page.locator('html')).toHaveCSS('color-scheme', scheme);
    await expect(page.locator('meta[name="color-scheme"]')).toHaveAttribute('content', scheme);
    await expect(page.locator('meta[name="theme-color"]')).toHaveAttribute('content', chrome);
  } finally {
    await appRequest.continue();
  }
}

for (const [saved, system] of [['dark', 'light'], ['light', 'dark']]) {
  test(`a saved ${saved} appearance is painted on reload with a ${system} system`, async ({page}) => {
    await page.emulateMedia({colorScheme: system});
    await page.goto('/?view=catalog');
    await expect(page.locator('.cover-tile').first()).toBeVisible();
    await page.getByRole('banner').getByRole('button', {name:'Preferences'}).click();
    const appearance = page.getByLabel('Appearance');
    await appearance.selectOption(saved);

    await expectThemeBeforeApp(page, () => page.reload({waitUntil: 'commit'}), saved);
    await expect(appearance).toHaveValue(saved);
  });
}

test('a first visit paints the system theme before the app loads', async ({page}) => {
  await page.emulateMedia({colorScheme: 'dark'});
  await expectThemeBeforeApp(page, () => page.goto('/', {waitUntil: 'commit'}), 'dark');
  await expect(page.locator('.cover-tile').first()).toBeVisible();
  await page.getByRole('banner').getByRole('button', {name:'Preferences'}).click();
  await expect(page.getByLabel('Appearance')).toHaveValue('system');
  await page.emulateMedia({colorScheme: 'light'});
  await expect(page.locator('body')).toHaveCSS('background-color', palette.light.background);
});

test('appearance follows the system and can be changed when storage is unavailable', async ({page}) => {
  await page.addInitScript(() => {
    Object.defineProperty(window, 'localStorage', {get() { throw new DOMException('Storage is blocked', 'SecurityError'); }});
  });
  await page.emulateMedia({colorScheme:'dark'});
  await expectThemeBeforeApp(page, () => page.goto('/', {waitUntil:'commit'}), 'dark');
  await page.getByRole('banner').getByRole('button', {name:'Preferences'}).click();
  await page.getByLabel('Appearance').selectOption('light');
  await expect(page.locator('body')).toHaveCSS('background-color', palette.light.background);
});
