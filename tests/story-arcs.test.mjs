import test from 'node:test';
import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {arcIsbnKey, arcMatches, inArc, storyArcReport} from '../src/StarfleetLibrary.Server/wwwroot/shared/story-arcs.js';
const arcs = JSON.parse(await readFile(new URL('../src/StarfleetLibrary.Server/wwwroot/shared/story-arcs.json', import.meta.url)));
const helix = arcs.find(arc => arc.id === 'double-helix');
const entry = (title, extra = {}) => ({book: {title, isbn:'', series:1, kind:0, format:0, ownership:0, bookNumber:'', ...extra}});
test('story reference has complete, sourced sets with valid ISBNs', () => {
  assert.equal(arcs.length,17);
  assert.equal(new Set(arcs.map(a => a.id)).size, arcs.length);
  assert.equal(arcs.reduce((sum, arc) => sum + arc.parts.length,0),77);
  const editions = new Set();
  for (const arc of arcs) {
    assert.deepEqual(arc.parts.map(part => part.number), Array.from({length:arc.parts.length},(_,i)=>i+1));
    assert.ok(arc.sources.length && arc.series.length);
    for (const part of arc.parts) assert.ok((part.series ?? arc.series).every(series => arc.series.includes(series)));
    for (const isbn of [...arc.parts.flatMap(part=>part.isbns), ...arc.omnibusIsbns]) {
      const key = arcIsbnKey(isbn);
      assert.ok(key && !editions.has(key), `Invalid or repeated ISBN ${isbn} in ${arc.name}`);
      editions.add(key);
    }
  }
});
test('the Avatar and Left Hand shopping references list each volume and the Avatar omnibus editions', () => {
  const avatar = arcs.find(arc => arc.id === 'avatar');
  const leftHand = arcs.find(arc => arc.id === 'the-left-hand-of-destiny');
  for (const arc of [avatar, leftHand]) {
    assert.deepEqual(arc.series, [2]);
    assert.deepEqual(arc.parts.map(part => part.title), [arc.name + ', Book One', arc.name + ', Book Two']);
  }
  assert.deepEqual(avatar.parts.map(part => part.isbns), [
    ['9780743400503', '9780743423304', '9781471106941'],
    ['9780743400510', '9780743423311', '9781471106958']
  ]);
  assert.deepEqual(avatar.omnibusIsbns, ['9781416534150', '9781416560746']);
  assert.ok(leftHand.parts[0].isbns.includes('9780743423281'));
  assert.ok(leftHand.parts[1].isbns.includes('9780743423298'));
});

test('an edition belongs only to its chosen arc, even with a known ISBN or omnibus title', () => {
  for (const book of [entry('Avatar, Book One', {series:2, isbn:'074340050X'}).book,
                      entry('The Left Hand of Destiny', {series:2, isbn:'0743423283'}).book,
                      entry('Twist of Faith', {isbn:'9781416534150'}).book]) {
    for (const storyArcId of [undefined, '', 'none', 'unknown-id']) {
      const unassigned = {...book, storyArcId};
      assert.equal(arcs.some(arc => inArc(arcs, unassigned, arc.id)), false);
      assert.equal(arcs.some(arc => arc.parts.some(part => arcMatches(arcs, arc, part, unassigned))), false);
    }
    const assigned = {...book, storyArcId:'avatar', storyArcPart:2};
    assert.deepEqual(arcs.filter(arc => inArc(arcs, assigned, arc.id)).map(arc => arc.id), ['avatar']);
    const avatar = arcs.find(arc => arc.id === 'avatar');
    assert.deepEqual(avatar.parts.filter(part => arcMatches(arcs, avatar, part, assigned)).map(part => part.number), [2]);
  }
});

