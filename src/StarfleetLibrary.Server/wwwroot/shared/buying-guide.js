import {compareLabels, parseBookNumber, seriesNames, seriesCodes, formats, mainSeries, matchesPublication, suggestedNumberEnd as referenceEnd} from './catalog.js';
import {arcIsbnKey, hasStoryArc, isArcOmnibus, storyArcReport, inArc, includesSeries} from './story-arcs.js';
import {titleKey} from './cover-groups.js';
export function parseNumberedReference(tsv) {
  return tsv.trim().split(/\r?\n/).map(line => {
    const [series, number, title, isbn] = line.split('\t');
    if (!title || !arcIsbnKey(isbn) || !parseBookNumber(number) || !/^[0-8]$/.test(series)) throw new Error('Invalid numbered reference');
    return {series:Number(series), number:Number(number), title, isbn:arcIsbnKey(isbn)};
  });
}
const numberKey = (series, number) => `number:${series}:${number}`;
const arcKey = (id, part) => `arc:${id}:${part}`;
const printFormat = format => format === 0 || format === 1;
const approved = e => e?.id && e.metadata && !e.withdrawn && (e.version == null || e.version > 0);
const isComic = book => book.kind === 1 || book.publicationType === 1;
const individualBook = b => !isComic(b) && b.publicationType !== 8 && b.storyArcPart !== 0;
const novelBook = b => individualBook(b) && (b.publicationType == null || matchesPublication(b, 'novels'));
const editionOrder = (a,b) => a.metadata.format - b.metadata.format ||
  Number(!a.metadata.coverAssetId) - Number(!b.metadata.coverAssetId) || a.id.localeCompare(b.id);

// A Pocket number identifies the work internally. Titan numbers and ISBNs
// select the UK printing of that work, never a second independent gap.
export const classicRun = series => [0,1,2,3].includes(series);
const pocket = book => /^pocket books$/i.test(book.publisher?.trim() ?? '');
const titan = book => /^titan books$/i.test(book.publisher?.trim() ?? '');
const localNumber = (book, series = book.series) => classicRun(series) && !!book.publisher?.trim() && !pocket(book);

export function parseTitanReference(tsv) {
  const lines = tsv.trim().split(/\r?\n/);
  const seen = new Set(), works = new Set();
  return parseNumberedReference(tsv).map((row, index) => {
    const pocketNumber = parseBookNumber(lines[index].split('\t')[4]);
    const id = numberKey(row.series, row.number), work = numberKey(row.series, pocketNumber);
    if (!pocketNumber || seen.has(id) || works.has(work)) throw new Error('Invalid Titan numbering');
    seen.add(id);
    works.add(work);
    return {...row, pocketNumber};
  });
}

export function suggestedNumberEnd(entries, series, catalog = [], preferences = {}) {
  if (preferences.numbering === 'titan' && classicRun(series)) {
    return (preferences.titanNovels ?? []).reduce((end, row) => row.series === series ? Math.max(end, row.number) : end, 0);
  }
  let end = referenceEnd([], series);
  function include(book) {
    if (mainSeries(book) !== series || !novelBook(book) || localNumber(book, series)) return;
    end = Math.max(end, parseBookNumber(book.bookNumber) ?? 0);
  }
  for (const {book} of entries) include(book);
  for (const edition of catalog) if (approved(edition)) include(edition.metadata);
  return end;
}

// Ignore reference annotations like "(The Lost Years, Book 2)" and differences
// in initials such as "IDIC" versus "I.D.I.C." only when matching guide entries.
const runTitle = (series, title) => series + ':' +
  titleKey(title.replace(/\s*\((?:[^()]+, Book \d+|novelization)\)\s*$/i, '')).replace(/\s/g, '');
const credits = authors => (authors ?? '').split(',').map(name =>
  name.normalize('NFD').toLowerCase().replace(/[^\p{L}\p{Nd}]/gu,'')).filter(Boolean);

