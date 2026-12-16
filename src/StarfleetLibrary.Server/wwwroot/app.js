import {bookSearch, compareLabels, seriesNames, seriesCodes, formats, readingStates, filterBooks, publicationTypes, publicationLabel, supportsRelaunch} from '/shared/catalog.js';
import {setSeriesReferences} from './shared/series.js';
import {buyingGuide, guideSections, parseNumberedReference, parseTitanReference, suggestedNumberEnd, classicRun} from '/shared/buying-guide.js?v=guide-comics';
import {guideCard, shoppingPicker} from './shopping.js?v=guide-order';
import {arcLabel, hasStoryArc} from '/shared/story-arcs.js';
import {passwordDialogs, readPasswordLink} from './passwords.js?v=library';
import {viewFromLocation, sharedCollectionRoute, sharedCollectionUrl, showFriends, showPublicFriendship} from './sharing.js?v=public-friends';
import {bookScanner} from './book-scanner.js';
import {chooseFeaturedCover, featuredComparison} from './featured-covers.js';
import {editionComparison, editionLinkDescription, linkedEditionButton, linkedEditionList, linkEditions} from './edition-links.js?v=unified-catalog';
import {showReferenceDirectory} from './reference-directory.js';
import {adminSections, showMembers} from './admin-members.js?v=unified-catalog';
import {accountMenu, clearCollectionProfile, showCollectionProfile, showProfile, showPreferences} from './profile.js?v=guide-config';
import {escape, memberIdentity} from './member-avatar.js';
import {authorField as authorPickerField, authorPicker, authorLinks, authorOptions, loadAuthors} from './author-picker.js';
import {publisherDirectory, publisherField, publisherPicker} from './publisher-picker.js';
import {showIncompleteMetadata} from './incomplete-metadata.js?v=remember-filters';
import {choiceOptions, classificationOptions, kindOptions} from './filter-options.js';
import {clearFormError, lastEdit, showFormError} from './form-errors.js';
import {renderCatalogTable, toggleCatalogWork} from './catalog-table.js';
import {reviewMetadata} from './review-metadata.js';
import {createReviewBadge} from './review-badge.js';
import {editCover} from './cover-editor.js';
import {watchPopupForm, forgetPopupForm, mayLeavePopup, beginPopupSave, sendingPopupChanges} from './popup-edits.js';

