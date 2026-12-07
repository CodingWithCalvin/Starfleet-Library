import {mainSeries} from './series.js';
import {arcIsbnKey, arcMatches, isArcOmnibus} from './story-arcs.js';
const brands = '(?:the )?(?:next generation|original series|animated series)|deep space (?:nine|9)|voyager|enterprise|discovery|picard|strange new worlds|titan|new frontier|vanguard|seekers|(?:starfleet )?corps of engineers|department of temporal investigations|lower decks|prodigy';
const words = text => text.replace(/[^\p{L}\p{Nd}]+/gu,' ').trim();
export function titleKey(title) {
  let text=title.normalize('NFD').replace(/\p{M}/gu,'').toLowerCase().replace(/['’]/g,'');
  text=text.replace(/\s*[(\[]([^()\[\]]+)[)\]]\s*$/, (whole,label) => new RegExp(`^(?:star trek(?: (?:${brands}))?|(?:${brands}))(?: (?:book )?[0-9]+)?$`).test(words(label)) ? '' : whole);
  let key=words(text);
  if(key.startsWith('star trek ')) key=key.slice(10).replace(new RegExp(`^(?:${brands}) (?=.+)`),'');
  else if(new RegExp(`^\\s*(?:${brands})\\s*[:—–-]\\s*\\S`).test(text))key=key.replace(new RegExp(`^(?:${brands}) `),'');
  return key.replace(/^the (?=.+)/,'');
}
function describe(book, arcs) {
  let reference=null, referenceTitle=null;
  if((book.kind??0)===0) {
    const omnibus=arcs.find(arc=>isArcOmnibus(arc,book,arcs));
    if(omnibus)reference='omnibus:'+omnibus.id;
    else {
      const matches=arcs.flatMap(arc=>arc.parts.filter(part=>arcMatches(arcs,arc,part,book)).map(part=>({arc,part})));
      if(matches.length===1) {const {arc,part}=matches[0];reference=`arc:${arc.id}:${part.number}`;referenceTitle=titleKey(part.title);}
    }
  }
  const raw=String(book.bookNumber??'').trim().replace(/^#\s*/,'');
  const number=/^\d+$/.test(raw) && +raw>0 && +raw<=1000 ? +raw : null;
  return {title:titleKey(book.title),isbn:arcIsbnKey(book.isbn),series:mainSeries(book),kind:book.kind??0,number,reference,referenceTitle};
}
function sameWork(first,second) {
  if(incompatible(first,second))return false;
  if(first.reference && second.reference)return true;
  if(first.isbn && first.isbn===second.isbn)return true;
  return !!first.title && (first.title===second.title || first.referenceTitle===second.title || first.title===second.referenceTitle);
}
function incompatible(first,second) {
  if(first.kind!==second.kind)return true;
  if(first.reference && second.reference)return first.reference!==second.reference;
  if(first.isbn && first.isbn===second.isbn)return false;
  // Other includes crossover works; title equality alone cannot bridge series.
  return first.series!==second.series || first.number!=null && second.number!=null && first.number!==second.number;
}
export const sameCoverTitle=(first,second,arcs=[])=>sameWork(describe(first,arcs),describe(second,arcs));
export const sameCoverGroup=(first,second,arcs=[])=>first.ownership===second.ownership && sameCoverTitle(first,second,arcs);
export function coverFormatCounts(entries) {
  const counts=new Map();
  for(const {book} of entries)counts.set(book.format,(counts.get(book.format)??0)+1);
  return [...counts].sort(([a],[b])=>a-b).map(([format,count])=>({format,count}));
}
// Group only filtered rows. ISBN/title bridges stay consistent in the detail copy picker.
export function groupCovers(entries,arcs=[]) {
  const works=entries.map(entry=>describe(entry.book,arcs)),parents=entries.map((_,i)=>i);
  const root=i=>{while(parents[i]!==i){parents[i]=parents[parents[i]];i=parents[i];}return i;};
  for(let i=0;i<entries.length;i++)for(let j=0;j<i;j++)
    if(entries[i].book.ownership===entries[j].book.ownership && sameWork(works[i],works[j])) {
      const left=root(i),right=root(j);
      if(left!==right && !works.some((a,x)=>root(x)===left && works.some((b,y)=>root(y)===right && incompatible(a,b))))parents[left]=right;
    }
  const groups=new Map();entries.forEach((entry,i)=>{const key=root(i);if(!groups.has(key))groups.set(key,[]);groups.get(key).push(entry);});return [...groups.values()];
}
