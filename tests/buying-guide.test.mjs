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
const guide = (entries, first, last, format = null, physical = true, series = 1) => buyingGuide(entries, novels, arcs, series, format, first, last, physical);
test('owning the first DS9 Avatar paperback puts only Book Two on its buying guide', () => {
  const first = assigned('avatar', 1, 'Avatar, Book One', {series:2, isbn:'074340050X'});
  const second = assigned('avatar', 2, 'Avatar, Book Two', {series:2});
  const missing = entries => buyingGuide(entries, novels, arcs, 2, 0, 1, 1, true, true, 'avatar').items.map(i => i.title);
  assert.deepEqual(missing([first]), ['Avatar, Book Two']);
  assert.deepEqual(missing([first, second]), []);
});

test('The Left Hand of Destiny and the Destiny trilogy start their own buying guides', () => {
  const leftHand = 'the-left-hand-of-destiny';
  const bookOne = assigned(leftHand, 1, 'The Left Hand of Destiny, Book One', {series:2});
  const trilogyOne = assigned('destiny', 1, 'Gods of Night', {series:2});
  const arcItems = entries => buyingGuide(entries, novels, arcs, 2, 0, 1, 1, true).items
    .filter(item => item.key.startsWith('arc:')).map(item => item.title);
  assert.deepEqual(arcItems([bookOne]), ['The Left Hand of Destiny, Book Two']);
  assert.deepEqual(arcItems([trilogyOne]), ['Lost Souls', 'Mere Mortals']);
  const unnumbered = assigned(leftHand, null, 'The Left Hand of Destiny', {series:2});
  const report = buyingGuide([unnumbered], novels, arcs, 2, 0, 1, 1, true);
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
  const scopedGuide = (entries, startedOnly, arcId) => buyingGuide(entries,novels,[arc],1,null,51,52,false,startedOnly,arcId);
  const reasons = result => result.items.find(i => i.key==='number:1:52').reasons;
  const number = 'Missing TNG #52. ';
  const part = 'Missing Double Helix · part 2 of 6. ';
  assert.deepEqual(reasons(scopedGuide([],true,arc.id)),[
    number+'You selected the TNG numbered range.',part+'You selected this arc.'
  ]);
  assert.deepEqual(reasons(scopedGuide([],false,'')),[
    number+'You selected the TNG numbered range.',part+'You included unstarted arcs.'
  ]);
  // Both scopes generate the same gaps, but only the broader scope has a matching owned book.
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
  const selected = entries => buyingGuide(entries, novels, arcs, 1, 0, 51, 51, true, true, arc.id);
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
  const stillNeeded = guide([digital],1,1,null,false).items;
  assert.equal(stillNeeded.length,1);
  assert.deepEqual(stillNeeded[0].formats,['Print']);
  assert.deepEqual(stillNeeded[0].ownedFormats,['E-book']);
  assert.deepEqual(stillNeeded[0].reasons,['Missing TNG #1. You selected the TNG numbered range.']);
  assert.equal(stillNeeded[0].formatReason,'Missing a print copy for this run.');
  assert.equal(guide([digital],1,1).items[0].formatReason,'Print editions only is on. You have no print copy.');
  assert.equal(guide([digital],1,1,1).items[0].formatReason,'No hardcover copy in your collection.');
  assert.equal(guide([digital],1,1,2,false).items.length,0);
  const omnibus = assigned('double-helix', 0, 'Double Helix Omnibus',{format:2});
  const omnibusNeeds = guide([omnibus],51,56,null,false);
  assert.equal(omnibusNeeds.items.length,6);
  assert.ok(omnibusNeeds.items.every(item => item.ownedFormats.join() === 'E-book (omnibus)'));
  assert.ok(omnibusNeeds.items.every(item => item.formatReason === 'Missing a print copy for this run.'));
  assert.match(shoppingList(omnibusNeeds), /Already own: E-book \(omnibus\)/);
  assert.equal(guide([omnibus],51,56,2,false).items.length,0);
  assert.equal(guide([omnibus],51,56).items.length,6);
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
test('broadening a shopping list keeps every print need and includes digitally started runs and digital wishes', () => {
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
  assert.ok([...printKeys].every(k=>broadKeys.has(k)));
  assert.equal(broadKeys.size,broad.items.length);
  assert.ok(broad.items.some(i=>i.key==='number:2:2' && !printKeys.has(i.key) && i.formats.includes('Any format')));
  assert.ok(broad.items.some(i=>i.title==='A digital-only wish' && !printKeys.has(i.key)));
  const infection = broad.items.find(i=>i.key==='number:1:51');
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
  const report = guide([entry(n.title,{isbn:n.isbn,format:2,ownership:1})],10,10,null,false);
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

test('eight e-books in a 97-book series leave all 96 print needs on the broader list', () => {
  const firstNine = novels.filter(n=>n.series===0 && n.number<=9);
  assert.equal(firstNine.length,9);
  const entries = firstNine.map(n=>entry(n.title,{series:0,format:n.number===1 ? 0 : 2,isbn:n.isbn}));
  const report = physical => buyingGuide(entries,novels,[],0,null,1,97,physical);
  const print = report(true), broad = report(false);
  assert.equal(print.items.length,96);
  assert.deepEqual(broad.items.map(i=>i.key),print.items.map(i=>i.key));
  assert.equal(broad.items.filter(i=>i.ownedFormats.includes('E-book')).length,8);
  assert.ok(broad.items.every(i=>i.formats.join()==='Print'));
});

test('curated reference ISBNs are distinguished from the ISBN on a wished edition', () => {
  const novel = novels.find(n=>n.series===1 && n.number===10);
  const digitalWish = isbn => entry(novel.title,{isbn,ownership:1,format:2});
  const report = wish => buyingGuide([wish],novels,[],1,2,10,10,false);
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
  const report = buyingGuide([wish,comic,owned],novels,[],null,null,1,97,true,true,'',[],titanGuide);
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
  const report = series => buyingGuide(shelf,novels,[arc],series,null,1,1,true,true,arc.id,catalog);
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
    const report = buyingGuide(shelf,[],[],null,null,1,1);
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
  return buyingGuide(shelf, novels, [], 0, format, n, n, true, true, '', catalog, settings);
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
  assert.equal(buyingGuide([copy(cry)],novels,[],0,0,28,28,true,true,'',[cry],titanGuide).items.length,0);
});

test('strict numbering starts runs with other publishers but requires the preferred printing to fill gaps', () => {
  const third = edition('third','A Flag Full of Stars',{series:0,publisher:'Other Press',bookNumber:'1'});
  for (const [prefs,preferred,other,count] of [[titanGuide,ukFlag,usFlag,62],[pocketGuide,usFlag,ukFlag,97]]) {
    const strict = {...prefs,preferredPublisherOnly:true};
    const automatic = buyingGuide([copy(third)],novels,[],null,null,1,1,true,true,'',[usFlag,ukFlag,third],strict);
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
  const gaps = preferredPublisherOnly => buyingGuide([copy(us)],novels,[],1,0,1,1,true,true,'',[us,uk],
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
    const report = buyingGuide([wish],novels,[],series,0,1,20,true,true,'',[],titanGuide);
    assert.deepEqual(report.items.map(item => item.title),[wish.book.title]);
    assert.ok(report.warnings.some(w => w.includes('Titan Books')));
  }
  const first = assigned('avatar',1,'Avatar, Book One',{series:2});
  const avatar = buyingGuide([first],novels,arcs,2,0,1,27,true,true,'avatar',[],titanGuide);
  assert.deepEqual(avatar.items.map(item => item.title),['Avatar, Book Two']);
  assert.deepEqual(buyingGuide([],novels,[],1,0,29,63,true,true,'',[],titanGuide).items,[]);
  const custom = edition('other','Custom series',{series:20,bookNumber:'5',publisher:'Other Press'});
  const report = buyingGuide([],novels,[],20,0,5,5,true,true,'',[custom],{...titanGuide,preferredPublisherOnly:true});
  assert.deepEqual(report.items[0].editions,[custom]);
});

test('a Titan reprint fills the Pocket slot without changing its own number, ISBN or wishlist choice', () => {
  const fields = {series:0, authors:'Brad Ferguson', publisher:'Pocket Books'};
  const us = edition('us','A Flag Full of Stars',{...fields,bookNumber:'54',isbn:'9780671739188'});
  const uk = edition('uk',us.metadata.title,{...fields,publisher:'Titan Books',bookNumber:'46',isbn:'9781852863548',coverAssetId:'cover'});
  const cry = edition('cry','The Cry of the Onlies',{...fields,authors:'Judy Klass',bookNumber:'46',isbn:'9780671681678'});
  const catalog = [uk,cry,us], before = structuredClone(catalog);
  const gaps = (shelf,list=catalog,reference=novels) =>
    buyingGuide(shelf,reference,[],0,0,46,54,true,true,'',list).items.filter(i=>['number:0:46','number:0:54'].includes(i.key));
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
  assert.equal(buyingGuide(shelf,novels,[],null,null,1,97,true,true,'',[local,high]).items.length,0);
  const one = buyingGuide(shelf,novels,[],0,0,1,1,true,true,'',[local,high]).items[0];
  assert.match(one.title,/Motion Picture/);
  assert.deepEqual(one.editions,[]);
  const wish = buyingGuide([copy(local,1)],novels,[],0,0,1,1,true,true,'',[local]).items;
  assert.deepEqual(wish.map(i=>i.key),['work:bantam','number:0:1']);
  const outside = edition('other','Another numbered series',{publisher:'Other Press',series:20,bookNumber:'5'});
  assert.equal(suggestedNumberEnd([copy(outside)],20),5);
  assert.equal(buyingGuide([copy(outside)],novels,[],20,0,5,5,true,true,'',[outside]).items.length,0);
});

test('only unambiguous matches can translate an alternate printing to a Pocket number', () => {
  const pocket = edition('p','The IDIC Epidemic',{series:0,bookNumber:'38',publisher:'Pocket Books',authors:'Writer A, Writer B'});
  const foreign = (id,fields,work) => edition(id,'The I.D.I.C. Epidemic',{series:0,publisher:'Titan Books',authors:'Writer B, Writer A',...fields},work);
  const unnumbered = foreign('uk',{});
  const unrelated = foreign('other',{authors:'Different Writer',bookNumber:'38'});
  const linked = foreign('linked',{title:'Alternate title',bookNumber:'46'},pocket.workId);
  const differentSeries = foreign('elsewhere',{series:1});
  const at38 = catalog => buyingGuide([],novels,[],0,0,38,38,true,true,'',catalog).items[0].editions;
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
  const items = buyingGuide([],novels,[arc],0,0,46,54,true,true,arc.id,[printing]).items;
  assert.equal(items.length,1);
  assert.equal(items[0].key,'number:0:54');
  assert.equal(items[0].reasons.length,2);
  assert.deepEqual(items[0].editions,[printing]);
});

test('a withdrawn copy counts as owned but a withdrawn wish is never a shopping recommendation', () => {
  const old = {...edition('old','Old printing',{bookNumber:'1'}),withdrawn:true};
  const replacement = edition('new','Reprint',{bookNumber:'1'});
  const report = entries => buyingGuide(entries,[],[],1,0,1,1,true,true,'',[replacement]);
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
  const guideFor = (catalog, format = 0) => buyingGuide([],novels,[],1,format,1,1,false,true,'',catalog).items[0];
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
  const report = buyingGuide(shelf,[],[arc],null,null,1,1,false,true,'',catalog);
  assert.equal(suggestedNumberEnd([copy(first)],20,catalog),2);
  assert.equal(report.items.length,1);
  const item = report.items[0];
  assert.equal(item.key,'number:20:2');
  assert.deepEqual(item.editions,[audio,second]);
  assert.equal(item.title,audio.metadata.title);
  assert.equal(item.isbn,audio.metadata.isbn);
  assert.equal(item.reasons.length,3);
  assert.deepEqual(item.formats,['Audiobook','Print']);
  const filtered = buyingGuide(shelf,[],[arc],20,0,1,2,true,true,arc.id,catalog);
  assert.deepEqual(filtered.items.map(x=>x.editions),[[second]]);
  assert.equal(JSON.stringify(catalog),before);
});

test('a linked format can supply a shopping option without silently assigning an owned copy to an arc', () => {
  const arc = {id:'trilogy',name:'Trilogy',series:[1],parts:[{number:1,title:'Part one'}]};
  const ebook = edition('ebook','Title',{format:2,storyArcId:arc.id,storyArcPart:1});
  const print = edition('paperback','Different print title',{isbn:'9780306406157'},ebook.workId);
  const set = edition('omnibus','All three',{storyArcId:arc.id,storyArcPart:0});
  const view = shelf => buyingGuide(shelf,[],[arc],1,0,1,1,true,true,arc.id,[set,ebook,print]);
  assert.deepEqual(view([copy(ebook)]).items[0].editions,[print]);
  assert.equal(view([copy(print)]).items.length,1);
  assert.equal(view([copy(set)]).items.length,0);
});

test('wishes keep the specific catalog edition and separate unrelated works with the same title', () => {
  const paperback = edition('paper','Same title',{isbn:'9780306406157'});
  const other = edition('other','Same title',{isbn:'9780743420907'});
  const hardcover = edition('hard','Changed title',{format:1},paperback.workId);
  const stale = copy({...paperback,metadata:{...paperback.metadata,title:'Old title'}},1);
  const result = buyingGuide([copy(other),stale,copy(hardcover,1)],[],[],null,null,1,1,true,true,'',[other,paperback,hardcover]);
  assert.equal(result.items.length,1);
  assert.deepEqual(result.items[0].editions,[paperback,hardcover]);
  assert.equal(result.items[0].title,'Same title');
  assert.equal(result.items[0].isbn,paperback.metadata.isbn);
});
