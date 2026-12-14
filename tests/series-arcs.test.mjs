import test from 'node:test';
import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {seriesNames, seriesCodes, mainSeries, filterBooks, numberedReport} from '../src/StarfleetLibrary.Server/wwwroot/shared/catalog.js';
import {inArc, arcLabel, storyArcReport} from '../src/StarfleetLibrary.Server/wwwroot/shared/story-arcs.js';
import {buyingGuide, parseNumberedReference} from '../src/StarfleetLibrary.Server/wwwroot/shared/buying-guide.js';
import {setSeriesReferences} from '../src/StarfleetLibrary.Server/wwwroot/shared/series.js';
const initialSeries = JSON.parse(await readFile(new URL('../src/StarfleetLibrary.Core/ReferenceData/series.json', import.meta.url)));
setSeriesReferences([...initialSeries, {id:102,name:'Frontier Investigations',code:'FI',titlePrefixes:['frontier investigations']}]);
const arcs = JSON.parse(await readFile(new URL('../src/StarfleetLibrary.Core/ReferenceData/story-arcs.json', import.meta.url)));
const novels = parseNumberedReference(await readFile(new URL('../src/StarfleetLibrary.Server/wwwroot/shared/numbered-novels.tsv', import.meta.url), 'utf8'));
const entry = (title, extra={}) => ({book:{title, series:1, kind:0, format:0, ownership:0, isbn:'', bookNumber:'', ...extra}});
const assigned = (arc, part, title, extra = {}) => entry(title, {...extra, storyArcId:arc, storyArcPart:part});
const guide = (entries, series=null, arc='', format=null, print=true) =>
  buyingGuide(entries,novels,arcs,series,format,1,63,true,arc,[],{collectionFormat:print?'print':'any',includeNumberedGaps:true,includeStoryGaps:true});
