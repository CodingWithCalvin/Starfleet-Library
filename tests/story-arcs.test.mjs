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
test('Avatar matches each DS9 volume independently by its title, print ISBN or ebook ISBN', () => {
  const arc = arcs.find(a => a.id === 'avatar');
  assert.deepEqual(arc.series, [2]);
  assert.deepEqual(arc.parts.map(p => p.title), ['Avatar, Book One', 'Avatar, Book Two']);
  const matches = (title, isbn = '') => arc.parts.filter(part =>
    arcMatches(arcs, arc, part, entry(title, {series:2, isbn}).book)).map(part => part.number);
  for (const [number, title, ...isbns] of [
    [1, 'Avatar, Book One', '074340050X', '9780743423304', '9781471106941'],
    [2, 'Avatar, Book Two', '0743400518', '9780743423311', '9781471106958']
  ]) {
    assert.deepEqual(matches(title), [number]);
    for (const isbn of isbns) assert.deepEqual(matches('Avatar', isbn), [number]);
  }
  assert.deepEqual(matches('Avatar'), []);
  assert.deepEqual(matches('Twist of Faith'), [1, 2]);
  for (const isbn of ['9781416534150', '9781416560746']) assert.deepEqual(matches('Collected novels', isbn), [1, 2]);
});

test('The Left Hand of Destiny matches its two DS9 volumes without entering the Destiny trilogy', () => {
  const id = 'the-left-hand-of-destiny';
  const arc = arcs.find(a => a.id === id);
  const memberships = (title, extra = {}) => {
    const {book} = entry(title, {series:2, ...extra});
    return arcs.filter(a => inArc(arcs, book, a.id)).map(a => a.id);
  };
  assert.deepEqual(arc.series, [2]);
  for (const [index, word, isbn] of [[0, 'One', '0743423283'], [1, 'Two', '0743423291']]) {
    const title = 'The Left Hand of Destiny, Book ' + word;
    assert.equal(arc.parts[index].title, title);
    for (const book of [entry(title, {series:2}).book, entry('Unidentified volume', {series:7, isbn}).book]) {
      assert.deepEqual(arc.parts.filter(p => arcMatches(arcs, arc, p, book)).map(p => p.number), [index + 1]);
      assert.equal(inArc(arcs, book, 'destiny'), false);
    }
  }
  const unnumbered = 'Deep Space Nine: The Left Hand of Destiny';
  assert.deepEqual(memberships(unnumbered), [id]);
  assert.deepEqual(memberships(unnumbered + ' / The Dominion War').sort(), ['dominion-war', id]);
  assert.deepEqual(memberships(unnumbered, {series:1}), []);
  assert.deepEqual(memberships(unnumbered, {series:7}), []);
  assert.deepEqual(memberships('The Left Hand of Destiny, Book Two', {series:1}), []);
  assert.deepEqual(memberships('The Left Hand of Destiny, Book One', {series:7}), [id]);
  assert.deepEqual(memberships(unnumbered, {storyArcId:'destiny'}), ['destiny']);
  assert.deepEqual(memberships(unnumbered, {storyArcId:'none'}), []);
  assert.deepEqual(memberships(unnumbered, {isbn:'9781416551713'}), ['destiny']);
  assert.deepEqual(memberships('Destiny: volume unknown'), ['destiny']);
});

