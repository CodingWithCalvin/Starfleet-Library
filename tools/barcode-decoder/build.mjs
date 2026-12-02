// Run npm ci and npm run build here when updating the checked-in browser reader.
import {createHash} from 'node:crypto';
import {copyFile, mkdir, readFile} from 'node:fs/promises';
import {ZXING_WASM_SHA256, ZXING_WASM_VERSION} from 'zxing-wasm/reader';

const source = new URL('./node_modules/zxing-wasm/', import.meta.url);
const target = new URL('../../src/StarfleetLibrary.Server/wwwroot/vendor/zxing-' + ZXING_WASM_VERSION + '/', import.meta.url);
const wasm = new URL('dist/reader/zxing_reader.wasm', source);
const hash = createHash('sha256').update(await readFile(wasm)).digest('hex');
if (hash !== ZXING_WASM_SHA256) throw new Error('The decoder and its WebAssembly binary do not match.');

await mkdir(new URL('reader/', target), {recursive: true});
for (const [from, to] of [
  ['dist/es/reader/index.js', 'reader/index.js'], ['dist/es/share.js', 'share.js'],
  ['dist/reader/zxing_reader.wasm', 'zxing_reader.wasm'], ['LICENSE', 'LICENSE-MIT.txt'],
]) await copyFile(new URL(from, source), new URL(to, target));