function numberedIndex(novels, titanNovels) {
  const byIsbn = new Map(), byNumber = new Map(), byTitle = new Map(), authors = new Map();
  const byTitanNumber = new Map(), titanByWork = new Map();
  function alias(title, novel) {
    const key = runTitle(novel.series, title);
    const prior = byTitle.get(key);
    if (prior === undefined) byTitle.set(key, novel);
    else if (prior && prior.number !== novel.number) byTitle.set(key, null);
  }
  for (const novel of novels) {
    byIsbn.set(novel.isbn, novel);
    byNumber.set(numberKey(novel.series, novel.number), novel);
    alias(novel.title, novel);
  }
  for (const row of titanNovels) {
    const key = numberKey(row.series, row.pocketNumber);
    const work = byNumber.get(key) ?? {...row, number:row.pocketNumber, isbn:''};
    byIsbn.set(row.isbn, work);
    byTitanNumber.set(numberKey(row.series, row.number), row);
    titanByWork.set(key, row);
    alias(row.title, work);
  }
  function registerPocket(book, novel) {
    if (!novel || !classicRun(novel.series) || !pocket(book)) return;
    alias(book.title, novel);
    const key = numberKey(novel.series, novel.number);
    if (!authors.has(key)) authors.set(key, new Set());
    for (const name of credits(book.authors)) authors.get(key).add(name);
  }
  function direct(book) {
    if (!novelBook(book)) return null;
    const reference = byIsbn.get(arcIsbnKey(book.isbn));
    if (reference && reference.series === book.series) return reference;
    if (localNumber(book)) return null;
    const number = parseBookNumber(book.bookNumber);
    if (number == null) return null;
    return byNumber.get(numberKey(book.series, number)) ??
      {series:book.series, number, title:book.title, isbn:arcIsbnKey(book.isbn) ?? ''};
  }
  function matchTitle(book) {
    if (!novelBook(book) || !book.title) return null;
    const novel = byTitle.get(runTitle(book.series, book.title));
    if (!novel) return null;
    const known = authors.get(numberKey(novel.series, novel.number));
    const names = credits(book.authors);
    return known?.size && names.length && !names.some(name => known.has(name)) ? null : novel;
  }
  return {byIsbn, byNumber, byTitanNumber, titanByWork, direct, registerPocket, matchTitle};
}

// Only approved edition IDs may become shopping links. A reference can describe a
// missing slot while an edition awaits review, but cannot supply an actionable ID.
function catalogIndex(catalog, entries, numbers) {
  const byId = new Map(), byIsbn = new Map(), bySlot = new Map();
  const workNumbers = new Map(), workParts = new Map(), arcNumbers = new Map();
  const comicParts = new Set();
  const workKey = (id, series) => id && series + ':' + id;
  const assignedPart = book => hasStoryArc(book.storyArcId) && book.storyArcPart > 0 && arcKey(book.storyArcId, book.storyArcPart);
  function assign(map, id, value) {
    if (!id || !value) return;
    const other = map.get(id);
    // Different explicit assignments make the shared value ambiguous.
    if (other === undefined) map.set(id, value);
    else if (other && (typeof value === 'string' ? other !== value :
      other.series !== value.series || other.number !== value.number)) map.set(id, null);
  }
  function link(key, edition) {
    if (!key) return;
    if (!bySlot.has(key)) bySlot.set(key, []);
    bySlot.get(key).push(edition);
  }
  for (const edition of catalog) if (approved(edition)) byId.set(edition.id, edition);
  if (!catalog.length) {
    for (const {edition} of entries) if (approved(edition)) byId.set(edition.id, edition);
  }
  for (const edition of byId.values()) {
    const book = edition.metadata;
    const isbn = arcIsbnKey(book.isbn);
    if (isbn) byIsbn.set(isbn, edition);
    if (isComic(book) && assignedPart(book)) comicParts.add(assignedPart(book));
    if (!individualBook(book)) continue;
    const novel = numbers.direct({...book, series:mainSeries(book)});
    numbers.registerPocket(book, novel);
    if (novel) assign(workNumbers, workKey(edition.workId, novel.series), novel);
    assign(workParts, edition.workId, assignedPart(book));
  }
  function numberFor(book) {
    if (!novelBook(book)) return null;
    const direct = numbers.direct(book);
    if (direct) return direct;
    const key = workKey(book.workId, book.series);
    // Conflicting numbers on a linked work must not be resolved by a guess.
    return workNumbers.has(key) ? workNumbers.get(key) : numbers.matchTitle(book);
  }
  for (const edition of byId.values()) {
    const book = edition.metadata;
    if (!individualBook(book)) continue;
    // A linked edition may offer another format, but only the explicit part
    // assignment on a member's own copy can satisfy a gap.
    const part = hasStoryArc(book.storyArcId) ? assignedPart(book) : workParts.get(edition.workId);
    link(part, edition);
    const novel = numberFor({...book, workId:edition.workId, series:mainSeries(book)});
    if (!novel) continue;
    link(numberKey(novel.series, novel.number), edition);
    assign(arcNumbers, assignedPart(book), novel);
  }
  function normalize({book, edition, copy}) {
    const id = book.editionId ?? edition?.id ?? copy?.editionId;
    const sameIsbn = byIsbn.get(arcIsbnKey(book.isbn));
    const match = id ? byId.get(id) : sameIsbn?.metadata.format === book.format ? sameIsbn : null;
    const data = match?.metadata ?? book;
    return {book:{...book, ...data, series:mainSeries(data), workId:match?.workId ?? book.workId, editionId:match?.id}};
  }
  return {byId, bySlot, comicParts, arcNumbers, numberFor, normalize, workParts};
}

