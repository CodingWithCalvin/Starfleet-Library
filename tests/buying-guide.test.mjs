import test from 'node:test';
import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {buyingGuide, guideSections, parseNumberedReference, parseTitanReference, shoppingList, suggestedNumberEnd} from '../src/StarfleetLibrary.Server/wwwroot/shared/buying-guide.js';
import {arcLabel, storyArcReport} from '../src/StarfleetLibrary.Server/wwwroot/shared/story-arcs.js';
import {setSeriesReferences} from '../src/StarfleetLibrary.Server/wwwroot/shared/series.js';
const seriesDirectory = JSON.parse(await readFile(new URL('../src/StarfleetLibrary.Core/ReferenceData/series.json', import.meta.url)));
setSeriesReferences(seriesDirectory);
const arcs = JSON.parse(await readFile(new URL('../src/StarfleetLibrary.Core/ReferenceData/story-arcs.json', import.meta.url)));
const novels = parseNumberedReference(await readFile(new URL('../src/StarfleetLibrary.Server/wwwroot/shared/numbered-novels.tsv', import.meta.url), 'utf8'));
const entry = (title, extra = {}) => ({book:{title, series:1, kind:0, format:0, ownership:0, isbn:'', bookNumber:'', ...extra}});
const assigned = (arc, part, title, extra = {}) => entry(title, {...extra, storyArcId:arc, storyArcPart:part});
const bothGaps = {includeNumberedGaps:true,includeStoryGaps:true};
const guideWithGaps = (entries, reference, stories, series, format, first, last, physical, startedOnly, arc, catalog, preferences) =>
  buyingGuide(entries, reference, stories, series, format, first, last, startedOnly, arc, catalog,
    {...bothGaps, collectionFormat:physical === false ? 'any' : 'print', ...preferences});
const guide = (entries, first, last, format = null, physical = true, series = 1) => guideWithGaps(entries, novels, arcs, series, format, first, last, physical);
test('owning the first DS9 Avatar paperback puts only Book Two on its buying guide', () => {
  const first = assigned('avatar', 1, 'Avatar, Book One', {series:2, isbn:'074340050X'});
  const second = assigned('avatar', 2, 'Avatar, Book Two', {series:2});
  const missing = entries => guideWithGaps(entries, novels, arcs, 2, 0, 1, 1, true, true, 'avatar').items.map(i => i.title);
  assert.deepEqual(missing([first]), ['Avatar, Book Two']);
  assert.deepEqual(missing([first, second]), []);
});

test('The Left Hand of Destiny and the Destiny trilogy start their own buying guides', () => {
  const leftHand = 'the-left-hand-of-destiny';
  const bookOne = assigned(leftHand, 1, 'The Left Hand of Destiny, Book One', {series:2});
  const trilogyOne = assigned('destiny', 1, 'Gods of Night', {series:2});
  const arcItems = entries => guideWithGaps(entries, novels, arcs, 2, 0, 1, 1, true).items
    .filter(item => item.key.startsWith('arc:')).map(item => item.title);
  assert.deepEqual(arcItems([bookOne]), ['The Left Hand of Destiny, Book Two']);
  assert.deepEqual(arcItems([trilogyOne]), ['Lost Souls', 'Mere Mortals']);
  const unnumbered = assigned(leftHand, null, 'The Left Hand of Destiny', {series:2});
  const report = guideWithGaps([unnumbered], novels, arcs, 2, 0, 1, 1, true);
  assert.deepEqual(report.items.filter(item => item.key.startsWith('arc:')).map(item => item.key).sort(),
    ['arc:' + leftHand + ':1', 'arc:' + leftHand + ':2']);
  assert.ok(report.warnings.some(message => message.startsWith('The Left Hand of Destiny:')));
  assert.ok(!report.warnings.some(message => message.startsWith('Destiny:')));
});

test('a crossover started in one franchise reveals only the selected franchise and format gaps', () => {
  const tng = assigned('dominion-war', 1, 'Behind Enemy Lines', {isbn:'067102499X'});
  const missing = books => guide(books,1,1,0,false,2).items
    .filter(item => item.reasons.some(reason => reason.startsWith('Missing The Dominion War')))
    .map(item => item.title);
  assert.deepEqual(missing([tng]), ['Call to Arms','Sacrifice of Angels']);
  assert.deepEqual(missing([tng,assigned('dominion-war', 2, 'Call to Arms', {series:2})]), ['Sacrifice of Angels']);
  assert.deepEqual(missing([assigned('dominion-war', 1, 'Behind Enemy Lines', {format:2})]), []);
  assert.deepEqual(missing([assigned('dominion-war', 1, 'Behind Enemy Lines', {ownership:1})]), []);
});

