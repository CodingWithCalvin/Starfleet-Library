import {parseBookNumber, seriesCodes, formats, mainSeries, matchesPublication, suggestedNumberEnd as referenceEnd} from './catalog.js';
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
const individualBook = b => (b.kind ?? 0) === 0 && b.publicationType !== 8 && b.storyArcPart !== 0;
const novelBook = b => individualBook(b) && (b.publicationType == null || matchesPublication(b, 'novels'));
const editionOrder = (a,b) => a.metadata.format - b.metadata.format ||
  Number(!a.metadata.coverAssetId) - Number(!b.metadata.coverAssetId) || a.id.localeCompare(b.id);

// The four classic numbered runs use Pocket Books. A reprint's spine number
// belongs to its publisher, even when it happens to match a Pocket number.
export const usesPocketNumbers = series => [0,1,2,3].includes(series);
const pocket = book => /^pocket books$/i.test(book.publisher?.trim() ?? '');
const localNumber = (book, series = book.series) => usesPocketNumbers(series) && !!book.publisher?.trim() && !pocket(book);
const pocketOrder = (a,b) => Number(pocket(b.metadata)) - Number(pocket(a.metadata)) || editionOrder(a,b);

export function suggestedNumberEnd(entries, series, catalog = []) {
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

function numberedIndex(novels) {
  const byIsbn = new Map(), byNumber = new Map(), byTitle = new Map(), authors = new Map();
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
  function registerPocket(book, novel) {
    if (!novel || !usesPocketNumbers(novel.series) || !pocket(book)) return;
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
  return {byIsbn, byNumber, direct, registerPocket, matchTitle};
}

// Only approved edition IDs may become shopping links. A reference can describe a
// missing slot while an edition awaits review, but cannot supply an actionable ID.
function catalogIndex(catalog, entries, numbers) {
  const byId = new Map(), byIsbn = new Map(), bySlot = new Map();
  const workNumbers = new Map(), workParts = new Map(), arcNumbers = new Map();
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
  return {byId, bySlot, arcNumbers, numberFor, normalize};
}

function shelfIndex(entries, arcs, numbers, index) {
  // Existing copies still count as owned after withdrawal, but a retired
  // wishlist edition must not become a shopping recommendation.
  const normalized = entries.filter(({book, edition}) =>
    book.ownership !== 1 || !edition || approved(edition)).map(index.normalize);
  const membership = new Map();
  const ownership = new Map();
  function recordOwned(key, format, omnibus = false) {
    if (!ownership.has(key)) ownership.set(key, {individual:new Set(), omnibus:new Set()});
    ownership.get(key)[omnibus ? 'omnibus' : 'individual'].add(format);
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
        if (book.ownership === 0) recordOwned(key, book.format, omnibus);
      }
      return {part, key, isbn, owned};
    });
    return {arc, slots, unmatched:report.unmatched};
  });
  const books = normalized.map(({book}) => {
    const slot = membership.get(book);
    const number = index.numberFor(book) ?? slot?.number;
    const key = number ? numberKey(number.series, number.number) : slot?.key ??
      (book.workId ? 'work:' + book.workId : `title:${book.kind ?? 0}:${book.series}:${titleKey(book.title)}`);
    if (book.ownership === 0) recordOwned(key, book.format);
    return {book, key, number};
  });
  return {books, reports, ownership};
}