test('Double Helix identifies the missing print part while recognizing ebook omnibus coverage', () => {
  const entries = helix.parts.slice(0,5).map(part=>entry(`Double Helix, Book ${part.number}: ${part.title}`,{isbn:part.isbns[0]}));
  entries.push(structuredClone(entries[0]),entry('Double Helix Omnibus',{format:2}));
  const before = JSON.stringify(entries);
  const print = storyArcReport(entries,arcs,helix,null,true);
  assert.equal(print.ownedCount,5);
  assert.deepEqual(print.slots.filter(slot=>slot.missing).map(slot=>slot.part.title),['The First Virtue']);
  assert.equal(print.slots[5].otherFormats.length,1);
  const all = storyArcReport(entries,arcs,helix,null);
  assert.equal(all.ownedCount,6);
  assert.equal(all.slots[5].status,'Owned via omnibus');
  assert.equal(JSON.stringify(entries),before);
  entries.push(entry('The First Virtue',{ownership:1}));
  assert.equal(storyArcReport(entries,arcs,helix,null,true).slots[5].status,'On wishlist');
  entries.push(entry('The First Virtue',{format:1}));
  assert.equal(storyArcReport(entries,arcs,helix,null,true).ownedCount,6);
  assert.equal(storyArcReport(entries,arcs,helix,0).ownedCount,5);
});
test('Day of Honor credits the four numbered novels across franchises and tracks the companions separately', () => {
  const arc = arcs.find(a => a.id === 'day-of-honor');
  const books = [
    entry('Day of Honor: Ancient Blood', {isbn:'0671002384'}),
    entry('Day of Honor: Armageddon Sky', {series:7, isbn:'9780671006754'}),
    entry('Her Klingon Soul: Day of Honor', {series:3}),
    entry("Treaty’s Law: Day of Honor", {series:7}),
    entry('Armageddon Sky', {series:2, format:2})
  ];
  const report = series => storyArcReport(books, arcs, arc, null, true, series);
  assert.deepEqual(report(null).slots.map(s => !s.missing), [true,true,true,true,false,false]);
  assert.deepEqual(report(2).slots.map(s => s.part.label), ['Book 2 of 4','Young-reader companion']);
  assert.deepEqual(report(3).slots.map(s => s.part.label), ['Book 3 of 4','Television novelization']);
  assert.deepEqual(report(0).slots.map(s => s.part.title), ["Treaty's Law"]);
  const optOut = entry('Her Klingon Soul', {isbn:'9780671002404', storyArcId:'none', series:3});
  assert.equal(storyArcReport([optOut], arcs, arc, null).ownedCount, 0);
  const episode = entry('Day of Honor', {isbn:'9780743455916', series:3});
  assert.deepEqual(storyArcReport([episode], arcs, arc, null).slots.map(s => !s.missing), [false,false,false,false,true,false]);
  for (const ambiguous of [entry('Day of Honor', {series:7}), entry('Honor Bound', {series:7, isbn:'9780743457170'})])
    assert.equal(storyArcReport([ambiguous], arcs, arc, null).ownedCount, 0);
  const omnibus = entry('Day of Honor', {isbn:'9780743455909', series:7, format:2});
  assert.equal(storyArcReport([omnibus], arcs, arc, 2).ownedCount, 6);
  assert.equal(storyArcReport([omnibus], arcs, arc, null, true).ownedCount, 0);
});

test('crossover finales fill their own slots and keep the other novels on the list', () => {
  const invasion = arcs.find(a => a.id === 'invasion');
  const gateways = arcs.find(a => a.id === 'gateways');
  const fury = entry('The Final Fury', {isbn:'9780671541811',series:3});
  assert.deepEqual(storyArcReport([fury], arcs, invasion, null).slots.map(s => !s.missing), [false,false,false,true]);
  const voyager = entry("No Man's Land", {isbn:'9780743418577',series:3});
  const finale = entry('What Lay Beyond', {series:7});
  assert.deepEqual(storyArcReport([voyager,finale], arcs, gateways, null).slots.map(s => !s.missing),
    [false,false,false,false,true,false,true]);
});
test('arc matching uses exact ISBN/title variants and reports uncertain entries', () => {
  const book = entry('Star Trek: The Next Generation: Double Helix, Book One: Infection').book;
  assert.equal(arcMatches(arcs,helix,helix.parts[0],book),true);
  assert.equal(arcMatches(arcs,helix,helix.parts[1],book),false);
  assert.equal(arcMatches(arcs,helix,helix.parts[0],{...book,kind:1}),false);
  assert.equal(arcMatches(arcs,helix,helix.parts[0],{...book,title:'Double Helix Infection unrelated sequel'}),false);
  const conflicting = {...book,isbn:helix.parts[1].isbns[0],series:3};
  assert.equal(arcMatches(arcs,helix,helix.parts[0],conflicting),false);
  assert.equal(arcMatches(arcs,helix,helix.parts[1],conflicting),true);
  assert.equal(storyArcReport([entry('Double Helix Collection')],arcs,helix,null).unmatched.length,1);
  const destiny = arcs.find(arc=>arc.id==='destiny');
  assert.equal(arcMatches(arcs,destiny,destiny.parts[2],entry('Lost Souls (Destiny, Book III)',{series:7}).book),true);
});