test('a full crossover omnibus filed under one franchise covers the other installments', () => {
  const arc = arcs.find(a => a.id === 'day-of-honor');
  const omnibus = assigned(arc.id, 0, 'Day of Honor Omnibus', {series:1});
  const report = book => storyArcReport([book], arcs, arc, 0, false, 2);
  assert.deepEqual(report(omnibus).slots.map(s => s.status), ['Owned via omnibus','Owned via omnibus']);
  const individual = assigned(arc.id, 2, omnibus.book.title, {series:1, isbn:'9780671006754'});
  assert.deepEqual(report(individual).slots.map(s => s.status), ['Owned','Missing']);
  assert.equal(arcLabel(arcs, individual.book), 'Day of Honor · Book 2 of 4');
  assert.equal(report(entry(omnibus.book.title, {storyArcId:'none'})).ownedCount, 0);
});
test('gap explanations distinguish collection evidence from explicit filters', () => {
  const arc = arcs.find(a => a.id === 'double-helix');
  const scopedGuide = (entries, startedOnly, arcId) => guideWithGaps(entries,novels,[arc],1,null,51,52,false,startedOnly,arcId);
  const reasons = result => result.items.find(i => i.key==='number:1:52').reasons;
  const number = 'Missing TNG #52. ';
  const part = 'Missing Double Helix · part 2 of 6. ';
  assert.deepEqual(reasons(scopedGuide([],true,arc.id)),[
    number+'You selected the TNG numbered range.',part+'You selected this arc.'
  ]);
  assert.deepEqual(reasons(scopedGuide([],false,'')),[
    number+'You selected the TNG numbered range.',part+'You included unstarted arcs.'
  ]);
  const firstDigital = assigned(arc.id, 1, arc.parts[0].title,{isbn:arc.parts[0].isbns[0], format:2});
  assert.deepEqual(reasons(scopedGuide([firstDigital],true,arc.id)),[
    number+'You own other numbered TNG books.',part+'You started this arc.'
  ]);
});
test('buying guide merges wishes, numbered gaps and arcs; ISBNs fill blank numbers', () => {
  assert.equal(novels.length,208);
  const helix = arcs.find(a => a.id === 'double-helix');
  const books = helix.parts.slice(0,5).map(p => assigned(helix.id, p.number, p.title, {isbn:p.isbns[0]}));
  const wish = assigned(helix.id, 6, 'The First Virtue', {isbn:helix.parts[5].isbns[0], ownership:1});
  books.push(wish, structuredClone(wish));
  const before = JSON.stringify(books), result = guide(books,51,56);
  assert.equal(result.items.length,1); assert.equal(result.items[0].reasons.length,3);
  assert.deepEqual(result.items[0].formats,['Paperback']);
  assert.deepEqual(result.items[0].reasons,['On your wishlist (Paperback)','Missing TNG #56. You own other numbered TNG books.','Missing Double Helix · part 6 of 6. You started this arc.']);
  assert.match(shoppingList(result),/Missing TNG #56/);
  assert.equal(JSON.stringify(books),before);
  books.push(assigned(helix.id, 6, 'The First Virtue'));
  assert.equal(guide(books,51,56).items.length,0);
});
test('an unassigned numbered book fills its numbered slot but cannot fill an arc slot', () => {
  const arc = arcs.find(a => a.id === 'double-helix');
  const first = entry('Infection', {isbn:arc.parts[0].isbns[0]});
  const selected = entries => guideWithGaps(entries, novels, arcs, 1, 0, 51, 51, true, true, arc.id);
  const gap = selected([first]).items.find(i => i.key === 'number:1:51');
  assert.deepEqual(gap.reasons, ['Missing Double Helix · part 1 of 6. You selected this arc.']);
  assert.equal(guide([first],51,51).items.length, 0);
  assert.equal(selected([assigned(arc.id, 1, 'Infection', {isbn:first.book.isbn})]).items.some(i => i.key === gap.key), false);
});

test('hardcover wishes survive paperback ownership; ebooks do not fill print gaps', () => {
  const novel = novels.find(n => n.series === 1 && n.number === 1);
  const paper = entry(novel.title,{isbn:novel.isbn}), wish = entry(novel.title,{isbn:novel.isbn,format:1,ownership:1});
  assert.deepEqual(guide([paper,wish],1,1).items[0].formats,['Hardcover']);
  assert.equal(guide([paper,wish],1,1,0).items.length,0);
  assert.equal(guide([entry(novel.title,{isbn:novel.isbn,format:2})],1,1).items.length,1);
  const digital = entry(novel.title,{isbn:novel.isbn,format:2});
  const stillNeeded = guide([digital],1,1).items;
  assert.equal(stillNeeded.length,1);
  assert.deepEqual(stillNeeded[0].formats,['Print']);
  assert.deepEqual(stillNeeded[0].ownedFormats,['E-book']);
  assert.deepEqual(stillNeeded[0].reasons,['Missing TNG #1. You selected the TNG numbered range.']);
  assert.equal(stillNeeded[0].formatReason,'Your goal is a print copy.');
  assert.deepEqual(guide([digital],1,1,null,false).items,[]);
  assert.equal(guide([digital],1,1,1).items[0].formatReason,'No hardcover copy in your collection.');
  assert.equal(guide([digital],1,1,2,false).items.length,0);
  const omnibus = assigned('double-helix', 0, 'Double Helix Omnibus',{format:2});
  const omnibusNeeds = guide([omnibus],51,56);
  assert.equal(omnibusNeeds.items.length,6);
  assert.ok(omnibusNeeds.items.every(item => item.ownedFormats.join() === 'E-book (omnibus)'));
  assert.ok(omnibusNeeds.items.every(item => item.formatReason === 'Your goal is a print copy.'));
  assert.match(shoppingList(omnibusNeeds), /Already own: E-book \(omnibus\)/);
  assert.equal(guide([omnibus],51,56,2,false).items.length,0);
  assert.equal(guide([omnibus],51,56,null,false).items.length,0);
  assert.equal(guide([entry('Star Trek: The Next Generation: '+novel.title)],1,1).items.length,0);
});
test('invalid ranges preserve wishlist and arcs, comics do not fill novel gaps', () => {
  const comic = entry('My comic',{series:8,kind:1,ownership:1,bookNumber:'1'});
  const result = guide([comic],0,0,null,true,8);
  assert.equal(result.items.length,1); assert.equal(result.items[0].kind,1);
  assert.deepEqual(result.items[0].reasons,['On your wishlist (Paperback)']); assert.ok(result.warnings.length);
  assert.equal(guide([comic],0,0).items.length,0);
  assert.equal(guide([],99,99,null,true,8).items[0].title,'SNW #99 (title unknown)');
  assert.equal(guide([entry('My comic',{series:8,kind:1,bookNumber:'1'})],1,1,null,true,8).items.length,1);
  assert.ok(!guide([entry('Unknown',{bookNumber:'56'}), entry('Infection')],56,56).items.some(i => i.key === 'number:1:56'));
});
test('accepting all formats counts digitally started runs and preserves digital wishes under both goals', () => {
  const tng = novels.find(n => n.series === 1 && n.number === 1);
  const ds9 = novels.find(n => n.series === 2 && n.number === 1);
  const entries = [
    entry(tng.title, {isbn:tng.isbn}),
    entry(ds9.title, {series:2, format:2, isbn:ds9.isbn}),
    entry('A digital-only wish', {format:3, ownership:1}),
    entry('A print wish', {format:1, ownership:1}),
    entry('Infection', {format:2, storyArcId:'double-helix', storyArcPart:1})
  ];
  const print = guide(entries,1,63,null,true,null), broad = guide(entries,1,63,null,false,null);
  const printKeys = new Set(print.items.map(i=>i.key)), broadKeys = new Set(broad.items.map(i=>i.key));
  assert.ok(printKeys.has('number:1:51') && !broadKeys.has('number:1:51'));
  assert.equal(broadKeys.size,broad.items.length);
  assert.ok(broad.items.some(i=>i.key==='number:2:2' && !printKeys.has(i.key) && i.formats.includes('Any format')));
  assert.ok(broad.items.some(i=>i.title==='A digital-only wish' && printKeys.has(i.key)));
  const infection = print.items.find(i=>i.key==='number:1:51');
  assert.deepEqual(infection.ownedFormats,['E-book']);
  assert.deepEqual(infection.reasons,['Missing TNG #51. You own other numbered TNG books.']);
  const remaining = broad.items.find(i=>i.key==='number:1:52');
  assert.deepEqual(remaining.reasons,['Missing TNG #52. You own other numbered TNG books.','Missing Double Helix · part 2 of 6. You started this arc.']);
  const explicitDigital = guide(entries,1,1,2,false,1);
  assert.ok(explicitDigital.items.every(i=>i.formats.every(f=>f==='E-book')));
  const logicalKeys = report => report.items.map(i=>i.key).sort();
  assert.deepEqual(logicalKeys(guide([entry(tng.title,{isbn:tng.isbn})],1,5,null,true)), logicalKeys(guide([entry(tng.title,{isbn:tng.isbn})],1,5,null,false)));
});

test('wishlist and arc identification do not turn a filled or out-of-range number into a numbered gap', () => {
  const last = arcs.find(a=>a.id==='double-helix').parts.at(-1);
  const first = entry('Infection',{storyArcId:'double-helix',storyArcPart:1});
  const paperWish = assigned('double-helix', 6, last.title,{isbn:last.isbns[0], ownership:1});
  const audioWish = assigned('double-helix', 6, last.title,{isbn:last.isbns[0], ownership:1,format:3});
  const outOfRange = guide([first, paperWish, audioWish, structuredClone(paperWish)],51,51,null,false);
  const part = outOfRange.items.find(i=>i.key==='number:1:56');
  assert.deepEqual(part.reasons,['On your wishlist (Paperback, Audiobook)','Missing Double Helix · part 6 of 6. You started this arc.']);
  assert.deepEqual(part.formats,['Paperback','Audiobook']);
  const hardcover = assigned('double-helix', 6, last.title,{isbn:last.isbns[0],format:1});
  const exactWish = guide([first,hardcover,paperWish],56,56).items.find(i=>i.key==='number:1:56');
  assert.deepEqual(exactWish.reasons,['On your wishlist (Paperback)']);
  assert.deepEqual(exactWish.ownedFormats,['Hardcover']);
  assert.equal(exactWish.formatReason,'');
  assert.deepEqual(exactWish.gapFormats,[]);
  const alreadyOwned = guide([hardcover, assigned('double-helix', 6, last.title,{isbn:last.isbns[0],format:1,ownership:1})],56,56);
  assert.ok(!alreadyOwned.items.some(i=>i.key==='number:1:56' || i.onWishlist));
});

test('an electronic wishlist target does not hide a separate print gap for the same work', () => {
  const n = novels.find(x=>x.series===1 && x.number===10);
  const report = guide([entry(n.title,{isbn:n.isbn,format:2,ownership:1})],10,10);
  assert.equal(report.items.length,1);
  const item = report.items[0];
  assert.deepEqual(item.wishlistFormats,['E-book']);
  assert.deepEqual(item.gapFormats,['Print']);
  assert.deepEqual(item.formats,['E-book','Print']);
  assert.deepEqual(item.reasons,['On your wishlist (E-book)','Missing TNG #10. You selected the TNG numbered range.']);
  assert.equal(item.formatReason,'');
  const [heading, line, ...others] = shoppingList(report).split('\n');
  assert.equal(heading,'The Next Generation (1)');
  assert.ok(line.startsWith('☐ ' + n.title));
  assert.deepEqual(others, []);
});

test('eight e-books and a paperback in a 97-book series leave 96 print gaps or 88 reading gaps', () => {
  const firstNine = novels.filter(n=>n.series===0 && n.number<=9);
  assert.equal(firstNine.length,9);
  const entries = firstNine.map(n=>entry(n.title,{series:0,format:n.number===1 ? 0 : 2,isbn:n.isbn}));
  const report = collectionFormat => guideWithGaps(entries,novels,[],0,null,1,97,true,true,'',[],{collectionFormat});
  const print = report('print'), broad = report('printOrEbook');
  assert.equal(print.items.length,96);
  assert.equal(print.items.filter(i=>i.ownedFormats.includes('E-book')).length,8);
  assert.equal(broad.items.length,88);
  assert.ok(broad.items.every(i=>!i.ownedFormats.length && i.formats.join()==='Print or e-book'));
  assert.deepEqual(broad.items.map(i=>i.key),report('any').items.map(i=>i.key));
});

test('curated reference ISBNs are distinguished from the ISBN on a wished edition', () => {
  const novel = novels.find(n=>n.series===1 && n.number===10);
  const digitalWish = isbn => entry(novel.title,{isbn,ownership:1,format:2});
  const report = wish => guideWithGaps([wish],novels,[],1,2,10,10,false);
  const fallback = report(digitalWish(''));
  assert.equal(fallback.items[0].isbn,novel.isbn);
  assert.equal(fallback.items[0].isbnIsReference,true);
  assert.ok(shoppingList(fallback).includes('Reference ISBN ' + novel.isbn));
  const actual = report(digitalWish('9780306406157'));
  assert.equal(actual.items[0].isbn,'9780306406157');
  assert.equal(actual.items[0].isbnIsReference,false);
  assert.ok(shoppingList(actual).includes(' · ISBN 9780306406157'));
});

const edition = (id, title, fields = {}, workId = id) => ({
  id, workId, version:1, metadata:{kind:0, format:0, series:1, title, ...fields}
});
const copy = (e, ownership = 0) => ({edition:e, book:{...e.metadata, editionId:e.id, workId:e.workId, ownership}});

const titanNovels = parseTitanReference(await readFile(new URL('../src/StarfleetLibrary.Server/wwwroot/shared/titan-novels.tsv', import.meta.url), 'utf8'));
const titanGuide = {numbering:'titan', titanNovels};
const pocketGuide = {numbering:'pocket', titanNovels};

test('series groups combine wishes and gaps once and keep the selected numbering', () => {
  const owned = entry('Deep Domain',{series:0,bookNumber:'33',publisher:'Pocket Books'});
  const wish = entry('The Great Starship Race',{series:0,ownership:1,isbn:'9781852864897',publisher:'Titan Books'});
  const comic = entry('Zed',{series:2,kind:1,ownership:1});
  const report = guideWithGaps([wish,comic,owned],novels,[],null,null,1,97,true,true,'',[],titanGuide);
  const groups = guideSections(report.items);
  assert.deepEqual(groups.map(g=>[g.name,g.items.length]),[['Deep Space Nine',1],['The Original Series',61]]);
  assert.equal(groups[1].items[0].title, wish.book.title);
  assert.equal(groups[1].items[0].reasons.length,2);
  assert.equal(groups[1].items[0].numbering,'Titan Books #62 · Pocket Books #67');
  assert.equal(groups.flatMap(g=>g.items).length,new Set(report.items.map(row=>row.key)).size);
  assert.deepEqual(guideSections(report.items.filter(row=>row.onWishlist)).map(g=>g.items.length),[1,1]);
  assert.deepEqual(guideSections([]),[]);
  assert.match(shoppingList(report),/^Deep Space Nine \(1\)\n☐ Zed.*\n\nThe Original Series \(61\)\n☐ The Great Starship Race/);
});

test('unmatched crossover parts use specific series, then a shared section if ambiguous', () => {
  const arc = {id:'test-arc',name:'Test arc',series:[1,2,7],parts:[
    {number:1,title:'Starter',series:[1]},
    {number:2,title:'Specific',series:[2,7]},
    {number:3,title:'Ambiguous'},
    {number:4,title:'Catalog match'},
    {number:5,title:'Wished',series:[1,2]}
  ]};
  const shelf = [assigned(arc.id,1,'Starter'),assigned(arc.id,5,'Wished',{series:2,ownership:1})];
  const catalog = [edition('match','Catalog match',{series:1,storyArcId:arc.id,storyArcPart:4})];
  const report = series => guideWithGaps(shelf,novels,[arc],series,null,1,1,true,true,arc.id,catalog);
  const grouped = series => guideSections(report(series).items).map(g=>[g.name,g.items.map(item=>item.title)]);
  assert.deepEqual(grouped(null),[
    ['Deep Space Nine',['Wished','Specific']],
    ['Multiple series',['Ambiguous']],
    ['The Next Generation',['Catalog match']]
  ]);
  assert.deepEqual(grouped(2),[['Deep Space Nine',['Wished','Ambiguous','Catalog match','Specific']]]);
});

test('custom series use the directory name and unresolved books stay on the list', () => {
  const directory = [{id:91,name:'New shelf',code:'NEW'}];
  setSeriesReferences(directory);
  try {
    const shelf = [entry('Signed copy',{series:91,ownership:1}),entry('Unknown',{series:92,ownership:1})];
    const report = guideWithGaps(shelf,[],[],null,null,1,1);
    assert.deepEqual(guideSections(report.items).map(g=>g.name),['New shelf','Other']);
  } finally {
    setSeriesReferences(seriesDirectory);
  }
});

test('Titan entries cover TOS 1–62 and TNG 1–28 and map to distinct Pocket works', () => {
  assert.equal(titanNovels.length,90);
  assert.equal(new Set([...novels,...titanNovels].map(row => row.isbn)).size,novels.length + titanNovels.length);
  const title = name => name.split(' (')[0].replace(/^The /,'').replace('Honour','Honor').toLowerCase().replace(/[^a-z0-9]/g,'');
  for (const [series,limit] of [[0,62],[1,28]]) {
    const run = titanNovels.filter(row => row.series === series);
    assert.deepEqual(run.map(row => row.number).sort((a,b) => a-b),Array.from({length:limit},(_,i) => i+1));
    assert.equal(suggestedNumberEnd([],series,[],titanGuide),limit);
    for (const row of run) {
      const us = novels.find(n => n.series === series && n.number === row.pocketNumber);
      assert.ok(us, row.title);
      assert.equal(title(row.title),title(us.title),row.title);
      if (series === 1) assert.equal(row.pocketNumber,row.number);
    }
  }
  const first = '0\t1\tChain of Attack\t9780907610854\t32';
  assert.throws(() => parseTitanReference(first+'\n0\t1\tDeep Domain\t9780907610861\t33'));
  assert.throws(() => parseTitanReference(first+'\n0\t2\tDeep Domain\t9780907610861\t32'));
});

const usFlag = edition('us','A Flag Full of Stars',{series:0,publisher:'Pocket Books',bookNumber:'54',isbn:'9780671739188'});
const ukFlag = edition('uk','A Flag Full of Stars',{series:0,publisher:'Titan Books',bookNumber:'46',isbn:'9781852863548'});
const flagGuide = (shelf, settings, catalog = [usFlag,ukFlag], format = 0) => {
  const n = settings.numbering === 'titan' ? 46 : 54;
  return guideWithGaps(shelf, novels, [], 0, format, n, n, true, true, '', catalog, settings);
};

test('changing publisher renumbers one gap, prioritizes that printing and accepts either edition', () => {
  for (const [settings,first,second,n] of [[titanGuide,ukFlag,usFlag,46],[pocketGuide,usFlag,ukFlag,54]]) {
    const report = flagGuide([],settings);
    assert.equal(report.items.length,1);
    const [flag] = report.items;
    assert.deepEqual(flag.editions,[first,second]);
    assert.equal(flag.isbn,first.metadata.isbn);
    assert.ok(flag.reasons[0].startsWith('Missing TOS #'+n+'.'));
    const label = [first,second].map(e => e.metadata.publisher+' #'+e.metadata.bookNumber).join(' · ');
    assert.equal(flag.numbering,label);
    assert.ok(shoppingList(report).includes(label));
    assert.deepEqual(flagGuide([copy(second)],settings).items,[]);
  }
  const cry = edition('cry','The Cry of the Onlies',{series:0,publisher:'Pocket Books',bookNumber:'46',isbn:'9780671681678'});
  assert.deepEqual(flagGuide([copy(cry)],titanGuide).items[0].editions,[ukFlag,usFlag]);
  assert.equal(guideWithGaps([copy(cry)],novels,[],0,0,28,28,true,true,'',[cry],titanGuide).items.length,0);
});

test('strict numbering starts runs with other publishers but requires the preferred printing to fill gaps', () => {
  const third = edition('third','A Flag Full of Stars',{series:0,publisher:'Other Press',bookNumber:'1'});
  for (const [prefs,preferred,other,count] of [[titanGuide,ukFlag,usFlag,62],[pocketGuide,usFlag,ukFlag,97]]) {
    const strict = {...prefs,preferredPublisherOnly:true};
    const automatic = guideWithGaps([copy(third)],novels,[],null,null,1,1,true,true,'',[usFlag,ukFlag,third],strict);
    assert.equal(automatic.items.length,count);
    const [gap] = flagGuide([copy(other)],strict,[other,preferred,third]).items;
    assert.deepEqual(gap.editions,[preferred]);
    assert.ok(gap.reasons[0].includes(preferred.metadata.publisher));
    assert.deepEqual(gap.ownedFormats,['Paperback']);
    assert.deepEqual(flagGuide([copy(preferred)],strict).items,[]);
    const [wish] = flagGuide([copy(preferred),copy(other,1)],strict).items;
    assert.equal(wish.onWishlist,true);
    assert.deepEqual(wish.editions,[other]);
    assert.equal(wish.isbn,other.metadata.isbn);
    assert.deepEqual(wish.gapFormats,[]);
    const [both] = flagGuide([copy(other,1)],strict).items;
    assert.deepEqual(both.editions,[other,preferred]);
    assert.equal(both.isbn,other.metadata.isbn);
    assert.equal(both.reasons.length,2);
  }
});

test('publisher filtering also applies where the TNG spine numbers are identical', () => {
  const us = edition('us','Ghost Ship',{publisher:'Pocket Books',bookNumber:'1',isbn:'0671665790'});
  const uk = edition('uk','Ghost Ship',{publisher:'Titan Books',bookNumber:'1',isbn:'1852860677'});
  const gaps = preferredPublisherOnly => guideWithGaps([copy(us)],novels,[],1,0,1,1,true,true,'',[us,uk],
    {...titanGuide,preferredPublisherOnly}).items;
  assert.deepEqual(gaps(false),[]);
  assert.deepEqual(gaps(true).map(item => item.editions),[[uk]]);
});

test('Titan gaps without a matching catalog edition carry only a verified UK paperback reference', () => {
  const strict = {...titanGuide,preferredPublisherOnly:true};
  const report = flagGuide([],strict,[usFlag,{...ukFlag,version:0}]);
  const [gap] = report.items;
  assert.deepEqual(gap.editions,[]);
  assert.equal(gap.isbn,ukFlag.metadata.isbn);
  assert.equal(gap.isbnIsReference,true);
  assert.match(shoppingList(report),/Reference ISBN 9781852863548/);
  const fallback = flagGuide([],titanGuide,[usFlag]);
  assert.equal(fallback.items[0].isbn,usFlag.metadata.isbn);
  assert.equal(fallback.items[0].preferredISBN,'Titan Books ISBN 9781852863548');
  assert.match(shoppingList(fallback),/Titan Books ISBN 9781852863548/);
  assert.equal(flagGuide([],strict,[],1).items[0].isbn,'');
  const renamed = entry('Alternate title',{series:0,publisher:'Titan Books',isbn:'1-85286-354-4'});
  assert.deepEqual(flagGuide([renamed],pocketGuide,[]).items,[]);
});

test('Titan omits unsupported numbers and runs while retaining wishlist, story arcs and custom series', () => {
  for (const series of [2,3]) {
    assert.equal(suggestedNumberEnd([],series,[],titanGuide),0);
    const wish = entry('My wishlist title',{series,ownership:1});
    const report = guideWithGaps([wish],novels,[],series,0,1,20,true,true,'',[],titanGuide);
    assert.deepEqual(report.items.map(item => item.title),[wish.book.title]);
    assert.ok(report.warnings.some(w => w.includes('Titan Books')));
  }
  const first = assigned('avatar',1,'Avatar, Book One',{series:2});
  const avatar = guideWithGaps([first],novels,arcs,2,0,1,27,true,true,'avatar',[],titanGuide);
  assert.deepEqual(avatar.items.map(item => item.title),['Avatar, Book Two']);
  assert.deepEqual(guideWithGaps([],novels,[],1,0,29,63,true,true,'',[],titanGuide).items,[]);
  const custom = edition('other','Custom series',{series:20,bookNumber:'5',publisher:'Other Press'});
  const report = guideWithGaps([],novels,[],20,0,5,5,true,true,'',[custom],{...titanGuide,preferredPublisherOnly:true});
  assert.deepEqual(report.items[0].editions,[custom]);
});

test('a Titan reprint fills the Pocket slot without changing its own number, ISBN or wishlist choice', () => {
  const fields = {series:0, authors:'Brad Ferguson', publisher:'Pocket Books'};
  const us = edition('us','A Flag Full of Stars',{...fields,bookNumber:'54',isbn:'9780671739188'});
  const uk = edition('uk',us.metadata.title,{...fields,publisher:'Titan Books',bookNumber:'46',isbn:'9781852863548',coverAssetId:'cover'});
  const cry = edition('cry','The Cry of the Onlies',{...fields,authors:'Judy Klass',bookNumber:'46',isbn:'9780671681678'});
  const catalog = [uk,cry,us], before = structuredClone(catalog);
  const gaps = (shelf,list=catalog,reference=novels) =>
    guideWithGaps(shelf,reference,[],0,0,46,54,true,true,'',list).items.filter(i=>['number:0:46','number:0:54'].includes(i.key));
  const [flag,onlies] = gaps([]);
  assert.deepEqual([flag.key,flag.editions,flag.isbn],['number:0:54',[us,uk],us.metadata.isbn]);
  assert.deepEqual([onlies.key,onlies.editions],['number:0:46',[cry]]);
  assert.deepEqual(gaps([copy(uk)]).map(i=>i.title),[cry.metadata.title]);
  assert.deepEqual(gaps([copy(cry)]).map(i=>i.title),[us.metadata.title]);
  const wish = gaps([copy(uk,1)])[0];
  assert.equal(wish.key,'number:0:54');
  assert.equal(wish.isbn,uk.metadata.isbn);
  assert.deepEqual(wish.editions,[uk,us]);
  assert.equal(wish.reasons.length,2);
  // Either the shipped bibliography or the Pocket catalog is enough on its own.
  assert.deepEqual(gaps([copy(uk)],[]).map(i=>i.key),['number:0:46']);
  assert.deepEqual(gaps([copy(uk)],catalog,[]).map(i=>i.key),['number:0:46']);
  assert.deepEqual(catalog,before);
});

test('unmatched local numbers do not start, extend or fill Pocket runs', () => {
  const local = edition('bantam','Star Trek 1',{series:0,bookNumber:'1',publisher:'Bantam Books'});
  const high = edition('reprint','Unknown reprint',{series:0,bookNumber:'920',publisher:'Other Press'});
  const shelf = [copy(local),copy(high)];
  assert.equal(suggestedNumberEnd(shelf,0,[high]),97);
  assert.equal(guideWithGaps(shelf,novels,[],null,null,1,97,true,true,'',[local,high]).items.length,0);
  const one = guideWithGaps(shelf,novels,[],0,0,1,1,true,true,'',[local,high]).items[0];
  assert.match(one.title,/Motion Picture/);
  assert.deepEqual(one.editions,[]);
  const wish = guideWithGaps([copy(local,1)],novels,[],0,0,1,1,true,true,'',[local]).items;
  assert.deepEqual(wish.map(i=>i.key),['work:bantam','number:0:1']);
  const outside = edition('other','Another numbered series',{publisher:'Other Press',series:20,bookNumber:'5'});
  assert.equal(suggestedNumberEnd([copy(outside)],20),5);
  assert.equal(guideWithGaps([copy(outside)],novels,[],20,0,5,5,true,true,'',[outside]).items.length,0);
});

test('only unambiguous matches can translate an alternate printing to a Pocket number', () => {
  const pocket = edition('p','The IDIC Epidemic',{series:0,bookNumber:'38',publisher:'Pocket Books',authors:'Writer A, Writer B'});
  const foreign = (id,fields,work) => edition(id,'The I.D.I.C. Epidemic',{series:0,publisher:'Titan Books',authors:'Writer B, Writer A',...fields},work);
  const unnumbered = foreign('uk',{});
  const unrelated = foreign('other',{authors:'Different Writer',bookNumber:'38'});
  const linked = foreign('linked',{title:'Alternate title',bookNumber:'46'},pocket.workId);
  const differentSeries = foreign('elsewhere',{series:1});
  const at38 = catalog => guideWithGaps([],novels,[],0,0,38,38,true,true,'',catalog).items[0].editions;
  assert.deepEqual(at38([unrelated,unnumbered,pocket,differentSeries,linked]),[pocket,linked,unnumbered]);
  const ambiguous = edition('second',pocket.metadata.title,{...pocket.metadata,bookNumber:'39'});
  assert.deepEqual(at38([pocket,unnumbered,ambiguous]),[pocket]);
  const conflicting = {...ambiguous,workId:pocket.workId};
  assert.deepEqual(at38([pocket,linked,conflicting]),[pocket]);
});

test('a reprint with a Pocket reference ISBN uses that slot, including for merged arc and number gaps', () => {
  const arc = {id:'run',name:'Example',series:[0],parts:[{number:1,title:'Different printing'}]};
  const printing = edition('print','Different printing',{series:0,publisher:'Titan Books',bookNumber:'46',
    isbn:'0-671-73918-2',storyArcId:'run',storyArcPart:1});
  const items = guideWithGaps([],novels,[arc],0,0,46,54,true,true,arc.id,[printing]).items;
  assert.equal(items.length,1);
  assert.equal(items[0].key,'number:0:54');
  assert.equal(items[0].reasons.length,2);
  assert.deepEqual(items[0].editions,[printing]);
});

test('a withdrawn copy counts as owned but a withdrawn wish is never a shopping recommendation', () => {
  const old = {...edition('old','Old printing',{bookNumber:'1'}),withdrawn:true};
  const replacement = edition('new','Reprint',{bookNumber:'1'});
  const report = entries => guideWithGaps(entries,[],[],1,0,1,1,true,true,'',[replacement]);
  assert.equal(report([copy(old)]).items.length,0);
  const [gap] = report([copy(old,1)]).items;
  assert.equal(gap.onWishlist,false);
  assert.deepEqual(gap.editions,[replacement]);
});

test('approved catalog numbers supply titles, editions and exact-format ISBNs before reference fallbacks', () => {
  const print = edition('print', 'A revised title', {bookNumber:'1',isbn:'9780306406157',coverAssetId:'cover'});
  const digital = edition('digital', 'Digital title', {format:2,bookNumber:'1',isbn:'9780743420907'});
  const rejected = [
    {...print,id:'pending',version:0},
    {...print,id:'withdrawn',withdrawn:true},
    edition('comic','A comic',{bookNumber:'1',kind:1}),
    edition('set','A collection',{bookNumber:'1',publicationType:8}),
    edition('other','Another series',{bookNumber:'1',series:2}),
    edition('guide','A guide',{bookNumber:'1',publicationType:4})
  ];
  const guideFor = (catalog, format = 0) => guideWithGaps([],novels,[],1,format,1,1,false,true,'',catalog).items[0];
  const paper = guideFor([...rejected,digital,print]);
  assert.deepEqual(paper.editions,[print]);
  assert.equal(paper.isbn,print.metadata.isbn);
  assert.equal(paper.title,print.metadata.title);
  assert.equal(paper.isbnIsReference,false);
  assert.deepEqual(guideFor([print,digital],2).editions,[digital]);
  const other = guideFor([digital]);
  assert.equal(other.title,digital.metadata.title);
  assert.equal(other.isbn,'');
  assert.deepEqual(other.editions,[]);
  const reference = guideFor(rejected);
  assert.equal(reference.title,novels.find(n=>n.series===1&&n.number===1).title);
  assert.equal(reference.isbnIsReference,true);
  assert.deepEqual(reference.editions,[]);
});

test('numbered and explicit arc metadata merge catalog-only parts while preserving every wish', () => {
  const arc = {id:'run',name:'New arc',series:[20],parts:[{number:1,title:'First part'},{number:2,title:'Second part'}]};
  const first = edition('first','First',{series:20,bookNumber:'1',storyArcId:arc.id,storyArcPart:1});
  const second = edition('second','Second',{series:20,bookNumber:'2',storyArcId:arc.id,storyArcPart:2,coverAssetId:'image'});
  const audio = edition('audio','Second recording',{series:20,format:3,storyArcId:arc.id,storyArcPart:2,isbn:'9780306406157'},second.workId);
  const catalog = [first,second,audio];
  const before = JSON.stringify(catalog);
  const shelf = [copy(first),copy(audio,1),copy(audio,1)];
  const report = guideWithGaps(shelf,[],[arc],null,null,1,1,true,true,'',catalog);
  assert.equal(suggestedNumberEnd([copy(first)],20,catalog),2);
  assert.equal(report.items.length,1);
  const item = report.items[0];
  assert.equal(item.key,'number:20:2');
  assert.deepEqual(item.editions,[audio,second]);
  assert.equal(item.title,audio.metadata.title);
  assert.equal(item.isbn,audio.metadata.isbn);
  assert.equal(item.reasons.length,3);
  assert.deepEqual(item.formats,['Audiobook','Print']);
  const filtered = guideWithGaps(shelf,[],[arc],20,0,1,2,true,true,arc.id,catalog);
  assert.deepEqual(filtered.items.map(x=>x.editions),[[second]]);
  assert.equal(JSON.stringify(catalog),before);
});

test('a linked format can supply a shopping option without silently assigning an owned copy to an arc', () => {
  const arc = {id:'trilogy',name:'Trilogy',series:[1],parts:[{number:1,title:'Part one'}]};
  const ebook = edition('ebook','Title',{format:2,storyArcId:arc.id,storyArcPart:1});
  const print = edition('paperback','Different print title',{isbn:'9780306406157'},ebook.workId);
  const set = edition('omnibus','All three',{storyArcId:arc.id,storyArcPart:0});
  const view = shelf => guideWithGaps(shelf,[],[arc],1,0,1,1,true,true,arc.id,[set,ebook,print]);
  assert.deepEqual(view([copy(ebook)]).items[0].editions,[print]);
  assert.equal(view([copy(print)]).items.length,1);
  assert.equal(view([copy(set)]).items.length,0);
});

test('wishes keep the specific catalog edition and separate unrelated works with the same title', () => {
  const paperback = edition('paper','Same title',{isbn:'9780306406157'});
  const other = edition('other','Same title',{isbn:'9780743420907'});
  const hardcover = edition('hard','Changed title',{format:1},paperback.workId);
  const stale = copy({...paperback,metadata:{...paperback.metadata,title:'Old title'}},1);
  const result = guideWithGaps([copy(other),stale,copy(hardcover,1)],[],[],null,null,1,1,true,true,'',[other,paperback,hardcover]);
  assert.equal(result.items.length,1);
  assert.deepEqual(result.items[0].editions,[paperback,hardcover]);
  assert.equal(result.items[0].title,'Same title');
  assert.equal(result.items[0].isbn,paperback.metadata.isbn);
});

const completeGuide = (catalog, {shelf = [], goals = [1], series = null, format = null,
  stories = [], arc = '', first = 1, last = 63, ...filters} = {}) =>
  buyingGuide(shelf, novels, stories, series, format, first, last, true, arc, catalog,
    {completeSeries:goals, ...filters});

test('numeric sorting puts missing spine numbers before standalone and story-only titles without reordering the source', () => {
  const wish = assigned('pair',1,'Zulu',{ownership:1});
  const pair = {id:'pair',name:'Pair',series:[1],parts:[{number:1,title:'Zulu'},{number:2,title:'Alpha'}]};
  const ten = entry('A Rock and a Hard Place',{ownership:1,bookNumber:'10'});
  const {items} = guideWithGaps([wish,ten],novels,[pair],1,null,2,10,true,false);
  const before = structuredClone(items);
  const [section] = guideSections(items,'number');
  assert.deepEqual(section.items.map(i=>i.seriesNumber),[2,3,4,5,6,7,8,9,10,null,null]);
  assert.equal(section.items[8].onWishlist,true);
  assert.deepEqual(section.groups.map(g=>g.name),['Numbered series','Pair']);
  assert.deepEqual(section.items.slice(-2).map(i=>[i.title,i.storyArcId,i.storyArcPart,i.onWishlist]),[
    ['Zulu','pair',1,true],['Alpha','pair',2,false]
  ]);
  assert.deepEqual(items,before);
  assert.deepEqual(guideSections(items)[0].items,before);
});

test('series order groups named arcs, then sorts positive parts numerically ahead of collections and unnumbered books', () => {
  const alpha = {id:'alpha',name:'Alpha',series:[1],parts:[
    {number:2,title:'Zed'},{number:10,title:'Apple'},{number:3,title:'Ghost Ship'}
  ]};
  const beta = {id:'beta',name:'Beta',series:[1],parts:[]};
  const wish = edition('wish','Apple',{storyArcId:'alpha',storyArcPart:10});
  const catalog = [
    edition('late','Zed',{storyArcId:'alpha',storyArcPart:2}),
    edition('none','Alpha, Part 4',{storyArcId:'none'}),
    edition('unknown','Another standalone',{storyArcId:'retired',storyArcPart:1}),
    edition('numbered','Ghost Ship',{bookNumber:'1',storyArcId:'alpha',storyArcPart:3}),
    edition('collection','A collection',{storyArcId:'beta'}),
    edition('omnibus','A complete set',{storyArcId:'alpha',storyArcPart:0}),
    edition('extra','Additional notes',{storyArcId:'alpha',storyArcPart:null}),
    wish
  ];
  const {items} = completeGuide(catalog,{shelf:[copy(wish,1)],stories:[beta,alpha]});
  const [section] = guideSections(items,'number');
  assert.deepEqual(section.groups.map(g=>[g.name,g.items.map(i=>i.title)]),[
    ['Numbered series',['Ghost Ship']],
    ['Alpha',['Zed','Apple','A complete set','Additional notes']],
    ['Beta',['A collection']],
    ['Other titles',['Alpha, Part 4','Another standalone']]
  ]);
  assert.deepEqual(section.groups[1].items.map(i=>i.storyArcPart),[2,10,0,null]);
  assert.equal(section.items[2].onWishlist,true);
  assert.deepEqual(section.items,section.groups.flatMap(g=>g.items));
  assert.deepEqual(section.items.map(i=>i.key).sort(),items.map(i=>i.key).sort());
  assert.deepEqual(guideSections(items),[{name:'The Next Generation',items}]);
  assert.equal(items[0].title,'Apple');
});

test('manual wishes and crossover gaps group within each series without inferring story assignments from titles', () => {
  const arc = {id:'cross',name:'Crossover',series:[1,2],parts:[
    {number:1,title:'Chapter one',series:[1]},{number:2,title:'Chapter two',series:[2]},
    {number:3,title:'Chapter three',series:[1]}
  ]};
  const shelf = [assigned(arc.id,1,'Chapter one',{ownership:1})];
  const options = {stories:[arc],arc:arc.id,shelf,goals:[],includeStoryGaps:true};
  const sections = guideSections(completeGuide([],options).items,'number');
  assert.deepEqual(sections.map(s=>[s.name,s.groups.map(g=>[g.name,g.items.map(i=>i.storyArcPart)])]),[
    ['Deep Space Nine',[['Crossover',[2]]]],
    ['The Next Generation',[['Crossover',[1,3]]]]
  ]);
  const unassigned = edition('none','Chapter one',{storyArcId:'none'});
  const unknown = entry('Chapter three',{ownership:1,storyArcId:'auto'});
  const manual = completeGuide([unassigned],{stories:[arc],goals:[],shelf:[copy(unassigned,1),unknown]});
  assert.deepEqual(guideSections(manual.items,'number')[0].groups.map(g=>g.name),['Other titles']);
});

test('numeric sorting follows the selected run for linked wishes and Complete Series', () => {
  const wish = edition('linked','Alternate cover title',{series:0,format:1},usFlag.workId);
  const crisis = edition('crisis','Crisis on Centaurus',{series:0,bookNumber:'28'});
  const late = edition('late','In the Name of Honor',{series:0,bookNumber:'97'});
  const sorted = settings => {
    const report = completeGuide([usFlag,ukFlag,wish,crisis,late],{...settings,goals:[0],shelf:[copy(wish,1)]});
    const [section] = guideSections(report.items,'number');
    return section.items.map(i=>[i.editions[0].id,i.seriesNumber]);
  };
  assert.deepEqual(sorted(pocketGuide),[['crisis',28],['linked',54],['late',97]]);
  assert.deepEqual(sorted(titanGuide),[['linked',46],['crisis',47],['late',null]]);
});

test('A started run and arc add nothing to manual wishes until each gap source is enabled', () => {
  const arc = {id:'pair',name:'Pair',series:[1],parts:[{number:1,title:'Ghost Ship'},{number:2,title:'Second Adventure'}]};
  const owned = edition('owned','Ghost Ship',{bookNumber:'1',storyArcId:arc.id,storyArcPart:1});
  const part = edition('part','Second Adventure',{storyArcId:arc.id,storyArcPart:2});
  const numbered = edition('two','The Peacekeepers',{bookNumber:'2'});
  const wish = edition('wish','Saved wish',{series:3});
  const shelf = [copy(owned),copy(wish,1)];
  const catalog = [owned,part,numbered,wish];
  const defaults = buyingGuide(shelf,novels,[arc],null,null,1,2,true,'',catalog);
  assert.deepEqual(defaults.items.map(i=>i.editions),[[wish]]);
  const view = options => completeGuide(catalog,{shelf,stories:[arc],series:1,last:2,goals:[],...options})
    .items.map(i=>i.editions);
  assert.deepEqual(view({}),[]);
  assert.deepEqual(view({arc:arc.id}),[]);
  assert.deepEqual(view({includeNumberedGaps:true}),[[numbered]]);
  assert.deepEqual(view({includeStoryGaps:true}),[[part]]);
  assert.deepEqual(view(bothGaps),[[part],[numbered]]);
});

test('Only enabled sources report unmatched arc parts and numbering warnings', () => {
  const arc = {id:'pair',name:'Pair',series:[1],parts:[{number:1,title:'Known title'}]};
  const shelf = [assigned(arc.id,null,'Unknown title')];
  const warnings = options => completeGuide([],{shelf,stories:[arc],series:1,last:0,goals:[],...options}).warnings;
  assert.deepEqual(warnings({}),[]);
  assert.deepEqual(warnings({includeStoryGaps:true}),['Pair: review 1 unmatched owned titles.']);
  const numbered = warnings({includeNumberedGaps:true});
  assert.equal(numbered.length,2);
  assert.match(numbered[0],/Numbered gaps omitted/);
  assert.match(numbered[1],/no recognized series number/);
});

test('Complete Series includes catalog numbers and unstarted arc books without generating reference gaps', () => {
  const arc = {id:'pair',name:'Pair',series:[1],parts:[{number:1,title:'First Adventure'},{number:2,title:'Unlisted'}]};
  const part = edition('one','First Adventure',{storyArcId:arc.id,storyArcPart:1});
  const numbered = edition('two','The Peacekeepers',{bookNumber:'2'});
  const catalog = [part,numbered,edition('voy','Elsewhere',{series:3})];
  const view = options => completeGuide(catalog,{stories:[arc],series:1,first:40,last:42,...options}).items;
  const guide = view({});
  assert.deepEqual(guide.map(i=>i.editions),[[part],[numbered]]);
  for (const item of guide) assert.match(item.reasons.join(' '),/Complete Series.*The Next Generation/);
  assert.deepEqual(view({arc:arc.id}).map(i=>i.editions),[[part]]);
  assert.deepEqual(view({series:3}),[]);
  assert.deepEqual(view({goals:[1,3],series:3}).map(i=>i.title),['Elsewhere']);
});

test('Removing an overlapping wish keeps its goal until the book is owned or the goal is removed', () => {
  const view = (shelf, goals = [0]) => completeGuide([usFlag,ukFlag],{shelf,goals,series:0,
    first:1,last:2,...titanGuide,preferredPublisherOnly:true}).items;
  const wished = view([copy(usFlag,1)]);
  assert.equal(wished.length,1);
  assert.deepEqual(wished[0].editions,[usFlag,ukFlag]);
  assert.equal(wished[0].isbn,usFlag.metadata.isbn);
  assert.equal(wished[0].onWishlist,true);
  assert.deepEqual(wished[0].wishedEditionIds,[usFlag.id]);
  assert.match(wished[0].reasons.join(' '),/Complete Series/);
  const automatic = view([]);
  assert.equal(automatic.length,1);
  assert.equal(automatic[0].key,wished[0].key);
  assert.equal(automatic[0].onWishlist,false);
  assert.deepEqual(automatic[0].wishedEditionIds,[]);
  assert.deepEqual(automatic[0].editions,[ukFlag]);
  assert.equal(automatic[0].isbn,ukFlag.metadata.isbn);
  assert.match(automatic[0].reasons.join(' '),/Complete Series/);
  assert.deepEqual(view([copy(ukFlag)]),[]);
  assert.deepEqual(view([],[]),[]);
});

test('Complete Series adds approved standalones and unstarted parts without changing the shelf or wishes', () => {
  const arc = {id:'cold-equations', name:'Cold Equations', series:[1],
    parts:[{number:1,title:'The Persistence of Memory'},{number:2,title:'Silent Weapons'}]};
  const part = edition('one',arc.parts[0].title,{storyArcId:arc.id,storyArcPart:1});
  const standalone = edition('rain','A Hard Rain',{isbn:'9780743419260'});
  const wish = edition('wish','Voyager wish',{series:3});
  const catalog = [standalone,part,wish,edition('other','Another series',{series:3}),
    {...edition('pending',arc.parts[1].title,{storyArcId:arc.id,storyArcPart:2}),version:0},
    {...edition('retired','Withdrawn'),withdrawn:true}];
  const options = {shelf:[copy(wish,1)],stories:[arc]};
  const before = structuredClone({catalog,options});
  const report = completeGuide(catalog,options);
  assert.deepEqual(report.items.map(i=>i.title),['Voyager wish','A Hard Rain','The Persistence of Memory']);
  assert.deepEqual(report.items.map(i=>i.onWishlist),[true,false,false]);
  assert.match(shoppingList(report),/A Hard Rain.*Complete Series.*The Next Generation/);
  assert.deepEqual(report.items[1].editions,[standalone]);
  assert.deepEqual({catalog,options},before);
  assert.deepEqual(completeGuide(catalog,{...options,goals:[]}).items.map(i=>i.title),['Voyager wish']);
  assert.deepEqual(completeGuide([],options).items.map(i=>i.title),['Voyager wish']);
});

test('Complete Series honors linked print formats, exact wishes and digital-only releases', () => {
  const paper = edition('paper','A Hard Rain',{isbn:'9780743419260'});
  const hard = edition('hard','A different cover title',{format:1,isbn:'9780306406157'},paper.workId);
  const ebook = edition('ebook','A Hard Rain',{format:2,isbn:'9780743419277'},paper.workId);
  const short = edition('short','Digital exclusive',{format:2,publicationType:11});
  const view = (shelf, options = {}) => completeGuide([paper,hard,ebook,short],{shelf,...options}).items;
  const [gap] = view([copy(ebook)]);
  assert.deepEqual(gap.editions,[paper,hard]);
  assert.deepEqual(gap.ownedFormats,['E-book']);
  assert.deepEqual(view([copy(ebook)],{collectionFormat:'printOrEbook'}).map(i=>i.title),['Digital exclusive']);
  assert.deepEqual(view([copy(ebook)],{format:2}).map(i=>i.editions),[[short]]);
  assert.deepEqual(view([copy(hard),copy(hard)]),[]);
  assert.deepEqual(view([copy(hard)],{format:0}).map(i=>i.editions),[[paper]]);
  const wished = view([copy(ebook),copy(hard,1)]);
  assert.equal(wished.length,1);
  assert.equal(wished[0].onWishlist,true);
  assert.equal(wished[0].isbn,hard.metadata.isbn);
});

test('the saved goal counts qualifying copies across complete series, numbered and story gaps', () => {
  const arc = {id:'pair', name:'Pair', series:[1], parts:[{number:1,title:'Ghost Ship'},{number:2,title:'The Peacekeepers'}]};
  const first = edition('first','Ghost Ship',{bookNumber:'1',storyArcId:arc.id,storyArcPart:1});
  const linked = [0,1,2,3].map(format => edition('second-' + format,'The Peacekeepers',
    {bookNumber:'2',storyArcId:arc.id,storyArcPart:2,format},'second'));
  const [paper,hard,ebook,audio] = linked;
  const view = (copies,collectionFormat,format = null) => completeGuide([first,...linked],{
    ...bothGaps, stories:[arc], shelf:[copy(first),...copies], series:1, last:2, collectionFormat, format
  }).items;
  const [print] = view([copy(ebook)]);
  assert.deepEqual(print.editions,[paper,hard]);
  assert.deepEqual(print.formats,['Print']);
  assert.equal(print.formatReason,'Your goal is a print copy.');
  assert.equal(print.reasons.length,2);
  assert.deepEqual(view([copy(ebook)],'printOrEbook'),[]);
  const [reading] = view([copy(audio)],'printOrEbook');
  assert.deepEqual(reading.formats,['Print or e-book']);
  assert.deepEqual(reading.editions,[paper,hard,ebook]);
  assert.equal(reading.formatReason,'Your goal is a print copy or an e-book.');
  assert.deepEqual(view([copy(audio)],'any'),[]);
  assert.deepEqual(view([],'any')[0].editions,linked);
  assert.deepEqual(view([copy(ebook)],'any',0).map(i=>i.editions),[[paper]]);
  assert.deepEqual(view([copy(ebook)],'any'),[]);
});

test('exact wishes stay editable outside the collection goal and respect an explicit format filter', () => {
  const paper = edition('paper','A Hard Rain');
  const ebook = edition('ebook','A Hard Rain',{format:2},paper.workId);
  const audio = edition('audio','A Hard Rain',{format:3},paper.workId);
  const catalog = [paper,ebook,audio];
  const view = (shelf,options = {}) => completeGuide(catalog,{shelf,...options}).items;
  const [manual] = view([copy(ebook),copy(audio,1)],{goals:[]});
  assert.deepEqual(manual.wishedEditionIds,[audio.id]);
  assert.deepEqual(manual.editions,[audio]);
  assert.equal(manual.formatReason,'');
  assert.deepEqual(manual.formats,['Audiobook']);
  const [combined] = view([copy(audio,1)],{collectionFormat:'printOrEbook'});
  assert.deepEqual(combined.editions,[audio,paper,ebook]);
  assert.deepEqual(combined.formats,['Audiobook','Print or e-book']);
  const [preferred] = view([copy(ebook,1)],{collectionFormat:'printOrEbook'});
  assert.deepEqual(preferred.formats,['E-book']);
  assert.deepEqual(preferred.editions,[ebook,paper]);
  assert.deepEqual(view([copy(audio,1)],{format:3}).map(i=>i.editions),[[audio]]);
  const [filtered] = view([copy(audio,1)],{format:0});
  assert.equal(filtered.onWishlist,false);
  assert.deepEqual(filtered.editions,[paper]);
});

test('Complete Series groups obvious reprints without hiding distinct adaptations and publication types', () => {
  const first = edition('first','The Q Continuum',{authors:'Greg Cox',publicationType:8});
  const later = edition('later','Star Trek: The Q Continuum',{authors:'Greg Cox',publicationType:8,format:1});
  const otherAuthor = edition('other','The Q Continuum',{authors:'Another Writer',publicationType:8});
  const original = edition('novel','The Q Continuum',{authors:'Greg Cox',publicationType:10});
  const comic = edition('comic','The Q Continuum',{authors:'Greg Cox',kind:1,publicationType:1});
  const adult = edition('adult','Nemesis',{authors:'A Writer',publicationType:7});
  const youth = edition('ya','Nemesis',{authors:'A Writer',publicationType:7,isYoungAdult:true});
  const catalog = [first,later,otherAuthor,original,comic,adult,youth];
  const rows = completeGuide(catalog).items;
  assert.equal(rows.length,6);
  assert.deepEqual(rows.find(i=>i.editions.includes(first)).editions,[first,later]);
  const remaining = completeGuide(catalog,{shelf:[copy(later),copy(adult)]}).items;
  assert.deepEqual(remaining.map(i=>i.editions[0].id).sort(),['comic','novel','other','ya']);
  const wished = completeGuide([first,later],{shelf:[copy(later,1)]}).items;
  assert.equal(wished.length,1);
  assert.equal(wished[0].editions[0],later);
});

test('Complete Series reconciles linked titles and alternate printings in any catalog order', () => {
  const hard = edition('hard','Alternate cover title',{authors:'Greg Cox',format:1},'first');
  const paper = edition('paper','The Q Continuum',{authors:'Greg Cox'},'first');
  const reprint = edition('reprint','The Q Continuum',{authors:'Greg Cox'},'second');
  for (const catalog of [[hard,reprint,paper],[hard,paper,reprint],[reprint,hard,paper]]) {
    const items = completeGuide(catalog).items;
    assert.equal(items.length,1);
    assert.deepEqual(items[0].editions.map(e=>e.id).sort(),['hard','paper','reprint']);
    assert.deepEqual(completeGuide(catalog,{shelf:[copy(paper)]}).items,[]);
  }
});

test('Complete Series never hides a specific wish due to a title and author match', () => {
  const original = edition('early','Genesis Force',{authors:'John Vornholt',isbn:'9780743465021'});
  const reprint = edition('new','Genesis Force',{authors:'John Vornholt',isbn:'9781416577188'});
  const result = completeGuide([original,reprint],{shelf:[copy(original),copy(reprint,1)]});
  assert.equal(result.items.length,1);
  assert.equal(result.items[0].isbn,reprint.metadata.isbn);
  assert.ok(result.items[0].onWishlist);
});

test('Complete Series recognizes an owned edition by ID when the work ID and author are unavailable', () => {
  const book = edition('one','Rare printing',{},null);
  assert.deepEqual(completeGuide([book]).items.map(i=>i.editions),[[book]]);
  assert.deepEqual(completeGuide([book],{shelf:[copy(book)]}).items,[]);
  assert.equal(completeGuide([book],{shelf:[copy(book,1)]}).items.length,1);
});

test('opting out of comic suggestions preserves exact wishes, active filters and the printable list', () => {
  const book = edition('prose','Novel',{publicationType:10});
  const comic = edition('issue','Comic issue',{kind:1,publicationType:1});
  const digital = edition('digital','Graphic novel',{kind:1,publicationType:1,format:2,isbn:'9780306406157'});
  const print = edition('print','Graphic novel',{kind:1,publicationType:1},digital.workId);
  const catalog = [book, comic, digital, print, edition('legacy','Legacy comic',{publicationType:1})];
  const original = structuredClone(catalog);
  const view = filters => completeGuide(catalog,{shelf:[copy(digital,1)],...filters});
  const defaults = view({});
  assert.deepEqual(defaults,view({includeComics:true}));
  assert.equal(defaults.items.length,4);
  assert.deepEqual(defaults.items[0].editions,[digital,print]);
  const filtered = view({includeComics:false});
  assert.deepEqual(filtered.items.map(i=>i.editions),[[digital],[book]]);
  assert.deepEqual(filtered.items[0].wishedEditionIds,[digital.id]);
  assert.deepEqual(filtered.items[0].gapFormats,[]);
  assert.equal(filtered.items[0].isbn,digital.metadata.isbn);
  assert.match(shoppingList(filtered),/Graphic novel.*9780306406157/);
  assert.doesNotMatch(shoppingList(filtered),/Comic issue|Legacy comic/);
  assert.deepEqual(view({includeComics:false,kind:'1'}).items.map(i=>i.editions),[[digital]]);
  assert.deepEqual(view({includeComics:false,kind:'0'}).items.map(i=>i.editions),[[book]]);
  assert.deepEqual(view({includeComics:false,classification:'1',format:0}).items,[]);
  assert.deepEqual(catalog,original);
});

test('excluded comic-only story parts never reappear as reference gaps or displace numbered novels', () => {
  const story = {id:'pair',name:'Pair',series:[1],parts:[{number:1,title:'Illustrated'},{number:2,title:'Second'}]};
  const comic = edition('issue','Illustrated',{storyArcId:story.id,storyArcPart:1,kind:1,publicationType:1,bookNumber:'1'});
  const novel = edition('novel','Ghost Ship',{bookNumber:'1',publicationType:10});
  const view = catalog => completeGuide(catalog,{...bothGaps,series:1,last:1,stories:[story],arc:story.id,includeComics:false});
  assert.deepEqual(view([comic]).items.map(i=>i.title),['Second']);
  const prose = edition('prose','First',{storyArcId:story.id,storyArcPart:1,publicationType:10});
  assert.deepEqual(view([comic,prose]).items.map(i=>i.title),['First','Second']);
  const guide = completeGuide([comic,novel],{includeComics:false,includeNumberedGaps:true,series:1,last:1});
  assert.deepEqual(guide.items.map(i=>i.editions),[[novel]]);
});

test('Complete Series respects directory membership, multiple goals, publication, kind and arc filters', () => {
  const custom = {id:92,name:'Academy',code:'AC',titlePrefixes:['Academy']};
  setSeriesReferences([...seriesDirectory,custom]);
  try {
    const story = {id:'term',name:'Term',series:[92],parts:[{number:1,title:'Academy: Opening Day'}]};
    const first = edition('first',story.parts[0].title,{series:7,isYoungAdult:true,publicationType:10,storyArcId:story.id,storyArcPart:1});
    const comic = edition('comic','Illustrated',{series:92,kind:1,publicationType:1});
    const relaunch = edition('relaunch','Afterwards',{series:0,publicationType:10,isRelaunch:true});
    const catalog = [first,comic,relaunch,edition('outside','A different shelf')];
    const view = filters => completeGuide(catalog,{goals:[0,92],stories:[story],...filters}).items;
    const ids = filters => view(filters).map(i=>i.editions[0].id).sort();
    assert.deepEqual(guideSections(view({})).map(g=>g.name),['Academy','The Original Series']);
    assert.deepEqual(ids({series:92,last:0}),['comic','first']);
    assert.deepEqual(ids({classification:'relaunch'}),['relaunch']);
    assert.deepEqual(ids({classification:'young-adult'}),['first']);
    assert.deepEqual(ids({kind:'1'}),['comic']);
    assert.deepEqual(ids({arc:story.id}),['first']);
  } finally { setSeriesReferences(seriesDirectory); }
});

test('Complete Series merges a wish with a numbered arc gap and keeps other numbers outside the range', () => {
  const arc = {id:'pair',name:'Pair',series:[1],parts:[{number:1,title:'Ghost Ship'},{number:2,title:'The Peacekeepers'}]};
  const first = edition('one','Ghost Ship',{bookNumber:'1',storyArcId:arc.id,storyArcPart:1});
  const second = edition('two','The Peacekeepers',{bookNumber:'2',storyArcId:arc.id,storyArcPart:2});
  const outside = edition('third','The Children of Hamlin',{bookNumber:'3'});
  const options = {...bothGaps,series:1,last:2,stories:[arc],shelf:[copy(first),copy(second,1)]};
  const items = completeGuide([first,second,outside],options).items;
  assert.equal(items.length,1);
  assert.deepEqual(items[0].editions,[second]);
  assert.ok(items[0].onWishlist);
  assert.match(items[0].reasons.join(' '),/Missing TNG #2/);
  assert.match(items[0].reasons.join(' '),/Missing Pair/);
});

test('Complete Series keeps titles beyond the Titan run unless matching the publisher or requesting gaps', () => {
  const late = edition('late','The Forgotten War',{publisher:'Pocket Books',bookNumber:'57'});
  const standAlone = edition('other','The Valiant',{publisher:'Pocket Books',format:1});
  const anyPublisher = completeGuide([late],{...titanGuide,series:1,last:28});
  assert.deepEqual(anyPublisher.items.map(i=>i.editions),[[late]]);
  assert.equal(anyPublisher.items[0].numbering,'');
  assert.deepEqual(anyPublisher.warnings,[]);
  const numbered = completeGuide([late],{...titanGuide,includeNumberedGaps:true});
  assert.deepEqual(numbered.items,[]);
  const goals = completeGuide([late,standAlone],{...titanGuide,preferredPublisherOnly:true});
  assert.deepEqual(goals.items.map(i=>i.editions),[[standAlone]]);
  const strict = {...titanGuide,preferredPublisherOnly:true,completeSeries:[0]};
  assert.deepEqual(flagGuide([copy(usFlag)],strict).items.map(i=>i.editions),[[ukFlag]]);
  assert.deepEqual(flagGuide([copy(ukFlag)],strict).items,[]);
});