export function buyingGuide(entries, novels, arcs, series, format, first, last, physicalOnly = false, startedArcsOnly = true, arcId = '', catalog = []) {
  const numbers = numberedIndex(novels);
  const index = catalogIndex(catalog, entries, numbers);
  const {books, reports, ownership} = shelfIndex(entries, arcs, numbers, index);
  const selectedArcKeys = new Set(reports.find(({arc}) => arc.id === arcId)?.slots.map(slot => slot.key));
  const print = {label:'Print', matches:printFormat};
  const any = {label:'Any format', matches:() => true};
  const selected = format != null ? {label:formats[format], matches:value => value === format} : physicalOnly ? print : any;
  // Broadening the list retains print runs and also finds runs begun in any format.
  const scopes = selected === any ? [print, any] : [selected];
  const items = new Map();
  const warnings = new Set();
  const inSeries = book => series == null || book.series === series;
  function itemFor(key, title, kind = 0) {
    if (!items.has(key)) items.set(key, {key, title, isbn:'', kind, isbnIsReference:true, wishes:new Set(), candidates:new Set(), wishlistFormats:new Set(), gaps:new Map(), gapFormats:new Set()});
    return items.get(key);
  }
  function addGap(key, title, isbn, reason, context, started, scope, allowedFormats, slot = key) {
    const item = itemFor(key, title);
    for (const edition of index.bySlot.get(slot) ?? []) {
      if (series == null || mainSeries(edition.metadata) === series) item.candidates.add(edition);
    }
    item.isbn ||= isbn;
    // Print and all-format runs can identify the same gap. Prefer the scope where the member owns a book.
    if (started || !item.gaps.has(reason)) item.gaps.set(reason, context);
    if (allowedFormats?.length) {
      for (const value of allowedFormats.filter(scope.matches)) item.gapFormats.add(formats[value]);
    } else item.gapFormats.add(scope.label);
  }
  for (const {book, key, number} of books) {
    if (book.ownership !== 1 || !inSeries(book) || !selected.matches(book.format) || (arcId && !inArc(arcs, book, arcId))) continue;
    // An explicit wish is for that individual edition/format, even when its contents are in a collected omnibus.
    if (ownership.get(key)?.individual.has(book.format)) continue;
    const item = itemFor(key, book.title, book.kind ?? 0);
    if (book.editionId) item.wishes.add(index.byId.get(book.editionId));
    item.wishlistFormats.add(formats[book.format]);
    const editionIsbn = arcIsbnKey(book.isbn);
    if (editionIsbn && item.isbnIsReference) {
      item.isbn = editionIsbn;
      item.isbnIsReference = false;
    } else item.isbn ||= number?.isbn ?? '';
  }
  const owned = books.filter(({book}) => book.ownership === 0);
  for (const scope of scopes) {
    const startedSeries = new Set(owned.filter(({book, number}) => number && scope.matches(book.format)).map(({number}) => number.series));
    const seriesToCheck = series == null ? startedSeries : [series];
    for (const run of seriesToCheck) {
      const start = series == null ? 1 : first, end = series == null ? suggestedNumberEnd(entries, run, catalog) : last;
      if (!Number.isInteger(start) || !Number.isInteger(end) || start < 1 || end < start || end > 1000) {
        if (!arcId) warnings.add('Numbered gaps omitted: choose a valid first and last number. Some series have no standard numbered run.');
        continue;
      }
      const started = startedSeries.has(run);
      const context = started ? `You own other numbered ${seriesCodes.get(run)} books.` : `You selected the ${seriesCodes.get(run)} numbered range.`;
      for (let number = start; number <= end; number++) {
        const key = numberKey(run, number);
        const novel = numbers.byNumber.get(key);
        if (arcId && !selectedArcKeys.has(key)) continue;
        const held = ownership.get(key);
        if (held && [...held.individual, ...held.omnibus].some(scope.matches)) continue;
        const label = `${seriesCodes.get(run)} #${number}`;
        addGap(key, novel?.title ?? label + ' (title unknown)', novel?.isbn ?? '', 'Missing ' + label, context, started, scope);
      }
    }
    for (const {arc, slots, unmatched} of reports) {
      if ((series != null && !arc.series.includes(series)) || (arcId && arc.id !== arcId)) continue;
      const available = slots.filter(({part}) => !part.formats || part.formats.some(scope.matches));
      const started = available.some(slot => slot.owned.some(({book}) => scope.matches(book.format))) ||
        unmatched.some(({book}) => scope.matches(book.format));
      if (!arcId && startedArcsOnly && !started) continue;
      const context = started ? 'You started this arc.' : arcId ? 'You selected this arc.' : 'You included unstarted arcs.';
      for (const {part, key, isbn, owned} of available) {
        if (!includesSeries(arc, part, series) || owned.some(({book}) => scope.matches(book.format))) continue;
        const detail = part.label ?? `part ${part.number} of ${arc.parts.length}`;
        addGap(key, part.title, isbn, `Missing ${arc.name} · ${detail}`, context, started, scope, part.formats, arcKey(arc.id, part.number));
      }
    }
  }
  for (const {arc, unmatched} of reports) {
    if ((series != null && !arc.series.includes(series)) || (arcId && arc.id !== arcId)) continue;
    const count = unmatched.filter(({book}) => inSeries(book) && selected.matches(book.format)).length;
    if (count) warnings.add(`${arc.name}: review ${count} unmatched owned titles.`);
  }
  const uncertain = arcId ? 0 : owned.filter(({book, number}) => !number && inSeries(book) && (book.kind ?? 0) === 0 && selected.matches(book.format)).length;
  if (uncertain) warnings.add(`${uncertain} owned editions have no recognized series number. Review numbering; some may be unnumbered releases.`);
  const rows = [...items.values()].map(({key, title, isbn, isbnIsReference, kind, wishlistFormats:wishes, gaps, gapFormats:targets, wishes:exact, candidates}) => {
    const wishlistFormats = formats.filter(label => wishes.has(label));
    const onWishlist = wishlistFormats.length > 0;
    if (targets.size > 1) targets.delete(any.label);
    const gapFormats = [...targets];
    const needed = new Set([...wishlistFormats, ...gapFormats]);
    if (needed.size > 1) needed.delete(any.label);
    if (wishlistFormats.some(label => label === formats[0] || label === formats[1])) needed.delete(print.label);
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
      } else if (format == null && ![...heldFormats].some(printFormat)) {
        if (physicalOnly) formatReason = 'Print editions only is on. You have no print copy.';
        else if (gapFormats.some(label => [print.label, formats[0], formats[1]].includes(label))) {
          formatReason = 'Missing a print copy for this run.';
        }
      }
    }
    const choices = [...candidates].filter(e => !exact.has(e) &&
      (targets.has(any.label) || targets.has(formats[e.metadata.format]) || (targets.has(print.label) && printFormat(e.metadata.format))));
    // Never substitute an alternate edition for a specific wishlist ISBN.
    const pocketRun = key.startsWith('number:') && usesPocketNumbers(Number(key.split(':')[1]));
    const order = pocketRun ? pocketOrder : editionOrder;
    const editions = [...exact, ...choices.sort(order)];
    if (editions.length) {
      title = editions[0].metadata.title;
      isbn = arcIsbnKey(editions[0].metadata.isbn) ?? '';
      isbnIsReference = false;
    } else if (candidates.size && !onWishlist) {
      // A title is still useful when the catalog has only other formats.
      title = [...candidates].sort(order)[0].metadata.title;
      isbn = '';
    }
    return {key, title, isbn, isbnIsReference, kind, onWishlist, wishlistFormats, gapFormats, formats:[...needed], reasons, formatReason, ownedFormats, editions};
  });
  return {items:rows.sort((a,b) => Number(b.onWishlist) - Number(a.onWishlist) || a.title.localeCompare(b.title)), warnings:[...warnings]};
}

export const shoppingList = report => report.items.map(item => [
  `☐ ${item.title}`, ...item.reasons, ...(item.formatReason ? [item.formatReason] : []), 'Look for: ' + item.formats.join(', '),
  ...(item.ownedFormats.length ? ['Already own: ' + item.ownedFormats.join(', ')] : []),
  ...(item.isbn ? [(item.isbnIsReference ? 'Reference ISBN ' : 'ISBN ') + item.isbn] : [])
].join(' · ')).join('\n');