const filters = {ownership:0,search:'',series:'',arc:'',format:'',kind:'',reading:'',sort:'title'};
test('Explicit Dominion War assignments fill the correct TNG and DS9 parts while ebooks stay out of print gaps',()=>{
 const arc=arcs.find(a=>a.id==='dominion-war');
 const books=[assigned(arc.id,1,'The Dominion War, Book One: Behind Enemy Lines',{isbn:'9780671024994'}),assigned(arc.id,1,'The Dominion War: Book 1',{format:2}),assigned(arc.id,3,'Star Trek: The Next Generation: The Dominion War: Tunnel Through the Stars',{format:2}),assigned(arc.id,2,'Star Trek: Deep Space Nine: The Dominion Wars: Call to Action',{series:2,format:2}),assigned(arc.id,4,'Star Trek: The Dominion War: Sacrifice of Angels',{series:2,format:2})];
 assert.equal(filterBooks(books,{...filters,arc:arc.id},arcs).length,5);
 assert.equal(storyArcReport(books,arcs,arc,null,true).ownedCount,1);
 assert.equal(storyArcReport(books,arcs,arc,2).ownedCount,4);
 assert.deepEqual(storyArcReport([],arcs,arc,null,true,1).slots.map(s=>s.part.number),[1,3]);
 assert.deepEqual(storyArcReport([],arcs,arc,null,true,2).slots.map(s=>s.part.number),[2,4]);
 assert.equal(guide(books,null,arc.id).items.length,3);
 assert.deepEqual(guide(books,1,arc.id).items.map(i=>i.title),['Tunnel Through the Stars']);
 assert.equal(guide(books,null,arc.id,2,false).items.length,0);
 assert.equal(guide(books,null,arc.id,null,false).items.length,0);
});
test('main series retain old IDs and recognize explicitly branded imports without overwriting saved classifications', () => {
  assert.equal(seriesNames.get(1),'The Next Generation'); assert.equal(seriesCodes.get(8),'SNW'); assert.equal(seriesCodes.get(9),'TITAN');
  assert.equal(mainSeries(entry('Star Trek: Titan: Taking Wing',{series:7}).book),9);
  assert.equal(mainSeries(entry('Star Trek: New Frontier',{series:7,kind:1}).book),10);
  assert.equal(mainSeries(entry('Department of Temporal Investigations: Shield of the Gods',{series:7}).book),14);
  assert.equal(mainSeries(entry('Star Trek: Titan: Taking Wing',{series:1}).book),1);
  assert.equal(mainSeries(entry('Star Trek: Frontier Investigations: Beyond Home',{series:7}).book),102);
  assert.equal(mainSeries(entry('Star Trek: Frontier Investigations: Beyond Home',{series:1}).book),1);
});
test('arc filtering and labels use saved choices and preserve unnumbered assignments', () => {
  assert.equal(inArc(arcs,entry('Rogue: Section 31').book,'section-31'),false);
  assert.equal(inArc(arcs,entry('Star Trek: The Fall: Peaceable Kingdoms',{series:7}).book,'the-fall'),false);
  assert.equal(inArc(arcs,entry('The Fall of Terok Nor',{series:2}).book,'the-fall'),false);
  assert.equal(inArc(arcs,entry('Star Trek: Manifest Destiny',{series:7,kind:1}).book,'destiny'),false);
  assert.equal(inArc(arcs,entry('Rogue: Section 31',{storyArcId:'none'}).book,'section-31'),false);
  const manual=entry('Custom title',{storyArcId:'destiny',storyArcPart:3});
  assert.equal(arcLabel(arcs,manual.book),'Destiny · Part 3');
  manual.book.storyArcId='coda'; assert.equal(inArc(arcs,manual.book,'destiny'),false);
  manual.book.storyArcId='destiny';
  const destiny=arcs.find(a=>a.id==='destiny');
  assert.equal(storyArcReport([manual],arcs,destiny,null,true).ownedCount,1);
  assert.equal(storyArcReport([entry('Custom title',{storyArcId:'destiny'})],arcs,destiny,null,true).ownedCount,0);
  assert.equal(storyArcReport([entry('Custom omnibus',{storyArcId:'destiny',storyArcPart:0,format:2})],arcs,destiny,null,true).ownedCount,0);
  assert.equal(storyArcReport([entry('Custom omnibus',{storyArcId:'destiny',storyArcPart:0,format:2})],arcs,destiny,2).ownedCount,3);
});
test('collection and wishlist combine main series, arc, format and text search', () => {
  const books=[assigned('section-31',2,'Rogue: Section 31'),assigned('section-31',2,'Rogue: Section 31',{format:2}),assigned('section-31',2,'Rogue: Section 31',{ownership:1}),assigned('section-31',3,'Shadow',{series:3}),entry('A different TNG book')];
  assert.equal(filterBooks(books,{...filters,series:'1',arc:'section-31',format:'0'},arcs).length,1);
  assert.equal(filterBooks(books,{...filters,ownership:1,series:'1',arc:'section-31'},arcs).length,1);
  assert.equal(filterBooks(books,{...filters,search:'Section 31'},arcs).length,3);
  assert.equal(filterBooks(books,filters,arcs).length,4);
});
test('book searches ignore punctuation and spacing within each searchable field', () => {
  const books = [
    entry('Q-Space: Captain’s Prerogative', {authors:'René D. Lewis', isbn:'9780671758837'}),
    entry('Star', {authors:'Fleet'}),
  ];
  const titles = search => filterBooks(books, {...filters, search}, arcs).map(row => row.book.title);
  const target = [books[0].book.title];
  for (const query of ['QSpace', 'Q Space', 'Q—Space', 'space, captains', "Captain's Prerogative",
    'rene d lewis', '978-0-671-75883-7']) {
    assert.deepEqual(titles(query), target, query);
  }
  assert.deepEqual(titles('  '), books.map(row => row.book.title));
  assert.deepEqual(titles('—:!?'), []);
  assert.deepEqual(titles('Star Fleet'), []);
});
test('explicitly selected arcs show unstarted gaps and intersect the main series and print format', () => {
  assert.equal(guide([],null,'section-31').items.length,6);
  assert.deepEqual(guide([],1,'section-31').items.map(i=>i.title),['Control','Rogue']);
  assert.equal(guide([assigned('section-31',2,'Rogue: Section 31')],null,'section-31').items.length,5);
  assert.equal(guide([assigned('section-31',2,'Rogue: Section 31',{format:2})],null,'section-31').items.length,6);
  assert.ok(guide([],null,'section-31').items.every(i=>i.reasons.includes('Missing Section 31 · Novel. You selected this arc.')));
  const print=guide([],null,'typhon-pact'), ebooks=guide([],null,'typhon-pact',2,false);
  assert.equal(print.items.length,7); assert.equal(ebooks.items.length,8);
  assert.ok(!print.items.some(i=>i.title==='The Struggle Within'));
  const novella=ebooks.items.find(i=>i.title==='The Struggle Within');
  assert.deepEqual(novella.reasons,['Missing Typhon Pact · Ebook novella. You selected this arc.']);
  assert.deepEqual(novella.formats,['E-book']);
  assert.deepEqual(guide([],null,'typhon-pact',null,false).items.find(i=>i.title===novella.title).formats,['E-book']);
  assert.equal(guide([],null,'destiny').items.length,3);
  assert.equal(guide([],9,'destiny').items.length,3);
});
test('numbered reports restrict arc slots and all-series guide combines started runs and wishes', () => {
  const report=numberedReport([],1,null,1,63,true,'double-helix',arcs,novels);
  assert.deepEqual(report.slots.map(s=>s.number),[51,52,53,54,55,56]);
  const selected=guide([],1,'double-helix');
  assert.equal(selected.items.length,6); assert.ok(selected.items.every(i=>i.reasons.some(r=>r.startsWith('Missing Double Helix'))));
  const books=[entry('Ghost ship',{isbn:novels.find(n=>n.series===1 && n.number===1).isbn}),entry('Titan wish',{series:9,ownership:1})];
  const before=JSON.stringify(books), all=guide(books);
  assert.equal(all.items.filter(i=>i.key.startsWith('number:1:')).length,62);
  assert.equal(all.items[0].title,'Titan wish'); assert.equal(JSON.stringify(books),before);
});
