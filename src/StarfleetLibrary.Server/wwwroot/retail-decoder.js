import {prepareZXingModule, readBarcodes} from './vendor/zxing-3.1.8/reader/index.js';

prepareZXingModule({overrides: {
  locateFile: () => new URL('./vendor/zxing-3.1.8/zxing_reader.wasm', import.meta.url).href,
}});

const options = {
  formats: ['ISBN', 'EAN13', 'EAN8', 'UPCA', 'UPCE'],
  eanAddOnSymbol: 'Read', textMode: 'Plain', maxNumberOfSymbols: 1,
};

export async function decodeRetailFrame(image) {
  const [result] = await readBarcodes(image, options);
  if (!result?.isValid) return null;
  const metadata = result.extra ? JSON.parse(result.extra) : {};
  const suffix = metadata.EanAddOn;
  let value = result.text;
  const supplement = /^(?:\d{2}|\d{5})$/.test(suffix) && value.endsWith(suffix) &&
    [8, 12, 13].includes(value.length - suffix.length) ? suffix : undefined;
  if (supplement) value = value.slice(0, -supplement.length);
  let format = {ISBN: 'ean_13', EAN13: 'ean_13', EAN8: 'ean_8', UPCA: 'upc_a', UPCE: 'upc_e'}[result.format];
  // ZXing may normalize UPC-E to its full GTIN; preserve the number printed on the book.
  if (format === 'upc_e' && metadata.UPCE) value = metadata.UPCE;
  if ((format === 'ean_13' || format === 'upc_a') && /^0\d{12}$/.test(value)) {
    value = value.slice(1);
    format = 'upc_a';
  }
  const length = {ean_13: 13, ean_8: 8, upc_a: 12, upc_e: 8}[format];
  if (value.length !== length || !/^\d+$/.test(value)) return null;
  return supplement ? {value, format, supplement} : {value, format};
}
