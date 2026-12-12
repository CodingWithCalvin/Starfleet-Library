import {parseBookNumber, seriesCodes, formats, mainSeries, suggestedNumberEnd} from './catalog.js';
import {arcIsbnKey, isArcOmnibus, storyArcReport, inArc, includesSeries} from './story-arcs.js';
import {titleKey} from './cover-groups.js';
export function parseNumberedReference(tsv) {
  return tsv.trim().split(/\r?\n/).map(line => {
    const [series, number, title, isbn] = line.split('\t');
    if (!title || !arcIsbnKey(isbn) || !parseBookNumber(number) || !/^[0-8]$/.test(series)) throw new Error('Invalid numbered reference');
    return {series:Number(series), number:Number(number), title, isbn:arcIsbnKey(isbn)};
  });
}
const numberKey = (series, number) => `number:${series}:${number}`;
const printFormat = format => format === 0 || format === 1;

function numberedIndex(novels) {
  const byIsbn = new Map(), byNumber = new Map(), byTitle = new Map();
  for (const novel of novels) {
    byIsbn.set(novel.isbn, novel);
    byNumber.set(numberKey(novel.series, novel.number), novel);
    const title = novel.series + ':' + titleKey(novel.title);
    byTitle.set(title, byTitle.has(title) ? null : novel);
  }
  function lookup(book) {
    if ((book.kind ?? 0) !== 0) return null;
    const isbn = arcIsbnKey(book.isbn);
    if (byIsbn.has(isbn)) return byIsbn.get(isbn);
    const number = parseBookNumber(book.bookNumber);
    if (number != null) return byNumber.get(numberKey(book.series, number)) ??
      {series:book.series, number, title:book.title, isbn:isbn ?? ''};
    return byTitle.get(book.series + ':' + titleKey(book.title)) ?? null;
  }
  return {byIsbn, byNumber, lookup};
}

function shelfIndex(entries, arcs, numbers) {
  const normalized = entries.map(({book}) => ({book:{...book, series:mainSeries(book)}}));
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
      const number = (part.isbns || []).map(value => numbers.byIsbn.get(arcIsbnKey(value))).find(Boolean) ??
        numbers.lookup({title:part.title, series:(part.series ?? arc.series)[0]});
      const key = number ? numberKey(number.series, number.number) : `arc:${arc.id}:${part.number}`;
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
    const number = numbers.lookup(book) ?? slot?.number;
    const key = number ? numberKey(number.series, number.number) : slot?.key ??
      `title:${book.kind ?? 0}:${book.series}:${titleKey(book.title)}`;
    if (book.ownership === 0) recordOwned(key, book.format);
    return {book, key, number};
  });
  return {books, reports, ownership};
}

export function buyingGuide(entries, novels, arcs, series, format, first, last, physicalOnly = false, startedArcsOnly = true, arcId = '') {
  const numbers = numberedIndex(novels);
  const {books, reports, ownership} = shelfIndex(entries, arcs, numbers);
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
    if (!items.has(key)) items.set(key, {key, title, isbn:'', kind, isbnIsReference:true, wishlistFormats:new Set(), gaps:new Map(), gapFormats:new Set()});
    return items.get(key);
  }
  function addGap(key, title, isbn, reason, context, started, scope, allowedFormats) {
    const item = itemFor(key, title);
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
      const start = series == null ? 1 : first, end = series == null ? suggestedNumberEnd(entries, run) : last;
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
        addGap(key, part.title, isbn, `Missing ${arc.name} · ${detail}`, context, started, scope, part.formats);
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
  const rows = [...items.values()].map(({key, title, isbn, isbnIsReference, kind, wishlistFormats:wishes, gaps, gapFormats:targets}) => {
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
    return {key, title, isbn, isbnIsReference, kind, onWishlist, wishlistFormats, gapFormats, formats:[...needed], reasons, formatReason, ownedFormats};
  });
  return {items:rows.sort((a,b) => Number(b.onWishlist) - Number(a.onWishlist) || a.title.localeCompare(b.title)), warnings:[...warnings]};
}

export const shoppingList = report => report.items.map(item => [
  `☐ ${item.title}`, ...item.reasons, ...(item.formatReason ? [item.formatReason] : []), 'Look for: ' + item.formats.join(', '),
  ...(item.ownedFormats.length ? ['Already own: ' + item.ownedFormats.join(', ')] : []),
  ...(item.isbn ? [(item.isbnIsReference ? 'Reference ISBN ' : 'ISBN ') + item.isbn] : [])
].join(' · ')).join('\n');