test('Double Helix identifies the missing print part while recognizing ebook omnibus coverage', () => {
  const entries = helix.parts.slice(0,5).map(part=>entry(`Double Helix, Book ${part.number}: ${part.title}`,{isbn:part.isbns[0], storyArcId:helix.id, storyArcPart:part.number}));
  entries.push(structuredClone(entries[0]),entry('Double Helix Omnibus',{format:2,storyArcId:helix.id,storyArcPart:0}));
  const before = JSON.stringify(entries);
  const print = storyArcReport(entries,arcs,helix,null,true);
  assert.equal(print.ownedCount,5);
  assert.deepEqual(print.slots.filter(slot=>slot.missing).map(slot=>slot.part.title),['The First Virtue']);
  assert.equal(print.slots[5].otherFormats.length,1);
  const all = storyArcReport(entries,arcs,helix,null);
  assert.equal(all.ownedCount,6);
  assert.equal(all.slots[5].status,'Owned via omnibus');
  assert.equal(JSON.stringify(entries),before);
  entries.push(entry('The First Virtue',{ownership:1,storyArcId:helix.id,storyArcPart:6}));
  assert.equal(storyArcReport(entries,arcs,helix,null,true).slots[5].status,'On wishlist');
  entries.push(entry('The First Virtue',{format:1,storyArcId:helix.id,storyArcPart:6}));
  assert.equal(storyArcReport(entries,arcs,helix,null,true).ownedCount,6);
  assert.equal(storyArcReport(entries,arcs,helix,0).ownedCount,5);
});
test('Day of Honor credits the four numbered novels across franchises and tracks the companions separately', () => {
  const arc = arcs.find(a => a.id === 'day-of-honor');
  const member = (part, title, fields) => entry(title, {...fields, storyArcId:arc.id, storyArcPart:part});
  const books = [
    member(1, 'Day of Honor: Ancient Blood', {isbn:'0671002384'}),
    member(2, 'Day of Honor: Armageddon Sky', {series:7, isbn:'9780671006754'}),
    member(3, 'Her Klingon Soul: Day of Honor', {series:3}),
    member(4, "Treaty’s Law: Day of Honor", {series:7}),
    member(2, 'Armageddon Sky', {series:2, format:2})
  ];
  const report = series => storyArcReport(books, arcs, arc, null, true, series);
  assert.deepEqual(report(null).slots.map(s => !s.missing), [true,true,true,true,false,false]);
  assert.deepEqual(report(2).slots.map(s => s.part.label), ['Book 2 of 4','Young-reader companion']);
  assert.deepEqual(report(3).slots.map(s => s.part.label), ['Book 3 of 4','Television novelization']);
  assert.deepEqual(report(0).slots.map(s => s.part.title), ["Treaty's Law"]);
  const optOut = entry('Her Klingon Soul', {isbn:'9780671002404', storyArcId:'none', series:3});
  assert.equal(storyArcReport([optOut], arcs, arc, null).ownedCount, 0);
  const episode = member(5, 'Day of Honor', {isbn:'9780743455916', series:3});
  assert.deepEqual(storyArcReport([episode], arcs, arc, null).slots.map(s => !s.missing), [false,false,false,false,true,false]);
  for (const ambiguous of [entry('Day of Honor', {series:7}), entry('Honor Bound', {series:7, isbn:'9780743457170'})])
    assert.equal(storyArcReport([ambiguous], arcs, arc, null).ownedCount, 0);
  const omnibus = member(0, 'Day of Honor', {isbn:'9780743455909', series:7, format:2});
  assert.equal(storyArcReport([omnibus], arcs, arc, 2).ownedCount, 6);
  assert.equal(storyArcReport([omnibus], arcs, arc, null, true).ownedCount, 0);
});

test('crossover finales fill their own slots and keep the other novels on the list', () => {
  const invasion = arcs.find(a => a.id === 'invasion');
  const gateways = arcs.find(a => a.id === 'gateways');
  const fury = entry('The Final Fury', {isbn:'9780671541811',series:3,storyArcId:invasion.id,storyArcPart:4});
  assert.deepEqual(storyArcReport([fury], arcs, invasion, null).slots.map(s => !s.missing), [false,false,false,true]);
  const voyager = entry("No Man's Land", {isbn:'9780743418577',series:3,storyArcId:gateways.id,storyArcPart:5});
  const finale = entry('What Lay Beyond', {series:7,storyArcId:gateways.id,storyArcPart:7});
  assert.deepEqual(storyArcReport([voyager,finale], arcs, gateways, null).slots.map(s => !s.missing),
    [false,false,false,false,true,false,true]);
});
test('a chosen arc without a part stays unnumbered even for a known novel or omnibus ISBN', () => {
  for (const book of [entry('Infection', {isbn:helix.parts[0].isbns[0], storyArcId:helix.id}),
                      entry('Double Helix Omnibus', {isbn:helix.omnibusIsbns[0], storyArcId:helix.id})]) {
    const report = storyArcReport([book], arcs, helix, null);
    assert.equal(report.ownedCount, 0);
    assert.deepEqual(report.unmatched, [book]);
  }
  const comic = entry('Infection', {kind:1, storyArcId:helix.id, storyArcPart:1});
  assert.ok(inArc(arcs, comic.book, helix.id));
  assert.equal(storyArcReport([comic], arcs, helix, null).ownedCount, 0);
});
