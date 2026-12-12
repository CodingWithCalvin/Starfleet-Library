import test from 'node:test';
import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {reviewMetadata} from '../src/StarfleetLibrary.Server/wwwroot/review-metadata.js';
import {setSeriesReferences} from '../src/StarfleetLibrary.Server/wwwroot/shared/series.js';
setSeriesReferences(JSON.parse(await readFile(new URL('../src/StarfleetLibrary.Core/ReferenceData/series.json', import.meta.url))));

const arcs = [{id:'dominion-war',name:'The Dominion War'}];
const old = {title:'A Fury Scorned', authors:'Pamela Sargent, George Zebrowski', format:2,
  series:1, publicationType:0, kind:0, pageCount:0, storyArcId:'', storyArcPart:null,
  coverAssetId:'a'.repeat(64), publicationYear:'1998', publisher:'Pocket Books'};
const draft = {baseVersion:2, current:{version:2,metadata:old}, state:0};

test('catalog revisions display only edited fields with human-readable values and artwork', () => {
  const html = reviewMetadata({...draft, metadata:{...old, series:2, coverAssetId:'b'.repeat(64), storyArcId:'dominion-war',
    storyArcPart:0, publicationYear:'1999', internalFlag:'never show'}}, old, arcs);
  for (const text of ['The Next Generation','Deep Space Nine','The Dominion War','Omnibus',
    'Publication year','1998','1999','Previous cover','Submitted cover']) assert.ok(html.includes(text),text);
  assert.doesNotMatch(html, /Pocket Books|Pamela Sargent|A Fury Scorned|internalFlag|publicationYear|coverAssetId|storyArcPart|dominion-war/);
  assert.doesNotMatch(html.replace(/src="[^"]*"/g,''), /a{64}|b{64}/);
});
test('first definitions expose populated fields and distinguish zero-valued selections from empty data', () => {
  const html = reviewMetadata({baseVersion:0,metadata:{...old,format:0,title:'Q & A',coverAssetId:null, publisher:'DK'}}, null, arcs);
  assert.match(html,/Q &amp; A/); assert.match(html,/Paperback/); assert.match(html,/Novel/);
  assert.match(html,/DK \(Dorling Kindersley\)/); assert.doesNotMatch(html,/Page count|Cover artwork|Story arc|Not set|<dt>Kind/);
});
test('an older blank story arc and No story arc have the same review label', () => {
  assert.match(reviewMetadata({...draft,metadata:{...old,storyArcId:'none'}},old,arcs), /No edition details changed/);
  assert.match(reviewMetadata({...draft,metadata:{...old,storyArcId:'auto'}},old,arcs), /No edition details changed/);
  const html = reviewMetadata({...draft,metadata:{...old,storyArcId:'dominion-war'}},old,arcs);
  assert.match(html, /<td>No story arc<\/td><td>The Dominion War<\/td>/);
});

test('uses the actual base of a historical revision and keeps grouping separate from metadata changes', () => {
  const proposal = {...draft, state:1,current:{version:9},metadata:{...old,authors:'New & Revised'}};
  assert.match(reviewMetadata(proposal, old, arcs),/unavailable for comparison/);
  const snapshot = reviewMetadata({...proposal,baseMetadata:old},{...old,publisher:'Later'}, arcs);
  assert.match(snapshot,/Pamela Sargent, George Zebrowski/); assert.match(snapshot,/New &amp; Revised/);
  assert.doesNotMatch(snapshot,/Later|Publisher|Publication year/);
  assert.equal(reviewMetadata({...proposal,workLink:{}},old,arcs),'');
});