// Alternate printings may still be awaiting an edition link. Only coalesce
// unnumbered books with matching credits, audience and publication type.
function editionSignature(book) {
  const authors = credits(book.authors).sort();
  if (!book.title || !authors.length || isComic(book) || parseBookNumber(book.bookNumber) || book.storyArcPart > 0) return;
  return JSON.stringify([book.series, book.publicationType ?? 0, !!book.isYoungAdult, titleKey(book.title), authors]);
}

function completionIndex(index, reports, goals) {
  const groups = new Map(), slotsByEdition = new Map(), aliases = new Map(), parents = new Map();
  if (!goals.size) return {groups};
  const slotKeys = new Map();
  for (const {arc, slots} of reports) {
    for (const {part, key} of slots) slotKeys.set(arcKey(arc.id, part.number), key);
  }
  const work = book => book.workId ? 'work:' + book.workId : book.editionId && 'edition:' + book.editionId;
  function root(key) {
    while (parents.has(key)) key = parents.get(key);
    return key;
  }
  function keyFor(book) {
    return slotsByEdition.get(book.editionId) ?? root(aliases.get(editionSignature(book)) ?? work(book));
  }
  // Discover links before grouping. One ISBN may bridge a title variant on a
  // linked work and a third printing listed under a different work ID.
  const records = [];
  for (const edition of index.byId.values()) {
    const series = mainSeries(edition.metadata);
    if (!goals.has(series)) continue;
    const book = {...edition.metadata, series, workId:edition.workId, editionId:edition.id};
    const number = index.numberFor(book);
    const part = individualBook(book) && (hasStoryArc(book.storyArcId) && book.storyArcPart > 0
      ? arcKey(book.storyArcId, book.storyArcPart) : index.workParts.get(book.workId));
    // Use the same keys as existing gaps, including arcs in numbered runs.
    const slot = number ? numberKey(series, number.number) : slotKeys.get(part);
    if (slot) slotsByEdition.set(edition.id, slot);
    const signature = !slot && editionSignature(book);
    if (signature) {
      const key = root(work(book)), prior = root(aliases.get(signature));
      if (prior && prior !== key) parents.set(key, prior);
      else aliases.set(signature, key);
    }
    records.push({edition, book, number});
  }
  for (const {edition, book, number} of records) {
    const key = keyFor(book);
    if (!groups.has(key)) groups.set(key, {series:book.series, number, editions:[]});
    groups.get(key).editions.push(edition);
  }
  return {groups, keyFor};
}

