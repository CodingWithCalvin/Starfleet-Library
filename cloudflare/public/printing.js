import {seriesNames, seriesCodes, formats, catalogLabel, numberedReport} from './catalog.js';
import {arcLabel, arcIsbnKey, storyArcReport, partLabel} from './story-arcs.js';
import {buyingGuide} from './buying-guide.js';

export function wishlistPrintDocument(entries, arcs, scope) {
  return {title:'Wishlist',scope,rows:entries.filter(e=>e.book.ownership===1).map(({book})=>({title:book.title,authors:book.authors,
    identification:[catalogLabel(book),book.bookNumber?.trim()?'#'+book.bookNumber.trim().replace(/^#/,''):'',arcLabel(arcs,book)].filter(Boolean).join(' · '),format:formats[book.format],isbn:book.isbn})),
    notes:['Each row is a saved wishlist edition. Check off a row when found.']};
}
export function missingPrintDocument(entries, novels, arcs, mode, series, format, first, last, physicalOnly, startedArcsOnly, arcId) {
  if(!arcs || !novels)throw new Error('The book references are still loading. Retry printing once they have loaded.');
  const formatLabel=physicalOnly?'Print books':formats[format]??'Any format';
  let scope=[seriesNames[series]??'All series',arcs.find(a=>a.id===arcId)?.name??'All story arcs',formatLabel].join(' · ');
  const rows=[],notes=['ISBNs for missing books are reference editions; check the format and ISBN of the copy you find. Blank authors or ISBNs are unknown.'];
  if(mode==='buying') {
    const guide=buyingGuide(entries,novels,arcs,series,format,first,last,physicalOnly,startedArcsOnly,arcId);
    rows.push(...guide.items.map(item=>({title:item.title,authors:entries.find(e=>e.book.ownership===1 && e.book.title.toLowerCase()===item.title.toLowerCase())?.book.authors??'',identification:item.reasons.join(' · '),format:item.formats.join(', '),isbn:item.isbn})));
    notes.push(...guide.warnings);
  } else if(mode==='arcs') {
    for(const arc of arcs.filter(a=>(series==null || a.series.includes(series)) && (!arcId || a.id===arcId))) {
      const report=storyArcReport(entries,arcs,arc,format,physicalOnly,series);
      if(!arcId && startedArcsOnly && !report.ownedCount && !report.unmatched.length)continue;
      rows.push(...report.slots.filter(s=>s.missing).map(s=>({title:s.part.title,authors:'',identification:arc.name+' · '+partLabel(s.part),format:formatLabel,isbn:s.part.isbns.map(arcIsbnKey).find(Boolean)??''})));
      if(report.unmatched.length)notes.push(`${arc.name}: review ${report.unmatched.length} unmatched owned titles.`);
    }
  } else if(mode==='numbers') {
    const report=numberedReport(entries,series,format,first,last,physicalOnly,arcId,arcs,novels);
    for(const slot of report.slots.filter(s=>s.missing)) {
      const reference=novels.find(n=>n.series===series && n.number===slot.number);
      rows.push({title:reference?.title??'Title unknown',authors:'',identification:`${seriesCodes[series]} #${slot.number}`,format:formatLabel,isbn:reference?.isbn??''});
    }
    notes.push(`Based on saved book numbers; ${report.needsNumber.length} owned editions have blank or invalid numbers. Review numbering before shopping.`);
  } else throw new Error('Unknown print view.');
  if(mode!=='arcs' && series!=null)scope+=` · Range #${first}–#${last}`;
  if(mode!=='numbers' && !arcId)scope+=startedArcsOnly?' · Started story arcs only':' · All supported story arcs';
  return {title:mode==='buying'?'Buying guide':mode==='arcs'?'Missing story-arc books':'Missing numbered books',scope,rows,notes};
}

let returnFocus=null, returnScroll=0;
const $=id=>document.getElementById(id);
const element=(tag,text='',className='')=>{const e=document.createElement(tag);e.textContent=text;e.className=className;return e;};
export function closePrintPreview(restore=true) {
  $('print-preview').hidden=true; $('print-page').replaceChildren(); document.body.classList.remove('print-preview-open');
  if(restore){returnFocus?.focus({preventScroll:true});window.scrollTo(0,returnScroll);} returnFocus=null;
}
export function initializePrinting() {
  $('print-back').addEventListener('click',()=>closePrintPreview());
  $('print-now').addEventListener('click',()=>window.print());
  document.addEventListener('keydown',event=>{if(event.key==='Escape' && !$('print-preview').hidden){event.preventDefault();closePrintPreview();}});
}
export function showPrintPreview(report) {
  returnFocus=document.activeElement; returnScroll=window.scrollY;
  const page=$('print-page');page.replaceChildren();
  page.append(element('div','STARFLEET LIBRARY','print-brand'),element('h1',report.title),element('p',report.scope,'scope'),
    element('p',`${report.rows.length} ${report.rows.length===1?'item':'items'} · Prepared ${new Date().toLocaleDateString()}`,'prepared'));
  if(!report.rows.length)page.append(element('p','No books match these filters.','empty'));
  else {
    const table=element('table'),head=element('thead'),heading=element('tr'),body=element('tbody');
    for(const [label,cls] of [['','check'],['Book / author','book'],['Series / part','identification'],['Format','format'],['ISBN','isbn']]){
      const th=element('th',label,'print-'+cls); th.scope='col'; if(!label)th.setAttribute('aria-label','Found');heading.append(th);
    }
    head.append(heading);table.append(head,body);
    for(const row of report.rows){
      const tr=element('tr'),check=element('td'),book=element('td');check.append(element('span','','tick'));
      book.append(element('strong',row.title),element('span',row.authors??'','author'));
      tr.append(check,book,element('td',row.identification),element('td',row.format),element('td',row.isbn||'—','isbn-value'));body.append(tr);
    }
    page.append(table);
  }
  if(report.notes.length){const notes=element('aside','','notes');report.notes.forEach(note=>notes.append(element('p',note)));page.append(notes);}
  document.body.classList.add('print-preview-open');$('print-preview').hidden=false;window.scrollTo(0,0);$('print-back').focus();
}
