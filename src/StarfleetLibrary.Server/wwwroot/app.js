import {seriesNames, seriesCodes, formats, readingStates, filterBooks, suggestedNumberEnd} from '/shared/catalog.js';
import {buyingGuide, parseNumberedReference} from '/shared/buying-guide.js';
import {passwordDialogs, readPasswordLink} from './passwords.js';
import {viewFromLocation, sharedCollectionRoute, sharedCollectionUrl, showFriends, showPublicFriendship} from './sharing.js?v=public-friends';
import {bookScanner} from './book-scanner.js';

const $ = selector => document.querySelector(selector);
const escape = value => String(value ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const options = (values, all) => (all === undefined ? '' : `<option value="">${escape(all)}</option>`) + values.map((v,i) => `<option value="${i}">${escape(v)}</option>`).join('');
const publicationTypes = ['Novel','Comic','Reference book','Technical manual','Guide','Other licensed publication'];
const states = ['Pending','Approved','Rejected','Superseded'];
const titles = {catalog:'Book catalog',collection:'Collection',wishlist:'Wishlist',guide:'Buying guide',reviews:'Review submissions',submissions:'My submissions',account:'Your account',admin:'Administration'};
titles.import='Import collection';
titles.friends='Friends';
titles.shared='Shared collection';
const descriptions = {catalog:'Officially licensed Star Trek publications, curated together.',collection:'Your editions, reading progress and notes. Available wherever you sign in.',wishlist:'The next additions to your library.',guide:'A quick shopping list of wishes, numbered gaps and missing story parts.',reviews:'Verify the edition and its licensing evidence. Three other members must approve each revision.',submissions:'Track your definitions and proposed corrections.',account:'Manage your library sign-in and devices.'};
descriptions.admin='Review shared book data, handle reports and manage catalog availability.';
descriptions.import='Import your collection and wishlist from an Excel workbook.';
descriptions.friends='Manage your friends and choose who can see your collection.';
descriptions.shared='';
const defaults = () => ({search:'',series:'',arc:'',format:'',kind:'',reading:'',sort:'title',layout:'covers',first:1,last:97,physical:true});
const state = {account:null, editions:[], copies:[], ownEditions:[], withdrawn:[], proposals:[], arcs:[], novels:[], view:'catalog', filters:{}, generation:0};
const passwordLink = readPasswordLink();
const passwords = passwordDialogs({api, modal, busy, finishSignIn, rememberDestination, refreshAccount});
const destinationKey = 'starfleet.signin.destination';
const filters = () => state.filters[state.view] ??= defaults();
const scanner = bookScanner({
  api, escape, cover, formats,
  viewEdition: item => {
    if (!edition(item.id)) state.editions.push(item);
    showEdition(item.id);
  },
  submitEdition: code => {
    metadataForm();
    const form = $('#definition-form');
    if (form) form.elements[code.kind === 'isbn' ? 'isbn' : 'publisherIdentifier'].value = code.value;
  },
  searchTitle: () => {
    const loaded = state.view === 'catalog' ? Promise.resolve() : navigate('catalog');
    $('#search').focus();
    $('#search').select();
    return loaded;
  },
  signIn: () => passwords.login('', 'Sign in to check your collection and wishlist.')
});

async function apiResponse(path, method='GET', data, signal) {
  const headers = {};
  if (method !== 'GET') headers['X-CSRF-Token'] = state.account?.csrf ?? '';
  let body;
  if (data instanceof Blob) {body=data;headers['Content-Type']='application/octet-stream';}
  else if (data !== undefined) {body=JSON.stringify(data);headers['Content-Type']='application/json';}
  const response = await fetch(path,{method,headers,body,signal,credentials:'same-origin',cache:'no-store'});
  const result = response.status === 204 ? null : await response.json().catch(() => null);
  if (!response.ok) {
    const error = new Error(result?.error ?? (response.status === 401 ? 'Sign in to continue.' : response.status === 429 ? 'Too many attempts. Please try again later.' : `The request failed (${response.status}). Please try again.`));
    error.status = response.status;
    throw error;
  }
  return {data: result, headers: response.headers};
}
async function api(path, method, data, signal) {
  return (await apiResponse(path, method, data, signal)).data;
}
function message(text) {$('#notice').textContent=text;$('#notice').hidden=!text;}
function modal(title, html) {
  $('#dialog-title').textContent=title;$('#dialog-content').innerHTML=html;$('#dialog-error').hidden=true;
  if (!$('#dialog').open) $('#dialog').showModal();
}
function closeModal() {$('#dialog').close();}
function clearDialog() {
  $('#dialog-content').replaceChildren();
  $('#dialog-title').textContent='';
  $('#dialog-error').textContent='';
}
async function busy(button, action) {
  if(button) button.disabled=true;
  try {await action();}
  catch(error) {
    if($('#dialog').open){$('#dialog-error').textContent=error.message;$('#dialog-error').hidden=false;}
    else message(error.message);
  } finally {if(button) button.disabled=false;}
}
function cover(metadata, css='') {
  return metadata.coverAssetId ? `<img class="${css}" src="/api/covers/${encodeURIComponent(metadata.coverAssetId)}" alt="Cover of ${escape(metadata.title)}" loading="lazy">` :
    `<span class="cover-placeholder ${css}"><small>STAR TREK</small>${escape(metadata.title)}</span>`;
}
function edition(id) {return [...state.editions,...state.ownEditions].find(e => e.id === id);}
function activeCopies() {return state.copies.filter(c => !c.deleted);}
function entries() {return activeCopies().map(c => {const e=edition(c.editionId);return e ? {id:c.id,book:{...e.metadata,...c,workId:e.workId},edition:e,copy:c}:null;}).filter(Boolean);}
function snapshotFilters() {
  const f=filters(); for(const name of ['search','series','arc','format','kind','reading','sort','layout']) f[name]=$('#'+name).value;
  f.first=Number($('#first').value);f.last=Number($('#last').value);f.physical=$('#physical').checked;
}
function restoreFilters() {
  const f=filters();for(const name of ['search','series','arc','format','kind','reading','sort','layout','first','last']) $('#'+name).value=f[name];
  $('#physical').checked=f.physical;
}
async function loadCollection() {
  const memberId=state.account?.member?.id;
  if(!memberId){state.copies=[];state.ownEditions=[];state.withdrawn=[];return;}
  const data=await api('/api/collection');
  if(state.account?.member?.id!==memberId)return;
  state.copies=data.copies;state.ownEditions=data.editions;state.withdrawn=data.withdrawn;
}
async function loadCatalog() {
  const result=[];let total=1;
  while(result.length<total){const page=await api('/api/catalog?skip='+result.length);total=page.total;if(!page.editions.length)break;result.push(...page.editions);}
  state.editions=result;
}
async function navigate(view, push=true) {
  if(!Object.hasOwn(titles,view))view='catalog';
  scanner.close();
  if($('#dialog').open)closeModal();
  clearDialog();
  if(state.view) snapshotFilters();state.view=view;const generation=++state.generation;
  if(push) history.pushState(null,'','/?view='+view);
  state.shared=null;
  hidePublicFriendship();
  const sharedRoute=view==='shared'?sharedCollectionRoute():null;
  document.body.dataset.view=view;$('#page-title').textContent=titles[view];$('#page-description').textContent=descriptions[view];
  const navView=sharedRoute?.type==='friend'?'friends':view;
  document.querySelectorAll('nav [data-view]').forEach(b => b.setAttribute('aria-current',b.dataset.view===navView?'page':'false'));
  $('#controls').hidden=['account','reviews','submissions','admin','import','friends','shared'].includes(view);
  $('#submit-book').hidden=['account','import','friends','shared'].includes(view);$('#print').hidden=!['guide','wishlist'].includes(view);
  $('#share-collection').hidden=view!=='collection'||!state.account?.member;
  $('#scan-button').hidden=!['collection','wishlist','guide','catalog'].includes(view)||(view!=='catalog'&&!state.account?.member);
  $('#layout').disabled=view==='guide';$('#reading').disabled=['guide','catalog','shared'].includes(view);
  $('#reading').closest('label').hidden=view==='shared';
  $('#sort option[value="newest"]').hidden=view==='shared';
  restoreFilters();message('');$('#result-count').textContent='';
  if(view!=='catalog'&&!(view==='shared'&&sharedRoute?.type!=='friend')&&!state.account?.member){renderSignIn();return;}
  $('#content').innerHTML='<p class="empty">Loading…</p>';
  try {
    if(view==='friends'){
      await showFriends({api,busy,escape,message,current:()=>generation===state.generation});return;
    }
    if(view==='shared'){
      if(!sharedRoute){sharedUnavailable();return;}
      const {data: collection, headers} = await apiResponse(sharedRoute.endpoint);
      if(generation!==state.generation)return;
      state.shared=collection;
      $('#page-title').textContent=collection.displayName+'’s collection';
      $('#page-description').textContent=sharedRoute.type==='friend'?'Books owned by your friend.':'Public book collection.';
      $('#controls').hidden=false;
      if (sharedRoute.type !== 'friend') {
        void showPublicFriendship({
          element: $('#public-friendship'), route: sharedRoute, contentLocation: headers.get('Content-Location'),
          signedIn: !!state.account?.member, api,
          signIn: () => passwords.login('', 'Sign in to send this member a friend request.'),
          current: () => generation === state.generation && state.shared === collection,
          unavailable: sharedUnavailable
        });
      }
    }
    if(['collection','wishlist','guide','import'].includes(view))await loadCollection();
    if(view==='catalog')await Promise.all([loadCatalog(),loadCollection()]);
    if(['reviews','submissions'].includes(view)){
      const [proposals, validation]=await Promise.all([api('/api/proposals?mine='+(view==='submissions')),view==='reviews'?api('/api/spreadsheet-imports/validation'):[]]);
      if(generation!==state.generation)return;
      state.proposals=proposals;state.validation=validation;
    }
    if(view==='admin'){await renderAdmin();return;}
    if(view==='import'){await renderImport();return;}
    if(generation===state.generation)render();
  } catch(error){if(generation===state.generation){if(view==='shared'&&error.status===404){sharedUnavailable();return;}$('#content').innerHTML='<p class="empty">This view could not be loaded. Your saved library is unchanged.</p>';message(error.message);}}
}
function hidePublicFriendship() {
  const panel = $('#public-friendship');
  panel.hidden = true;
  panel.replaceChildren();
}
function sharedUnavailable() {
  state.shared=null;
  hidePublicFriendship();
  if ($('#dialog').open) closeModal();
  $('#controls').hidden=true;
  $('#page-description').textContent='';$('#result-count').textContent='';
  $('#page-title').textContent='Collection unavailable';
  $('#content').innerHTML='<p class="empty">Check the link or ask the member if they are still sharing this collection.</p>';
}
function signInButtons() {
  return '<div class="actions"><button data-action="signin" class="primary">Sign in</button><button data-action="register">Create an account</button></div>';
}

async function refreshAccount() {
  applyAccount(await api('/api/account'));
  return state.account.member;
}
function applyAccount(account) {
  if(state.account?.member && state.account.member.id!==account.member?.id){
    Object.assign(state,{copies:[], ownEditions:[], withdrawn:[], proposals:[], validation:[], importId:null, importPreview:null, importRow:null, shared:null, filters:{}, view:null});
  }
  state.account=account;
  $('#account-button').textContent=account.member?.displayName??'Sign in';
  $('#admin-nav').hidden=!account.member?.isAdmin;
}

function rememberDestination() {
  // Store only library destinations. Passwords and email verification tokens stay out of storage.
  const query = new URLSearchParams(location.search);
  const shared = state.view === 'shared' ? sharedCollectionRoute() : null;
  const destination = {
    view: state.view,
    connect: query.get('connect'),
    definition: query.get('definition'),
    friend: shared?.type === 'friend' ? shared.key : null,
    handle: shared?.type === 'handle' ? shared.key : null,
    publicCollection: shared?.type === 'public' ? shared.key : null,
    expires: Date.now() + 30 * 60 * 1000
  };
  try { sessionStorage.setItem(destinationKey, JSON.stringify(destination)); } catch {}
}

async function finishSignIn() {
  const member = await refreshAccount();
  if (!member) return false;
  const scanned = scanner.takeSignInCode();
  closeModal();
  const current = new URLSearchParams(location.search);
  let remembered;
  try {
    const saved = JSON.parse(sessionStorage.getItem(destinationKey));
    if (passwordLink && saved?.expires > Date.now()) remembered = saved;
    sessionStorage.removeItem(destinationKey);
  } catch {}
  const view = viewFromLocation(remembered?.view || (state.view === 'catalog' ? 'collection' : state.view));
  const connect = current.get('connect') || remembered?.connect;
  const definition = current.get('definition') || remembered?.definition;
  const shared = sharedCollectionRoute() || (remembered?.friend ? {type:'friend',key:remembered.friend} :
    remembered?.handle ? {type:'handle',key:remembered.handle} :
    remembered?.publicCollection ? {type:'public',key:remembered.publicCollection} : null);
  if(view==='shared'&&shared) history.replaceState(null,'',sharedCollectionUrl(shared.type,shared.key));
  await navigate(definition ? 'catalog' : view, false);
  const destination = new URL(state.view==='shared'&&shared ? sharedCollectionUrl(shared.type,shared.key) : '/?view='+state.view, location.origin);
  if (connect) destination.searchParams.set('connect', connect);
  if (definition) destination.searchParams.set('definition', definition);
  history.replaceState(null, '', destination.pathname + destination.search);
  if (connect) await nativeConnect(connect);
  else if (definition) showEdition(definition);
  else if (scanned) await scanner.recheck(scanned);
  return true;
}
function renderSignIn() {
  const prompt=state.view==='friends'?'Sign in to add friends and manage collection sharing.':state.view==='shared'?'Sign in with the account your friend connected with.':'Use your library email and password to see your collection and wishlist.';
  $('#content').innerHTML=`<section class="account-panel"><h2>Sign in to your library</h2><p>${prompt}</p>${signInButtons()}</section>`;
}
function render() {
  if(['admin','import','friends'].includes(state.view))return;
  if(state.view==='account'){renderAccount();return;}
  if(['reviews','submissions'].includes(state.view)){renderReviews();return;}
  if(state.view==='guide'){renderGuide();return;}
  const f=filters(),ownership=state.view==='wishlist'?1:0;
  const shared=state.view==='shared';
  if(shared&&!state.shared)return;
  const available=shared?state.shared.editions:state.editions;
  const source=state.view==='catalog'||shared?available.map(e=>({id:e.id,edition:e,count:e.count??1,book:{...e.metadata,ownership:0,readingStatus:0,workId:e.workId}})):entries();
  const rows=filterBooks(source,{...f,ownership},state.arcs);
  const itemCount=rows.reduce((sum,row)=>sum+(row.count??1),0);
  $('#result-count').textContent=state.view==='catalog'?`${itemCount} editions`:`${itemCount} ${itemCount===1?'copy':'copies'}`;
  if(shared&&!rows.length){
    $('#content').innerHTML=source.length?'<p class="empty">No books match these filters.</p>':'<p class="empty">There are no books to show in this collection yet.</p>';
    return;
  }
  if(!rows.length){$('#content').innerHTML=`<div class="empty"><h2>${source.length?'No matching books':'Your next discovery starts here'}</h2><p>${source.length?'Try another search or clear your filters.':state.view==='catalog'?'The community catalog is waiting for its first approved editions.':'Browse the book catalog to add an approved edition.'}</p>${state.view==='catalog'?'':'<button data-go="catalog">Browse book catalog</button>'}</div>`;return;}
  if(f.layout==='table') {
    $('#content').innerHTML=`<div class="table-wrap"><table><thead><tr><th>Title</th><th>Author</th><th>Series / #</th><th>Format</th>${shared?'<th>Copies</th>':''}<th>ISBN</th></tr></thead><tbody>${rows.map(r=>`<tr><td><button class="link" data-edition="${r.edition.id}" ${r.copy?`data-copy="${r.id}"`:''}>${escape(r.book.title)}</button></td><td>${escape(r.book.authors)}</td><td>${seriesCodes[r.book.series]} ${escape(r.book.bookNumber)}</td><td>${formats[r.book.format]}${r.book.kind===1?' · COMIC':''}</td>${shared?`<td>${r.count}</td>`:''}<td>${escape(r.book.isbn)}</td></tr>`).join('')}</tbody></table></div>`;
  } else if(f.layout==='cards') {
    $('#content').innerHTML=`<div class="card-grid">${rows.map(r=>`<button class="book-card" data-edition="${r.edition.id}" ${r.copy?`data-copy="${r.id}"`:''}>${cover(r.book,'thumb')}<span><small>${seriesCodes[r.book.series]} ${escape(r.book.bookNumber? '#'+r.book.bookNumber:'')}</small><h3>${escape(r.book.title)}</h3><p>${escape(r.book.authors)}</p><small>${formats[r.book.format]}${r.book.kind===1?' · COMIC':''}${shared&&r.count>1?' · '+r.count+' copies':''}</small></span></button>`).join('')}</div>`;
  } else {
    const groups=new Map();for(const row of rows){const key=row.edition.workId;if(!groups.has(key))groups.set(key,[]);groups.get(key).push(row);}
    $('#result-count').textContent+=` · ${groups.size} covers`;
    $('#content').innerHTML=`<div class="cover-grid">${[...groups.values()].map(group=>{
      const first=group.find(row=>row.book.coverAssetId)||group[0], counts=new Map();
      let quantity=0;
      for(const row of group){
        const copies=row.count??1;
        counts.set(row.book.format,(counts.get(row.book.format)||0)+copies);
        quantity+=copies;
      }
      const units=state.view==='catalog'?(quantity===1?'edition':'editions'):(quantity===1?'copy':'copies');
      return `<button class="cover-tile" data-edition="${first.edition.id}" data-work="${first.edition.workId}" aria-label="${escape(first.book.title)}; ${quantity} ${units}">${cover(first.book)}<span class="badges">${[...counts].map(([format,count])=>`<span class="badge">${formats[format]}${count>1?' ×'+count:''}</span>`).join('')}</span></button>`;
    }).join('')}</div>`;
  }
}
function renderGuide() {
  const f=filters();
  const report=buyingGuide(entries(),state.novels,state.arcs,f.series===''?null:Number(f.series),f.format===''?null:Number(f.format),f.first,f.last,f.physical,true,f.arc);
  const search=f.search.toLowerCase();let rows=report.items.filter(x=>(x.title+' '+x.isbn+' '+x.reasons.join(' ')).toLowerCase().includes(search));
  if(f.kind!=='') rows=rows.filter(x=>x.reasons.some(r=>r.includes('COMIC'))===(f.kind==='1'));
  $('#result-count').textContent=`${rows.length} books to look for`;
  $('#content').innerHTML=(rows.length?rows.map(x=>`<article class="guide-item"><span class="tick" aria-hidden="true"></span><div><h3>${escape(x.title)}</h3><p>${escape(x.reasons.join(' · '))} · ${escape(x.formats.join(', '))}</p>${x.isbn?`<p>ISBN ${escape(x.isbn)}</p>`:''}</div></article>`).join(''):'<p class="empty">No missing books in this selection.</p>')+report.warnings.map(x=>`<p class="muted">${escape(x)}</p>`).join('');
}
function renderReviews() {
  const reviewing=state.view==='reviews';
  const listedProposals=new Set(state.proposals.map(p=>p.id));
  const queue=reviewing?(state.validation||[]).filter(r=>r.status==='queued'||(r.status==='pending'&&r.proposalId&&!listedProposals.has(r.proposalId))):[];
  $('#result-count').textContent=reviewing?`${state.proposals.length} submissions · ${queue.length} spreadsheet entries`:state.proposals.length+' submissions';
  const submissions=state.proposals.length?`<div class="review-list">${state.proposals.map(p=>`<button class="review-item" data-proposal="${p.id}"><span><strong>${escape(p.metadata.title)}</strong><small>${formats[p.metadata.format]} · ${escape(p.metadata.isbn||p.metadata.publisherIdentifier)} · ${states[p.state]}</small></span><span class="review-votes">${p.approvals} / ${p.requiredApprovals} approvals</span></button>`).join('')}</div>`:'<p class="muted">No submissions to show.</p>';
  $('#content').innerHTML=reviewing?`<section><h2>Awaiting votes</h2>${submissions}</section><section class="form-section"><h2>Spreadsheet validation</h2>${queue.length?`<p>Check the edition and its licensing evidence before submitting it for approval.</p><div class="review-list">${queue.map(r=>`<button class="review-item" ${r.status==='pending'?'data-proposal="'+escape(r.proposalId)+'"':'data-validate-row="'+escape(r.id)+'"'}><span><strong>${escape(r.title||r.isbn)}</strong><small>${escape([r.authors,r.isbn,formats[r.format]].filter(Boolean).join(' · '))}</small></span><span class="review-votes">${r.status==='pending'?'Review submission':'Check edition'}</span></button>`).join('')}</div>`:'<p class="muted">No spreadsheet entries need validation.</p>'}</section>`:submissions;
}
function renderAccount() {
  const member = state.account.member;
  const credentials = member.hasPassword
    ? `<p>${escape(member.email)}</p><button data-action="forgot-password">Reset password</button>`
    : '<p>Set up email sign-in to keep access to this library after you sign out.</p><button class="primary" data-action="enroll">Set up email sign-in</button>';
  $('#content').innerHTML = `<div class="account-panel"><p class="account-name">${escape(member.displayName)}</p>${credentials}<div class="actions"><button data-go="friends">Friends and collection sharing</button><button data-action="export">Export my library</button><button data-action="signout">Sign out</button><button data-action="revoke" class="danger">Sign out all devices</button></div></div>`;
}
function showSharedEdition(id,workId) {
  const item=state.shared?.editions.find(e=>e.id===id);
  if(!item)return;
  const m=item.metadata;
  const arc=state.arcs.find(a=>a.id===m.storyArcId);
  const details=[['Author',m.authors],['Series',seriesNames[m.series]],['Series number',m.bookNumber],['Story / arc',arc?.name],['Part',m.storyArcPart===0?'Omnibus':m.storyArcPart],['Type',m.kind===1?'Comic':'Book']];
  const editions=workId?state.shared.editions.filter(e=>e.workId===workId):[item];
  modal(m.title,`<div class="detail-hero">${cover(m,'detail-cover')}<dl>${details.filter(([,v])=>v!==undefined&&v!==null&&v!=='').map(([label,value])=>`<dt>${escape(label)}</dt><dd>${escape(value)}</dd>`).join('')}</dl></div>
    <h3 class="form-section">Editions in this collection</h3><ul class="shared-editions">${editions.map(({metadata:book,count})=>`<li><strong>${escape(formats[book.format])}${count>1?' ×'+count:''}</strong> ${escape([book.publisher,book.publicationYear].filter(Boolean).join(' · '))}${book.isbn?'<small>ISBN '+escape(book.isbn)+'</small>':''}</li>`).join('')}</ul>`);
}
function showEdition(id,copyId,workId) {
  if(state.view==='shared'){showSharedEdition(id,workId);return;}
  const e=edition(id);if(!e)return;
  const m=e.metadata, copies=activeCopies().filter(c=>{const d=edition(c.editionId);return d&&(workId?d.workId===workId:d.id===id);});
  modal(m.title,`<div class="detail-hero">${cover(m,'detail-cover')}<div><p>${escape(m.authors)}</p><dl><dt>Series / number</dt><dd>${escape(seriesNames[m.series])}${m.bookNumber?' · #'+escape(m.bookNumber):''}</dd><dt>Edition</dt><dd>${formats[m.format]} · ${escape(m.publisher)} ${escape(m.publicationYear)}</dd><dt>ISBN / publisher identifier</dt><dd>${escape(m.isbn||m.publisherIdentifier)}</dd><dt>Publication type</dt><dd>${publicationTypes[m.publicationType]}</dd></dl></div></div>
    ${state.withdrawn.includes(e.id)?'<p class="notice">This definition has been withdrawn. Your existing copies remain in your library.</p>':''}
    <div class="actions">${state.account.member&&!state.withdrawn.includes(e.id)?`<button class="primary" data-add="0" data-id="${e.id}">Add owned copy</button><button data-add="1" data-id="${e.id}">Add to wishlist</button><button data-correct="${e.id}">Propose correction</button><button data-related="${e.id}">Submit another format</button>`:!state.account.member?'<button data-action="signin">Sign in to add this book</button>':''}</div>
    ${copies.length?`<h3 class="form-section">Your copies</h3><div class="copy-list">${copies.map(c=>`<button data-edit-copy="${c.id}"><span>${formats[edition(c.editionId).metadata.format]} · ${c.ownership===1?'Wishlist':readingStates[c.readingStatus]}</span><small>${escape(c.notes.slice(0,50))} Edit →</small></button>`).join('')}</div>`:''}
    ${workId&&state.view==='catalog'?`<h3 class="form-section">Approved editions</h3><div class="copy-list">${state.editions.filter(x=>x.workId===workId&&x.id!==id).map(x=>`<button data-edition="${x.id}">${formats[x.metadata.format]} · ${escape(x.metadata.isbn||x.metadata.publisherIdentifier)}</button>`).join('')}</div>`:''}
    <h3 class="form-section">Definition details</h3>${metadataDetails(m)}<p>${escape(m.eligibilityNotes)}</p>
    <p class="muted">Approved revision ${e.version}. <a href="${escape(m.officialSourceUrl)}" target="_blank" rel="noopener noreferrer">Publisher / license reference ↗</a></p><div class="actions"><button data-history="${e.id}">Revision history</button>${state.account.member?`<button data-report="${e.id}">Report a problem</button>`:''}${state.account.member?.isAdmin?`<button data-admin-definition="${e.id}">Admin details</button>`:''}</div>`);
  if(copyId)editCopy(copyId);
}
function editCopy(id) {
  const copy=state.copies.find(c=>c.id===id);if(!copy)return;const e=edition(copy.editionId);
  modal('Your copy: '+e.metadata.title,`<p class="muted">${formats[e.metadata.format]} · ${escape(e.metadata.isbn)}</p><form id="copy-form" class="form-grid"><label>In my library<select name="ownership">${options(['Owned','Wishlist'])}</select></label><label>Reading<select name="readingStatus">${options(readingStates)}</select></label><label>Current page<input name="currentPage" type="number" min="0"></label><label>Rating<select name="rating">${options(['Not rated','1 star','2 stars','3 stars','4 stars','5 stars'])}</select></label><label class="full">Private notes<textarea name="notes" maxlength="20000"></textarea></label><div class="actions full"><button class="primary" type="submit">Save copy</button><button type="button" class="danger" data-delete-copy="${copy.id}">Remove this copy</button></div></form><p class="muted form-section">Book details and artwork come from the community definition. Your notes and reading history stay private.</p>`);
  const form=$('#copy-form');for(const key of ['ownership','readingStatus','currentPage','rating','notes'])form.elements[key].value=copy[key];
  form.onsubmit=event=>{event.preventDefault();busy(event.submitter,async()=>{const data=new FormData(form);await api('/api/collection','POST',{...copy,ownership:Number(data.get('ownership')),readingStatus:Number(data.get('readingStatus')),currentPage:Number(data.get('currentPage')),rating:Number(data.get('rating')),notes:data.get('notes'),finishedAt:Number(data.get('readingStatus'))===2?(copy.finishedAt||new Date().toISOString()):null});await loadCollection();closeModal();render();message('Your copy has been saved.');});};
}
async function addCopy(id,ownership) {
  await api('/api/collection','POST',{id:crypto.randomUUID(),editionId:id,revision:0,ownership,readingStatus:0,currentPage:0,rating:0,notes:'',addedAt:new Date().toISOString(),deleted:false});
  await loadCollection();showEdition(id);render();message(ownership===1?'Added to your wishlist.':'Added an owned copy.');
}
function metadataForm(existing=null,proposal=null,related=null,importRow=null,validationRow=null) {
  if(!state.account.member){passwords.login('', 'Sign in to submit an edition for community review.');return;}
  const original=proposal?.metadata||existing?.metadata;
  const m=original?{...original}:{title:'',authors:'',isbn:'',publisherIdentifier:'',publisher:'',publicationYear:'',edition:'',format:0,kind:0,publicationType:0,series:7,bookNumber:'',storyArcId:'',storyArcPart:null,pageCount:0,coverAssetId:null,officialSourceUrl:'',eligibilityNotes:''};
  if(related){Object.assign(m,related.metadata,{isbn:'',publisherIdentifier:'',edition:'',coverAssetId:null});}
  if(importRow){for(const key of ['title','authors','isbn','publisher','publicationYear','edition','format','kind','series','bookNumber','storyArcId','storyArcPart','pageCount'])m[key]=importRow.source[key];m.publicationType=m.kind===1?1:0;m.coverAssetId=importRow.coverAssetId;}
  if(validationRow){
    for(const key of ['title','authors','isbn','publisher','publicationYear','edition','series','bookNumber','storyArcId','storyArcPart','pageCount']){
      if(validationRow[key]!=null)m[key]=validationRow[key];
    }
    m.format=validationRow.format??'';
    m.publicationType=validationRow.kind===1?1:'';
  }
  const locked=!!existing||!!proposal;
  modal(locked?'Propose a definition revision':'Submit a book definition',`<form id="definition-form"><fieldset class="form-section"><legend>START WITH THE ISBN</legend><div class="lookup-row"><label>ISBN<input name="isbn" inputmode="text" maxlength="30" placeholder="ISBN-10 or ISBN-13" ${locked?'readonly':''}></label><button type="button" id="lookup">Look up ISBN</button></div><p class="muted">Lookup fills a draft. Check the format against the edition you own.</p></fieldset><div class="form-grid"><label class="full">Title<input name="title" required maxlength="500"></label><label class="full">Authors<input name="authors" maxlength="1000"></label><label>Format<select name="format" ${locked?'disabled':''}>${options(formats)}</select></label><label>Publication type<select name="publicationType">${options(publicationTypes)}</select></label><label>Series<select name="series">${options(seriesNames)}</select></label><label>Series number<input name="bookNumber" maxlength="40"></label><label>Story / arc collection<select name="storyArcId"><option value="">Infer from references</option><option value="none">No story arc</option>${state.arcs.map(a=>`<option value="${a.id}">${escape(a.name)}</option>`).join('')}</select></label><label>Part number (0 = omnibus)<input name="storyArcPart" type="number" min="0" max="1000"></label><label>Publisher<input name="publisher" required maxlength="300"></label><label>Publication year<input name="publicationYear" maxlength="4" inputmode="numeric"></label><label>Edition description<input name="edition" maxlength="300"></label><label>Pages<input name="pageCount" type="number" min="0"></label><label class="full">Publisher / issue identifier (if no ISBN)<input name="publisherIdentifier" maxlength="200"></label></div>
    <fieldset class="form-section"><legend>COVER ARTWORK</legend><div id="cover-preview"></div><div class="actions"><label>Upload cover<input id="cover-file" type="file" accept="image/jpeg,image/png,image/webp"></label><button type="button" id="isbn-cover">Find cover by ISBN</button><button type="button" id="remove-cover">Remove cover</button></div><small>JPEG, PNG or WebP, up to 5 MB. Artwork is published after this revision is approved.</small></fieldset>
    <fieldset class="form-section"><legend>OFFICIAL STAR TREK LICENSE EVIDENCE</legend><div class="form-grid"><label class="full">Publisher or license-holder page<input name="officialSourceUrl" type="url" required placeholder="https://…" maxlength="2000"></label><label class="full">How does the source establish eligibility?<textarea name="eligibilityNotes" required maxlength="4000" placeholder="Identify the publication and the official Star Trek licensing evidence on the linked page."></textarea></label></div></fieldset>
    <p class="notice">Three other members must approve this exact revision before it can be added to collections. Existing approved details remain visible while corrections are reviewed.</p><div class="actions"><button class="primary" type="submit">Submit for review</button></div></form>`);
  const form=$('#definition-form');
  if(!locked){
    const relation=document.createElement('fieldset');relation.className='form-section';relation.innerHTML=`<legend>OTHER EDITIONS OF THE SAME BOOK</legend><p class="muted">Link formats of the same story so they share one cover group. Different volumes should remain separate.</p><div class="lookup-row"><label>Find the book's title<input id="work-query" value="${escape(m.title)}"></label><button type="button" id="find-work">Find matching books</button></div><label>Work / story<select name="workId"><option value="">Create a separate work</option>${related?`<option value="${related.workId}">${escape(related.metadata.title)}</option>`:''}</select></label><small id="work-status"></small>`;
    form.insertBefore(relation,form.querySelector('fieldset:nth-of-type(2)'));form.elements.workId.value=related?.workId||'';
    $('#find-work').onclick=e=>busy(e.target,async()=>{const data=await api('/api/catalog?q='+encodeURIComponent($('#work-query').value));const works=new Map(data.editions.filter(e=>e.metadata.kind===(Number(form.elements.publicationType.value)===1?1:0)).map(e=>[e.workId,e]));const selected=form.elements.workId.value;form.elements.workId.innerHTML='<option value="">Create a separate work</option>'+[...works.values()].map(e=>`<option value="${e.workId}">${escape(e.metadata.title)} — ${escape(e.metadata.authors)}</option>`).join('');form.elements.workId.value=works.has(selected)?selected:'';$('#work-status').textContent=works.size?'Choose the same story, even when this edition has another format or ISBN.':'No matching approved works. Try a shorter title.';});
  }
  if(importRow)form.elements.format.disabled=true;
  if(validationRow){
    for(const [name,label] of [['format','Choose the format'],['publicationType','Choose the publication type']]){
      form.elements[name].prepend(new Option(label,''));
      form.elements[name].required=true;
    }
    if(validationRow.isbn)form.elements.isbn.readOnly=true;
    else {form.elements.title.readOnly=true;form.elements.authors.readOnly=true;}
    if(validationRow.format!=null)form.elements.format.disabled=true;
    if(validationRow.kind===1)form.elements.publicationType.disabled=true;
    if(validationRow.kind===0)form.elements.publicationType.querySelector('option[value="1"]').disabled=true;
  }
  const fill=()=>{for(const [key,value]of Object.entries(m))if(form.elements[key])form.elements[key].value=value??'';$('#cover-preview').innerHTML=m.coverAssetId?cover(m,'upload-preview'):'';};fill();
  $('#lookup').onclick=()=>busy($('#lookup'),async()=>{const result=await api('/api/lookup/'+encodeURIComponent(form.elements.isbn.value));for(const key of ['title','authors','publisher','publicationYear','pageCount','series','bookNumber'])m[key]=result[key];if(validationRow&&!validationRow.isbn){m.title=validationRow.title;m.authors=validationRow.authors;}if(!locked)m.isbn=result.isbn;for(const key of ['format','publicationType','publisherIdentifier','edition','storyArcId','storyArcPart','officialSourceUrl','eligibilityNotes'])m[key]=form.elements[key].value;fill();});
  $('#cover-file').onchange=()=>busy($('#isbn-cover'),async()=>{const file=$('#cover-file').files[0];if(!file)return;const asset=await api('/api/covers','POST',file);m.coverAssetId=asset.id;$('#cover-preview').innerHTML=cover({...m,title:form.elements.title.value},'upload-preview');});
  $('#isbn-cover').onclick=()=>busy($('#isbn-cover'),async()=>{const asset=await api('/api/covers/isbn/'+encodeURIComponent(form.elements.isbn.value),'POST');m.coverAssetId=asset.id;$('#cover-preview').innerHTML=cover(m,'upload-preview');});
  $('#remove-cover').onclick=()=>{m.coverAssetId=null;$('#cover-preview').innerHTML='';};
  form.onsubmit=event=>{event.preventDefault();busy(event.submitter,async()=>{
    for(const key of ['title','authors','isbn','publisherIdentifier','publisher','publicationYear','edition','bookNumber','storyArcId','officialSourceUrl','eligibilityNotes'])m[key]=form.elements[key].value;
    for(const key of ['format','publicationType','series','pageCount'])m[key]=Number(form.elements[key].value);
    m.kind=m.publicationType===1?1:0;m.storyArcPart=form.elements.storyArcPart.value===''?null:Number(form.elements.storyArcPart.value);
    const path=validationRow?`/api/spreadsheet-imports/validation/${validationRow.id}/submit`:importRow?`/api/imports/${state.importId}/submit/${importRow.source.id}`:'/api/proposals';
    await api(path,'POST',{metadata:m,editionId:existing?.id||proposal?.editionId||null,baseVersion:existing?.version??proposal?.baseVersion??0,supersedes:proposal?.id||null,workId:form.elements.workId?.value||null});
    closeModal();await navigate(validationRow?'reviews':importRow?'import':'submissions');message('Submitted for three independent reviews.');
  });};
}
async function showProposal(id) {
  const p=await api('/api/proposals/'+id),m=p.metadata;
  const current=p.current?.metadata;
  const changed=current?Object.keys(m).filter(k=>m[k]!==current[k]&&k!=='validationError'):[];
  modal(m.title,`<div class="detail-hero">${cover(m,'detail-cover')}<div><p>${escape(m.authors)}</p><p>${formats[m.format]} · ${escape(m.publisher)} ${escape(m.publicationYear)}<br>${escape(m.isbn||m.publisherIdentifier)}</p><p>${escape(seriesNames[m.series])} ${escape(m.bookNumber?'#'+m.bookNumber:'')}</p><p>${states[p.state]} · ${p.reviews.filter(r=>r.approve).length} / 3 approvals</p></div></div><h3 class="form-section">License evidence</h3><p><a href="${escape(m.officialSourceUrl)}" target="_blank" rel="noopener noreferrer">Open publisher / license reference ↗</a></p><p>${escape(m.eligibilityNotes)}</p>
    ${(p.relatedEditions||[]).length?'<h3>Other editions grouped with this book</h3><p class="muted">Confirm these are editions of the same story, not different volumes.</p><ul>'+p.relatedEditions.map(e=>`<li>${escape(e.metadata.title)} · ${formats[e.metadata.format]} · ${escape(e.metadata.isbn||e.metadata.publisherIdentifier)}</li>`).join('')+'</ul>':''}
    ${current?'<h3>Proposed changes</h3>'+changed.map(k=>`<div class="change"><strong>${escape(k)}</strong><del>${escape(current[k]??'—')}</del><ins>${escape(m[k]??'—')}</ins></div>`).join(''):''}
    <details class="form-section"><summary>All submitted metadata</summary><dl>${Object.entries(m).filter(([k])=>!['validationError','coverAssetId','officialSourceUrl','eligibilityNotes'].includes(k)).map(([k,v])=>`<dt>${escape(k)}</dt><dd>${escape(v??'—')}</dd>`).join('')}</dl></details>
    ${p.state===0&&p.submitterId!==state.account.member.id?`<form id="review-form"><label class="check"><input id="license-check" type="checkbox">I verified that this is an officially licensed Star Trek publication.</label><label class="check"><input id="metadata-check" type="checkbox">I checked the edition, ISBN, format, artwork and metadata.</label><label class="form-section">Review notes<textarea id="review-comment" maxlength="2000"></textarea></label><div class="actions"><button class="primary" type="submit">Approve this revision</button><button id="request-correction" type="button">Request a correction</button></div></form>`:''}
    ${p.state===0&&p.submitterId===state.account.member.id?'<p class="notice">You cannot review your own submission. Replacing it starts a fresh review with zero approvals.</p><button id="replace-proposal">Revise submission</button>':''}
    ${state.account.member?.isAdmin&&p.state===0?`<div class="actions"><button class="danger" data-reject="${p.id}">Reject submission</button></div>`:''}
    <div class="actions"><button data-report="${p.id}" data-is-proposal="true">Report a problem</button></div>
    ${(p.decisions||[]).map(d=>`<p class="notice">Administrator decision: ${escape(d.reason)}</p>`).join('')}<h3 class="form-section">Reviews</h3>${p.reviews.length?p.reviews.map(r=>`<div class="review-comment"><strong>${escape(r.displayName)}</strong> · ${r.approve?'Approved':'Correction requested'}<p>${escape(r.comment)}</p></div>`).join(''):'<p class="muted">No reviews yet.</p>'}`);
  if($('#review-form')) {
    const save=async approve=>{await api('/api/proposals/'+id+'/review','POST',{approve,confirmsLicense:$('#license-check').checked,confirmsMetadata:$('#metadata-check').checked,comment:$('#review-comment').value});await showProposal(id);if(['submissions','reviews'].includes(state.view))await navigate(state.view,false);};
    $('#review-form').onsubmit=e=>{e.preventDefault();busy(e.submitter,()=>save(true));};
    $('#request-correction').onclick=e=>busy(e.target,()=>save(false));
  }
  if($('#replace-proposal'))$('#replace-proposal').onclick=()=>metadataForm(null,p);
}
async function nativeConnect(id) {
  if(!state.account.member){passwords.login('', 'Sign in to connect your device to your library.');return;}
  let request;
  try { request = await api('/api/native/' + encodeURIComponent(id)); }
  catch (error) {
    if (error.status !== 404) throw error;
    modal('Device request expired', '<p>Return to Starfleet Library on your device and select Sign in again to get a new connection code.</p>');
    return;
  }
  modal('Connect Starfleet Library',`<p>Allow the ${request.client==='iphone'?'iPhone':'previously installed'} app to use your account as <strong>${escape(state.account.member.displayName)}</strong>?</p><p class="notice">Compare this code with the one shown in the app: <strong>${escape(request.comparisonCode)}</strong></p><p>Continue only if you just started signing in on this device.</p><button id="approve-native" class="primary">Connect this device</button>`);
  $('#approve-native').onclick=e=>busy(e.target,async()=>{await api('/api/native/'+encodeURIComponent(id)+'/approve','POST');modal('You’re connected','<p>Return to Starfleet Library. Your collection will load automatically.</p>');history.replaceState(null,'','/?view=collection');});
}
async function accountAction(action) {
  if(action==='signin'){passwords.login();return;}
  if(['register','enroll','forgot-password'].includes(action)){passwords.requestEmail(action,state.account.member?.email);return;}
  if(action==='export'){
    const data=await api('/api/collection');const url=URL.createObjectURL(new Blob([JSON.stringify({exportedAt:new Date().toISOString(),...data},null,2)],{type:'application/json'}));const a=document.createElement('a');a.href=url;a.download='starfleet-library.json';a.click();setTimeout(()=>URL.revokeObjectURL(url),1000);return;
  }
  if(action==='revoke'&&!confirm('Sign out on every device, including this browser? Your library will remain saved.'))return;
  await api('/api/account/'+(action==='revoke'?'revoke-all':'signout'),'POST');
  await refreshAccount();
  await navigate('catalog');
}
async function renderImport() {
  const generation=state.generation;
  const [saved,history,preview]=await Promise.all([
    api('/api/imports/'),api('/api/spreadsheet-imports/'),state.importId?api('/api/imports/'+state.importId):null
  ]);
  if(state.view!=='import'||generation!==state.generation)return;
  state.importPreview=preview;
  $('#result-count').textContent=history.length?`${history.filter(r=>r.status==='added').length} added · ${history.filter(r=>r.status==='queued'||r.status==='pending').length} awaiting validation or approval`:'';
  const statuses={added:'Added to library',queued:'Needs validation',pending:'Awaiting approval',rejected:'Declined'};
  $('#content').innerHTML=`<section><h2>Upload a workbook</h2>
    <p><a href="/library-import-template.xlsx" download>Download the Excel template</a> and enter one copy per row. Include an ISBN or both the title and author. Format and kind help identify the edition.</p>
    <p class="muted">Approved matches go into your collection or wishlist. Other rows go to community validation and are added when an edition is approved. Your shelf and notes stay private.</p>
    <form id="import-upload" class="lookup-row"><label>Excel workbook (.xlsx)<input id="import-file" type="file" accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" required aria-describedby="import-limit"></label><button type="submit" class="primary">Import workbook</button></form>
    <small id="import-limit">Up to 5 MB and 5,000 copies. Use plain values in the first worksheet.</small></section>
    ${history.length?`<section class="form-section"><h2>Your spreadsheet imports</h2><div class="table-wrap"><table><thead><tr><th>Book</th><th>ISBN</th><th>Format</th><th>Status</th></tr></thead><tbody>${history.map(r=>`<tr><td>${escape(r.title||edition(r.editionId)?.metadata.title||'Title pending')}</td><td>${escape(r.isbn||'—')}</td><td>${escape(formats[r.format??edition(r.editionId)?.metadata.format]||'Unspecified')}</td><td>${escape(statuses[r.status]||r.status)}${r.status==='rejected'&&r.reason?`<br><small>${escape(r.reason)}</small>`:''}</td></tr>`).join('')}</tbody></table></div></section>`:''}
    ${saved.length?`<details class="form-section" ${preview?'open':''}><summary>Earlier saved previews</summary><div class="copy-list">${saved.map(s=>`<button data-open-import="${escape(s.id)}">Preview from ${new Date(s.createdAt).toLocaleString()}</button>`).join('')}</div></details>`:''}
    ${preview?`<div class="stats form-section"><div><strong>${preview.ready}</strong><span>Ready to import</span></div><div><strong>${preview.needsReview}</strong><span>Need matching / approval</span></div><div><strong>${preview.imported}</strong><span>Already imported</span></div></div><p class="muted">${preview.owned} owned copies · ${preview.wishlist} wishlist entries · ${preview.covers} included cover images</p><div class="actions"><button id="import-ready" class="primary" ${preview.ready?'':'disabled'}>Import ${preview.ready} ready copies</button><button id="refresh-import">Refresh matches</button><button id="discard-import">Discard this preview</button></div><div class="table-wrap form-section"><table><thead><tr><th>Original book</th><th>Format / shelf</th><th>Match</th><th></th></tr></thead><tbody>${preview.rows.map(r=>`<tr><td>${escape(r.source.title)}<br><small>${escape(r.source.isbn||'No ISBN')}</small></td><td>${formats[r.source.format]}<br><small>${r.source.ownership===1?'Wishlist':'Owned'}</small></td><td>${r.status==='ready'?'Ready':r.status==='pending'?'Awaiting approval':r.status==='imported'?'Imported':'Needs review'}</td><td><button data-import-row="${r.source.id}">${r.status==='ready'||r.status==='imported'?'Inspect':'Review match'}</button></td></tr>`).join('')}</tbody></table></div>`:''}`;
  $('#import-upload').onsubmit=event=>{
    event.preventDefault();
    const file=$('#import-file').files[0];
    if(!file)return;
    busy(event.submitter,async()=>{
      if(!/\.xlsx$/i.test(file.name))throw new Error('Choose an Excel workbook with an .xlsx extension.');
      if(file.size>5*1024*1024)throw new Error('Choose a workbook of 5 MB or less.');
      const result=await api('/api/spreadsheet-imports/','POST',file);
      if(generation!==state.generation)return;
      message(`Workbook imported. ${result.added} added · ${result.queued} queued · ${result.skipped} already imported.`);
      await renderImport();
    });
  };
  if(preview){
    $('#refresh-import').onclick=e=>busy(e.target,renderImport);
    $('#import-ready').onclick=e=>busy(e.target,async()=>{const result=await api('/api/imports/'+preview.id+'/commit','POST',{sourceIds:preview.rows.filter(r=>r.status==='ready').map(r=>r.source.id)});await loadCollection();await renderImport();message(`Imported ${result.imported} copies. ${preview.needsReview} still need matching or approval.`);});
    $('#discard-import').onclick=e=>busy(e.target,async()=>{if(!confirm('Discard this private preview? Copies already imported into your account will remain.'))return;await api('/api/imports/'+preview.id,'DELETE');state.importId=null;await renderImport();});
  }
}
function validateSpreadsheetRow(id) {
  const row=state.validation.find(r=>r.id===id);
  if(!row)return;
  const canModerate=state.account.member.isAdmin||state.account.member.isOwner;
  modal(row.title||row.isbn,`<p class="muted">Submitted book details</p>
    <dl class="metadata">${[['Title',row.title],['Author',row.authors],['ISBN',row.isbn],['Format',formats[row.format]],['Kind',['Book','Comic'][row.kind]]].map(([key,value])=>`<div><dt>${key}</dt><dd>${escape(value||'Unspecified')}</dd></div>`).join('')}</dl>
    <div class="actions"><button id="prepare-definition" class="primary">Prepare a definition</button></div>
    ${canModerate?`<section class="form-section"><h3>Match an approved edition</h3>
      <form id="approved-match-search" class="lookup-row"><label>Search by title or ISBN<input name="query" required value="${escape(row.isbn||row.title)}"></label><button type="submit">Search</button></form>
      <div id="approved-matches" class="copy-list" aria-live="polite"></div></section><button class="danger" id="decline-entry">Decline entry</button>`:''}`);
  $('#prepare-definition').onclick=()=>metadataForm(null,null,null,null,row);
  const search=$('#approved-match-search');
  if(!search)return;
  $('#decline-entry').onclick=()=>decisionForm('Decline spreadsheet entry','Explain why this entry cannot join the catalog. The reason will appear in the uploader’s import history.',async reason=>{
    await api('/api/spreadsheet-imports/validation/'+id+'/reject','POST',{reason});
    closeModal();await navigate('reviews',false);message('Spreadsheet entry declined.');
  });
  search.onsubmit=event=>{
    event.preventDefault();
    busy(event.submitter,async()=>{
      const query=search.elements.query.value.trim();
      if(!query)return;
      const {editions}=await api('/api/catalog?q='+encodeURIComponent(query));
      if(!search.isConnected)return;
      const matches=editions.filter(e=>(!row.isbn||row.isbn===e.metadata.isbn)&&(row.format==null||row.format===e.metadata.format)&&(row.kind==null||row.kind===e.metadata.kind));
      const results=$('#approved-matches');
      results.innerHTML=matches.map(e=>`<button data-match-candidate="${escape(e.id)}"><span><strong>${escape(e.metadata.title)}</strong><br><small>${escape([e.metadata.authors,formats[e.metadata.format],e.metadata.isbn||e.metadata.publisherIdentifier].filter(Boolean).join(' · '))}</small></span>Inspect</button>`).join('')||'<p class="muted">No approved editions match these details.</p>';
      results.onclick=event=>{
        const button=event.target.closest('[data-match-candidate]');
        if(!button)return;
        const candidate=matches.find(e=>e.id===button.dataset.matchCandidate);
        const m=candidate.metadata;
        modal('Confirm edition match',`<p>Link the spreadsheet entry <strong>${escape(row.title||row.isbn)}</strong> to this approved edition.</p>${metadataDetails(m)}
          <p><a href="${escape(m.officialSourceUrl)}" target="_blank" rel="noopener noreferrer">Publisher or license-holder reference ↗</a></p><p>${escape(m.eligibilityNotes)}</p>
          <div class="actions"><button id="confirm-match" class="primary">Use this approved edition</button><button id="change-match">Back to validation</button></div>`);
        $('#change-match').onclick=()=>validateSpreadsheetRow(id);
        $('#confirm-match').onclick=e=>busy(e.target,async()=>{
          await api('/api/spreadsheet-imports/validation/'+id+'/match','POST',{editionId:candidate.id});
          closeModal();await navigate('reviews',false);message('Matched to an approved edition.');
        });
      };
    });
  };
}
async function showImportRow(id) {
  const row=state.importPreview.rows.find(r=>r.source.id===id);state.importRow=row;const b=row.source;
  modal(b.title,`<p class="notice">${escape(row.message)}</p>${metadataDetails({...b,publicationType:b.kind===1?1:0})}<details class="form-section"><summary>Your private copy details</summary><p>${b.ownership===1?'Wishlist':'Owned'} · ${readingStates[b.readingStatus]} · Page ${b.currentPage} · Rating ${b.rating}/5</p><p>${escape(b.notes||'No notes')}</p><small>Added ${new Date(b.addedAt).toLocaleDateString()}${b.finishedAt?' · Finished '+new Date(b.finishedAt).toLocaleDateString():''}</small></details>
    ${row.status==='imported'?'<p>This copy has already been imported. Re-importing leaves its current notes and progress unchanged.</p>':`<h3 class="form-section">Choose the matching edition</h3><form id="match-search" class="lookup-row"><label>Search approved titles or ISBNs<input name="query" value="${escape(b.title)}"></label><button type="submit">Search</button></form><div id="match-results" class="copy-list"></div><div class="actions"><button id="import-submit">Submit a new definition</button>${row.proposalId?`<button data-proposal="${row.proposalId}">View pending submission</button>`:''}${row.proposalId&&state.account.member.isAdmin?'<button id="initial-approval">Review initial-catalog approval</button>':''}</div><p class="muted">Only approved definitions can be imported. The selected edition must keep this copy’s ${formats[b.format].toLowerCase()} format.</p>`}`);
  if(row.status==='imported')return;
  const results=editions=>{$('#match-results').innerHTML=editions.filter(e=>e.metadata.format===b.format&&e.metadata.kind===b.kind).map(e=>`<button data-match-import="${e.id}"><span>${escape(e.metadata.title)}<br><small>${formats[e.metadata.format]} · ${escape(e.metadata.isbn||e.metadata.publisherIdentifier)}</small></span><span>Choose</span></button>`).join('')||'<p class="muted">No matching approved editions in this format.</p>';};results(row.candidates);
  $('#match-search').onsubmit=e=>{e.preventDefault();busy(e.submitter,async()=>{const result=await api('/api/catalog?q='+encodeURIComponent(new FormData(e.target).get('query')));results(result.editions);});};
  $('#import-submit').onclick=()=>metadataForm(null,null,null,row);
  if($('#initial-approval'))$('#initial-approval').onclick=()=>decisionForm('Approve an initial catalog definition','Verify the submitted metadata and official licensing evidence first. This uses the one-time administrator exception for the initial catalog and records your reason.',async reason=>{
    const overview=await api('/api/admin/overview');if(overview.bootstrap?.closedAt)throw new Error('The initial import is closed. This definition needs community approval.');
    const batch=overview.bootstrap||await api('/api/bootstrap','POST');
    await api(`/api/bootstrap/${batch.id}/stage/${row.proposalId}`,'POST');await api('/api/bootstrap/approve/'+row.proposalId,'POST',{reason});closeModal();await renderImport();message('Initial definition approved. Its matching copies are ready to import.');
  });
}
function metadataDetails(m) {
  const arc=state.arcs.find(a=>a.id===m.storyArcId);
  const rows=[['Title',m.title],['Authors',m.authors],['ISBN',m.isbn],['Publisher identifier',m.publisherIdentifier],['Format',formats[m.format]],['Publication type',publicationTypes[m.publicationType]],['Series',seriesNames[m.series]],['Series number',m.bookNumber],['Story / arc',arc?.name||(m.storyArcId==='none'?'None':'Unassigned')],['Part',m.storyArcPart===0?'Omnibus':m.storyArcPart],['Publisher',m.publisher],['Year',m.publicationYear],['Edition',m.edition],['Pages',m.pageCount||'Unknown']];
  return `<dl class="metadata">${rows.filter(([,v])=>v!==null&&v!==undefined&&v!=='').map(([k,v])=>`<div><dt>${escape(k)}</dt><dd>${escape(v)}</dd></div>`).join('')}</dl>`;
}
async function showHistory(id) {
  const rows=await api('/api/catalog/'+id+'/history');
  modal('Definition revision history',rows.map((row,i)=>`<details class="revision" ${i===0?'open':''}><summary>Revision ${row.version} · ${escape(row.contributor)}${row.initialImport?' · Initial catalog import':''}</summary><p class="muted">Submitted ${new Date(row.submittedAt).toLocaleDateString()}</p>${metadataDetails(row.metadata)}<p>${escape(row.metadata.eligibilityNotes)}</p><a href="${escape(row.metadata.officialSourceUrl)}" target="_blank" rel="noopener noreferrer">License reference ↗</a></details>`).join(''));
}
function decisionForm(title,description,save) {
  modal(title,`<p>${escape(description)}</p><form id="decision-form"><label>Reason<textarea name="reason" required maxlength="2000"></textarea></label><div class="actions"><button type="submit" class="primary">Save decision</button></div></form>`);
  $('#decision-form').onsubmit=e=>{e.preventDefault();const reason=new FormData(e.target).get('reason');busy(e.submitter,()=>save(reason));};
}
function reportForm(id,isProposal) {
  decisionForm('Report a book problem','Describe the licensing, edition, metadata or artwork concern so an administrator can investigate.',async reason=>{await api('/api/reports','POST',{subjectId:id,isProposal,reason});modal('Report submitted','<p>An administrator will review your report.</p>');});
}
async function adminDefinition(id) {
  const data=await api('/api/admin/definitions/'+id);const d=data.definition;
  const m=d.approvedMetadata?JSON.parse(d.approvedMetadata):null;
  modal(d.title,`<p class="notice">${d.withdrawn?'Withdrawn':d.version?'Approved revision '+d.version:'Awaiting approval'}</p>${m?metadataDetails(m):'<p>This edition has no approved metadata yet.</p>'}
    ${d.version?`<div class="actions"><button id="availability" class="${d.withdrawn?'':'danger'}">${d.withdrawn?'Restore approved definition':'Withdraw definition'}</button></div><p class="muted">Withdrawal removes this definition from the shared catalog and prevents new collection additions. Existing owners keep their records.</p>`:''}
    <h3 class="form-section">Submissions</h3><div class="copy-list">${data.proposals.map(p=>`<button data-proposal="${p.id}">${states[p.state]} · Based on revision ${p.baseVersion} · ${new Date(p.submittedAt).toLocaleDateString()}</button>`).join('')}</div><h3>Audit history</h3>${data.audit.map(a=>`<div class="review-comment"><strong>${escape(a.action)}</strong><p>${escape(a.reason)}</p><small>${new Date(a.createdAt).toLocaleString()}</small></div>`).join('')}`);
  if($('#availability'))$('#availability').onclick=()=>decisionForm(d.withdrawn?'Restore definition':'Withdraw definition','Record the licensing or moderation reason. This does not edit the approved metadata.',async reason=>{await api('/api/admin/definitions/'+id+'/availability','POST',{withdrawn:!d.withdrawn,reason});await loadCatalog();await loadCollection();await adminDefinition(id);if(state.view==='admin')await renderAdmin();else render();});
}
async function renderAdmin() {
  if(!state.account.member?.isAdmin){$('#content').innerHTML='<p class="empty">Administrator access is required.</p>';return;}
  const generation=state.generation;
  const [overview,reports]=await Promise.all([api('/api/admin/overview'),api('/api/admin/reports')]);
  if(generation!==state.generation)return;
  $('#result-count').textContent='Shared catalog administration';
  $('#content').innerHTML=`<div class="stats"><div><strong>${overview.approved}</strong><span>Approved editions</span></div><div><strong>${overview.pending}</strong><span>Pending revisions</span></div><div><strong>${overview.reports}</strong><span>Open reports</span></div></div>
    <h2 class="form-section">Book definitions</h2><form id="admin-search" class="lookup-row"><label>Search all definitions<input name="query" type="search" placeholder="Title or canonical ISBN"></label><button type="submit">Search</button></form><div id="admin-definitions" class="form-section"></div>
    <h2>Reports</h2>${reports.length?reports.map(r=>`<article class="review-comment"><p>${escape(r.reason)}</p><small>${new Date(r.createdAt).toLocaleString()}</small><div class="actions"><button ${r.isProposal?'data-proposal':'data-admin-definition'}="${r.subjectId}">Inspect ${r.isProposal?'submission':'book definition'}</button><button data-resolve-report="${r.id}">Resolve report</button></div></article>`).join(''):'<p class="muted">No reports awaiting review.</p>'}
    <details class="form-section"><summary>Initial catalog import</summary><p>The administrator exception applies only to the first imported catalog. After it is closed, all new definitions and revisions require three other members.</p>
    ${!overview.bootstrap?'<button id="open-bootstrap">Start initial import</button>':overview.bootstrap.closedAt?'<p class="notice">Initial import closed. The administrator approval exception is permanently disabled.</p>':`<p class="notice">Initial import is open. Check each edition and its official licensing source before approval.</p><form id="stage-bootstrap" class="lookup-row"><label>Your initial submission ID<input name="proposal" required placeholder="Submission ID"></label><button type="submit">Stage definition</button></form><div class="copy-list">${overview.staged.map(p=>`<div class="review-comment"><strong>${escape(JSON.parse(p.metadata).title)}</strong><div class="actions"><button data-proposal="${p.id}">Inspect submission</button><button class="bootstrap-approve" data-bootstrap-id="${p.id}">Approve initial definition</button></div></div>`).join('')}</div><button id="close-bootstrap" class="danger">Permanently close initial import</button>`}</details>
    ${state.account.member.isOwner?'<details class="form-section"><summary>Member access (owner only)</summary><p>Assign administrators or suspend abusive accounts. This screen does not expose anyone’s collection.</p><form id="member-search" class="lookup-row"><label>Member name<input name="query" type="search"></label><button type="submit">Find members</button></form><div id="member-results" class="copy-list"></div></details>':''}`;
  let skip=0,query='';
  const definitions=async()=>{const data=await api('/api/admin/definitions?q='+encodeURIComponent(query)+'&skip='+skip);$('#admin-definitions').innerHTML=`<div class="table-wrap"><table><thead><tr><th>Definition</th><th>ISBN</th><th>Status</th></tr></thead><tbody>${data.items.map(d=>`<tr><td><button class="link" data-admin-definition="${d.id}">${escape(d.title)}</button></td><td>${escape(d.isbn13)}</td><td>${d.withdrawn?'Withdrawn':d.version?'Approved · v'+d.version:'Pending'}</td></tr>`).join('')}</tbody></table></div><div class="actions"><button id="admin-prev" ${skip===0?'disabled':''}>Previous</button><span>${data.total} definitions</span><button id="admin-next" ${skip+100>=data.total?'disabled':''}>Next</button></div>`;$('#admin-prev').onclick=e=>busy(e.target,async()=>{skip=Math.max(0,skip-100);await definitions();});$('#admin-next').onclick=e=>busy(e.target,async()=>{skip+=100;await definitions();});};
  $('#admin-search').onsubmit=e=>{e.preventDefault();query=new FormData(e.target).get('query');skip=0;busy(e.submitter,definitions);};await definitions();
  if($('#open-bootstrap'))$('#open-bootstrap').onclick=()=>decisionForm('Start the initial catalog import','This exception can only be opened once. Confirm that the source catalog is backed up and ready for review.',async()=>{await api('/api/bootstrap','POST');closeModal();await renderAdmin();});
  if($('#stage-bootstrap'))$('#stage-bootstrap').onsubmit=e=>{e.preventDefault();const id=new FormData(e.target).get('proposal');busy(e.submitter,async()=>{await api('/api/bootstrap/'+overview.bootstrap.id+'/stage/'+encodeURIComponent(id),'POST');await renderAdmin();});};
  document.querySelectorAll('.bootstrap-approve').forEach(button=>button.onclick=()=>decisionForm('Approve initial definition','Record your verification of this edition and its official Star Trek licensing evidence. This is an audited exception for the initial catalog only.',async reason=>{await api('/api/bootstrap/approve/'+button.dataset.bootstrapId,'POST',{reason});closeModal();await renderAdmin();}));
  if($('#close-bootstrap'))$('#close-bootstrap').onclick=()=>decisionForm('Permanently close initial import','After closing, administrators cannot approve further initial definitions. This cannot be reopened.',async()=>{await api('/api/bootstrap/'+overview.bootstrap.id+'/close','POST');closeModal();await renderAdmin();});
  if($('#member-search'))$('#member-search').onsubmit=e=>{e.preventDefault();busy(e.submitter,async()=>{const members=await api('/api/admin/members?q='+encodeURIComponent(new FormData(e.target).get('query')));$('#member-results').innerHTML=members.map(m=>`<button class="member-access" data-member-id="${m.id}" ${m.isOwner?'disabled':''}>${escape(m.displayName)} · ${m.isOwner?'Owner':m.isAdmin?'Administrator':'Member'}${m.suspended?' · Suspended':''}</button>`).join('');document.querySelectorAll('.member-access').forEach(button=>button.onclick=()=>{const m=members.find(x=>x.id===button.dataset.memberId);modal('Member access: '+m.displayName,`<form id="access-form"><label class="check"><input name="admin" type="checkbox" ${m.isAdmin?'checked':''}>Administrator</label><label class="check"><input name="suspended" type="checkbox" ${m.suspended?'checked':''}>Suspend account</label><label>Reason<textarea name="reason" required maxlength="2000"></textarea></label><div class="actions"><button type="submit" class="primary">Save access</button></div></form>`);$('#access-form').onsubmit=event=>{event.preventDefault();const form=event.target;busy(event.submitter,async()=>{await api('/api/admin/members/'+m.id,'POST',{isAdmin:form.elements.admin.checked,suspended:form.elements.suspended.checked,reason:form.elements.reason.value});closeModal();await renderAdmin();});};});});};
}
function appearance() {
  const preference=$('#theme').value;document.documentElement.dataset.theme=preference==='system'?(matchMedia('(prefers-color-scheme: dark)').matches?'dark':'light'):preference;
  try{localStorage.setItem('starfleet.appearance',preference);}catch{}
}
async function start() {
  try{$('#theme').value=localStorage.getItem('starfleet.appearance')||'system';}catch{} appearance();
  $('#theme').onchange=appearance;matchMedia('(prefers-color-scheme: dark)').addEventListener('change',appearance);
  $('#close-dialog').onclick=closeModal;$('#account-button').onclick=()=>state.account.member?navigate('account'):accountAction('signin');
  $('#dialog').addEventListener('close',()=>{if(!$('#dialog').open){clearDialog();scanner.takeSignInCode();}});
  $('#scan-button').onclick=scanner.open;
  $('#filter-button').onclick=()=>{const visible=$('#filters').hidden;$('#filters').hidden=!visible;$('#filter-button').setAttribute('aria-expanded',String(visible));};
  $('#submit-book').onclick=()=>metadataForm();$('#print').onclick=()=>window.print();
  $('#search').oninput=()=>{snapshotFilters();if(state.account?.member||['catalog','shared'].includes(state.view))render();};
  for(const id of ['series','arc','format','kind','reading','sort','layout','first','last','physical'])$('#'+id).onchange=()=>{if(id==='series'&&state.view==='guide')$('#last').value=suggestedNumberEnd(entries(),Number($('#series').value))||1;snapshotFilters();if(state.account?.member||['catalog','shared'].includes(state.view))render();};
  $('#reset-filters').onclick=()=>{state.filters[state.view]=defaults();restoreFilters();render();};
  document.addEventListener('click',event=>{const button=event.target.closest('button,a[data-go]');if(!button||button.closest('.sharing-dashboard')||!Object.keys(button.dataset).length)return;busy(button,async()=>{
    if(button.dataset.view)await navigate(button.dataset.view);
    if(button.dataset.go)await navigate(button.dataset.go);
    if(button.dataset.edition)showEdition(button.dataset.edition,button.dataset.copy,button.dataset.work);
    if(button.dataset.editCopy)editCopy(button.dataset.editCopy);
    if(button.dataset.add!==undefined)await addCopy(button.dataset.id,Number(button.dataset.add));
    if(button.dataset.correct)metadataForm(edition(button.dataset.correct));
    if(button.dataset.related)metadataForm(null,null,edition(button.dataset.related));
    if(button.dataset.proposal)await showProposal(button.dataset.proposal);
    if(button.dataset.history)await showHistory(button.dataset.history);
    if(button.dataset.validateRow)validateSpreadsheetRow(button.dataset.validateRow);
    if(button.dataset.importRow)await showImportRow(button.dataset.importRow);
    if(button.dataset.openImport){state.importId=button.dataset.openImport;await renderImport();}
    if(button.dataset.matchImport){await api(`/api/imports/${state.importId}/select/${state.importRow.source.id}`,'POST',{editionId:button.dataset.matchImport});closeModal();await renderImport();}
    if(button.dataset.report)reportForm(button.dataset.report,button.dataset.isProposal==='true');
    if(button.dataset.adminDefinition)await adminDefinition(button.dataset.adminDefinition);
    if(button.dataset.reject)decisionForm('Reject submission','Explain what makes this submission ineligible or unsuitable. Its author can see this reason.',async reason=>{await api('/api/admin/proposals/'+button.dataset.reject+'/reject','POST',{reason});await showProposal(button.dataset.reject);});
    if(button.dataset.resolveReport)decisionForm('Resolve report','Record the investigation and outcome. Resolving a report does not change the book automatically.',async reason=>{await api('/api/admin/reports/'+button.dataset.resolveReport+'/resolve','POST',{reason});closeModal();await renderAdmin();});
    if(button.dataset.deleteCopy){if(!confirm('Remove this copy from your library? Other copies and the shared definition will remain.'))return;const copy=state.copies.find(c=>c.id===button.dataset.deleteCopy);await api('/api/collection','POST',{...copy,deleted:true});await loadCollection();closeModal();render();}
    if(button.dataset.action)await accountAction(button.dataset.action);
  });});
  document.addEventListener('error',event=>{const img=event.target;if(img instanceof HTMLImageElement&&img.src.includes('/api/covers/')){const placeholder=document.createElement('span');placeholder.className='cover-placeholder '+img.className;placeholder.textContent=img.alt.replace(/^Cover of /,'');img.replaceWith(placeholder);}},true);
  addEventListener('popstate',()=>navigate(viewFromLocation(state.account?.member?'collection':'catalog'),false));
  addEventListener('pageshow',event=>{
    if(event.persisted){
      if($('#dialog').open)closeModal();
      clearDialog();
      loadPage();
    }
  });
  await loadPage();
}

async function loadPage() {
  state.shared=null;
  hidePublicFriendship();
  $('#account-button').disabled = true;
  $('#controls').hidden=true;$('#submit-book').hidden=true;$('#share-collection').hidden=true;$('#print').hidden=true;
  $('#page-title').textContent='Starfleet Library';$('#page-description').textContent='';$('#result-count').textContent='';
  message('');
  $('#content').innerHTML = '<p class="empty">Loading the library…</p>';
  try {
    await loadInitialView();
    $('#account-button').disabled = false;
  } catch (error) {
    message(error.message);
    $('#content').innerHTML = '<div class="empty"><p>The library could not be loaded.</p><button type="button" id="retry-loading">Try again</button></div>';
    $('#retry-loading').onclick = loadPage;
  }
}

async function loadInitialView() {
  const [account,arcs,reference]=await Promise.all([api('/api/account'),fetch('/shared/story-arcs.json').then(r=>r.json()),fetch('/shared/numbered-novels.tsv').then(r=>r.text())]);
  applyAccount(account);state.arcs=arcs;state.novels=parseNumberedReference(reference);
  $('#series').innerHTML=options(seriesNames,'All series');$('#format').innerHTML=options(formats,'All formats');$('#reading').innerHTML=options(readingStates,'All reading states');
  $('#arc').innerHTML='<option value="">All story / arc collections</option>'+arcs.map(a=>`<option value="${a.id}">${escape(a.name)}</option>`).join('');
  // Preserve filters separately for each view; opening and closing details never resets them.
  restoreFilters();const query=new URLSearchParams(location.search);
  await navigate(viewFromLocation(account.member?'collection':'catalog'),false);
  if(query.has('definition')){const id=query.get('definition');if(!edition(id))state.editions.push(await api('/api/catalog/'+encodeURIComponent(id)));showEdition(id);}
  if(passwordLink) passwords.fromLink(passwordLink, account.member);
  else if(query.has('connect')) await nativeConnect(query.get('connect'));
  else if(account.member && !account.member.hasPassword && state.view !== 'account') {
    message('Set up email sign-in from Your account before signing out.');
  }
}
start();
