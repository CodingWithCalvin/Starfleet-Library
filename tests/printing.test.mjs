import test from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {wishlistPrintDocument,missingPrintDocument} from '../cloudflare/public/printing.js';
import {filterBooks} from '../cloudflare/public/catalog.js';
import {parseNumberedReference} from '../cloudflare/public/buying-guide.js';
const arcs=JSON.parse(readFileSync(new URL('../cloudflare/public/story-arcs.json',import.meta.url)));
const novels=parseNumberedReference(readFileSync(new URL('../cloudflare/public/numbered-novels.tsv',import.meta.url),'utf8'));
const entry=extra=>({id:crypto.randomUUID(),book:{title:'A book',authors:'An Author',isbn:'',bookNumber:'',series:1,format:0,kind:0,ownership:0,...extra}});
test('wishlist print uses filtered editions and excludes private metadata',()=>{
 const entries=[entry({title:'A <script> & book',ownership:1,bookNumber:'12',notes:'PRIVATE',rating:5}),entry({ownership:1,format:2}),entry({ownership:0})];
 const before=JSON.stringify(entries),filtered=filterBooks(entries,{ownership:1,series:'1',format:'0',kind:'',reading:'',search:'',sort:'title'});
 const report=wishlistPrintDocument(filtered,arcs,'TNG · Paperback');
 assert.equal(report.rows.length,1);assert.match(report.rows[0].identification,/#12/);assert.equal(report.rows[0].authors,'An Author');
 assert.equal(report.rows[0].title,'A <script> & book');assert.ok(!JSON.stringify(report).includes('PRIVATE'));assert.equal(JSON.stringify(entries),before);
 assert.equal(wishlistPrintDocument([],arcs,'All series').rows.length,0);
});
test('printable missing lists match selected arc, series, format and numbered range',()=>{
 const entries=[entry({title:'Behind Enemy Lines',isbn:'9780671024994'}),entry({title:'The Dominion War: Book 3',format:2})];
 for(const mode of ['arcs','buying']){
  const report=missingPrintDocument(entries,novels,arcs,mode,1,null,1,63,true,true,'dominion-war');
  assert.deepEqual(report.rows.map(row=>row.title),['Tunnel Through the Stars']);assert.match(report.scope,/The Dominion War/);assert.match(report.notes[0],/reference editions/);
 }
 const report=missingPrintDocument([entry({title:'Ghost Ship',bookNumber:'1'})],novels,arcs,'numbers',1,0,1,3,false,true,'');
 assert.deepEqual(report.rows.map(row=>row.identification),['TNG #2','TNG #3']);assert.equal(report.rows[0].title,'The Peacekeepers');
 assert.throws(()=>missingPrintDocument([],null,arcs,'numbers',1,0,1,3,false,true,''),/loading/);
 assert.throws(()=>missingPrintDocument([],novels,arcs,'numbers',null,0,1,3,false,true,''),/Choose a main series/);
 assert.throws(()=>missingPrintDocument([],novels,arcs,'numbers',1,0,3,1,false,true,''),/range/);
});
