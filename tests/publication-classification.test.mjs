import test from 'node:test';
import assert from 'node:assert/strict';
import {filterBooks, matchesPublication, publicationLabel, publicationTypes, supportsRelaunch} from '../src/StarfleetLibrary.Server/wwwroot/shared/catalog.js';
import {reviewMetadata} from '../src/StarfleetLibrary.Server/wwwroot/review-metadata.js';

const arc = {id:'crossover',name:'A Crossover',parts:[{number:1,title:'Part one'}]};
const book = {title:'Edition',kind:0,format:0,series:0,ownership:0,bookNumber:'',publicationType:0};
const filters = {ownership:0,format:'',series:'',kind:'',reading:'',sort:'title',search:''};

test('classifications preserve generic novels and distinguish novelizations, flags, and omnibus editions', () => {
  assert.equal(publicationTypes.length,14);
  assert.deepEqual(publicationTypes.slice(11),['Novella','Short story collection','Short story']);
  assert.equal(publicationLabel(book),'Novel');
  assert.equal(matchesPublication(book,'10'),false);
  for (const type of [0,6,7,10]) {
    const edition = {...book,publicationType:type,bookNumber:'#12',isYoungAdult:true,isRelaunch:true};
    for (const filter of ['novels','numbered','young-adult','relaunch',String(type)]) assert.ok(matchesPublication(edition,filter),filter);
    assert.ok(supportsRelaunch(type));
    assert.equal(matchesPublication({...edition,bookNumber:'Part II'},'numbered'),false);
    assert.equal(matchesPublication({...edition,bookNumber:'',storyArcId:arc.id,storyArcPart:1},'numbered'),false);
  }
  for (const type of [1,2,3,4,5,8,9,11,12,13]) {
    const edition = {...book,publicationType:type,bookNumber:'12'};
    assert.equal(matchesPublication(edition,'numbered'),false);
    assert.equal(matchesPublication(edition,'novels'),false);
    assert.equal(supportsRelaunch(type),[8,9,11,12,13].includes(type));
  }
  const omnibus = {...book,bookNumber:'12',storyArcId:arc.id,storyArcPart:0};
  assert.equal(publicationLabel(omnibus),'Omnibus');
  assert.equal(matchesPublication({...book,storyArcId:'none',storyArcPart:0},'8'),false);
  for (const filter of ['0','numbered','novels']) assert.equal(matchesPublication(omnibus,filter),false);
  assert.equal(matchesPublication(omnibus,'8'),true);
  assert.equal(matchesPublication({...book,publicationType:8},'8'),true);
  const comic = {...omnibus,publicationType:1,kind:1};
  assert.equal(publicationLabel(comic),'Comic omnibus');
  assert.ok(matchesPublication(comic,'1') && matchesPublication(comic,'8'));
});

test('search and filters compose with a saved story arc and keep broad book and comic choices independent', () => {
  const entries = [
    {...book,title:'Adaptation',publicationType:7,isYoungAdult:true,storyArcId:arc.id,storyArcPart:1},
    {...book,title:'Returning',publicationType:10,isRelaunch:true,bookNumber:'3'},
    {...book,title:'Illustrated',kind:1,publicationType:1,isYoungAdult:true}
  ].map((book,id) => ({id:String(id),book}));
  const find = overrides => filterBooks(entries,{...filters,...overrides},[arc]).map(row => row.book.title);
  assert.deepEqual(find({search:'YA film novelization'}),['Adaptation']);
  assert.deepEqual(find({search:'numbered novel'}),['Returning']);
  assert.deepEqual(find({classification:'young-adult',kind:'1'}),['Illustrated']);
  assert.deepEqual(find({classification:'young-adult',arc:arc.id}),['Adaptation']);
  assert.deepEqual(find({classification:'relaunch',search:'Original novel'}),['Returning']);
});

test('reviews show only changed classification fields and treat missing flags like false', () => {
  const current = {...book,publicationType:7}, template={baseVersion:1,current:{version:1}};
  const review = metadata => reviewMetadata({...template,metadata},current);
  assert.match(review({...current,isYoungAdult:false,isRelaunch:false}),/No edition details changed/);
  const added = review({...current,isYoungAdult:true,isRelaunch:true});
  assert.match(added,/<th scope="row">Young adult audience<\/th><td>Unmarked<\/td><td>Young adult<\/td>/);
  assert.match(added,/<th scope="row">Relaunch<\/th><td>Unmarked<\/td><td>Relaunch<\/td>/);
  const removed = reviewMetadata({...template,metadata:current},{...current,isYoungAdult:true});
  assert.match(removed,/<td>Young adult<\/td><td>Unmarked<\/td>/);
  const initial = reviewMetadata({baseVersion:0,metadata:{...current,isYoungAdult:false,isRelaunch:false}});
  assert.match(initial,/Film novelization/);
  assert.doesNotMatch(initial,/Young adult|Relaunch|Unmarked/);
});
