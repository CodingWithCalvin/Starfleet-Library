import {expect, test} from '@playwright/test';

const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aC5kAAAAASUVORK5CYII=', 'base64');
const covers = [
  {source:'Open Library',matchType:'title',title:'A Time to Heal',authors:'A. Writer',year:1999},
  {source:'Open Library',matchType:'titleAuthor',title:'A Time to Heal: An Alternate Printing',authors:'David Mack',year:2004},
  {source:'Simon & Schuster',matchType:'isbn'}
].map((cover,index) => ({...cover,id:'test-cover-' + index,width:600 + index,height:900 + index}));

function luminance(color) {
  const rgb = color.match(/\d+(\.\d+)?/g).slice(0,3).map(value => Number(value) / 255);
  const linear = rgb.map(c => c <= .04045 ? c / 12.92 : ((c + .055) / 1.055) ** 2.4);
  return linear[0] * .2126 + linear[1] * .7152 + linear[2] * .0722;
}

for (const device of [
  {name:'desktop',viewport:{width:1280,height:900},touch:false,theme:'light'},
  {name:'phone',viewport:{width:375,height:812},touch:true,theme:'dark'}
]) {
  test.describe(device.name, () => {
    test.use({
      viewport:device.viewport, hasTouch:device.touch, colorScheme:device.theme,
      isMobile:async ({browserName}, use) => use(device.touch && browserName !== 'firefox')
    });

    test('cover tools fit the form, open a file chooser and show a readable choice grid', async ({page}) => {
      await page.route('**/api/account', route => route.fulfill({json:{member:{id:'reader',displayName:'Reader',hasPassword:true}}}));
      await page.route('**/api/catalog?*', route => route.fulfill({json:{total:0,editions:[]}}));
      await page.route('**/api/collection', route => route.fulfill({json:{copies:[],editions:[],withdrawn:[]}}));
      await page.route('**/api/covers', route => route.fulfill({json:{id:'test-cover-upload'}}));
      await page.route('**/api/covers/test-cover-*', route => route.fulfill({contentType:'image/png',body:png}));
      await page.route('**/api/covers/choices', route => route.fulfill({json:{covers,incomplete:false}}));
      await page.goto('/?view=catalog');
      await expect(page.locator('html')).toHaveAttribute('data-theme',device.theme);
      await page.getByRole('button', {name:'Submit a book',exact:true}).click();
      const dialog = page.getByRole('dialog');
      await dialog.getByLabel('ISBN', {exact:true}).fill('9780743499446');
      const artwork = dialog.getByRole('group', {name:'Cover artwork'});
      const upload = artwork.getByLabel('Upload cover');
      await expect(upload).toHaveAccessibleDescription(/JPEG, PNG or WebP, up to 5 MB/);
      const [chooser] = await Promise.all([page.waitForEvent('filechooser'), upload.click()]);
      const filename = 'Starfleet-'.repeat(16) + 'front.png';
      await chooser.setFiles({name:filename, mimeType:'image/png', buffer:png});
      await expect(artwork.locator('#cover-preview img')).toHaveAttribute('src','/api/covers/test-cover-upload');
      expect(await upload.evaluate(input => input.files[0].name)).toBe(filename);
      const lookup = artwork.getByRole('button', {name:'Find Covers',exact:true});
      await expect(artwork.locator('.cover-tools button')).toHaveCount(2);
      await lookup.click();
      const choices = artwork.getByRole('region', {name:'Cover choices',exact:true});
      await expect(choices.getByText('3 covers found. Choose a cover to use.')).toBeFocused();
      const buttons = choices.getByRole('button', {name:/^Use cover /});
      await expect(buttons).toHaveCount(covers.length);
      await expect(artwork.locator('#cover-preview img')).toHaveAttribute('src','/api/covers/test-cover-upload');
      const publisherChoice = choices.getByRole('button', {name:/Simon & Schuster/});
      await expect(publisherChoice).toHaveAccessibleName(/Simon & Schuster.*602 × 902 px/);
      await expect.poll(() => buttons.locator('img').evaluateAll(images => images.every(image => image.naturalWidth > 0))).toBe(true);

      const geometry = await artwork.evaluate(panel => {
        const rect = element => element.getBoundingClientRect();
        const file = panel.querySelector('input[type=file]');
        const hint = rect(panel.querySelector('#cover-file-hint'));
        const tools = [...panel.querySelectorAll('.cover-tools button')].map(rect);
        const cards = [...panel.querySelectorAll('.isbn-cover-grid button')].map(rect);
        const bounds = rect(panel);
        const fileStyle = getComputedStyle(file), selector = getComputedStyle(file,'::file-selector-button');
        return {
          fileWidth:rect(file).width, fileColor:fileStyle.color, buttonColor:selector.color,
          buttonBackground:selector.backgroundColor, fileBackground:fileStyle.backgroundColor,
          fits:[rect(file),...tools,...cards].every(box => box.left >= bounds.left - 1 && box.right <= bounds.right + 1),
          ordered:rect(file).bottom <= hint.top + 1 && hint.bottom <= tools[0].top + 1 &&
            Math.max(...tools.map(box => box.bottom)) <= cards[0].top,
          height:Math.min(...tools.map(box => box.height)),
          buttonsWide:Math.max(...tools.map(box => box.width)),
          actionRows:new Set(tools.map(box => Math.round(box.top))).size,
          columns:new Set(cards.map(box => Math.round(box.left))).size,
          dialogOverflow:panel.closest('dialog').scrollWidth - panel.closest('dialog').clientWidth
        };
      });
      expect(geometry.fits).toBe(true);
      expect(geometry.ordered).toBe(true);
      expect(geometry.dialogOverflow).toBeLessThanOrEqual(1);
      expect(geometry.fileWidth).toBeLessThan(430);
      expect(geometry.buttonsWide).toBeLessThan(200);
      expect(geometry.height).toBeGreaterThanOrEqual(device.touch ? 40 : 32);
      expect(geometry.actionRows).toBe(1);
      expect(geometry.columns).toBe(device.touch ? 2 : 3);
      expect(geometry.buttonColor).toBe(geometry.fileColor);
      expect(geometry.buttonBackground).not.toBe(geometry.fileBackground);
      const colors = [geometry.buttonColor,geometry.buttonBackground].map(luminance);
      expect((Math.max(...colors) + .05) / (Math.min(...colors) + .05)).toBeGreaterThanOrEqual(4.5);

      if (device.touch) {
        await page.setViewportSize({width:320,height:device.viewport.height});
        const series = dialog.getByRole('combobox', {name:'Series',exact:true});
        await series.selectOption({label:'Department of Temporal Investigations'});
        const widths = await series.evaluate(select => ({
          field:select.getBoundingClientRect().width,
          form:select.form.getBoundingClientRect().width,
          overflow:select.closest('dialog').scrollWidth - select.closest('dialog').clientWidth
        }));
        expect(widths.field, 'The Series field must fit the phone form with a long option selected').toBeLessThanOrEqual(widths.form + 1);
        expect(widths.overflow, 'The definition dialog should scroll vertically only').toBeLessThanOrEqual(1);

        const publication = dialog.getByRole('combobox', {name:'Publication type',exact:true});
        await publication.selectOption({label:'Other licensed publication'});
        const layout = await publication.evaluate(select => {
          // Exercise wider system font metrics even when the host's default font is narrow.
          select.style.fontFamily = 'monospace';
          select.style.fontSize = '18px';
          const field = select.getBoundingClientRect(), form = select.form.getBoundingClientRect();
          const dialog = select.closest('dialog');
          return {right:field.right, formRight:form.right, overflow:dialog.scrollWidth-dialog.clientWidth};
        });
        expect(layout.right, 'The publication picker must stay within the form').toBeLessThanOrEqual(layout.formRight + 1);
        expect(layout.overflow).toBeLessThanOrEqual(1);
      }

      await publisherChoice.click();
      await expect(choices).toBeHidden();
      await expect(lookup).toBeFocused();
      await expect(artwork.locator('#cover-preview img')).toHaveAttribute('src','/api/covers/test-cover-2');
      await expect(upload).toHaveValue('');
    });
  });
}