function shelfIndex(entries, arcs, numbers, index, preferred, goals) {
  // Existing copies still count as owned after withdrawal, but a retired
  // wishlist edition must not become a shopping recommendation.
  const normalized = entries.filter(({book, edition}) =>
    book.ownership !== 1 || !edition || approved(edition)).map(index.normalize);
  const membership = new Map();
  const ownership = new Map();
  const preferredOwnership = new Map();
  function recordOwned(key, book, omnibus = false) {
    if (!ownership.has(key)) ownership.set(key, {individual:new Set(), omnibus:new Set()});
    ownership.get(key)[omnibus ? 'omnibus' : 'individual'].add(book.format);
    if (preferred(book)) {
      if (!preferredOwnership.has(key)) preferredOwnership.set(key, new Set());
      preferredOwnership.get(key).add(book.format);
    }
  }
  const reports = arcs.map(arc => {
    const report = storyArcReport(normalized, arcs, arc, null);
    const slots = report.slots.map(({part, owned, wishlist}) => {
      const isbn = (part.isbns || []).map(arcIsbnKey).find(Boolean) ?? '';
      const slot = arcKey(arc.id, part.number);
      const number = index.arcNumbers.get(slot) ??
        (part.isbns || []).map(value => numbers.byIsbn.get(arcIsbnKey(value))).find(Boolean) ??
        numbers.matchTitle({title:part.title, series:(part.series ?? arc.series)[0]});
      const key = number ? numberKey(number.series, number.number) : slot;
      for (const {book} of [...owned, ...wishlist]) {
        const omnibus = isArcOmnibus(arc, book);
        if (!omnibus && !membership.has(book)) membership.set(book, {key, number});
        if (book.ownership === 0) recordOwned(key, book, omnibus);
      }
      return {part, key, isbn, owned, run:number?.series};
    });
    return {arc, slots, unmatched:report.unmatched};
  });
  const completion = completionIndex(index, reports, goals);
  const books = normalized.map(({book}) => {
    const slot = membership.get(book);
    const number = index.numberFor(book) ?? slot?.number;
    const key = number ? numberKey(number.series, number.number) : slot?.key ??
      (goals.has(book.series) ? completion.keyFor(book) : null) ??
      (book.workId ? 'work:' + book.workId : `title:${book.kind ?? 0}:${book.series}:${titleKey(book.title)}`);
    if (book.ownership === 0) recordOwned(key, book);
    return {book, key, number};
  });
  return {books, reports, ownership, preferredOwnership, complete:completion.groups};
}

// A crossover part may accept both a specific series and Other / Crossover (7).
// Use the specific series when there is just one, and never repeat a card.
function guideSeries(series, edition, partSeries = []) {
  let id = series ?? (edition && mainSeries(edition.metadata));
  if (id == null) {
    const specific = partSeries.filter(id => id !== 7);
    if (specific.length > 1) return {id:'multiple', name:'Multiple series'};
    id = specific[0] ?? partSeries[0];
  }
  if (!seriesNames.has(id)) return {id:'other', name:'Other'};
  return {id, name:seriesNames.get(id), code:seriesCodes.get(id)};
}

// A numbered novel can also be part of an arc. Its series number takes
// precedence so the same card never appears in two groups.
function guideGroups(items) {
  const numbered = {name:'Numbered series', items:[]};
  const other = {name:'Other titles', items:[]};
  const arcs = new Map();
  for (const item of items) {
    if (item.seriesNumber != null) numbered.items.push(item);
    else if (item.storyArcName) {
      const id = item.storyArcId ?? item.storyArcName;
      if (!arcs.has(id)) arcs.set(id, {name:item.storyArcName, items:[]});
      arcs.get(id).items.push(item);
    } else other.items.push(item);
  }
  const byTitle = (a,b) => compareLabels(a.title,b.title);
  const part = item => item.storyArcPart > 0 ? item.storyArcPart : Infinity;
  numbered.items.sort((a,b) => a.seriesNumber - b.seriesNumber || byTitle(a,b));
  const stories = [...arcs.values()].sort((a,b) => compareLabels(a.name,b.name));
  for (const group of stories) group.items.sort((a,b) => part(a) - part(b) || byTitle(a,b));
  other.items.sort(byTitle);
  return [numbered, ...stories, other].filter(group => group.items.length);
}

