import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import test from 'node:test';
import {drawBookBarcode} from './browser/fixtures/book-barcode.js';
import {decodeRetailFrame} from '../src/StarfleetLibrary.Server/wwwroot/retail-decoder.js';
import {prepareZXingModule} from '../src/StarfleetLibrary.Server/wwwroot/vendor/zxing-3.1.8/reader/index.js';

const wasm = new URL('../src/StarfleetLibrary.Server/wwwroot/vendor/zxing-3.1.8/zxing_reader.wasm', import.meta.url);
prepareZXingModule({overrides: {wasmBinary: await readFile(wasm)}});

function barcodePixels(value, supplement, format) {
  const image = {
    getContext() {
      image.data = new Uint8ClampedArray(image.width * image.height * 4);
      return {
        fillRect(x, y, width, height) {
          const color = this.fillStyle === '#fff' ? 255 : 0;
          for (let row = y; row < y + height; row++) {
            const start = (row * image.width + x) * 4;
            image.data.fill(color, start, start + width * 4);
            for (let alpha = start + 3; alpha < start + width * 4; alpha += 4) image.data[alpha] = 255;
          }
        },
      };
    },
  };
  return drawBookBarcode(image, value, supplement, format);
}

for (const [value, format, supplement] of [
  ['9780671047238', 'ean_13'], ['9780671047238', 'ean_13', '51999'],
  ['012345000058', 'upc_a', '03'], ['012345000058', 'upc_a', '00311'],
  ['96385074', 'ean_8'], ['04252614', 'upc_e'],
]) {
  test('read ' + format + ' ' + value + (supplement ? ' with add-on ' + supplement : ''), async () => {
    const frame = barcodePixels(value, supplement, format);
    const expected = supplement ? {value, format, supplement} : {value, format};
    assert.deepEqual(await decodeRetailFrame(frame), expected);
  });
}

test('ignore a barcode with a bad check digit', async () => {
  assert.equal(await decodeRetailFrame(barcodePixels('9780671047239')), null);
});
