import {seriesNames, seriesCodes, mainSeries} from './series.js';
import {hasStoryArc, inArc, arcLabel, arcIsbnKey} from './story-arcs.js';
export {seriesNames, seriesCodes, mainSeries};
export const formats = ['Paperback', 'Hardcover', 'E-book', 'Audiobook'];
export const readingStates = ['Unread', 'Reading', 'Finished'];
export function parseBookNumber(value) {
  const text = String(value ?? '').trim().replace(/^#\s*/, '');
  const number = Number(text);
  return /^[0-9]+$/.test(text) && Number.isInteger(number) && number >= 1 && number <= 1000 ? number : null;
}
export const publicationTypes = ['Novel','Comic','Reference book','Technical manual','Guide','Other licensed publication',
  'Episode novelization','Film novelization','Omnibus','Anthology','Original novel','Novella','Short story collection','Short story'];
const novelTypes = new Set([0,6,7,10]);
export const supportsRelaunch = type => novelTypes.has(type) || [8,9,11,12,13].includes(type);
export const publicationChoices = [
  ...publicationTypes.map((label,id) => [String(id),id === 0 ? 'Novel (unspecified)' : label]),
  ['novels','All novels'],['numbered','Numbered novels'],['young-adult','Young adult'],['relaunch','Relaunch']
];

function publicationType(book) {
  return book.publicationType ?? (book.kind === 1 ? 1 : null);
}
function omnibus(book) {
  return book.publicationType === 8 || (hasStoryArc(book.storyArcId) && book.storyArcPart === 0);
}
function numberedNovel(book) {
  return novelTypes.has(publicationType(book)) && !omnibus(book) && parseBookNumber(book.bookNumber) !== null;
}
export function matchesPublication(book, choice) {
  if (!choice) return true;
  const type = publicationType(book);
  switch (choice) {
    case 'novels': return novelTypes.has(type) && !omnibus(book);
    case 'numbered': return numberedNovel(book);
    case 'young-adult': return book.isYoungAdult === true;
    case 'relaunch': return book.isRelaunch === true;
    case '8': return omnibus(book);
    case '0': return type === 0 && !omnibus(book);
    default: return type !== null && String(type) === choice;
  }
}
export function publicationLabel(book) {
  const type = publicationType(book);
  let base = publicationTypes[type] || '';
  if (omnibus(book)) base = base && type !== 0 && type !== 8 ? base + ' omnibus' : 'Omnibus';
  if (numberedNovel(book)) base = 'Numbered ' + base.toLowerCase();
  if (book.isYoungAdult) base = base ? 'Young adult ' + base.toLowerCase() : 'Young adult';
  return [base,book.isRelaunch && 'Relaunch'].filter(Boolean).join(' · ');
}
function searchPublication(book, matches) {
  const label = publicationLabel(book);
  return matches(label) || (book.isYoungAdult && matches(label.replace('Young adult','YA'))) ||
    (numberedNovel(book) && matches('Numbered novel'));
}
export function suggestedNumberEnd(entries, series) {
  return Math.max([97, 63, 27, 21][series] ?? 0, ...entries.filter(({book}) => mainSeries(book) === series && (book.kind ?? 0) === 0).map(({book}) => parseBookNumber(book.bookNumber) ?? 0));
}
export function numberedReport(entries, series, format, first, last, physicalOnly = false, arcId = '', arcs = [], novels = []) {
  if (series == null) throw new RangeError('Choose a main series to review its numbered run.');
  if (!Number.isInteger(first) || !Number.isInteger(last) || first < 1 || last < first || last > 1000) throw new RangeError('Choose a whole-number range between 1 and 1000.');
  const selected = entries.filter(({book}) => mainSeries(book) === series && (book.kind ?? 0) === 0 && (!arcId || inArc(arcs, book, arcId)));
  const inFormat = ({book}) => (format == null || book.format === format) && (!physicalOnly || book.format === 0 || book.format === 1);
  const owned = selected.filter(entry => entry.book.ownership === 0 && inFormat(entry));
  const referenceParts = arcs.find(arc => arc.id === arcId)?.parts ?? [];
  const referenceIsbns = new Set(referenceParts.flatMap(part => (part.isbns || []).map(arcIsbnKey)));
  const arcNumbers = new Set(novels.filter(n => n.series === series && referenceIsbns.has(arcIsbnKey(n.isbn))).map(n => n.number));
  const slots = Array.from({length: last - first + 1}, (_, index) => {
    const number = first + index;
    const matches = selected.filter(({book}) => parseBookNumber(book.bookNumber) === number);
    const copies = matches.filter(entry => entry.book.ownership === 0 && inFormat(entry));
    const wishlist = matches.filter(entry => entry.book.ownership === 1 && inFormat(entry));
    const otherFormats = matches.filter(entry => entry.book.ownership === 0 && !inFormat(entry));
    return {number, owned: copies, wishlist, otherFormats, missing: copies.length === 0, status: copies.length ? 'Owned' : wishlist.length ? 'On wishlist' : 'Missing'};
  });
  return {slots: slots.filter(slot => !arcId || selected.some(({book}) => parseBookNumber(book.bookNumber) === slot.number) || arcNumbers.has(slot.number)), needsNumber: owned.filter(({book}) => parseBookNumber(book.bookNumber) == null), outsideRange: owned.filter(({book}) => {const number = parseBookNumber(book.bookNumber); return number != null && (number < first || number > last);})};
}
export const catalogLabel = book => [book.kind === 1 ? 'COMIC' : '', seriesCodes.get(mainSeries(book)) ?? 'OTHER'].filter(Boolean).join(' · ');
const collator = new Intl.Collator(undefined, {numeric: true, sensitivity: 'base'});
export const compareLabels = collator.compare;
const searchKey = value => String(value ?? '').normalize('NFKD').toLowerCase().replace(/[^\p{L}\p{N}]/gu, '');
export function bookSearch(query) {
  const text = String(query ?? '').trim();
  if (!text) return () => true;
  const key = searchKey(text);
  return value => key.length > 0 && searchKey(value).includes(key);
}
export {groupCovers, sameCoverGroup, sameCoverTitle} from './cover-groups.js';
export function filterBooks(entries, filters, arcs = []) {
  const matches = bookSearch(filters.search);
  const isbn = arcIsbnKey(filters.search);
  const results = entries.filter(({book}) => book && book.ownership === filters.ownership &&
    (filters.series === '' || mainSeries(book) === Number(filters.series)) &&
    (!filters.author || book.authorIds?.includes(filters.author)) &&
    (!filters.arc || inArc(arcs, book, filters.arc)) &&
    (filters.format === '' || book.format === Number(filters.format)) &&
    (filters.kind === '' || (book.kind ?? 0) === Number(filters.kind)) &&
    matchesPublication(book,filters.classification) &&
    (filters.reading === '' || book.readingStatus === Number(filters.reading)) &&
    (matches(book.title) || matches(book.authors) || matches(book.isbn) || matches(book.isbn13) || matches(book.publisherIdentifier) ||
      (isbn && isbn === (book.isbn13 || arcIsbnKey(book.isbn))) || matches(book.bookNumber) ||
      matches(seriesNames.get(mainSeries(book))) || matches(catalogLabel(book)) || searchPublication(book,matches) || matches(arcLabel(arcs, book))));
  return results.sort((a, b) => {
    let order = 0;
    if (filters.sort === 'newest') order = (Date.parse(b.book.addedAt) || 0) - (Date.parse(a.book.addedAt) || 0);
    if (filters.sort === 'author') order = collator.compare(a.book.authors, b.book.authors);
    if (filters.sort === 'series') order = collator.compare(seriesNames.get(mainSeries(a.book)), seriesNames.get(mainSeries(b.book))) || collator.compare(a.book.bookNumber, b.book.bookNumber);
    return order || collator.compare(a.book.title, b.book.title) || (a.book.format - b.book.format) || collator.compare(a.id, b.id);
  });
}