const $ = selector => document.querySelector(selector);
const options = (labels, prompt) => choiceOptions(labels.entries(), prompt);
const copyConditions=['Poor','Fair','Good','Very Good','Near Mint','Mint'];
const physicalFormat = format => format === 0 || format === 1;
const copyCondition = (copy, format) => copy?.ownership === 0 && physicalFormat(format) ? copyConditions[copy.condition] : null;
const states = ['Pending','Approved','Rejected','Superseded'];
const titles = {catalog:'Book Catalog',collection:'Collection',guide:'Buying Guide',reviews:'Review Submissions',submissions:'My Submissions',profile:'Profile'};
titles.import='Import Collection';
titles.members='Members';
titles.reports='Reports';
titles.references='Series & Story Arcs';
titles.friends='Friends';
titles.shared='Shared Collection';
titles.incomplete='Incomplete Metadata';
const descriptions = {catalog:'Officially licensed Star Trek publications, curated together.',collection:'Your editions, reading progress and notes. Available wherever you sign in.',guide:'Save an edition or choose a series to complete.',reviews:'Verify the licensing and edition details of proposed books and corrections.',submissions:'Track your definitions and proposed corrections.',profile:''};
descriptions.members='Find library members and review their account access.';
descriptions.references='Manage catalog series, story arcs and their numbered parts.';
descriptions.reports='Review problems reported on book definitions and submissions.';
descriptions.import='Import your collection and wishlist from an Excel workbook.';
descriptions.friends='Manage your friends and choose who can see your collection.';
descriptions.shared='';
descriptions.incomplete='Find approved editions with missing details and propose a correction for community review.';
const defaults = () => ({search:'',catalogStatus:'approved',author:'',series:'',arc:'',format:'',kind:'',classification:'',reading:'',sort:'title',first:1,last:97});
const pageLayouts = {catalog:'table', collection:'covers', shared:'covers'};
const layoutValues = ['cards','covers','table'];
for (const view of Object.keys(pageLayouts)) {
  try {
    const saved = localStorage.getItem('starfleet.layout.' + view);
    if (layoutValues.includes(saved)) pageLayouts[view] = saved;
  } catch {}
}
const state = {account:null, editions:[], shopping:[], catalogDefinitions:[], copies:[], ownEditions:[], withdrawn:[], proposals:[], arcs:[], novels:[], view:null, filters:{}, generation:0};
const passwordLink = readPasswordLink();
const passwords = passwordDialogs({api, modal, busy, finishSignIn, rememberDestination, refreshAccount});
const memberMenu = accountMenu(() => passwords.login());
const destinationKey = 'starfleet.signin.destination';
const filters = () => state.filters[state.view] ??= defaults();
const approvalsInFlight = new Set();
const reviewBadge = createReviewBadge(api);
const adminViews = ['members','references','reports'];
const managingCatalog = () => state.view === 'catalog' && !!state.account?.member?.isAdmin;
const approvedEdition = e => e.version > 0 && !e.withdrawn;
function hasCatalogStatus(e, status) {
  switch (status) {
    case 'all': return true;
    case 'awaiting': return !e.withdrawn && !!e.pendingProposalId;
    case 'unpublished': return !e.withdrawn && !e.version;
    case 'withdrawn': return !!e.withdrawn;
    default: return approvedEdition(e);
  }
}
function catalogStatus(e) {
  if (e.withdrawn) return 'Withdrawn';
  if (!e.version) return e.pendingProposalId ? 'Awaiting review' : 'Unpublished';
  return e.pendingProposalId ? 'Approved · revision awaiting review' : 'Approved';
}
const scanner = bookScanner({
  api, escape, cover, formats,
  viewEdition: item => {
    if (!mayLeavePopup()) return;
    if (!edition(item.id)) state.editions.push(item);
    showEdition(item.id);
  },
  submitEdition: scannedCode => metadataForm({scannedCode}),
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
  if (method !== 'GET') sendingPopupChanges();
  const response = await fetch(path,{method,headers,body,signal,credentials:'same-origin',cache:'no-store'});
  const result = response.status === 204 ? null : await response.json().catch(() => null);
  if (!response.ok) {
    const error = new Error(result?.error ?? (response.status === 401 ? 'Sign in to continue.' : response.status === 429 ? 'Too many attempts. Please try again later.' : `The request failed (${response.status}). Please try again.`));
    error.status = response.status;
    error.field = result?.field;
    throw error;
  }
  return {data: result, headers: response.headers};
}
async function api(path, method, data, signal) {
  return (await apiResponse(path, method, data, signal)).data;
}
function message(text) {$('#notice').textContent=text;$('#notice').hidden=!text;}
function modal(title, html, member) {
  forgetPopupForm();
  if (member) $('#dialog-title').innerHTML=memberIdentity(member, title);
  else $('#dialog-title').textContent=title;
  $('#dialog-content').innerHTML=html;
  if (!$('#dialog').open) $('#dialog').showModal();
}
function closeModal() { forgetPopupForm(); $('#dialog').close(); }
function clearDialog() {
  forgetPopupForm();
  $('#dialog-content').replaceChildren();
  $('#dialog-title').textContent='';
}
const lastErrorField = new WeakMap();
async function busy(button, action, anchor = button) {
  const origin = button || anchor;
  const form = anchor?.closest('form') || button?.closest('form');
  const dialog = anchor?.closest('dialog');
  const submittedAt = lastEdit(form);
  clearFormError(lastErrorField.get(origin));
  clearFormError(anchor);
  const finishSave = beginPopupSave(form, origin);
  if(button) button.disabled=true;
  try {await action();}
  catch(error) {
    finishSave?.();
    if (anchor && (!anchor.isConnected || (dialog && !dialog.open))) return;
    let field;
    if (form && typeof error.field === 'string') {
      const control = form.elements.namedItem(error.field);
      field = control instanceof RadioNodeList ? [...control].find(item => item.checked) || control[0] : control;
    }
    const target = field?.name === 'authors' || error.field === 'authorIds' ? form?.elements.authorSearch || field || anchor : field || anchor;
    if (target && (form || dialog || anchor !== button || button?.hasAttribute('data-admin-approval'))) {
      if (lastEdit(target) > submittedAt) return;
      const invalid = target.matches('input,select,textarea') && (!!field || error.status === 400 || error.status === 422);
      showFormError(target, error.message, {invalid});
      if (origin) lastErrorField.set(origin, target);
    } else message(error.message);
  } finally { finishSave?.(); if(button) button.disabled=false; }
}
function cover(metadata, css='', fallbackAssetId) {
  const fallback=fallbackAssetId && fallbackAssetId!==metadata.coverAssetId ? ` data-fallback-cover="${escape(fallbackAssetId)}"` : '';
  const loading = css === 'upload-preview' ? 'eager' : 'lazy';
  return metadata.coverAssetId ? `<img class="${css}"${fallback} referrerpolicy="origin" src="/api/covers/${encodeURIComponent(metadata.coverAssetId)}" alt="Cover of ${escape(metadata.title)}" loading="${loading}">` :
    `<span class="cover-placeholder ${css}"><small>STAR TREK</small>${escape(metadata.title)}</span>`;
}
function edition(id) {
  if (managingCatalog()) {
    const definition = state.catalogDefinitions.find(item => item.id === id);
    if (definition) return definition;
  }
  const shelf = ['collection','guide'].includes(state.view);
  const first = shelf ? state.ownEditions : state.editions;
  const other = shelf ? state.editions : state.ownEditions;
  return first.find(e => e.id === id) ?? other.find(e => e.id === id);
}
function activeCopies() {return state.copies.filter(c => !c.deleted);}
function entries() {return activeCopies().map(c => {const e=edition(c.editionId);return e ? {id:c.id,book:{...e.metadata,...c,workId:e.workId},edition:state.withdrawn.includes(e.id)?{...e,withdrawn:true}:e,copy:c}:null;}).filter(Boolean);}
function setupFilterDisclosure() {
  const compact = matchMedia('(max-width: 850px)');
  const button = $('#filter-button'), panel = $('#filters');
  let compactExpanded = false;

  function update() {
    const expanded = !compact.matches || compactExpanded;
    const focus = document.activeElement;
    const focusToggle = !expanded && panel.contains(focus);
    const focusFilters = !compact.matches && focus === button;
    button.hidden = !compact.matches;
    panel.hidden = !expanded;
    button.setAttribute('aria-expanded', String(expanded));
    if (focusToggle) button.focus();
    if (focusFilters) $('#series').focus();
  }

  button.onclick = () => { compactExpanded = !compactExpanded; update(); };
  compact.addEventListener('change', update);
  update();
}

function snapshotFilters() {
  const f=filters(); for(const name of ['search','series','arc','format','kind','classification','reading','sort']) f[name]=$('#'+name).value;
  if(managingCatalog()) f.catalogStatus=$('#catalog-status').value;
  f.first=Number($('#first').value);f.last=Number($('#last').value);
}
function applyReferences(directory) {
  const selected = $('#series').value;
  state.references = directory;
  state.arcs = directory.arcs;
  setSeriesReferences(directory.series);
  $('#series').innerHTML = options(seriesNames, 'All series');
  $('#series').value = selected;
  refreshArcFilter($('#arc').value);
}
function arcChoicesForSeries(series) {
  return state.arcs.filter(arc => series === '' || arc.series.includes(Number(series))).map(arc => [arc.id, arc.name]);
}
function refreshArcFilter(selected) {
  const field = $('#arc');
  const choices = arcChoicesForSeries($('#series').value);
  field.innerHTML = choiceOptions(choices, 'All story / arc collections');
  field.value = choices.some(([id]) => id === selected) ? selected : '';
}
function restoreFilters() {
  const f=filters();for(const name of ['search','series','format','kind','classification','reading','sort','first','last']) $('#'+name).value=f[name];
  refreshArcFilter(f.arc);
  f.arc = $('#arc').value;
  $('#layout').value=pageLayouts[state.view] ?? 'covers';
  $('#catalog-status').value=f.catalogStatus;
}
async function loadCollection() {
  const memberId=state.account?.member?.id;
  if(!memberId){state.copies=[];state.ownEditions=[];state.withdrawn=[];return;}
  const data=await api('/api/collection');
  if(state.account?.member?.id!==memberId)return;
  state.copies=data.copies;state.ownEditions=data.editions;state.withdrawn=data.withdrawn??[];
}
let savingGuide;
async function readProfile() {
  // A quick navigation between Profile and the guide should see the last save.
  await savingGuide;
  return api('/api/account/profile');
}
const guideFormats = {
  print: ['Print only', 'Only paperbacks and hardcovers count. You’ll still see print gaps for e-books you own.'],
  printOrEbook: ['Print or e-book', 'A paperback, hardcover or e-book fills a gap. Audiobooks don’t count.'],
  any: ['Any format', 'Print copies, e-books and audiobooks all count.']
};
function guidePreferences(parent, initial, generation, onSaved) {
  parent.innerHTML = `<div class="guide-sources">
      <button type="button" id="complete-series" aria-haspopup="dialog"></button>
      <div class="guide-extras">
        <div><label class="check" title="Suggest missing numbers from numbered series you’ve started or filtered by."><input type="checkbox" name="includeNumberedGaps">Numbered gaps</label></div>
        <div><label class="check" title="Suggest missing parts of story arcs you’ve started or filtered by."><input type="checkbox" name="includeStoryGaps">Story arc gaps</label></div>
        <div><label class="check" title="Suggest titles classified as comics in the Book Catalog."><input type="checkbox" name="includeComics" checked aria-describedby="guide-save-note">Include comics and graphic novels</label></div>
      </div>
    </div>
    <div class="guide-preferences">
      <div><label>Collection format<select name="collectionFormat" aria-describedby="guide-format-help">
        ${choiceOptions(Object.entries(guideFormats).map(([key,[label]]) => [key,label]))}</select></label>
        <small id="guide-format-help"></small></div>
      <div><label>Numbering<select name="numbering">
        <option value="pocket">Pocket Books (US)</option><option value="titan">Titan Books (UK)</option></select></label>
        <small>Choose which publisher’s series numbers to follow.</small></div>
      <div><label>Count copies from<select name="matching">
        <option value="any">Any publisher</option><option value="preferred">Preferred publisher only</option></select></label>
        <small>Choose which publishers count toward numbered runs.</small></div>
    </div>
    <p class="guide-save-note" id="guide-save-note">Settings save automatically. Wished For titles keep their exact editions, even when comic suggestions are off.</p>`;
  const goals = parent.querySelector('#complete-series');
  const collectionFormat = parent.querySelector('[name=collectionFormat]');
  const numbering = parent.querySelector('[name=numbering]');
  const matching = parent.querySelector('[name=matching]');
  const switches = [...parent.querySelectorAll('input')];
  const fields = [collectionFormat, numbering, matching, ...switches];
  let saved = initial;
  function restore() {
    collectionFormat.value = saved?.collectionFormat ?? 'print';
    const [label, help] = guideFormats[collectionFormat.value];
    parent.querySelector('#guide-format-help').textContent = help;
    if (onSaved) $('#guide-format-summary').textContent = label;
    numbering.value = saved?.numbering ?? 'pocket';
    matching.value = saved?.preferredPublisherOnly ? 'preferred' : 'any';
    for (const field of switches) field.checked = saved?.[field.name] ?? field.defaultChecked;
    const ids = (saved?.completeSeries ?? []).filter(id => seriesNames.has(id))
      .sort((a,b) => compareLabels(seriesNames.get(a), seriesNames.get(b)));
    const names = ids.map(id => seriesNames.get(id));
    const selection = document.createElement('span');
    selection.textContent = ids.length > 1 ? ids.map(id => seriesCodes.get(id) || seriesNames.get(id)).join(', ') : names[0] || 'Choose series';
    goals.replaceChildren('Complete Series ', selection);
    goals.title = names.join(', ') || 'Choose one or more series';
    goals.classList.toggle('selected', ids.length > 0);
  }
  restore();
  function disable(value) {
    for (const field of [...fields, goals]) field.disabled = value;
  }
  async function save(update) {
    disable(true);
    const request = api('/api/account/profile/guide', 'PUT', {
      numbering:numbering.value, preferredPublisherOnly:matching.value === 'preferred', ...update
    });
    savingGuide = request.catch(() => {});
    try {
      const settings = await request;
      if (generation !== state.generation) return;
      saved = settings;
      restore();
      onSaved?.(settings);
    } finally {
      disable(false);
    }
  }
  goals.onclick = () => {
    const choices = [...seriesNames].sort((a,b) => compareLabels(a[1],b[1]));
    modal('Complete Series', `<form id="series-goals">
      <p>Choose one or more series. Your Buying Guide will suggest missing titles in those series, including standalone books and arcs you haven’t started. Your format and comic preferences apply. Your wishlist stays unchanged.</p>
      <fieldset><legend>Series to complete</legend><div class="goal-list">
        ${choices.map(([id,name]) => `<label class="check"><input type="checkbox" name="completeSeries" value="${id}" ${saved?.completeSeries?.includes(id) ? 'checked' : ''}>${escape(name)}</label>`).join('')}
      </div></fieldset>
      <div class="actions"><button type="submit" class="primary">Save choices</button><button type="button">Cancel</button></div>
    </form>`);
    const form = $('#series-goals');
    const selection = () => new FormData(form).getAll('completeSeries').map(Number).sort((a,b) => a-b);
    watchPopupForm(form, () => ({completeSeries:selection()}));
    form.querySelector('[type=button]').onclick = closeModal;
    form.onsubmit = event => {
      event.preventDefault();
      busy(event.submitter, async () => {
        await save({completeSeries:selection()});
        if (generation === state.generation) closeModal();
      });
    };
  };
  for (const field of fields) field.onchange = () => {
    fields.forEach(clearFormError);
    const update = {};
    if (field === collectionFormat) update.collectionFormat = collectionFormat.value;
    if (field.type === 'checkbox') update[field.name] = field.checked;
    save(update).catch(error => {
      if (generation !== state.generation) return;
      restore();
      showFormError(field, 'Could not save Buying Guide settings. ' + error.message);
    });
  };
  if (!initial) disable(true);
}
async function readNumbers(file, parse) {
  const response = await fetch('/shared/' + file);
  if (!response.ok) throw new Error('Numbered reference unavailable');
  return parse(await response.text());
}
// The catalog supplies shoppable editions. Reference data only fills gaps
// while the catalog is incomplete and must not block unrelated pages.
async function loadShopping(generation) {
  state.shopping = [];
  const [catalog, reference, titan, profile] = await Promise.allSettled([
    api('/api/catalog/shopping'),
    readNumbers('numbered-novels.tsv', parseNumberedReference),
    readNumbers('titan-novels.tsv', parseTitanReference),
    readProfile()
  ]);
  if (generation !== state.generation) return;
  if (reference.status === 'fulfilled') state.novels = reference.value;
  if (titan.status === 'fulfilled') state.titanNovels = titan.value;
  if (profile.status === 'rejected') message('Could not load your Buying Guide settings. Showing the defaults.');
  if (!state.titanNovels) message('The UK numbering reference is unavailable. Reopen the Buying Guide to try again.');
  const settings = profile.status === 'rejected' ? null : profile.value.guidePreferences ?? {numbering:'pocket',preferredPublisherOnly:false};
  state.guide = {...settings, titanNovels:state.titanNovels};
  guidePreferences($('#guide-settings'), settings, generation, saved => {
    Object.assign(state.guide, saved);
    refreshGuideRange();
    render();
  });
  if (catalog.status === 'fulfilled') state.shopping = catalog.value.editions.filter(approvedEdition);
  else message('Catalog matches are unavailable. Showing your saved wishes and gaps. Reopen the Buying Guide to try again.');
}
let catalogRequest = 0;
async function loadCatalog() {
  const request = ++catalogRequest;
  const member = state.account?.member;
  const admin = !!member?.isAdmin && state.view === 'catalog';
  const generation = state.generation;
  const url = admin ? '/api/admin/definitions?includeMetadata=true&skip=' : '/api/catalog?skip=';
  const editions = [];
  let total;
  do {
    const page = await api(url + editions.length);
    if (request !== catalogRequest || generation !== state.generation || member !== state.account?.member) return false;
    const batch = admin ? page.items : page.editions;
    editions.push(...batch);
    total = page.total;
    if (!batch.length) break;
  } while (editions.length < total);
  state.catalogDefinitions = admin ? editions : [];
  state.editions = admin ? editions.filter(approvedEdition) : editions;
  return true;
}
async function navigate(view, push=true) {
  if (push && !mayLeavePopup()) return;
  const legacyDefinitions = view === 'admin';
  if (legacyDefinitions || view === 'wishlist') {
    view = legacyDefinitions ? 'catalog' : 'guide';
    if (!push) {
      const url = new URL(location.href);
      url.searchParams.set('view', view);
      history.replaceState(history.state, '', url);
    }
  }
  if(view==='account')view='profile';
  if(!Object.hasOwn(titles,view))view='catalog';
  memberMenu.close();
  scanner.close();
  if($('#dialog').open)closeModal();
  clearDialog();
  if(state.view) snapshotFilters();state.view=view;const generation=++state.generation;
  if(legacyDefinitions && managingCatalog()) filters().catalogStatus='all';
  $('#catalog-status-field').hidden=!managingCatalog();
  $('#catalog-admin-tools').hidden=true;
  $('#catalog-admin-tools').replaceChildren();
  $('#guide-settings').replaceChildren();
  $('#guide-format-summary').textContent = '';
  if(push) history.pushState({libraryIndex:++historyIndex},'','/?view='+view);
  state.shared=null;
  clearCollectionProfile();
  hidePublicFriendship();
  const sharedRoute=view==='shared'?sharedCollectionRoute():null;
  document.body.dataset.view=view;$('#page-title').textContent=titles[view];$('#page-description').textContent=descriptions[view];
  const shopping = view==='guide';
  $('#format').options[0].textContent = shopping ? 'Use configuration' : 'All formats';
  const navView=shopping?'guide':sharedRoute?.type==='friend'?'friends':adminViews.includes(view)?'members':view;
  document.querySelectorAll('nav [data-view]').forEach(b => b.setAttribute('aria-current',b.dataset.view===navView?'page':'false'));
  $('#controls').hidden=adminViews.includes(view)||['profile','reviews','submissions','import','friends','shared','incomplete'].includes(view);
  $('#shopping-tools').hidden=!shopping||!state.account?.member;
  $('#wishlist-add').hidden=!shopping||!state.account?.member;
  $('#submit-book').hidden=adminViews.includes(view)||['profile','import','friends','shared','incomplete'].includes(view);
  $('#submit-book').classList.toggle('primary',!shopping);
  $('#guide-actions').hidden=!shopping||!state.account?.member;
  $('#share-collection').hidden=view!=='collection'||!state.account?.member;
  $('#scan-button').hidden=!['collection','guide','catalog'].includes(view)||(view!=='catalog'&&!state.account?.member);
  $('#layout').disabled=view==='guide';$('#reading').disabled=['guide','catalog','shared'].includes(view);
  $('#reading').closest('label').hidden=view==='shared'||view==='guide';
  $('#layout').closest('label').hidden=$('#sort').closest('label').hidden=view==='guide';
  $('#sort option[value="newest"]').hidden=view==='shared';
  restoreFilters();message('');$('#result-count').textContent='';
  if(view==='profile' && !state.account?.member){
    $('#page-title').textContent='Preferences';
    showPreferences($('#content'));
    return;
  }
  if(view!=='catalog'&&!(view==='shared'&&sharedRoute?.type!=='friend')&&!state.account?.member){renderSignIn();return;}
  $('#content').innerHTML='<p class="empty" role="status">Loading…</p>';
  try {
    if(view==='profile'){
      const member=state.account.member;
      const profile=await readProfile();
      if(generation!==state.generation)return;
      showProfile({content:$('#content'), member, profile, api, busy, modal, closeModal, message,
        current:()=>generation===state.generation,
        saved:updated=>{
          if(state.account?.member?.id!==member.id)return;
          Object.assign(state.account.member,{displayName:updated.displayName,avatarSource:updated.avatarSource,avatarUrl:updated.avatarUrl});
          memberMenu.update(state.account.member);
        },
        deleted:async()=>{
          applyAccount({member:null,csrf:''});
          await navigate('catalog');
          await refreshAccount();
          message('Your account has been deleted.');
        }});
      guidePreferences($('#profile-guide'), profile.guidePreferences, generation);
      return;
    }
    if(view==='friends'){
      await showFriends({api,busy,escape,message,current:()=>generation===state.generation});return;
    }
    if(view==='incomplete'){
      await showIncompleteMetadata($('#content'), $('#result-count'), api, () => generation===state.generation,
        filters().metadata ??= {}, state.account.member.id);
      return;
    }
    if(view==='shared'){
      if(!sharedRoute){sharedUnavailable();return;}
      const {data: collection, headers} = await apiResponse(sharedRoute.endpoint);
      if(generation!==state.generation)return;
      state.shared=collection;
      $('#page-title').textContent=collection.displayName+'’s collection';
      $('#page-description').textContent=sharedRoute.type==='friend'?'Books owned by your friend.':'Public book collection.';
      showCollectionProfile({...collection.profile, displayName:collection.displayName});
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
    if(view==='guide'){
      await Promise.all([loadCollection(),loadShopping(generation)]);
      if(generation===state.generation) refreshGuideRange();
    }
    if(['collection','import'].includes(view))await loadCollection();
    if(view==='collection' && generation===state.generation && state.account?.member) {
      const member = state.account.member;
      showCollectionProfile(member, true);
      void loadOwnCollectionProfile(member.id, generation);
    }
    if(view==='catalog')await Promise.all([loadCatalog(),loadCollection(),loadCatalogTools()]);
    if(['reviews','submissions'].includes(view))await loadReviews(view,generation);
    if(adminViews.includes(view)){await renderAdmin();return;}
    if(view==='import'){await renderImport();return;}
    if (generation === state.generation && ['catalog','collection','shared'].includes(view)) {
      const editions = view === 'shared' ? state.shared.editions : view === 'catalog' ? (managingCatalog() ? state.catalogDefinitions : state.editions) : state.ownEditions;
      if (editions.some(e => e.metadata?.authorIds?.length)) await loadAuthors(api).catch(() => {});
    }
    if(generation===state.generation)render();
  } catch(error){if(generation===state.generation){if(view==='shared'&&error.status===404){sharedUnavailable();return;}$('#content').innerHTML='<p class="empty">This view could not be loaded. Your saved library is unchanged.</p>';message(error.message);}}
}
async function loadOwnCollectionProfile(memberId, generation) {
  let profile;
  try { profile = await api('/api/account/profile'); }
  catch { return; } // The account name and picture still identify this shelf.
  if (generation === state.generation && state.account?.member?.id === memberId)
    showCollectionProfile(profile, true);
}
function hidePublicFriendship() {
  const panel = $('#public-friendship');
  panel.hidden = true;
  panel.replaceChildren();
}
function sharedUnavailable() {
  state.shared=null;
  clearCollectionProfile();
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
    clearCollectionProfile();
    Object.assign(state,{copies:[], ownEditions:[], withdrawn:[], proposals:[], validation:[], shared:null, filters:{}, view:null});
  }
  if (state.account?.member?.id !== account.member?.id || state.account?.member?.isAdmin !== account.member?.isAdmin) {
    state.catalogDefinitions=[];
    state.editions=[];
    state.shopping=[];
    state.guide=undefined;
  }
  state.account=account;
  memberMenu.update(account.member);
  reviewBadge.setMember(account.member);
  $('#admin-nav').hidden=!account.member?.isAdmin;
}

function rememberDestination() {
  // Store only library destinations. Passwords and email verification tokens stay out of storage.
  const query = new URLSearchParams(location.search);
  const shared = state.view === 'shared' ? sharedCollectionRoute() : null;
  const destination = {
    view: state.view,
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
  const definition = current.get('definition') || remembered?.definition;
  const shared = sharedCollectionRoute() || (remembered?.friend ? {type:'friend',key:remembered.friend} :
    remembered?.handle ? {type:'handle',key:remembered.handle} :
    remembered?.publicCollection ? {type:'public',key:remembered.publicCollection} : null);
  if(view==='shared'&&shared) history.replaceState(history.state,'',sharedCollectionUrl(shared.type,shared.key));
  await navigate(definition ? 'catalog' : view, false);
  const destination = new URL(state.view==='shared'&&shared ? sharedCollectionUrl(shared.type,shared.key) : '/?view='+state.view, location.origin);
  if (definition) destination.searchParams.set('definition', definition);
  history.replaceState(history.state, '', destination.pathname + destination.search);
  if (definition) showEdition(definition);
  else if (scanned) await scanner.recheck(scanned);
  return true;
}
function renderSignIn() {
  $('#controls').hidden = true;
  const prompt=state.view==='friends'?'Sign in to add friends and manage collection sharing.':state.view==='shared'?'Sign in with the account your friend connected with.':'Use your library email and password to see your collection and wishlist.';
  $('#content').innerHTML=`<section class="account-panel"><h2>Sign in to your library</h2><p>${prompt}</p>${signInButtons()}</section>`;
}
function catalogLinkIndicator(e) {
  return state.view === 'catalog' ? linkedEditionButton(e.id, e.linkedEditionCount) : '';
}
function render() {
  if(adminViews.includes(state.view)||['import','friends','profile','incomplete'].includes(state.view))return;
  if(['reviews','submissions'].includes(state.view)){renderReviews();return;}
  if(state.view==='guide'){renderGuide();return;}
  const f=filters(),ownership=0;
  const shared=state.view==='shared';
  if(shared&&!state.shared)return;
  const admin=managingCatalog();
  const available=shared?state.shared.editions:admin?state.catalogDefinitions.filter(e=>hasCatalogStatus(e,f.catalogStatus)):state.editions;
  const source=state.view==='catalog'||shared?available.map(e=>({id:e.id,edition:e,count:e.count??1,book:{...e.metadata,isbn13:e.isbn13,ownership:0,readingStatus:0,workId:e.workId}})):entries();
  const authorIds = new Set(source.filter(row => row.book.ownership === ownership).flatMap(row => row.book.authorIds || []));
  if (f.author) authorIds.add(f.author);
  const choices = authorOptions(authorIds);
  const authorFilter = $('#author-filter');
  authorFilter.closest('label').hidden = !choices.length;
  authorFilter.innerHTML = choiceOptions(choices, 'All authors');
  authorFilter.value = f.author;
  const rows=filterBooks(source,{...f,ownership},state.arcs);
  const itemCount=rows.reduce((sum,row)=>sum+(row.count??1),0);
  $('#result-count').textContent=state.view==='catalog'?`${itemCount} editions`:`${itemCount} ${itemCount===1?'copy':'copies'}`;
  if(shared&&!rows.length){
    $('#content').innerHTML=source.length?'<p class="empty">No books match these filters.</p>':'<p class="empty">There are no books to show in this collection yet.</p>';
    return;
  }
  if(!rows.length && admin){$('#content').innerHTML='<div class="empty"><h2>No matching books</h2><p>Try another search or catalog status.</p></div>';return;}
  if(!rows.length){$('#content').innerHTML=`<div class="empty"><h2>${source.length?'No matching books':'Your next discovery starts here'}</h2><p>${source.length?'Try another search or clear your filters.':state.view==='catalog'?'The community catalog is waiting for its first approved editions.':'Browse the book catalog to add an approved edition.'}</p>${state.view==='catalog'?'':'<button data-go="catalog">Browse Book Catalog</button>'}</div>`;return;}
  if(pageLayouts[state.view]==='table') {
    if(state.view==='catalog'){
      $('#content').innerHTML=renderCatalogTable(rows,{admin,catalogStatus,pendingReviewAction,approvedEdition});
      return;
    }
    const showCondition=state.view==='collection'&&rows.some(r=>physicalFormat(r.book.format));
    $('#content').innerHTML=`<div class="table-wrap"><table><thead><tr><th>Title</th><th>Author</th><th>Series / #</th><th>Format</th>${showCondition?'<th>Condition</th>':''}${shared?'<th>Copies</th>':''}<th>ISBN</th></tr></thead><tbody>${rows.map(r=>`<tr><td><button class="link" data-edition="${r.edition.id}" ${r.copy?`data-copy="${r.id}"`:''}>${escape(r.book.title)}</button>${catalogLinkIndicator(r.edition)}<small class="list-classification">${escape(publicationLabel(r.book))}</small></td><td>${authorLinks(r.book)}</td><td>${escape(seriesCodes.get(r.book.series) ?? '—')} ${escape(r.book.bookNumber)}</td><td>${formats[r.book.format]}</td>${showCondition?`<td>${physicalFormat(r.book.format)?copyCondition(r.copy,r.book.format)||'Not graded':''}</td>`:''}${shared?`<td>${r.count}</td>`:''}<td>${escape(r.book.isbn)}</td></tr>`).join('')}</tbody></table></div>`;
  } else if(pageLayouts[state.view]==='cards') {
    $('#content').innerHTML=`<div class="card-grid">${rows.map(r=>{
      const condition=copyCondition(r.copy,r.book.format);
      const card = `<button class="book-card" data-edition="${r.edition.id}" ${r.copy?`data-copy="${r.id}"`:''}>${cover(r.book,'thumb')}<span><small>${escape(seriesCodes.get(r.book.series) ?? '—')} ${escape(r.book.bookNumber? '#'+r.book.bookNumber:'')}</small><h3>${escape(r.book.title)}</h3><p>${escape(r.book.authors)}</p><small>${formats[r.book.format]??'Unknown format'}${publicationLabel(r.book)?' · '+escape(publicationLabel(r.book)):''}${admin && (!approvedEdition(r.edition)||r.edition.pendingProposalId)?' · '+catalogStatus(r.edition):''}${condition?' · '+condition:''}${shared&&r.count>1?' · '+r.count+' copies':''}</small></span></button>`;
      const indicator = catalogLinkIndicator(r.edition);
      return indicator ? `<div class="catalog-linked-card">${card}${indicator}</div>` : card;
    }).join('')}</div>`;
  } else {
    const groups=new Map();for(const row of rows){const key=admin&&!approvedEdition(row.edition)?row.edition.id:row.edition.workId;if(!groups.has(key))groups.set(key,[]);groups.get(key).push(row);}
    $('#result-count').textContent+=` · ${groups.size} ${groups.size===1?'cover':'covers'}`;
    $('#content').innerHTML=`<div class="cover-grid">${[...groups.values()].map(group=>{
      const first=group.find(row=>row.book.coverAssetId)||group[0], counts=new Map();
      const selected = admin ? group.find(row=>row.edition.pendingProposalId) ?? first : first;
      const coverAssetId=first.edition.featuredCoverAssetId || first.book.coverAssetId;
      let quantity=0;
      for(const row of group){
        const copies=row.count??1;
        counts.set(row.book.format,(counts.get(row.book.format)||0)+copies);
        quantity+=copies;
      }
      const units=state.view==='catalog'?(quantity===1?'edition':'editions'):(quantity===1?'copy':'copies');
      const tile = `<button class="cover-tile" data-edition="${selected.edition.id}" data-work="${first.edition.workId}" aria-label="${escape(first.book.title)}; ${quantity} ${units}">${cover({...first.book,coverAssetId}, '', first.book.coverAssetId)}<span class="badges">${[...counts].map(([format,count])=>`<span class="badge">${formats[format]??'Unknown format'}${count>1?' ×'+count:''}</span>`).join('')}</span></button>`;
      const status = admin && (!approvedEdition(first.edition) || group.some(row=>row.edition.pendingProposalId))
        ? `<span class="catalog-cover-status">${catalogStatus(selected.edition)}</span>` : '';
      const indicator = catalogLinkIndicator(first.edition) + status;
      return indicator ? `<div class="catalog-linked-cover">${tile}${indicator}</div>` : tile;
    }).join('')}</div>`;
  }
}
function refreshGuideRange() {
  const f = filters();
  const numbering = state.guide?.numbering ?? 'pocket';
  if (f.numbering !== numbering && f.series !== '' && classicRun(Number(f.series))) {
    f.first = 1;
    f.last = suggestedNumberEnd(entries(), Number(f.series), state.shopping, state.guide) || 1;
    $('#first').value = f.first;
    $('#last').value = f.last;
  }
  f.numbering = numbering;
}
function renderGuide() {
  const f = filters();
  $('#author-filter').closest('label').hidden = true;
  const series = f.series === '' ? null : Number(f.series);
  const format = f.format === '' ? null : Number(f.format);
  const shelf = entries();
  const report = buyingGuide(shelf, state.novels, state.arcs, series, format, f.first, f.last, true, f.arc, state.shopping,
    {...state.guide, classification:f.classification, kind:f.kind});
  const matches = bookSearch(f.search);
  const sort = $('#guide-sort').value;
  function numberLabel(item) {
    if (item.seriesNumber != null) return `${item.series.code || item.series.name} #${item.seriesNumber}`;
    if (!item.storyArcName) return '';
    if (item.storyArcPart === 0) return 'Omnibus';
    return item.storyArcPart > 0 ? `Part ${item.storyArcPart}` : '';
  }
  const rows = report.items.filter(item =>
    (f.kind === '' || item.kind === Number(f.kind)) &&
    ((item.onWishlist && matches('Wished For')) || matches(item.title) || matches(item.series.name) || matches(item.series.code) ||
      matches(item.isbn) || matches(item.storyArcName) || matches(numberLabel(item)) || matches(item.numbering) || matches(item.preferredISBN) ||
      item.editions.some(({metadata:m}) => matches(m.authors) || matches(m.title) || matches(m.isbn) || matches(m.publisherIdentifier)) || item.reasons.some(matches) || matches(item.formatReason) ||
      item.formats.some(matches) || item.ownedFormats.some(matches)));

  const uk = state.guide?.numbering === 'titan';
  const ukRange = uk && classicRun(series);
  const last = ukRange ? suggestedNumberEnd([], series, [], state.guide) : 1000;
  const numbered = !!state.guide?.includeNumberedGaps;
  const stories = !!state.guide?.includeStoryGaps;
  $('#first').closest('label').hidden = $('#last').closest('label').hidden = !numbered || series === null;
  $('#first').disabled = $('#last').disabled = !numbered || series === null || !last;
  $('#first').max = $('#last').max = last || 1000;
  const run = series === null ? 'numbered gaps' : `gaps in ${seriesCodes.get(series)} #${f.first}–${f.last}`;
  const arc = state.arcs.find(a => a.id === f.arc);
  const scope = format !== null ? ` Looking for ${formats[format].toLowerCase()} editions only.` : '';
  const publisher = uk ? 'Titan Books' : 'Pocket Books';
  const goals = (state.guide?.completeSeries ?? []).map(id => seriesCodes.get(id) || seriesNames.get(id)).filter(Boolean).sort(compareLabels);
  const sources = ['Your wishes'];
  if (goals.length && state.shopping.length) sources.push('missing titles in ' + goals.join(', '));
  if (numbered && last) sources.push(run);
  if (stories) sources.push(arc ? 'missing parts of ' + arc.name : 'story arc gaps');
  const numbering = (numbered || sort === 'number') && (series === null || classicRun(series)) ?
    ` ${publisher} numbering${uk ? ' (TOS and TNG)' : ''}. ${state.guide?.preferredPublisherOnly ? 'Only ' + publisher + ' editions count toward these runs.' : 'Any publisher counts.'}` : '';
  const comicNote = state.guide?.includeComics === false ? ' Comic suggestions are off.' : '';
  $('#page-description').textContent = new Intl.ListFormat('en').format(sources) + '.' + scope + comicNote + numbering;
  const countLabel = count => `${count} ${count === 1 ? 'title' : 'titles'}`;
  $('#result-count').innerHTML = countLabel(rows.length) + '<span> to look for</span>';
  // Keep the original row index for each edition picker, even after regrouping.
  const wishes = shelf.filter(row => row.book.ownership === 1);
  const byEdition = new Map();
  for (const row of wishes) {
    if (!byEdition.has(row.edition.id)) byEdition.set(row.edition.id, []);
    byEdition.get(row.edition.id).push(row);
  }
  const cards = new Map(rows.map((item, index) => {
    const saved = item.wishedEditionIds.flatMap(id => byEdition.get(id) ?? []);
    return [item.key, guideCard(item, index, cover, saved, sort === 'number' ? numberLabel(item) : '')];
  }));
  function grid(items, label) {
    const content = `<div class="guide-grid">${items.map(item => cards.get(item.key)).join('')}</div>`;
    if (!label) return content;
    return `<div class="guide-subgroup" role="group" aria-label="${escape(label)}">
      <p>${escape(label)} <span>${countLabel(items.length)}</span></p>${content}
    </div>`;
  }
  const sections = guideSections(rows, sort).map(({name, items, groups}, index) =>
    `<section class="guide-section" aria-labelledby="guide-series-${index}">
      <h2 id="guide-series-${index}">${escape(name)} <span>${countLabel(items.length)}</span></h2>
      ${groups ? groups.map(group => grid(group.items, group.name)).join('') : grid(items)}
    </section>`).join('');
  const empty = !goals.length && !numbered && !stories && !activeCopies().some(copy=>copy.ownership===1)
    ? '<div class="empty"><h2>Start your Buying Guide</h2><p>Choose Add from catalog to save an edition or open Configuration to choose a series to complete.</p></div>'
    : '<p class="empty">No titles match this selection.</p>';
  const withdrawn = wishes.filter(row => row.edition.withdrawn);
  const unavailable = withdrawn.map(({copy,book}) => `<p class="guide-unavailable">${escape(book.title)} · Withdrawn edition <button data-edit-copy="${escape(copy.id)}">Edit wish</button></p>`).join('');
  $('#content').innerHTML = (sections || empty) + unavailable +
    report.warnings.map(warning=>`<p class="muted">${escape(warning)}</p>`).join('');
  for (const button of $('#content').querySelectorAll('[data-choices]')) {
    button.onclick = () => openShoppingPicker(rows[Number(button.dataset.choices)].editions);
  }
}

function updateGuideFilters(changed) {
  if (changed === 'series' && $('#series').value !== '') {
    $('#last').value = suggestedNumberEnd(entries(), Number($('#series').value), state.shopping, state.guide) || 1;
    if (Number($('#first').value) > Number($('#last').value)) $('#first').value = 1;
  }
}
async function postReviewAction(path, data) {
  try {
    return await api(path, 'POST', data);
  } finally {
    // A conflict can also mean another reviewer already decided the submission.
    reviewBadge.refresh();
  }
}

let reviewsRequest = 0;
async function loadReviews(view, generation) {
  if (view === 'reviews') reviewBadge.refreshIfIdle();
  const request = ++reviewsRequest;
  const [proposals, validation] = await Promise.all([api('/api/proposals?mine='+(view==='submissions')),
    view==='reviews' ? api('/api/spreadsheet-imports/validation') : []]);
  if (request!==reviewsRequest || generation!==state.generation) return false;
  state.proposals=proposals;
  state.validation=validation;
  return true;
}
function approvalLabel(source) {
  if (source==='administrator') return 'Approved by administrator';
  if (source==='initialImport') return 'Approved during initial import';
  return source==='community' ? 'Approved by community review' : 'Approved';
}
function proposalType(row) {
  return [row.targetEditionId && 'Edition link', row.coverEditionId && 'Featured cover'].filter(Boolean).join(' · ');
}
function groupAction(link, cover) {
  if (link && cover) return 'edition link and featured cover';
  return link ? 'edition link' : cover ? 'featured cover' : '';
}
function adminApproveButton(id, action) {
  const label = action ? 'Approve '+action+' as administrator' : 'Approve as administrator';
  return `<button type="button" data-admin-approval="${escape(id)}" class="primary">${label}</button>`;
}
function pendingReviewAction(definition) {
  if (!definition.pendingProposalId) return '';
  const pending = definition.pendingProposal;
  const action = groupAction(pending?.targetEditionId,pending?.coverEditionId);
  const id = definition.pendingProposalId;
  return `<button data-proposal="${escape(id)}">Review ${action || 'pending revision'}</button> ${adminApproveButton(id, action)}`;
}
function reviewListItem(p) {
  const kind = proposalType(p);
  const status = p.state===1 ? approvalLabel(p.approvalSource) : p.approvals+' / '+p.requiredApprovals+' community approvals';
  const details = `<button class="review-item" data-proposal="${p.id}"><span><strong>${escape(p.metadata.title)}</strong><small>${kind ? kind+' · ' : ''}${formats[p.metadata.format]} · ${escape(p.metadata.isbn||p.metadata.publisherIdentifier)} · ${states[p.state]}</small></span><span class="review-votes">${status}</span></button>`;
  if (!state.account.member?.isAdmin) return details;
  const action = p.state===0 ? `<div class="review-card-action">${adminApproveButton(p.id,groupAction(p.targetEditionId,p.coverEditionId))}</div>` : '';
  return `<div class="admin-review-row" role="group" aria-label="${escape(p.metadata.title)}">${details}${action}</div>`;
}
function renderReviews() {
  const reviewing=state.view==='reviews';
  const listedProposals=new Set(state.proposals.map(p=>p.id));
  const queue=reviewing?(state.validation||[]).filter(r=>r.status==='queued'||(r.status==='pending'&&r.proposalId&&!listedProposals.has(r.proposalId))):[];
  $('#result-count').textContent=reviewing?`${state.proposals.length} submissions · ${queue.length} spreadsheet entries`:state.proposals.length+' submissions';
  const submissions=state.proposals.length ? '<div class="review-list">'+state.proposals.map(reviewListItem).join('')+'</div>' : '<p class="muted">No submissions to show.</p>';
  $('#content').innerHTML=reviewing?`<section><h2>Awaiting approval</h2>${submissions}</section><section class="form-section"><h2>Spreadsheet validation</h2>${queue.length?`<p>Check that the edition is an officially licensed Star Trek publication before submitting it for approval.</p><div class="review-list">${queue.map(r=>`<button class="review-item" ${r.status==='pending'?'data-proposal="'+escape(r.proposalId)+'"':'data-validate-row="'+escape(r.id)+'"'}><span><strong>${escape(r.title||r.isbn)}</strong><small>${escape([r.authors,r.isbn,formats[r.format]].filter(Boolean).join(' · '))}</small></span><span class="review-votes">${r.status==='pending'?'Review submission':'Check edition'}</span></button>`).join('')}</div>`:'<p class="muted">No spreadsheet entries need validation.</p>'}</section>`:submissions;
}
function showSharedEdition(id,workId) {
  const item=state.shared?.editions.find(e=>e.id===id);
  if(!item)return;
  const m=item.metadata;
  const details=[['Series',seriesNames.get(m.series)],['Series number',m.bookNumber],['Story / arc',arcLabel(state.arcs,m)],['Publication type',publicationLabel(m) || (m.kind===1?'Comic':'Book')]];
  const editions=workId?state.shared.editions.filter(e=>e.workId===workId):[item];
  modal(m.title,`<div class="detail-hero">${cover(m,'detail-cover')}<dl>${m.authors?'<dt>Author</dt><dd>'+authorLinks(m,true)+'</dd>':''}${details.filter(([,v])=>v!==undefined&&v!==null&&v!=='').map(([label,value])=>`<dt>${escape(label)}</dt><dd>${escape(value)}</dd>`).join('')}</dl></div>
    <h3 class="form-section">Editions in this collection</h3><ul class="shared-editions">${editions.map(({metadata:book,count})=>`<li><strong>${escape(formats[book.format])}${count>1?' ×'+count:''}</strong> ${escape([book.publisher,book.publicationYear].filter(Boolean).join(' · '))}${book.isbn?'<small>ISBN '+escape(book.isbn)+'</small>':''}</li>`).join('')}</ul>`);
}
function showEdition(id,copyId,workId,management) {
  if(state.view==='shared'){showSharedEdition(id,workId);return;}
  const e=management ? managementEdition(management) : edition(id);
  if(!e)return;
  const withdrawn=!!e.withdrawn || state.withdrawn.includes(id);
  const available=!!e.version && !withdrawn;
  const admin=!!state.account.member?.isAdmin;
  const m=e.metadata, copies=activeCopies().filter(c=>{const d=edition(c.editionId);return d&&(workId?d.workId===workId:d.id===id);});
  const wished = activeCopies().some(c => c.editionId === id && c.ownership === 1);
  const artwork = state.account.member && available && m.coverAssetId
    ? `<div class="edition-artwork">${cover(m,'detail-cover')}<button data-edit-artwork="${e.id}">Edit cover</button></div>`
    : cover(m,'detail-cover');
  modal(m.title,`<div class="detail-hero">${artwork}<div><p>${authorLinks(m,true)}</p><dl><dt>Series / number</dt><dd>${escape(seriesNames.get(m.series))}${m.bookNumber?' · #'+escape(m.bookNumber):''}</dd><dt>Edition</dt><dd>${escape([formats[m.format],m.publisher,m.publicationYear].filter(Boolean).join(' · ')||'Unknown')}</dd><dt>ISBN / publisher identifier</dt><dd>${escape(m.isbn||m.publisherIdentifier)}</dd><dt>Publication type</dt><dd>${escape(publicationLabel(m) || 'Unknown')}</dd></dl></div></div>
    ${catalogLinkIndicator(e)}
    ${withdrawn?'<p class="notice">This definition has been withdrawn. Existing owners keep their copies.</p>':''}
    <div class="actions">${state.account.member&&available?`<button class="primary" data-add="0" data-id="${e.id}">Add owned copy</button>${wished ? '<span class="shopping-saved">On your wishlist</span>' : `<button data-add="1" data-id="${e.id}">Add to wishlist</button>`}<button data-correct="${e.id}">Propose correction</button><button data-related="${e.id}">Submit another format</button>`:!state.account.member?'<button data-action="signin">Sign in to add this book</button>':''}</div>
    ${copies.length?`<h3 class="form-section">Your copies</h3><div class="copy-list">${copies.map(c=>{
      const format=edition(c.editionId).metadata.format;
      const labels=[formats[format],c.ownership===1?'Wishlist':readingStates[c.readingStatus],copyCondition(c,format)];
      return `<button data-edit-copy="${c.id}"><span>${labels.filter(Boolean).join(' · ')}</span><small>${escape(c.notes.slice(0,50))} Edit →</small></button>`;
    }).join('')}</div>`:''}
    <h3 class="form-section">${e.version?'Definition details':'Proposed definition'}</h3>${metadataDetails(m,arcLabel(state.arcs,m))}${publicationSource(m)}
    <p class="muted">${e.version?'Approved revision '+e.version+'.':catalogStatus(e)+'.'}</p><div class="actions">${state.account.member&&available?`<button data-link-editions="${e.id}">Link editions</button><button data-featured-cover="${e.id}">Choose featured cover</button>`:''}${available?`<button data-history="${e.id}">Revision history</button>`:''}${state.account.member?`<button data-report="${e.id}">Report a problem</button>`:''}</div>
    ${admin?'<section class="edition-management"><h3>Catalog management</h3><div id="edition-management-body">Loading management details…</div></section>':''}`);
  if(copyId){editCopy(copyId);return;}
  if(admin)loadEditionManagement($('#edition-management-body'),id,management);
}
function editCopy(id) {
  const copy=state.copies.find(c=>c.id===id);if(!copy)return;const e=edition(copy.editionId);
  const summary=[formats[e.metadata.format],e.metadata.isbn,arcLabel(state.arcs,e.metadata)].filter(Boolean).join(' · ');
  const physical=physicalFormat(e.metadata.format);
  modal('Your copy: '+e.metadata.title,`<p class="muted">${escape(summary)}</p><form id="copy-form" class="form-grid"><label>In my library<select name="ownership">${options(['Owned','Wishlist'])}</select></label>${physical?'<label>Physical condition<select name="condition">'+options(copyConditions,'Not graded')+'</select></label>':''}<label>Reading<select name="readingStatus">${options(readingStates)}</select></label><label>Current page<input name="currentPage" type="number" min="0"></label><label>Rating<select name="rating">${options(['Not rated','1 star','2 stars','3 stars','4 stars','5 stars'])}</select></label><label class="full">Private notes<textarea name="notes" maxlength="20000"></textarea></label><div class="actions full"><button class="primary" type="submit">Save copy</button><button type="button" class="danger" data-delete-copy="${copy.id}">Remove this copy</button></div></form><p class="muted form-section">Book details and artwork come from the community definition. Your notes and reading history stay private.</p>`);
  const form=$('#copy-form');
  for(const key of ['ownership','readingStatus','currentPage','rating','notes'])form.elements[key].value=copy[key];
  const grade=form.elements.condition;
  if(grade) {
    grade.value=copy.condition??'';
    const updateCondition=()=>{
      grade.disabled=form.elements.ownership.value!=='0';
      grade.closest('label').hidden=grade.disabled;
    };
    form.elements.ownership.addEventListener('change',updateCondition);
    updateCondition();
  }
  watchPopupForm(form);
  form.onsubmit=event=>{event.preventDefault();busy(event.submitter,async()=>{
    const data=new FormData(form), condition=data.get('condition');
    await api('/api/collection','POST',{...copy,ownership:Number(data.get('ownership')),condition:condition===null||condition===''?null:Number(condition),
      readingStatus:Number(data.get('readingStatus')),currentPage:Number(data.get('currentPage')),rating:Number(data.get('rating')),
      notes:data.get('notes'),finishedAt:Number(data.get('readingStatus'))===2?(copy.finishedAt||new Date().toISOString()):null});
    await loadCollection();closeModal();render();message('Your copy has been saved.');
  });};
}
function openShoppingPicker(editions) {
  shoppingPicker({editions, api, modal, cover, copies:activeCopies, busy, addWish:id => addCopy(id,1,true)});
}
async function showShoppingEdition(button) {
  const id = button.dataset.shopEdition;
  const full = await api('/api/catalog/'+encodeURIComponent(id));
  if (!button.isConnected || !approvedEdition(full)) return;
  const cached = state.editions.find(e => e.id===id);
  if (cached) Object.assign(cached,full);
  else state.editions.push(full);
  showEdition(id);
}
async function addCopy(id,ownership,keepPicker=false) {
  if (ownership===1 && activeCopies().some(c => c.editionId===id && c.ownership===1)) return;
  const generation=state.generation;
  await api('/api/collection','POST',{id:crypto.randomUUID(),editionId:id,revision:0,ownership,readingStatus:0,currentPage:0,rating:0,notes:'',addedAt:new Date().toISOString(),deleted:false});
  await loadCollection();
  if (generation!==state.generation) return;
  if (!keepPicker) showEdition(id);
  render();
  message(ownership===1?'Added to your wishlist.':'Added an owned copy.');
}
const catalogTitleStandard = `<details class="catalog-title-standard">
  <summary>Catalog title standard</summary>
  <ul>
    <li>Follow the title page or cover for wording. Use a colon and one space before a subtitle, as in <cite>Star Trek VI: The Undiscovered Country</cite>. Use a comma before a numbered volume label. Keep punctuation within the title, as in <cite>Q-in-Law</cite>. Book search ignores punctuation.</li>
    <li>Enter <cite>A Time to Die</cite> as the title. Choose <strong>The Next Generation</strong> for Series, <strong>A Time to...</strong> for Story / arc collection, and <strong>2</strong> for Part number. Use Series number for the numbered publishing line.</li>
    <li>Keep identifiers readers need to tell publications apart, such as <cite>The Genesis Wave, Book One</cite>, a comic issue number, or the title of an omnibus. Keep “Star Trek” when it belongs to the publication’s own title.</li>
    <li>Put binding and release details in Format and Edition description.</li>
  </ul>
</details>`;

function standardAuthors(value) {
  return value.split(';').map(name => name.trim()).filter(Boolean).join(', ');
}

function connectStoryArc(form, metadata, approved, locked) {
  const {series, storyArcId: arc, storyArcPart: part} = form.elements;
  const hint = form.querySelector('#arc-hint');
  let selected = metadata.storyArcId || '';
  if ((locked && !hasStoryArc(selected)) || selected === 'auto') selected = 'none';
  let partValue = metadata.storyArcPart ?? '';

  function refresh() {
    const choices = arcChoicesForSeries(series.value);
    const incompatible = hasStoryArc(selected) && !choices.some(([id]) => id === selected);
    const saved = incompatible && approved?.storyArcId === selected && approved.series === Number(series.value);
    const activeArc = state.arcs.find(item => item.id === selected);
    const name = activeArc?.name || selected;
    if (saved) choices.push([selected, name + ' (saved on this edition)']);
    choices.push(['none', 'No story arc']);
    arc.innerHTML = choiceOptions(choices, 'Choose a story arc');
    arc.options[0].disabled = true;
    arc.value = incompatible && !saved ? '' : selected;
    part.disabled = !hasStoryArc(arc.value);
    part.value = part.disabled ? '' : partValue;
    const eligibleParts = (activeArc?.parts || []).filter(item => !item.series || item.series.includes(Number(series.value)));
    form.querySelector('#arc-part-choices').replaceChildren(...eligibleParts.map(item => new Option(item.title,String(item.number))));
    hint.textContent = saved ? 'This edition has a saved arc outside its series. You can keep it or choose another.' :
      incompatible ? name + ' does not belong to this series. Choose a matching arc or select “No story arc”.' : '';
    hint.hidden = !hint.textContent;
  }
  series.addEventListener('input', refresh);
  arc.addEventListener('change', () => {
    selected = arc.value;
    partValue = '';
    refresh();
  });
  part.addEventListener('input', () => { partValue = part.value; });
  refresh();
  return refresh;
}

function connectBookLookup(form, scannedCode, publishers, isRevision, refreshSeriesArcs, authors) {
  const fields = form.elements;
  const lookup = form.querySelector('#lookup');
  const isbnStatus = form.querySelector('#lookup-status');
  const titleStatus = form.querySelector('#title-status');
  const titleQuery = form.querySelector('#title-query');
  const authorQuery = form.querySelector('#author-query');
  const results = form.querySelector('#title-results');
  const preview = form.querySelector('#lookup-suggestions');
  const previewRows = preview.querySelector('tbody');
  const edited = new Set();
  const suggestedValues = new Map();
  const beforeLookup = new Map();
  let request;

  function conflictsWithArc(series) {
    const arc = fields.storyArcId.value;
    return hasStoryArc(arc) && !state.arcs.find(item => item.id === arc)?.series.includes(Number(series));
  }
  function restoreDraft() {
    for (const [name, previous] of beforeLookup) {
      if (edited.has(name) || (name === 'series' && conflictsWithArc(previous))) continue;
      fields[name].value = previous;
    }
    refreshSeriesArcs();
    beforeLookup.clear();
    authors.resetSuggestion();
    publishers.refresh();
  }
  const fieldLabels = {
    title:'Title', authors:'Authors', publisher:'Publisher', publicationYear:'Publication year', pageCount:'Pages',
    series:'Series', bookNumber:'Series number', format:'Format', officialSourceUrl:'Publisher or license-holder page'
  };
  function showSuggestions() {
    const rows = [];
    for (const [name, value] of suggestedValues) {
      const field = fields[name];
      const current = field.value;
      if (current === value || (name === 'publisher' && publishers.value(current) === publishers.value(value))) continue;
      const display = text => {
        if (!text || (name === 'pageCount' && text === '0')) return 'Not set';
        return field.tagName === 'SELECT' ? Array.from(field.options).find(option => option.value === text)?.textContent : text;
      };
      rows.push(`<tr><th scope="row">${fieldLabels[name]}</th><td>${escape(display(current))}</td><td>${escape(display(value))}
        <button type="button" class="lookup-apply" data-lookup-field="${name}" aria-label="Use suggestion for ${fieldLabels[name]}">Use suggestion</button></td></tr>`);
    }
    previewRows.innerHTML = rows.join('');
    preview.hidden = !rows.length;
  }
  preview.onclick = event => {
    if (event.target.closest('.dismiss-lookup')) {
      suggestedValues.clear();
      showSuggestions();
      lookup.focus();
      return;
    }
    const name = event.target.closest('[data-lookup-field]')?.dataset.lookupField;
    if (!suggestedValues.has(name)) return;
    const field = fields[name];
    if (name === 'authors') {
      authors.suggest(suggestedValues.get(name), true);
      suggestedValues.delete(name);
      showSuggestions();
      fields.authorSearch.focus();
      return;
    }
    field.value = suggestedValues.get(name);
    if (name === 'publisher') publishers.refresh();
    clearFormError(field);
    field.dispatchEvent(new Event('input', {bubbles:true}));
    (previewRows.querySelector('button') || lookup).focus();
  };
  function fillEdition(result, status = isbnStatus) {
    restoreDraft();
    const suggestions = {
      title: result.title, authors: standardAuthors(result.authors || ''), publisher: result.publisher,
      publicationYear: result.publicationYear, pageCount: result.pageCount || null,
      series: result.series, bookNumber: result.bookNumber,
      format: result.suggestedFormat, officialSourceUrl: result.officialSourceUrl
    };
    for (const [name, value] of Object.entries(suggestions)) {
      const field = fields[name];
      if (value == null || value === '' || field.disabled || field.readOnly) continue;
      const suggestion = String(value);
      if (name === 'authors') {
        if (isRevision || edited.has(name) || field.value) suggestedValues.set(name, suggestion);
        else authors.suggest(suggestion);
        continue;
      }
      if (field.tagName === 'SELECT' && !Array.from(field.options).some(option => option.value === suggestion)) continue;
      const defaultValue = (name === 'series' && field.value === '7') || (name === 'pageCount' && field.value === '0');
      if (isRevision || edited.has(name) || (field.value && !defaultValue) || (name === 'series' && conflictsWithArc(suggestion))) {
        suggestedValues.set(name, suggestion);
        continue;
      }
      beforeLookup.set(name, field.value);
      field.value = value;
      clearFormError(field);
    }
    publishers.refresh();
    refreshSeriesArcs();
    preview.querySelector('h3').textContent = status === isbnStatus ? 'ISBN lookup suggestions' : 'Edition lookup suggestions';
    showSuggestions();
    if (!fields.isbn.readOnly) fields.isbn.value = result.isbn || '';
    status.hidden = false;
    status.textContent = [result.metadataSource && 'Edition metadata from ' + result.metadataSource + '.',
      isRevision && preview.hidden && 'No differences found.'].filter(Boolean).join(' ');
  }
  function resetSearch() {
    request?.abort();
    results?.replaceChildren();
    suggestedValues.clear();
    showSuggestions();
    for (const status of [isbnStatus, titleStatus]) {
      if (status) { status.hidden = true; status.textContent = ''; }
    }
    for (const field of [fields.isbn, titleQuery, authorQuery]) {
      if (field) clearFormError(field);
    }
  }
  function search(button, field, path, pending, display) {
    resetSearch();
    request = new AbortController();
    const {signal} = request;
    const current = () => !signal.aborted && form.isConnected && $('#dialog').open;
    const status = field === fields.isbn ? isbnStatus : titleStatus;
    status.hidden = false;
    status.textContent = pending;
    return busy(button, async () => {
      try {
        const response = await api(path, 'GET', undefined, signal);
        if (current()) display(response);
      } catch (failure) {
        if (current()) {
          status.hidden = true;
          status.textContent = '';
          throw failure;
        }
      }
    }, field);
  }
  form.addEventListener('input', ({target}) => {
    if (target === fields.isbn) {
      resetSearch();
      restoreDraft();
    } else if (target === titleQuery || target === authorQuery) {
      resetSearch();
    } else if (target.name) {
      edited.add(target.name);
      if (suggestedValues.has(target.name)) showSuggestions();
    }
  });
  const findEditions = form.querySelector('#find-editions');
  form.addEventListener('keydown', event => {
    if (event.key !== 'Enter' || event.isComposing) return;
    const button = event.target === fields.isbn ? lookup :
      event.target === titleQuery || event.target === authorQuery ? findEditions : null;
    if (button) {
      event.preventDefault();
      button.click();
    }
  });
  function lookUpIsbn() {
    const isbn = fields.isbn.value.trim();
    if (!isbn) {
      resetSearch();
      showFormError(fields.isbn, 'Enter an ISBN-10 or ISBN-13 to look up.', {invalid:true});
      return;
    }
    return search(lookup, fields.isbn, '/api/lookup/' + encodeURIComponent(isbn), 'Looking up ISBN…', fillEdition);
  }
  function useScannedCode({kind, value}) {
    if (!form.isConnected || !$('#dialog').open || fields.isbn.readOnly) return;
    if (kind === 'isbn') {
      if (fields.isbn.value !== value) restoreDraft();
      fields.isbn.value = value;
      return lookUpIsbn();
    }
    resetSearch();
    fields.publisherIdentifier.value = value;
    clearFormError(fields.publisherIdentifier);
    isbnStatus.hidden = false;
    isbnStatus.textContent = 'Scanned ' + value + ' into the publisher / issue identifier.';
  }
  lookup.onclick = lookUpIsbn;
  const scan = form.querySelector('#scan-definition');
  if (scan) scan.onclick = () => {
    scan.focus({preventScroll:true});
    scanner.openForSubmission(useScannedCode);
  };
  if (scannedCode) useScannedCode(scannedCode);
  if (!findEditions) return;
  findEditions.onclick = () => {
    const title = titleQuery.value.trim();
    if (!title) {
      resetSearch();
      showFormError(titleQuery, 'Enter a title to find editions.', {invalid:true});
      return;
    }
    const query = new URLSearchParams({title});
    if (authorQuery.value.trim()) query.set('author', authorQuery.value.trim());
    return search(findEditions, titleQuery, '/api/lookup/title?' + query, 'Searching for editions…', ({editions, notice}) => {
      const count = editions.length;
      titleStatus.textContent = [count ? `${count} matching ${count === 1 ? 'edition' : 'editions'}.` : 'No matching editions. Try another title or enter the details manually.', notice].filter(Boolean).join(' ');
      for (const result of editions) {
        const known = result.isbn && state.editions.find(e => e.metadata.isbn === result.isbn);
        const info = [result.authors, formats[result.suggestedFormat] || 'Format unknown', result.publisher, result.publicationYear,
          result.isbn ? 'ISBN ' + result.isbn : 'No ISBN listed'].filter(Boolean).join(' · ');
        const button = document.createElement('button');
        button.type = 'button';
        button.innerHTML = `<strong>${escape(result.title)}</strong><small>${escape(info)}</small><span>${known ? 'View in catalog' : 'Use this edition'}</span>`;
        button.onclick = () => {
          if (known) { if (mayLeavePopup()) showEdition(known.id); return; }
          resetSearch();
          fillEdition(result, titleStatus);
          fields.title.focus();
        };
        results.append(button);
      }
    });
  };
}

function metadataForm({existing, proposal, related, validationRow, scannedCode} = {}) {
  if(!state.account.member){passwords.login('', 'Sign in to submit an edition for community review.');return;}
  const original=proposal?.metadata||existing?.metadata;
  const m=original?{...original}:{title:'',authors:'',isbn:'',publisherIdentifier:'',publisher:'',publicationYear:'',edition:'',format:'',kind:0,publicationType:0,series:7,bookNumber:'',storyArcId:'',storyArcPart:null,pageCount:0,coverAssetId:null,officialSourceUrl:'',eligibilityNotes:''};
  if(related){Object.assign(m,related.metadata,{storyArcId:'',storyArcPart:null,isbn:'',publisherIdentifier:'',edition:'',format:'',coverAssetId:null,officialSourceUrl:'',eligibilityNotes:''});}
  if(validationRow){
    for(const key of ['title','authors','isbn','publisher','publicationYear','edition','series','bookNumber','storyArcId','storyArcPart','pageCount']){
      if(validationRow[key]!=null)m[key]=validationRow[key];
    }
    m.format=validationRow.format??'';
    m.publicationType=validationRow.kind===1?1:'';
  }
  const locked=!!existing||!!proposal;
  const adminCorrection=existing && (managingCatalog() || adminViews.includes(state.view));
  const titleHint = validationRow && !validationRow.isbn
    ? 'This spreadsheet row uses the title and author to identify the edition. You can propose a title correction after approval.'
    : 'Use the book’s distinctive title. Enter the series and story arc in their own fields.';
  const canChooseEdition = !locked && !validationRow?.isbn;
  const scanButton = canChooseEdition ? '<button type="button" id="scan-definition">Scan barcode</button>' : '';
  const titleSearch = !canChooseEdition ? '' : `<details class="title-lookup"><summary>Search by title</summary>
    <div class="lookup-row"><label>Book title to search<input id="title-query" value="${escape(m.title)}" maxlength="200"></label>
      <label>Author (optional)<input id="author-query" value="${escape(m.authors)}" maxlength="200"></label>
      <button type="button" id="find-editions">Find editions</button></div><p class="muted" id="title-status" role="status" hidden></p><div id="title-results"></div></details>`;
  modal(locked?'Propose a definition revision':'Submit a book definition',`<form id="definition-form"><fieldset class="form-section"><legend>FIND AN EDITION</legend><div class="lookup-row"><label>ISBN<input name="isbn" inputmode="text" maxlength="30" placeholder="ISBN-10 or ISBN-13" ${locked?'readonly':''}></label><button type="button" id="lookup">Look up ISBN</button>${scanButton}</div><p class="muted" id="lookup-status" role="status" hidden></p>${titleSearch}<section id="lookup-suggestions" aria-labelledby="lookup-suggestions-title" hidden>
      <h3 id="lookup-suggestions-title">ISBN lookup suggestions</h3><div class="table-wrap"><table class="edition-comparison"><thead><tr><th scope="col">Field</th><th scope="col">Current value</th><th scope="col">Lookup suggestion</th></tr></thead><tbody></tbody></table></div>
      <button type="button" class="dismiss-lookup">Dismiss suggestions</button>
    </section><p class="muted">Check the format against your copy.</p></fieldset><div class="form-grid">
    <div class="full catalog-title-field">
      <label>Title<input name="title" aria-describedby="catalog-title-hint" required maxlength="500"></label>
      <small id="catalog-title-hint">${titleHint}</small>
      ${catalogTitleStandard}
    </div>
    ${authorPickerField}<label>Format<select name="format" ${locked?'disabled':''}>${options(formats)}</select></label><div class="publication-fields"><label>Publication type<select name="publicationType">${options(publicationTypes)}</select></label>
      <label class="check"><input type="checkbox" name="isYoungAdult">Young adult audience</label>
      <label class="check"><input type="checkbox" name="isRelaunch">Relaunch</label></div><label>Series<select name="series">${options(seriesNames)}</select></label><label>Series number<input name="bookNumber" maxlength="40"></label><div><label>Story / arc collection<select name="storyArcId" aria-describedby="arc-hint" required></select></label><small id="arc-hint" role="status" hidden></small></div><label>Part number (0 = omnibus)<input name="storyArcPart" type="number" min="0" max="1000" list="arc-part-choices"></label><datalist id="arc-part-choices"></datalist>${publisherField}<label>Publication year<input name="publicationYear" maxlength="4" inputmode="numeric"></label><label>Edition description<input name="edition" maxlength="300"></label><label>Pages<input name="pageCount" type="number" min="0"></label><label class="full">Publisher / issue identifier (if no ISBN)<input name="publisherIdentifier" maxlength="200"></label></div>
    <fieldset class="form-section cover-artwork"><legend>COVER ARTWORK</legend>
      <div class="current-artwork"><div id="cover-preview"></div><button type="button" id="edit-cover" hidden>Edit cover</button></div>
      <label>Upload cover<input id="cover-file" name="coverAssetId" type="file" accept="image/jpeg,image/png,image/webp" aria-describedby="cover-file-hint"></label>
      <small id="cover-file-hint">JPEG, PNG or WebP, up to 5 MB. Artwork is published after this revision is approved.</small>
      <div class="cover-tools"><button type="button" id="find-covers">Find Covers</button><button type="button" id="remove-cover">Remove cover</button></div>
      <p id="cover-status" class="muted" role="status" hidden></p>
      <section id="cover-choices" aria-label="Cover choices" hidden>
        <p class="choice-summary" tabindex="-1"></p><div class="isbn-cover-grid"></div>
        <button type="button" class="dismiss-covers">Dismiss choices</button>
      </section>
    </fieldset>
    <fieldset class="form-section"><legend>PUBLICATION SOURCE</legend><div class="form-grid">
      <label class="full">Publisher or license-holder page (optional)<input name="officialSourceUrl" type="url" placeholder="https://…" maxlength="2000"></label>
      <details class="full" ${m.eligibilityNotes?.trim()?'open':''}><summary id="source-note-label">Source note (optional)</summary>
        <textarea aria-labelledby="source-note-label" name="eligibilityNotes" maxlength="4000" rows="2"></textarea>
      </details></div></fieldset>
    <p class="notice">A revision can be published after three other members approve it or an administrator verifies and approves it directly.</p><div class="actions"><button class="primary" type="submit">Submit for review</button>${adminCorrection?`<button type="button" data-admin-definition="${existing.id}">Back to definition</button>`:''}</div></form>`);
  const form=$('#definition-form');
  if(!locked){
    const relation=document.createElement('fieldset');relation.className='form-section';relation.innerHTML=`<legend>OTHER EDITIONS OF THE SAME BOOK</legend><p class="muted">Link formats of the same story so they share one cover group. Different volumes should remain separate.</p><div class="lookup-row"><label>Find by title, author or ISBN<input id="work-query" value="${escape(m.title)}"></label><button type="button" id="find-work">Find matching books</button></div><label>Work / story<select name="workId"><option value="">Create a separate work</option>${related?`<option value="${related.workId}">${escape(related.metadata.title)}</option>`:''}</select></label><small id="work-status"></small>`;
    form.insertBefore(relation,form.querySelector('fieldset:nth-of-type(2)'));form.elements.workId.value=related?.workId||'';
    const workQuery = form.querySelector('#work-query');
    $('#find-work').onclick=e=>busy(e.currentTarget,async()=>{
      const query = workQuery.value;
      const data = await api('/api/catalog?q='+encodeURIComponent(query));
      if (!workQuery.isConnected || workQuery.value !== query) return;
      const works = new Map(data.editions.filter(e=>e.metadata.kind===(Number(form.elements.publicationType.value)===1?1:0)).map(e=>[e.workId,e]));
      const selected = form.elements.workId.value;
      form.elements.workId.innerHTML = choiceOptions([...works.values()].map(e=>[e.workId,`${e.metadata.title} — ${e.metadata.authors}`]), 'Create a separate work');
      form.elements.workId.value = works.has(selected)?selected:'';
      form.querySelector('#work-status').textContent = works.size?'Choose the same story, even when this edition has another format or ISBN.':'No matching approved works. Try a title, author or ISBN.';
    }, workQuery);
  }
  if (!locked) {
    form.elements.format.prepend(new Option('Choose the format',''));
    form.elements.format.required = true;
  }
  if(validationRow){
    form.elements.publicationType.prepend(new Option('Choose the publication type',''));
    form.elements.publicationType.required=true;
    if(validationRow.isbn)form.elements.isbn.readOnly=true;
    else form.elements.title.readOnly=true;
    if(validationRow.format!=null)form.elements.format.disabled=true;
    if(validationRow.kind===1)form.elements.publicationType.disabled=true;
    if(validationRow.kind===0)form.elements.publicationType.querySelector('option[value="1"]').disabled=true;
  }
  for (const [key, value] of Object.entries(m)) {
    const field = form.elements[key];
    if (field?.type === 'checkbox') field.checked = value === true;
    else if (field && field.type !== 'file') field.value = value ?? '';
  }
  const {publicationType, isRelaunch} = form.elements;
  let relaunch = isRelaunch.checked;
  function refreshRelaunch() {
    isRelaunch.disabled = publicationType.value === '' || !supportsRelaunch(Number(publicationType.value));
    isRelaunch.checked = !isRelaunch.disabled && relaunch;
  }
  publicationType.addEventListener('change',refreshRelaunch);
  isRelaunch.addEventListener('change',() => { relaunch = isRelaunch.checked; });
  refreshRelaunch();
  const refreshSeriesArcs = connectStoryArc(form, m, existing?.metadata ?? proposal?.current?.metadata, locked);
  const authorField = form.elements.authors;
  const authors = authorPicker(form, api, m, existing?.metadata ?? proposal?.current?.metadata, !!validationRow && !validationRow.isbn);
  const coverPreview = form.querySelector('#cover-preview');
  const coverFile = form.elements.coverAssetId;
  const coverLookup = form.querySelector('#find-covers');
  const editButton = form.querySelector('#edit-cover');
  const coverStatus = form.querySelector('#cover-status');
  const coverChoices = form.querySelector('#cover-choices');
  const choiceGrid = coverChoices.querySelector('.isbn-cover-grid');
  const isbn = form.elements.isbn;
  const dialog = form.closest('dialog');
  let coverRequest;
  coverPreview.innerHTML = m.coverAssetId ? cover(m,'upload-preview') : '';
  editButton.hidden = !m.coverAssetId;
  const publishers = publisherPicker(form, api);
  connectBookLookup(form, scannedCode, publishers, locked, refreshSeriesArcs, authors);
  function setCover(asset) {
    const id = asset?.id ?? null;
    m.coverAssetId = id;
    editButton.hidden = !id;
    coverPreview.innerHTML = id ? cover({...m,title:form.elements.title.value},'upload-preview') : '';
    if (id) {
      const dimensions = asset.width && asset.height ? `${asset.width} × ${asset.height} px` : '';
      const caption = [asset.source, dimensions].filter(Boolean).join(' · ');
      if (caption) {
        const detail = document.createElement('small');
        detail.textContent = caption;
        coverPreview.append(detail);
      }
    }
    clearFormError(coverFile);
    clearFormError(coverLookup);
  }
  function clearChoices() {
    coverChoices.hidden = true;
    choiceGrid.replaceChildren();
  }
  function dismissChoices() {
    clearChoices();
    coverLookup.focus();
  }
  coverChoices.querySelector('.dismiss-covers').onclick = dismissChoices;
  editButton.onclick = () => {
    const image = coverPreview.querySelector('img');
    editCover(image, async (blob, signal) => {
      const asset = await api('/api/covers?editOf='+encodeURIComponent(m.coverAssetId), 'POST', blob, signal);
      if (signal.aborted || !dialog.open || !image.isConnected) return;
      clearChoices();
      coverFile.value = '';
      setCover({...asset, source:'Edited cover'});
    });
  };
  function showChoices(result, matchesSearch) {
    const summary = coverChoices.querySelector('.choice-summary');
    const count = result.covers.length;
    summary.textContent = (count === 1 ? '1 cover found.' : `${count} covers found.`) +
      (count ? ' Choose a cover to use.' : '') + (result.incomplete ? ' Some sources could not be reached.' : '');
    const matchLabels = {isbn:'ISBN match',titleAuthor:'Title and author match',title:'Title match'};
    if (result.covers.some(asset => asset.matchType === 'title' || asset.matchType === 'titleAuthor'))
      summary.textContent += ' Title searches can include artwork from other editions.';
    for (const [index, asset] of result.covers.entries()) {
      const choice = document.createElement('button');
      choice.type = 'button';
      const dimensions = `${asset.width} × ${asset.height} px`;
      const match = matchLabels[asset.matchType] ?? 'ISBN match';
      const details = asset.matchType === 'title' || asset.matchType === 'titleAuthor'
        ? [asset.title, asset.authors, asset.year && 'First published '+asset.year].filter(Boolean) : [];
      choice.setAttribute('aria-label', [`Use cover ${index + 1} from ${asset.source}, ${dimensions}`, match, ...details].join('. '));
      choice.innerHTML = cover({coverAssetId:asset.id, title:asset.title || form.elements.title.value}, 'candidate-image') +
        `<strong>${escape(asset.source)}</strong><small>${escape(dimensions)}</small><small>${escape(match)}</small>` +
        details.map(detail=>`<small>${escape(detail)}</small>`).join('');
      choice.onclick = () => {
        if (matchesSearch()) {
          coverFile.value = '';
          setCover(asset);
        }
        dismissChoices();
      };
      choiceGrid.append(choice);
    }
    coverChoices.hidden = false;
    summary.focus();
  }
  function loadCover(control, path, payload, status, stillSelected, receive = setCover) {
    coverRequest?.abort();
    clearChoices();
    clearFormError(coverLookup);
    const request = new AbortController();
    coverRequest = request;
    editButton.disabled = true;
    const {signal} = request;
    const cancel = () => request.abort();
    dialog.addEventListener('close', cancel, {once:true, signal});
    if (control === coverLookup) {
      for (const field of searchFields) field.addEventListener('input', cancel, {once:true, signal});
    }
    const current = () => !signal.aborted && form.isConnected && dialog.open && stillSelected();
    coverStatus.hidden = false;
    coverStatus.textContent = status;
    return busy(control, async () => {
      try {
        const result = await api(path, 'POST', payload, signal);
        if (current()) receive(result);
      } catch (error) {
        if (current()) throw error;
      } finally {
        request.abort();
        if (coverRequest === request) {
          coverRequest = null;
          editButton.disabled = false;
          coverStatus.hidden = true;
        }
      }
    });
  }
  coverFile.onchange = () => {
    const file = coverFile.files[0];
    if (file) loadCover(coverFile, '/api/covers', file, 'Uploading cover…', () => file === coverFile.files[0]);
  };
  let missingCoverTerms;
  function clearMissingCoverTerms() {
    if (missingCoverTerms?.isConnected && (isbn.value.trim() || form.elements.title.value.trim())) clearFormError(isbn);
  }
  const searchFields = [isbn, form.elements.title, authorField, form.elements.officialSourceUrl];
  for (const field of searchFields) {
    field.addEventListener('input', () => { clearChoices(); clearFormError(coverLookup); clearMissingCoverTerms(); });
  }
  coverLookup.onclick = () => {
    const terms = searchFields.map(field => field.value.trim());
    const [value, title, authors, source] = terms;
    if (!value && !title) {
      missingCoverTerms = showFormError(isbn, 'Enter an ISBN or a title to find covers.', {invalid:true});
      return;
    }
    clearMissingCoverTerms();
    const payload = {isbn:value, title, authors};
    if (value && URL.canParse(source)) {
      const page = new URL(source);
      if (page.protocol === 'https:' && !page.username && !page.password && !page.port &&
          ['www.simonandschuster.com', 'simonandschuster.com'].includes(page.hostname) &&
          /^\/books\/(?:[^/]+\/)*[0-9]{13}\/?$/.test(page.pathname)) {
        payload.page = page.origin + page.pathname;
      }
    }
    const matchesSearch = () => searchFields.every((field, index) => field.value.trim() === terms[index]);
    loadCover(coverLookup, '/api/covers/choices', payload, 'Finding covers…', matchesSearch, result => showChoices(result, matchesSearch));
  };
  watchPopupForm(form, () => ({storedCover:m.coverAssetId || '', selectedAuthors:authors.ids()}),
    values => ({...values, publisher:publishers.value(values.publisher || '')}));
  $('#remove-cover').onclick = () => { coverRequest?.abort(); clearChoices(); coverFile.value = ''; setCover(null); };
  form.onsubmit=event=>{event.preventDefault();busy(event.submitter,async()=>{
    if (!await publishers.validate()) return;
    if (!authors.validate()) return;
    m.authorIds = authors.ids();
    m.publisher=publishers.value();
    for(const key of ['title','authors','isbn','publisherIdentifier','publicationYear','edition','bookNumber','storyArcId','officialSourceUrl','eligibilityNotes'])m[key]=form.elements[key].value;
    if (original && !original.storyArcId && m.storyArcId === 'none') m.storyArcId = '';
    for(const key of ['format','publicationType','series','pageCount'])m[key]=Number(form.elements[key].value);
    m.isYoungAdult=form.elements.isYoungAdult.checked;
    m.isRelaunch=form.elements.isRelaunch.checked;
    m.kind=m.publicationType===1?1:0;m.storyArcPart=form.elements.storyArcPart.value===''?null:Number(form.elements.storyArcPart.value);
    const path=validationRow?`/api/spreadsheet-imports/validation/${validationRow.id}/submit`:'/api/proposals';
    await postReviewAction(path,{metadata:m,editionId:existing?.id||proposal?.editionId||null,baseVersion:existing?.version??proposal?.baseVersion??0,supersedes:proposal?.id||null,workId:form.elements.workId?.value||null});
    closeModal();
    if(adminCorrection)await refreshManagementView();
    else await navigate(validationRow?'reviews':'submissions');
    message('Submitted for approval.');
  });};
}
function reviewChecks(workLink, workCover) {
  return `<label class="check"><input id="license-check" name="confirmsLicense" type="checkbox">I verified that this is an officially licensed Star Trek publication.</label>
    <label class="check"><input id="metadata-check" name="confirmsMetadata" type="checkbox">I checked the edition, ISBN, format, artwork and metadata.</label>
    ${workLink?'<label class="check"><input name="confirmsWorkLink" type="checkbox" required>I verified that these are two editions of the same book or comic.</label>':''}
    ${workCover?'<label class="check"><input name="confirmsWorkCover" type="checkbox" required>I approve this featured cover for the grouped editions.</label>':''}`;
}
async function showSubmittedProposal(saved) {
  reviewBadge.refresh();
  if(managingCatalog())await refreshManagementView();
  await showProposal(saved.id);
  message('Submitted for review.');
}
async function showProposal(id) {
  const generation=state.generation;
  const p=await api('/api/proposals/'+id);
  if (generation!==state.generation) return;
  renderProposal(p);
}
function canPublish(p) {
  return p.state===0 && !p.withdrawn && !p.workLink?.stale && !p.workCover?.stale && p.baseVersion===(p.current?.version??0);
}
function unchangedLicenseEvidence(p) {
  if (!p.baseVersion) return '';
  const m=p.metadata, prior=p.baseMetadata??(p.state===0?p.current?.metadata:null);
  const grouped=!!(p.workLink||p.workCover);
  const evidence=publicationSource({
    officialSourceUrl:grouped||prior?.officialSourceUrl===m.officialSourceUrl ? m.officialSourceUrl : '',
    eligibilityNotes:grouped||prior?.eligibilityNotes===m.eligibilityNotes ? m.eligibilityNotes : ''
  });
  return evidence ? '<details class="form-section"><summary>View license evidence</summary>'+evidence+'</details>' : '';
}
function renderProposal(p) {
  const id=p.id,m=p.metadata;
  const current=p.current?.metadata;
  const groupChange=p.workLink||p.workCover;
  const action=groupAction(p.workLink,p.workCover);
  const stale=p.state===0 && !canPublish(p);
  const checkPublisher=p.state===0 && !groupChange && m.publisher && (!p.baseVersion || m.publisher!==current?.publisher);
  const linkTitle = ['Link these editions', 'Editions linked', 'Edition link rejected', 'Edition link superseded'][p.state] ?? 'Proposed edition link';
  const peerReview = p.state===0 && p.submitterId!==state.account.member.id ? `<form id="review-form">${reviewChecks(p.workLink, p.workCover)}<label class="form-section">Review notes (optional for approval)<textarea id="review-comment" name="comment" maxlength="2000"></textarea></label><div class="actions"><button class="primary" type="submit" ${stale?'disabled':''}>${action?'Approve '+action:'Approve this revision'}</button><button id="request-correction" type="button">Request a correction</button></div></form>` : '';
  modal(p.workLink ? linkTitle : m.title,`<p class="muted">${p.state===1 ? approvalLabel(p.approvalSource) : states[p.state]+' · '+p.reviews.filter(r=>r.approve).length+' / 3 community approvals'}</p>
    ${p.workLink?`<section class="form-section"><p>${escape(editionLinkDescription(m,p.workLink.targetEdition.metadata,p.state))}</p>
      ${editionComparison(m,p.workLink.targetEdition.metadata,p.state===0 && !stale && p.relatedEditions?.length)}${p.workLink.stale?'<p class="notice">One of these editions has changed since submission. This link needs a new proposal.</p>':''}</section>`:''}
    ${p.workCover ? featuredComparison(p.workCover, p.state===1) : ''}
    ${!groupChange&&!p.baseVersion&&(p.relatedEditions||[]).length?'<h3>Other editions grouped with this book</h3><p class="muted">Confirm these editions contain the same story or publication.</p><ul>'+p.relatedEditions.map(e=>`<li>${escape(e.metadata.title)} · ${formats[e.metadata.format]} · ${escape(e.metadata.isbn||e.metadata.publisherIdentifier)}</li>`).join('')+'</ul>':''}
    ${groupChange?'':reviewMetadata(p,current,state.arcs)}${unchangedLicenseEvidence(p)}
    ${p.state===0&&!groupChange&&(!p.baseVersion||m.title!==(p.baseMetadata??current)?.title)?catalogTitleStandard:''}
    ${stale&&!p.workLink?.stale&&!p.workCover?.stale?'<p class="notice">The approved edition has changed or was withdrawn. Review the current edition before submitting another revision.</p>':''}
    ${checkPublisher?`<p id="new-publisher" class="notice" hidden>New catalog publisher: ${escape(m.publisher)}</p>`:''}
    ${p.state===0&&!groupChange&&p.submitterId===state.account.member.id?'<p class="notice">Revising your submission restarts community voting. Other members can cast independent votes.</p><button id="replace-proposal">Revise submission</button>':''}
    ${state.account.member?.isAdmin&&p.state===0?`<section class="form-section"><h3>Administrator decision</h3><div class="actions">${canPublish(p) ? adminApproveButton(p.id,action) : ''}<button class="danger" data-reject="${p.id}">Reject submission</button></div></section>`:''}
    ${state.account.member?.isAdmin && peerReview ? '<details class="form-section"><summary>Community review</summary>'+peerReview+'</details>' : peerReview}
    ${p.state===1 && p.current && !p.withdrawn ? `<div class="actions"><button class="primary" data-add="0" data-id="${p.editionId}">Add to collection</button><button data-history="${p.editionId}">Revision history</button></div>` : ''}
    <div class="actions"><button data-report="${p.id}" data-is-proposal="true">Report a problem</button></div>
    ${(p.decisions||[]).map(d=>`<p class="notice">Administrator decision: ${escape(d.reason)}</p>`).join('')}<h3 class="form-section">Reviews</h3>${p.reviews.length?p.reviews.map(r=>`<div class="review-comment"><strong>${memberIdentity(r)}</strong> · ${r.approve?'Approved':'Correction requested'}${noteParagraph(r.comment)}</div>`).join(''):'<p class="muted">No community reviews.</p>'}`);
  const newPublisher = $('#new-publisher');
  if (newPublisher && m.publisher) {
    api('/api/catalog/publishers').then(data => {
      if (newPublisher.isConnected) newPublisher.hidden = publisherDirectory(data).includes(m.publisher);
    }).catch(() => {}); // Show the marker only after checking the approved list.
  }
  if($('#review-form')) {
    watchPopupForm($('#review-form'));
    const save=async approve=>{await postReviewAction('/api/proposals/'+id+'/review',{approve,confirmsLicense:$('#license-check').checked,confirmsMetadata:$('#metadata-check').checked,confirmsWorkLink:approve&&!!$('#review-form').elements.confirmsWorkLink?.checked,confirmsWorkCover:approve&&!!$('#review-form').elements.confirmsWorkCover?.checked,comment:$('#review-comment').value});await showProposal(id);if(['submissions','reviews'].includes(state.view))await navigate(state.view,false);};
    $('#review-form').onsubmit=e=>{e.preventDefault();busy(e.submitter,()=>save(true));};
    $('#request-correction').onclick=e=>busy(e.target,()=>save(false));
  }
  if($('#replace-proposal'))$('#replace-proposal').onclick=()=>metadataForm({proposal:p});
  if (p.current && !p.withdrawn) {
    const cached = state.editions.find(e => e.id===p.editionId);
    if (cached && cached.version<p.current.version) Object.assign(cached,p.current);
  }
}
async function approveAsAdministrator(id, button) {
  if (!state.account.member?.isAdmin || approvalsInFlight.has(id)) return;
  const generation = state.generation;
  const dialog = button.closest('dialog');
  approvalsInFlight.add(id);
  try {
    let latest;
    let notice = 'Approved by administrator.';
    try {
      await postReviewAction('/api/admin/proposals/'+id+'/approve',{});
    } catch (error) {
      if (error.status!==409) throw error;
      latest = await api('/api/proposals/'+id);
      if (latest.state===0) {
        if (generation!==state.generation || !button.isConnected) return;
        if (!canPublish(latest) && (dialog ? dialog.open : !$('#dialog').open)) {
          renderProposal(latest);
          return;
        }
        throw error;
      }
      notice = 'This submission was already decided.';
    }

    if (generation!==state.generation) return;
    // Replace the completed action immediately, even when loading the new list or details fails.
    const result = document.createElement('span');
    result.setAttribute('role','status');
    result.textContent = notice;
    if (button.parentElement?.classList.contains('review-card-action')) {
      // Keep the original button's footprint while its confirmation is visible.
      button.inert = true;
      button.after(result);
    } else {
      button.replaceWith(result);
    }
    message(notice);
    try {
      if (dialog?.open && result.isConnected) {
        latest ??= await api('/api/proposals/'+id);
        if (generation===state.generation && dialog.open && result.isConnected) renderProposal(latest);
      }
      if (generation!==state.generation) return;
      if (managingCatalog() || adminViews.includes(state.view)) await refreshManagementView();
      else if (['reviews','submissions'].includes(state.view)) {
        if (await loadReviews(state.view,generation)) renderReviews();
      }
    } catch {
      if (generation===state.generation) {
        result.textContent = notice+' Refresh to see the updated details.';
        message(result.textContent);
      }
    }
  } finally {
    approvalsInFlight.delete(id);
  }
}
async function accountAction(action) {
  if(action==='signin'){passwords.login();return;}
  if(['register','enroll','forgot-password'].includes(action)){passwords.requestEmail(action,state.account.member?.email);return;}
  if(action==='export'){
    const data=await api('/api/collection');const url=URL.createObjectURL(new Blob([JSON.stringify({exportedAt:new Date().toISOString(),...data},null,2)],{type:'application/json'}));const a=document.createElement('a');a.href=url;a.download='starfleet-library.json';a.click();setTimeout(()=>URL.revokeObjectURL(url),1000);return;
  }
  if(action==='revoke'&&!confirm('Sign out of all browser sessions, including this one?'))return;
  await api('/api/account/'+(action==='revoke'?'revoke-all':'signout'),'POST');
  await refreshAccount();
  await navigate('catalog');
}
async function renderImport() {
  const generation=state.generation;
  const history=await api('/api/spreadsheet-imports/');
  if(state.view!=='import'||generation!==state.generation)return;
  $('#result-count').textContent=history.length?`${history.filter(r=>r.status==='added').length} added · ${history.filter(r=>r.status==='queued'||r.status==='pending').length} awaiting validation or approval`:'';
  const statuses={added:'Added to library',queued:'Needs validation',pending:'Awaiting approval',rejected:'Declined'};
  $('#content').innerHTML=`<section><h2>Upload a workbook</h2>
    <p><a href="/library-import-template.xlsx" download>Download the Excel template</a> and enter one copy per row. Include an ISBN or both the title and author. Format and kind help identify the edition.</p>
    <p class="muted">Approved matches go into your collection or wishlist. Other rows go to community validation and are added when an edition is approved. Your shelf and notes stay private.</p>
    <form id="import-upload" class="lookup-row"><label>Excel workbook (.xlsx)<input id="import-file" type="file" accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" required aria-describedby="import-limit"></label><button type="submit" class="primary">Import workbook</button></form>
    <small id="import-limit">Up to 5 MB and 5,000 copies. Use plain values in the first worksheet.</small></section>
    ${history.length?`<section class="form-section"><h2>Your spreadsheet imports</h2><div class="table-wrap"><table><thead><tr><th>Book</th><th>ISBN</th><th>Format</th><th>Status</th></tr></thead><tbody>${history.map(r=>`<tr><td>${escape(r.title||edition(r.editionId)?.metadata.title||'Title pending')}</td><td>${escape(r.isbn||'—')}</td><td>${escape(formats[r.format??edition(r.editionId)?.metadata.format]||'Unspecified')}</td><td>${escape(statuses[r.status]||r.status)}${r.status==='rejected'&&r.reason?`<br><small>${escape(r.reason)}</small>`:''}</td></tr>`).join('')}</tbody></table></div></section>`:''}`;
  $('#import-upload').onsubmit=event=>{
    event.preventDefault();
    const field = $('#import-file');
    const file = field.files[0];
    if(!file)return;
    busy(event.submitter,async()=>{
      if(!/\.xlsx$/i.test(file.name))return showFormError(field, 'Choose an Excel workbook with an .xlsx extension.', {invalid:true});
      if(file.size>5*1024*1024)return showFormError(field, 'Choose a workbook of 5 MB or less.', {invalid:true});
      const result=await postReviewAction('/api/spreadsheet-imports/',file);
      if(generation!==state.generation)return;
      message(`Workbook imported. ${result.added} added · ${result.queued} queued · ${result.skipped} already imported.`);
      await renderImport();
    }, field);
  };
}
function validateSpreadsheetRow(id) {
  const row=state.validation.find(r=>r.id===id);
  if(!row)return;
  const canModerate=state.account.member.isAdmin||state.account.member.isOwner;
  modal(row.title||row.isbn,`<p class="muted">Submitted book details</p>
    <dl class="metadata">${[['Title',row.title],['Author',row.authors],['ISBN',row.isbn],['Format',formats[row.format]],['Kind',['Book','Comic'][row.kind]]].map(([key,value])=>`<div><dt>${key}</dt><dd>${escape(value||'Unspecified')}</dd></div>`).join('')}</dl>
    <div class="actions"><button id="prepare-definition" class="primary">Prepare a definition</button></div>
    ${canModerate?`<section class="form-section"><h3>Match an approved edition</h3>
      <form id="approved-match-search" class="lookup-row"><label>Search by title, author or ISBN<input name="query" required value="${escape(row.isbn||row.title)}"></label><button type="submit">Search</button></form>
      <div id="approved-matches" class="copy-list" aria-live="polite"></div></section><button class="danger" id="decline-entry">Decline entry</button>`:''}`);
  $('#prepare-definition').onclick=()=>metadataForm({validationRow:row});
  const search=$('#approved-match-search');
  if(!search)return;
  $('#decline-entry').onclick=()=>decisionForm('Decline spreadsheet entry','Explain why this entry cannot join the catalog. The reason will appear in the uploader’s import history.',async reason=>{
    await postReviewAction('/api/spreadsheet-imports/validation/'+id+'/reject',{reason});
    closeModal();await navigate('reviews',false);message('Spreadsheet entry declined.');
  });
  search.onsubmit=event=>{
    event.preventDefault();
    busy(event.submitter,async()=>{
      const query=search.elements.query.value.trim();
      if(!query)return;
      const {editions}=await api('/api/catalog?q='+encodeURIComponent(query));
      if(!search.isConnected || search.elements.query.value.trim() !== query)return;
      const matches=editions.filter(e=>(!row.isbn||row.isbn===e.metadata.isbn)&&(row.format==null||row.format===e.metadata.format)&&(row.kind==null||row.kind===e.metadata.kind));
      const results=$('#approved-matches');
      results.innerHTML=matches.map(e=>`<button data-match-candidate="${escape(e.id)}"><span><strong>${escape(e.metadata.title)}</strong><br><small>${escape([e.metadata.authors,formats[e.metadata.format],e.metadata.isbn||e.metadata.publisherIdentifier].filter(Boolean).join(' · '))}</small></span>Inspect</button>`).join('')||'<p class="muted">No approved editions match these details.</p>';
      results.onclick=event=>{
        const button=event.target.closest('[data-match-candidate]');
        if(!button)return;
        const candidate=matches.find(e=>e.id===button.dataset.matchCandidate);
        const m=candidate.metadata;
        modal('Confirm edition match',`<p>Link the spreadsheet entry <strong>${escape(row.title||row.isbn)}</strong> to this approved edition.</p>${metadataDetails(m)}
          ${publicationSource(m)}
          <div class="actions"><button id="confirm-match" class="primary">Use this approved edition</button><button id="change-match">Back to validation</button></div>`);
        $('#change-match').onclick=()=>validateSpreadsheetRow(id);
        $('#confirm-match').onclick=e=>busy(e.target,async()=>{
          await postReviewAction('/api/spreadsheet-imports/validation/'+id+'/match',{editionId:candidate.id});
          closeModal();await navigate('reviews',false);message('Matched to an approved edition.');
        });
      };
    }, search.elements.query);
  };
}
function publicationSource(metadata) {
  const url = metadata.officialSourceUrl?.trim();
  const link = /^https:\/\//i.test(url ?? '') ? `<p><a href="${escape(url)}" target="_blank" rel="noopener noreferrer">Publisher or license-holder reference ↗</a></p>` : '';
  return link + noteParagraph(metadata.eligibilityNotes);
}
function noteParagraph(note) {
  return note?.trim() ? `<p>${escape(note)}</p>` : '';
}
function metadataDetails(m, resolvedArc = '') {
  const hasArc = hasStoryArc(m.storyArcId);
  const arcName = hasArc ? state.arcs.find(a => a.id === m.storyArcId)?.name || 'Unlisted story arc (' + m.storyArcId + ')' : 'No story arc';
  const arcRows=resolvedArc ? [['Story / arc',resolvedArc]] : [['Story / arc',arcName],['Part',hasArc ? (m.storyArcPart===0?'Omnibus':m.storyArcPart) : null]];
  const rows=[['Title',m.title],['Authors',m.authors],['ISBN',m.isbn],['Publisher identifier',m.publisherIdentifier],['Format',formats[m.format]],['Publication type',publicationLabel(m)],['Series',seriesNames.get(m.series)],['Series number',m.bookNumber],...arcRows,['Publisher',m.publisher],['Year',m.publicationYear],['Edition',m.edition],['Pages',m.pageCount||'Unknown']];
  return `<dl class="metadata">${rows.filter(([,v])=>v!==null&&v!==undefined&&v!=='').map(([k,v])=>`<div><dt>${escape(k)}</dt><dd>${escape(v)}</dd></div>`).join('')}</dl>`;
}
async function showHistory(id) {
  const rows=await api('/api/catalog/'+id+'/history');
  modal('Definition revision history',rows.map((row,i)=>`<details class="revision" ${i===0?'open':''}><summary>Revision ${row.version} · ${proposalType(row) ? proposalType(row)+' · ' : ''} ${memberIdentity({displayName:row.contributor, avatarUrl:row.avatarUrl})}</summary><p class="muted">${approvalLabel(row.approvalSource)} · Submitted ${new Date(row.submittedAt).toLocaleDateString()}</p>${row.targetEditionId?`<p><a href="/?view=catalog&amp;definition=${encodeURIComponent(row.targetEditionId)}">View the linked edition</a></p>`:''}${state.account.member?`<button data-proposal="${row.id}">View reviewed changes</button>`:''}${metadataDetails(row.metadata)}${publicationSource(row.metadata)}</details>`).join(''));
}
function decisionForm(title,description,save) {
  modal(title,`<p>${escape(description)}</p><form id="decision-form">
    <label>Reason<textarea name="reason" required maxlength="2000"></textarea></label>
    <div class="actions"><button type="submit" class="primary">Save decision</button></div></form>`);
  const form = $('#decision-form');
  watchPopupForm(form);
  form.onsubmit=e=>{
    e.preventDefault();
    busy(e.submitter,()=>{
      const reason=form.elements.reason.value.trim();
      if (!reason) return showFormError(form.elements.reason, 'Enter a reason for this decision.', {invalid:true});
      return save(reason);
    });
  };
}
function reportForm(id,isProposal) {
  decisionForm('Report a book problem','Describe the licensing, edition, metadata or artwork concern so an administrator can investigate.',async reason=>{await api('/api/reports','POST',{subjectId:id,isProposal,reason});modal('Report submitted','<p>An administrator will review your report.</p>');});
}
function managementEdition(data) {
  const d=data.definition;
  const pending=data.proposals.find(p=>p.state===0);
  const raw=d.approvedMetadata || (pending ?? data.proposals[0])?.metadata;
  return {...d, linkedEditionCount:data.linkedEditionCount, pendingProposalId:pending?.id,
    metadata:raw?JSON.parse(raw):{title:d.title,isbn:d.isbn13}};
}
async function adminDefinition(id) {
  if(!state.account?.member?.isAdmin)return;
  const generation=state.generation;
  const data=await api('/api/admin/definitions/'+encodeURIComponent(id));
  if(generation===state.generation && state.account?.member?.isAdmin)showEdition(id,null,null,data);
}
async function loadEditionManagement(panel,id,data) {
  const member=state.account.member;
  try {
    data ??= await api('/api/admin/definitions/'+encodeURIComponent(id));
  } catch(error) {
    if(panel.isConnected)panel.textContent=error.message;
    return;
  }
  if(!panel.isConnected || !$('#dialog').open || member !== state.account?.member || !member.isAdmin)return;
  const d=data.definition;
  const administratorApprovals=new Set(data.audit.filter(entry=>entry.action==='proposal.admin-approved').map(entry=>entry.subjectId));
  panel.innerHTML=`${d.version?`<button id="availability" class="${d.withdrawn?'':'danger'}">${d.withdrawn?'Restore approved definition':'Withdraw definition'}</button><p class="muted">Withdrawal prevents new collection additions. Existing owners keep their copies.</p>`:''}
    <h3 class="form-section">Submissions</h3><div class="copy-list">${data.proposals.map(p=>`<button data-proposal="${p.id}">${proposalType(p) ? proposalType(p)+' · ' : ''}${p.state===0 ? 'Review pending revision' : administratorApprovals.has(p.id) ? approvalLabel('administrator') : states[p.state]} · Based on revision ${p.baseVersion} · ${new Date(p.submittedAt).toLocaleDateString()}</button>`).join('')}</div><h3>Audit history</h3>${data.audit.map(a=>`<div class="review-comment"><strong>${escape(a.action)}</strong>${noteParagraph(a.reason)}<small>${new Date(a.createdAt).toLocaleString()}</small></div>`).join('')}`;
  const availability=panel.querySelector('#availability');
  if(availability)availability.onclick=()=>decisionForm(d.withdrawn?'Restore definition':'Withdraw definition','Record the licensing or moderation reason.',async reason=>{
    await postReviewAction('/api/admin/definitions/'+id+'/availability',{withdrawn:!d.withdrawn,reason});
    await Promise.all([refreshManagementView(),loadCollection()]);
    await adminDefinition(id);
  });
}
async function refreshManagementView() {
  const generation=state.generation;
  if(managingCatalog()){
    const [updated] = await Promise.all([loadCatalog(),loadCatalogTools()]);
    if(updated && generation===state.generation)render();
  }else if(adminViews.includes(state.view))await renderAdmin();
}
function initialCatalogControls(overview) {
  if (overview.bootstrap?.closedAt) return '';
  const controls = !overview.bootstrap ? '<button id="open-bootstrap">Start initial import</button>':`<p class="notice">Initial import is open. Check each edition and its official licensing source before approval.</p><form id="stage-bootstrap" class="lookup-row"><label>Your initial submission ID<input name="proposal" required placeholder="Submission ID"></label><button type="submit">Stage definition</button></form><div class="copy-list">${overview.staged.map(p=>`<div class="review-comment"><strong>${escape(JSON.parse(p.metadata).title)}</strong><div class="actions"><button data-proposal="${p.id}">Inspect submission</button><button class="bootstrap-approve" data-bootstrap-id="${p.id}">Approve initial definition</button></div></div>`).join('')}</div><button id="close-bootstrap" class="danger">Permanently close initial import</button>`;
  return `<details class="form-section"><summary>Initial catalog import</summary><p>Administrators can review editions for a new catalog before opening it to community review.</p>${controls}</details>`;
}
function catalogWorkbookPanel() {
  return `<details class="form-section"><summary>Catalog workbook</summary>
    <p><a href="/api/admin/catalog-workbook/export" download>Export catalog (.xlsx)</a> to edit existing editions, or <a href="/api/admin/catalog-workbook/template" download>download the blank template (.xlsx)</a> to add new ones.</p>
    <p id="catalog-workbook-help">Enter one edition per row. New editions need a title, publisher, format, and an ISBN or publisher identifier. For existing editions, blank cells keep the current values. New editions and corrections go to review.</p>
    <small id="catalog-workbook-limit">Up to 5 MB and 5,000 editions per workbook.</small>
    <form id="catalog-workbook-upload" class="lookup-row"><label>Catalog workbook (.xlsx)<input type="file" name="workbook" accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" aria-describedby="catalog-workbook-help catalog-workbook-limit" required></label><button type="submit" class="primary">Import catalog workbook</button></form>
    <div id="catalog-workbook-result" role="status"></div></details>`;
}
async function renderAdmin() {
  if(!state.account.member?.isAdmin){$('#content').innerHTML='<p class="empty">Administrator access is required.</p>';return;}
  const generation=state.generation;
  const overview=await api('/api/admin/overview');
  if(generation!==state.generation)return;
  const sections=adminSections(state.view, overview.reports);
  if(state.view==='references') {
    const directory=await api('/api/catalog/references');
    if(generation!==state.generation)return;
    applyReferences(directory);
    const show = () => showReferenceDirectory({content:$('#content'),sections,directory:state.references,api,busy,modal,closeModal,
      saved:(kind,updated) => {
        const records = state.references[kind].filter(record => record.id !== updated.id);
        applyReferences({...state.references,[kind]:[...records,updated]});
        show();
        message(updated.name+' saved.');
      }});
    show();
    return;
  }
  if(state.view==='reports')return renderReports(sections, overview.reports, generation);
  if(state.view==='members')return showMembers({api, member:state.account.member, sections, busy, escape, modal, closeModal, message, current:()=>state.generation===generation});
}
async function loadCatalogTools() {
  if(!managingCatalog())return;
  const generation=state.generation;
  const overview=await api('/api/admin/overview');
  if(generation!==state.generation || !managingCatalog())return;
  const tools=$('#catalog-admin-tools');
  tools.innerHTML=catalogWorkbookPanel()+initialCatalogControls(overview);
  tools.hidden=false;
  const upload = $('#catalog-workbook-upload');
  const field = upload.elements.workbook;
  const feedback = $('#catalog-workbook-result');
  field.onchange = () => feedback.replaceChildren();
  upload.onsubmit = event => {
    event.preventDefault();
    const file = field.files[0];
    if (!file) return;
    busy(event.submitter, async () => {
      feedback.replaceChildren();
      if (!/\.xlsx$/i.test(file.name)) return showFormError(field, 'Choose an Excel workbook with an .xlsx extension.', {invalid:true});
      if (file.size > 5*1024*1024) return showFormError(field, 'Choose a workbook of 5 MB or less.', {invalid:true});
      field.disabled = true;
      let result;
      try {
        result = await postReviewAction('/api/admin/catalog-workbook/import', file);
      } finally {
        field.disabled = false;
      }
      if (!upload.isConnected) return;
      upload.reset();
      feedback.innerHTML = `<p>Submitted for review · New editions (${escape(result.added)}) · Corrections (${escape(result.revisions)})</p>
        <p>Unchanged rows (${escape(result.unchanged)}) · Skipped rows (${escape(result.skipped)})</p>
        ${result.issues.length ? `<ul>${result.issues.map(issue => `<li><strong>Row ${escape(issue.row)}</strong> · ${escape(issue.message)}</li>`).join('')}</ul>` : ''}`;
      if (result.added || result.revisions) {
        try {
          await loadCatalog();
          if (upload.isConnected) render();
        } catch {
          feedback.insertAdjacentHTML('beforeend', '<p>Refresh this page for the updated list of definitions.</p>');
        }
      }
    }, field);
  };
  if($('#open-bootstrap'))$('#open-bootstrap').onclick=()=>decisionForm('Start the initial catalog import','This exception can only be opened once. Confirm that the source catalog is backed up and ready for review.',async()=>{await api('/api/bootstrap','POST');closeModal();await refreshManagementView();});
  if($('#stage-bootstrap'))$('#stage-bootstrap').onsubmit=e=>{e.preventDefault();const field=e.currentTarget.elements.proposal;busy(e.submitter,async()=>{await api('/api/bootstrap/'+overview.bootstrap.id+'/stage/'+encodeURIComponent(field.value),'POST');await refreshManagementView();},field);};
  document.querySelectorAll('.bootstrap-approve').forEach(button=>button.onclick=()=>decisionForm('Approve initial definition','Record your verification of this edition and its official Star Trek licensing evidence. This is an audited exception for the initial catalog only.',async reason=>{await postReviewAction('/api/bootstrap/approve/'+button.dataset.bootstrapId,{reason});closeModal();await refreshManagementView();}));
  if($('#close-bootstrap'))$('#close-bootstrap').onclick=()=>decisionForm('Permanently close initial import','After closing, administrators cannot approve further initial definitions. This cannot be reopened.',async()=>{await api('/api/bootstrap/'+overview.bootstrap.id+'/close','POST');closeModal();await refreshManagementView();});
}
async function renderReports(sections, total, generation) {
  const pageSize = 200;
  const page = filters();
  const lastOffset = Math.max(0, Math.ceil(total / pageSize) - 1) * pageSize;
  const skip = page.reportOffset = Math.min(page.reportOffset ?? 0, lastOffset);
  const reports = await api('/api/admin/reports?skip=' + skip);
  if (generation !== state.generation || page.reportOffset !== skip) return;
  const cards = reports.map(r => `<article class="review-comment">
    <p>${escape(r.reason)}</p><small>${new Date(r.createdAt).toLocaleString()}</small>
    <div class="actions"><button ${r.isProposal ? 'data-proposal' : 'data-admin-definition'}="${r.subjectId}">Inspect ${r.isProposal ? 'submission' : 'book definition'}</button>
      <button data-resolve-report="${r.id}">Resolve report</button></div>
  </article>`).join('');
  const pages = total > pageSize ? `<div class="actions"><button id="reports-prev" ${skip === 0 ? 'disabled' : ''}>Previous</button>
    <span>${skip + 1}–${skip + reports.length} of ${total} reports</span><button id="reports-next" ${skip >= lastOffset ? 'disabled' : ''}>Next</button></div>` : '';
  $('#content').innerHTML = sections + (cards || '<p class="muted">No reports awaiting review.</p>') + pages;
  const changePage = offset => { page.reportOffset = offset; return renderAdmin(); };
  if (pages) {
    $('#reports-prev').onclick = e => busy(e.currentTarget, () => changePage(skip - pageSize));
    $('#reports-next').onclick = e => busy(e.currentTarget, () => changePage(skip + pageSize));
  }
}
let historyIndex = history.state?.libraryIndex ?? 0;
async function start() {
  history.replaceState({...history.state, libraryIndex:historyIndex}, '');
  $('#close-dialog').onclick=()=>{ if (mayLeavePopup()) closeModal(); };
  $('#dialog').addEventListener('cancel',event=>{
    if (!mayLeavePopup()) event.preventDefault();
  });
  $('#dialog').addEventListener('click',event=>{
    const leavesForm = event.target.closest('[data-admin-definition], [data-report], [data-reject], [data-admin-approval], #ask-delete, #keep-member');
    if (leavesForm && !mayLeavePopup()) {
      event.preventDefault();
      event.stopImmediatePropagation();
    }
  },true);
  $('#dialog').addEventListener('close',()=>{if(!$('#dialog').open){clearDialog();scanner.takeSignInCode();}});
  $('#scan-button').onclick=scanner.open;
  setupFilterDisclosure();
  $('#submit-book').onclick=()=>metadataForm();$('#print').onclick=()=>window.print();
  $('#wishlist-add').onclick=()=>openShoppingPicker();
  $('#search').oninput=()=>{snapshotFilters();if(state.account?.member||['catalog','shared'].includes(state.view))render();};
  const guideSort = $('#guide-sort');
  try {
    if (localStorage.getItem('starfleet.sort.guide') === 'number') guideSort.value = 'number';
  } catch {}
  guideSort.onchange = () => {
    try { localStorage.setItem('starfleet.sort.guide', guideSort.value); } catch {}
    render();
  };
  $('#layout').onchange = event => {
    const layout = event.currentTarget.value;
    if (!Object.hasOwn(pageLayouts,state.view) || !layoutValues.includes(layout)) return;
    pageLayouts[state.view] = layout;
    try { localStorage.setItem('starfleet.layout.' + state.view, layout); } catch {}
    if(state.account?.member||['catalog','shared'].includes(state.view)) render();
  };
  for(const id of ['series','arc','format','kind','classification','reading','sort','first','last','catalog-status'])$('#'+id).onchange=()=>{
    if (id === 'series') refreshArcFilter($('#arc').value);
    if(state.view==='guide') updateGuideFilters(id);
    snapshotFilters();
    if(state.account?.member||['catalog','shared'].includes(state.view)) render();
  };
  $('#author-filter').onchange = event => { filters().author = event.target.value; render(); };
  $('#reset-filters').onclick=()=>{state.filters[state.view]=defaults();restoreFilters();render();};
  document.addEventListener('click',event=>{const button=event.target.closest('button,a[data-go]');if(!button||button.closest('.sharing-dashboard')||!Object.keys(button.dataset).length)return;busy(button,async()=>{
    if(button.dataset.author) {
      if ($('#dialog').open) closeModal();
      filters().author = button.dataset.author;
      render();
      $('#search').focus();
    }
    if(button.dataset.toggleWork)toggleCatalogWork(button);
    if(button.dataset.view)await navigate(button.dataset.view);
    if(button.dataset.go)await navigate(button.dataset.go);
    if(button.dataset.edition)showEdition(button.dataset.edition,button.dataset.copy,button.dataset.work);
    if(button.dataset.shopEdition)await showShoppingEdition(button);
    if(button.dataset.editCopy)editCopy(button.dataset.editCopy);
    if(button.dataset.add!==undefined)await addCopy(button.dataset.id,Number(button.dataset.add));
    if (button.dataset.correct || button.dataset.editArtwork) {
      const current=await api('/api/catalog/'+encodeURIComponent(button.dataset.correct || button.dataset.editArtwork));
      if (button.isConnected) {
        metadataForm({existing:current});
        if (button.dataset.editArtwork && current.metadata.coverAssetId) {
          const editButton = $('#edit-cover');
          editButton.focus();
          editButton.click();
        }
      }
    }
    if(button.dataset.featuredCover) {
      const path='/api/catalog/'+encodeURIComponent(button.dataset.featuredCover);
      const [source,options]=await Promise.all([api(path),api(path+'/cover-options')]);
      if(button.isConnected)chooseFeaturedCover(source,options,{modal,api,busy,submitted:showSubmittedProposal});
    }
    if(button.dataset.linkedEditions) {
      const id = button.dataset.linkedEditions;
      const dialog = button.closest('dialog');
      const group = await api('/api/catalog/' + encodeURIComponent(id) + '/linked-editions');
      if (!button.isConnected || (dialog && !dialog.open)) return;
      for (const item of group.editions) {
        const cached = state.editions.find(e => e.id === item.id);
        if (cached) Object.assign(cached, item);
        else state.editions.push(item);
      }
      modal('Linked editions', group.editions.length > 1 ? linkedEditionList(group.editions, button.closest('.catalog-linked-cover') ? null : id) : '<p>This edition currently has no linked editions.</p>');
    }
    if(button.dataset.linkEditions) {
      const source=await api('/api/catalog/'+encodeURIComponent(button.dataset.linkEditions));
      if(button.isConnected)linkEditions(source,{modal,api,busy,submitted:showSubmittedProposal});
    }
    if(button.dataset.related)metadataForm({related:edition(button.dataset.related)});
    if(button.dataset.proposal)await showProposal(button.dataset.proposal);
    if(button.dataset.adminApproval)await approveAsAdministrator(button.dataset.adminApproval,button);
    if(button.dataset.history)await showHistory(button.dataset.history);
    if(button.dataset.validateRow)validateSpreadsheetRow(button.dataset.validateRow);
    if(button.dataset.report)reportForm(button.dataset.report,button.dataset.isProposal==='true');
    if(button.dataset.adminDefinition)await adminDefinition(button.dataset.adminDefinition);
    if(button.dataset.reject)decisionForm('Reject submission','Explain what makes this submission ineligible or unsuitable. Its author can see this reason.',async reason=>{await postReviewAction('/api/admin/proposals/'+button.dataset.reject+'/reject',{reason});if(managingCatalog())await refreshManagementView();await showProposal(button.dataset.reject);});
    if(button.dataset.resolveReport)decisionForm('Resolve report','Record the investigation and outcome.',async reason=>{
      const generation=state.generation;
      let notice='Report resolved.';
      try { await api('/api/admin/reports/'+button.dataset.resolveReport+'/resolve','POST',{reason}); }
      catch(error) {
        if(error.status!==409 && error.status!==404)throw error;
        notice='This report is no longer awaiting review.';
      }
      if(generation!==state.generation)return;
      closeModal();
      await renderAdmin();
      if(generation===state.generation)message(notice);
    });
    if(button.dataset.deleteCopy){if(!confirm('Remove this copy from your library? Other copies and the shared definition will remain.'))return;const copy=state.copies.find(c=>c.id===button.dataset.deleteCopy);await api('/api/collection','POST',{...copy,deleted:true});await loadCollection();closeModal();render();}
    if(button.dataset.action)await accountAction(button.dataset.action);
  });});
  document.addEventListener('error',event=>{const img=event.target;if(img instanceof HTMLImageElement&&img.src.includes('/api/covers/')){
    if(img.dataset.fallbackCover){
      const fallback=img.dataset.fallbackCover;
      delete img.dataset.fallbackCover;
      img.src='/api/covers/'+encodeURIComponent(fallback);
      return;
    }
    const placeholder=document.createElement('span');placeholder.className='cover-placeholder '+img.className;placeholder.textContent=img.alt.replace(/^Cover of /,'');img.replaceWith(placeholder);}},true);
  let restoringPopup = false;
  addEventListener('popstate',event=>{
    const targetIndex = event.state?.libraryIndex ?? 0;
    if (restoringPopup && targetIndex === historyIndex) { restoringPopup = false; return; }
    if (targetIndex === historyIndex && $('#dialog').open) return;
    if (!mayLeavePopup()) {
      restoringPopup = true;
      history.go(historyIndex - targetIndex);
      return;
    }
    historyIndex = targetIndex;
    navigate(viewFromLocation(state.account?.member?'collection':'catalog'),false);
  });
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
  memberMenu.close();
  $('#catalog-admin-tools').hidden=true;
  $('#catalog-admin-tools').replaceChildren();
  $('#catalog-status-field').hidden=true;
  ++state.generation;
  clearCollectionProfile();
  state.shared=null;
  hidePublicFriendship();
  $('.header-actions').hidden = true;
  $('#page-heading').hidden = true;
  $('nav').inert = true;
  $('#account-button').disabled = true;
  $('#shopping-tools').hidden=true;$('#controls').hidden=true;$('#submit-book').hidden=true;$('#wishlist-add').hidden=true;$('#share-collection').hidden=true;$('#guide-actions').hidden=true;
  $('#result-count').textContent='';
  message('');
  $('#content').innerHTML = '<p class="empty" role="status">Loading…</p>';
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
  const [account,directory]=await Promise.all([api('/api/account'),api('/api/catalog/references')]);
  applyAccount(account);applyReferences(directory);
  $('#kind').innerHTML=kindOptions;
  $('#classification').innerHTML=classificationOptions;
  $('#format').innerHTML=options(formats,'All formats');$('#reading').innerHTML=options(readingStates,'All reading states');
  // Preserve filters separately for each view; opening and closing details never resets them.
  if (state.view) restoreFilters();
  const query = new URLSearchParams(location.search);
  $('.header-actions').hidden = false;
  $('#page-heading').hidden = false;
  $('nav').inert = false;
  await navigate(viewFromLocation(query.has('definition')?'catalog':account.member?'collection':'catalog'),false);
  if(query.has('definition')){
    const id=query.get('definition');
    if(edition(id))showEdition(id);
    else message('This edition is unavailable.');
  }
  if(passwordLink) passwords.fromLink(passwordLink, account.member);
  else if(account.member && !account.member.hasPassword && state.view !== 'profile') {
    message('Set up email sign-in from your Profile before signing out.');
  }
}
start();
