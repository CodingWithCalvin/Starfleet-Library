import test from 'node:test';
import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {groupCovers, sameCoverGroup} from '../src/StarfleetLibrary.Server/wwwroot/shared/catalog.js';
import {coverFormatCounts} from '../src/StarfleetLibrary.Server/wwwroot/shared/cover-groups.js';
const arcs=JSON.parse(await readFile(new URL('../src/StarfleetLibrary.Server/wwwroot/shared/story-arcs.json',import.meta.url)));
const entry=(title,extra={})=>({book:{title,isbn:'',series:1,kind:0,format:2,ownership:0,bookNumber:'',...extra}});
test('cover grouping handles franchise labels, punctuation, ISBN equivalents and explicit story arc parts',()=>{
 for(const [a,b] of [['Before Dishonor','Star Trek: The Next Generation: Before Dishonor'],["The Devil's Heart",'The Devil’s Heart (Star Trek: The Next Generation)'],['Strike Zone','Strike Zone (Star Trek: The Next Generation, Book 5)'],['Q-Squared','Q Squared'],['Café','Cafe'],['Voyager: Spirit Walk: Old Wounds','Star Trek: Voyager: Spirit Walk: Old Wounds']])assert.equal(sameCoverGroup(entry(a).book,entry(b).book,arcs),true,a);
 assert.equal(sameCoverGroup(entry('Alternate title',{isbn:'0306406152'}).book,entry('Very different title',{isbn:'9780306406157'}).book,arcs),true);
 const part = {storyArcId:'dominion-war', storyArcPart:1};
 assert.equal(sameCoverGroup(entry('The Dominion War: Book 1',part).book,entry('Behind Enemy Lines',part).book,arcs),true);
 assert.equal(sameCoverGroup(entry('The Dominion War: Book 1').book,entry('Behind Enemy Lines',{isbn:'9780671024994'}).book,arcs),false);
 assert.equal(sameCoverGroup(entry('Genesis Wave: Book One').book,entry('The Genesis Wave, Book One',{isbn:'9780743411820',format:0}).book,arcs),true);
 assert.equal(sameCoverGroup(entry('Genesis Wave: Book One').book,entry('The Genesis Wave, Book Two').book,arcs),false);
 for(const [a,b] of [[entry('Gemworld, Book One'),entry('Gemworld, Book Two')],[entry('Double Helix Omnibus'),entry('Infection')],[entry('Title'),entry('Title',{kind:1})],[entry('Title'),entry('Title',{ownership:1})],[entry('Title',{bookNumber:'1'}),entry('Title',{bookNumber:'2'})]])assert.equal(sameCoverGroup(a.book,b.book,arcs),false);
});

test('format badges count each edition and follow the filtered copies',()=>{
 const copies=[entry('Genesis Wave: Book One'),entry('The Genesis Wave, Book One',{format:0}),entry('Genesis Wave: Book One',{format:0})];
 const groups=groupCovers(copies,arcs);assert.equal(groups.length,1);
 assert.deepEqual(coverFormatCounts(groups[0]),[{format:0,count:2},{format:2,count:1}]);
 assert.deepEqual(coverFormatCounts(groupCovers(copies.filter(e=>e.book.format===0),arcs)[0]),[{format:0,count:2}]);
});
test('ISBN/title bridges form consistent groups without altering editions or bridging conflicting franchises',()=>{
 const books=[entry('Alternate title',{isbn:'0306406152'}),entry('Actual title',{isbn:'9780306406157'}),entry('Star Trek: The Next Generation: Actual title')];
 const before=JSON.stringify(books);assert.equal(groupCovers(books,arcs).length,1);assert.equal(groupCovers(books,arcs)[0].length,3);assert.equal(JSON.stringify(books),before);
 assert.equal(groupCovers([books[2]],arcs)[0].length,1);
 assert.equal(groupCovers([entry('Ghost Ship'),entry('Ghost Ship',{series:7}),entry('Ghost Ship',{series:0})],arcs).length,3);
 assert.equal(sameCoverGroup(entry('Star Trek: Picard—Countdown',{isbn:'9781684068807',kind:1,series:6}).book,entry('Star Trek: Countdown',{isbn:'9781613772522',kind:1,series:7}).book,arcs),false);
});