// Sort each new section independently so the original report and edition pickers
// keep their original order. Alphabetical mode retains the priority of wishes.
export function guideSections(items, sort = 'title') {
  const sections = new Map();
  for (const item of items) {
    const {id, name} = item.series;
    if (!sections.has(id)) sections.set(id, {name, items:[]});
    sections.get(id).items.push(item);
  }
  if (sort === 'number') {
    for (const section of sections.values()) {
      section.groups = guideGroups(section.items);
      section.items = section.groups.flatMap(group => group.items);
    }
  }
  return [...sections.values()].sort((a,b) => compareLabels(a.name,b.name));
}

export function buyingGuide(entries, novels, arcs, series, format, first, last, startedArcsOnly = true, arcId = '', catalog = [], preferences = {}) {
  const {includeNumberedGaps = false, includeStoryGaps = false} = preferences;
  const includeComics = preferences.includeComics !== false;
  const uk = preferences.numbering === 'titan';
  const preferred = uk ? titan : pocket;
  const publisher = uk ? 'Titan Books' : 'Pocket Books';
  const numbers = numberedIndex(novels, preferences.titanNovels ?? []);
  const index = catalogIndex(catalog, entries, numbers);
  const goals = new Set((preferences.completeSeries ?? []).filter(id => series == null || id === series));
  const {books, reports, ownership, preferredOwnership, complete} = shelfIndex(entries, arcs, numbers, index, preferred, goals);
  const matchesKind = kind => preferences.kind == null || preferences.kind === '' || Number(preferences.kind) === (kind ?? 0);
  const matchesBook = book => matchesKind(book.kind) && matchesPublication(book, preferences.classification);
  const arcNames = new Map(arcs.map(arc => [arc.id, arc.name]));
  const selectedArcKeys = new Set(reports.find(({arc}) => arc.id === arcId)?.slots.map(slot => slot.key));
  // A temporary format filter overrides the collection goal for this view only.
  const goal = preferences.collectionFormat ?? 'print';
  const selected = format != null ? {label:formats[format], matches:value => value === format} :
    goal === 'any' ? {label:'Any format', matches:value => formats[value] != null} :
    goal === 'printOrEbook' ? {label:'Print or e-book', matches:value => printFormat(value) || value === 2} :
    {label:'Print', matches:printFormat};
  const items = new Map();
  const owned = books.filter(({book}) => book.ownership === 0);
  const warnings = new Set();
  const inSeries = book => series == null || book.series === series;
  // Use the same numbered slot for all editions, wishes and arc matches.
  // The slot is in Pocket order. Only a verified UK mapping supplies a Titan number.
  function runPosition(key, run) {
    if (!key.startsWith(`number:${run}:`)) return null;
    if (uk && classicRun(run)) return numbers.titanByWork.get(key)?.number ?? null;
    return parseBookNumber(key.split(':')[2]);
  }
  function itemFor(key, title, kind = 0) {
    if (!items.has(key)) items.set(key, {key, title, series, isbn:'', kind, isbnIsReference:true, wishes:new Set(), candidates:new Set(), wishlistFormats:new Set(), gaps:new Map(), gapFormats:new Set()});
    return items.get(key);
  }
  function addGap(key, title, isbn, reason, context, allowedFormats, slot = key) {
    const item = itemFor(key, title);
    for (const edition of index.bySlot.get(slot) ?? []) {
      if (series == null || mainSeries(edition.metadata) === series) item.candidates.add(edition);
    }
    item.isbn ||= isbn;
    item.gaps.set(reason, context);
    if (allowedFormats?.length) {
      for (const value of allowedFormats.filter(selected.matches)) item.gapFormats.add(formats[value]);
    } else item.gapFormats.add(selected.label);
    return item;
  }
  // Explicit wishes are independent of the default goal, but still respect filters.
  for (const {book, key, number} of books) {
    if (book.ownership !== 1 || !inSeries(book) || !matchesBook(book) || (format != null && book.format !== format) || (arcId && !inArc(arcs, book, arcId))) continue;
    // A saved catalog edition stays editable until its owner changes or removes the wish.
    // A reference-only match, without an edition, is satisfied by the owned format.
    if (!book.editionId && ownership.get(key)?.individual.has(book.format)) continue;
    const item = itemFor(key, book.title, book.kind ?? 0);
    item.series ??= book.series;
    item.story ??= book;
    if (book.editionId) item.wishes.add(index.byId.get(book.editionId));
    item.wishlistFormats.add(formats[book.format]);
    const editionIsbn = arcIsbnKey(book.isbn);
    if (editionIsbn && item.isbnIsReference) {
      item.isbn = editionIsbn;
      item.isbnIsReference = false;
    } else item.isbn ||= number?.isbn ?? '';
  }
  function addNumberedGaps() {
    const startedSeries = new Set(owned.filter(({book, number}) => number && selected.matches(book.format)).map(({number}) => number.series));
    const seriesToCheck = series == null ? startedSeries : [series];
    for (const run of seriesToCheck) {
      const useTitan = uk && classicRun(run);
      const strict = preferences.preferredPublisherOnly && classicRun(run);
      const limit = suggestedNumberEnd(entries, run, catalog, preferences);
      if (useTitan && !limit) {
        warnings.add(`No verified Titan Books numbered run for ${seriesCodes.get(run)}.`);
        continue;
      }
      const start = series == null ? 1 : first, end = series == null ? limit : last;
      if (!Number.isInteger(start) || !Number.isInteger(end) || start < 1 || end < start || end > 1000) {
        if (!arcId) warnings.add('Numbered gaps omitted: choose a valid first and last number. Some series have no standard numbered run.');
        continue;
      }
      const started = startedSeries.has(run);
      const context = strict ? `Only ${publisher} editions count toward this run.` :
        started ? `You own other numbered ${seriesCodes.get(run)} books.` : `You selected the ${seriesCodes.get(run)} numbered range.`;
      for (let number = start; number <= end; number++) {
        const spine = numberKey(run, number);
        const novel = useTitan ? numbers.byTitanNumber.get(spine) : numbers.byNumber.get(spine);
        if (useTitan && !novel) continue;
        const key = useTitan ? numberKey(run, novel.pocketNumber) : spine;
        if (arcId && !selectedArcKeys.has(key)) continue;
        const held = ownership.get(key);
        const qualifying = strict ? preferredOwnership.get(key) ?? [] : held ? [...held.individual, ...held.omnibus] : [];
        if ([...qualifying].some(selected.matches)) continue;
        const label = `${seriesCodes.get(run)} #${number}`;
        const item = addGap(key, novel?.title ?? label + ' (title unknown)', novel?.isbn ?? '', 'Missing ' + label, context);
        item.series ??= run;
        if (classicRun(run)) item.numberedGap = true;
      }
    }
  }
  function addStoryGaps() {
    for (const {arc, slots, unmatched} of reports) {
      if ((series != null && !arc.series.includes(series)) || (arcId && arc.id !== arcId)) continue;
      const available = slots.filter(({part}) => !part.formats || part.formats.some(selected.matches));
      const started = available.some(slot => slot.owned.some(({book}) => selected.matches(book.format))) ||
        unmatched.some(({book}) => selected.matches(book.format));
      if (!arcId && startedArcsOnly && !started) continue;
      const context = started ? 'You started this arc.' : arcId ? 'You selected this arc.' : 'You included unstarted arcs.';
      for (const {part, key, isbn, owned, run} of available) {
        if (!includesSeries(arc, part, series) || owned.some(({book}) => selected.matches(book.format))) continue;
        // Comic editions do not occupy novel slots. Avoid recreating a hidden
        // comic as a reference-only gap if the part has no prose edition.
        const slot = arcKey(arc.id, part.number);
        if (!includeComics && index.comicParts.has(slot) && !index.bySlot.has(slot)) continue;
        const detail = part.label ?? `part ${part.number} of ${arc.parts.length}`;
        const item = addGap(key, part.title, isbn, `Missing ${arc.name} · ${detail}`, context, part.formats, slot);
        item.series ??= run;
        item.partSeries = part.series ?? arc.series;
        item.story ??= {storyArcId:arc.id, storyArcPart:part.number};
      }
    }
  }
  // Both indexes still resolve owned copies, wishes and goals when the
  // corresponding suggestions are switched off.
  if (includeNumberedGaps) addNumberedGaps();
  if (includeStoryGaps) addStoryGaps();
  // Goals supplement the guide without creating wishes or inventing titles
  // for formats that have no approved edition. Keep exact wishes first.
  for (const [key, {series:run, number, editions}] of complete) {
    const classic = number && classicRun(run);
    const strict = classic && preferences.preferredPublisherOnly;
    // A numbering preference alone must not hide catalog titles beyond
    // the verified UK run when collecting any publisher.
    if (number && (includeNumberedGaps || strict)) {
      const position = runPosition(key, run);
      if (!position || (includeNumberedGaps && series != null && (position < first || position > last))) continue;
    }
    const candidates = editions.filter(({metadata:m}) => (includeComics || !isComic(m)) && matchesBook(m) &&
      (!arcId || inArc(arcs, m, arcId)) && (!strict || preferred(m)));
    const held = ownership.get(key);
    const ownedFormats = strict ? [...(preferredOwnership.get(key) ?? [])] :
      held ? [...held.individual, ...held.omnibus] : [];
    if (ownedFormats.some(selected.matches) || !candidates.some(e => selected.matches(e.metadata.format))) continue;
    const book = candidates[0].metadata;
    const item = itemFor(key, book.title, book.kind ?? 0);
    item.series ??= run;
    if (classic) item.numberedGap = true;
    for (const edition of candidates) item.candidates.add(edition);
    if (!item.gaps.size) {
      item.gaps.set('Complete Series', `You’re collecting every title in ${seriesNames.get(run)}.`);
    }
    item.gapFormats.add(selected.label);
  }
  if (includeStoryGaps) for (const {arc, unmatched} of reports) {
    if ((series != null && !arc.series.includes(series)) || (arcId && arc.id !== arcId)) continue;
    const count = unmatched.filter(({book}) => inSeries(book) && selected.matches(book.format)).length;
    if (count) warnings.add(`${arc.name}: review ${count} unmatched owned titles.`);
  }
  const uncertain = !includeNumberedGaps || arcId ? 0 : owned.filter(({book, number}) => !number && inSeries(book) && (book.kind ?? 0) === 0 && selected.matches(book.format)).length;
  if (uncertain) warnings.add(`${uncertain} owned editions have no recognized series number. Review numbering; some may be unnumbered releases.`);
  const rows = [...items.values()].map(({key, title, series, partSeries, story, isbn, isbnIsReference, kind, numberedGap, wishlistFormats:wishes, gaps, gapFormats:targets, wishes:exact, candidates}) => {
    const wishlistFormats = formats.filter(label => wishes.has(label));
    const onWishlist = wishlistFormats.length > 0;
    // A narrower story-part requirement or a qualifying wish already conveys the goal.
    if (targets.size > 1) targets.delete(selected.label);
    const gapFormats = [...targets];
    const needed = new Set(wishlistFormats);
    for (const label of gapFormats) {
      if (format == null && label === selected.label && formats.some((name, value) => wishes.has(name) && selected.matches(value))) continue;
      needed.add(label);
    }
    const reasons = [...gaps].map(([gap, context]) => `${gap}. ${context}`);
    if (onWishlist) reasons.unshift(`On your wishlist (${wishlistFormats.join(', ')})`);
    const held = ownership.get(key);
    const ownedFormats = formats.flatMap((label, value) => held?.individual.has(value) ? [label] :
      held?.omnibus.has(value) ? [label + ' (omnibus)'] : []);
    const heldFormats = new Set([...(held?.individual ?? []), ...(held?.omnibus ?? [])]);
    let formatReason = '';
    if (heldFormats.size) {
      if (format != null && !heldFormats.has(format)) {
        formatReason = `No ${formats[format].toLowerCase()} copy in your collection.`;
      } else if (format == null && gaps.size && ![...heldFormats].some(selected.matches)) {
        formatReason = goal === 'printOrEbook' ? 'Your goal is a print copy or an e-book.' : 'Your goal is a print copy.';
      }
    }
    const strict = numberedGap && preferences.preferredPublisherOnly;
    const eligible = [...candidates].filter(e => (!strict || preferred(e.metadata)) && matchesBook(e.metadata));
    if (!onWishlist && !eligible.length) {
      const reference = key.startsWith('number:') ? {kind:0, publicationType:0, bookNumber:key.split(':')[2]} : {kind};
      if (candidates.size ? ![...candidates].some(e => matchesBook(e.metadata)) : !matchesBook(reference)) return null;
    }
    const choices = eligible.filter(e => !exact.has(e) && selected.matches(e.metadata.format) &&
      (targets.has(selected.label) || targets.has(formats[e.metadata.format])));
    // Never substitute an alternate edition for a specific wishlist ISBN.
    const order = numberedGap ? (a,b) => Number(preferred(b.metadata)) - Number(preferred(a.metadata)) || editionOrder(a,b) : editionOrder;
    const editions = [...exact, ...choices.sort(order)];
    const primary = editions[0] ?? (onWishlist ? undefined : eligible.sort(order)[0]);
    const group = guideSeries(series, primary, partSeries);
    if (editions.length) {
      title = editions[0].metadata.title;
      isbn = arcIsbnKey(editions[0].metadata.isbn) ?? '';
      isbnIsReference = false;
    } else if (primary) {
      // A title is still useful when the catalog has only other formats.
      title = primary.metadata.title;
      isbn = '';
    }
    const alt = numbers.titanByWork.get(key);
    const numbering = alt ? (uk
      ? `Titan Books #${alt.number} · Pocket Books #${alt.pocketNumber}`
      : `Pocket Books #${alt.pocketNumber} · Titan Books #${alt.number}`) : '';
    if (numberedGap && uk && isbnIsReference && format != null && format !== 0) isbn = '';
    // An exact wish or the only shoppable edition can come from the other
    // publisher. Retain a verified reference for the requested printing.
    const reference = uk ? alt : numbers.byNumber.get(key);
    const preferredISBN = numberedGap && editions.length && !preferred(editions[0].metadata) &&
      (format == null || format === 0) && reference?.isbn && reference.isbn !== isbn
      ? `${publisher} ISBN ${reference.isbn}` : '';
    const seriesNumber = runPosition(key, group.id);
    // The displayed edition controls the assignment. Only use the wish or
    // reference part when the card has no catalog edition.
    const source = primary?.metadata ?? story;
    const storyArcId = hasStoryArc(source?.storyArcId) ? source.storyArcId : null;
    const storyArcName = arcNames.get(storyArcId) ?? null;
    const storyArcPart = storyArcId ? source.storyArcPart ?? null : null;
    return {key, title, series:group, seriesNumber, storyArcId, storyArcName, storyArcPart,
      isbn, isbnIsReference, numbering, preferredISBN, kind, onWishlist, wishedEditionIds:[...exact].map(e => e.id), wishlistFormats, gapFormats, formats:[...needed], reasons, formatReason, ownedFormats, editions};
  });
  return {items:rows.filter(Boolean).sort((a,b) => Number(b.onWishlist) - Number(a.onWishlist) || a.title.localeCompare(b.title)), warnings:[...warnings]};
}

const checklistLine = item => [
  `☐ ${item.title}`, ...(item.numbering ? [item.numbering] : []), ...item.reasons, ...(item.formatReason ? [item.formatReason] : []), 'Look for: ' + item.formats.join(', '),
  ...(item.ownedFormats.length ? ['Already own: ' + item.ownedFormats.join(', ')] : []),
  ...(item.isbn ? [(item.isbnIsReference ? 'Reference ISBN ' : 'ISBN ') + item.isbn] : []),
  ...(item.preferredISBN ? [item.preferredISBN] : [])
].join(' · ');

export const shoppingList = report => guideSections(report.items).map(({name, items}) =>
  [`${name} (${items.length})`, ...items.map(checklistLine)].join('\n')).join('\n\n');
