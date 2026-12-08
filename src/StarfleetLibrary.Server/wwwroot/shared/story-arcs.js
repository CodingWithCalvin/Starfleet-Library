import {mainSeries} from './series.js';
const words = ['', 'one', 'two', 'three', 'four', 'five', 'six', 'seven', 'eight', 'nine'];
const roman = ['', 'i', 'ii', 'iii', 'iv', 'v', 'vi', 'vii', 'viii', 'ix'];
const key = value => value.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().replace(/[^a-z0-9]+/g, ' ').trim()
  .replace(/^(?:star trek\s+)?(?:(?:the\s+)?(?:next generation|original series)|deep space (?:nine|9)|voyager|enterprise)\s+/, '').replace(/^star trek\s+/, '').replace(/^the\s+/, '');
export function arcIsbnKey(value) {
  let isbn = String(value ?? '').replace(/[\s-]/g, '').toUpperCase();
  if (/^[0-9]{9}[0-9X]$/.test(isbn)) {
    if ([...isbn].reduce((sum, digit, i) => sum + (10 - i) * (digit === 'X' ? 10 : Number(digit)), 0) % 11) return null;
    isbn = '978' + isbn.slice(0, 9);
    isbn += (10 - [...isbn].reduce((sum, digit, i) => sum + Number(digit) * (i % 2 ? 3 : 1), 0) % 10) % 10;
  }
  return /^97[89][0-9]{10}$/.test(isbn) && [...isbn].reduce((sum, digit, i) => sum + Number(digit) * (i % 2 ? 3 : 1), 0) % 10 === 0 ? isbn : null;
}
export const partLabel = part => part.label ?? `Part ${part.number}`;
export const includesSeries = (arc, part, series) => series == null || (part.series ?? arc.series).includes(series);
const omnibusTitleMatches = (arc, book) => arc.series.includes(mainSeries(book)) && arc.omnibusTitles.some(title => key(title) === key(book.title));
export function isArcOmnibus(arc, book, reference = [arc]) {
  if ((book.kind ?? 0) !== 0) return false;
  if (book.storyArcId && (book.storyArcId !== arc.id || book.storyArcPart != null))
    return book.storyArcId === arc.id && book.storyArcPart === 0;
  const isbn = arcIsbnKey(book.isbn);
  const known = isbn && knownIsbn(reference, isbn);
  return known ? known.arc === arc.id && known.part === 0 : omnibusTitleMatches(arc, book);
}
const titleIndexes = new WeakMap();
const isbnIndexes = new WeakMap();
function knownIsbn(reference, isbn) {
  if (!isbnIndexes.has(reference)) {
    const index = new Map();
    for (const arc of reference) {
      for (const part of arc.parts) for (const value of part.isbns) index.set(arcIsbnKey(value), {arc:arc.id, part:part.number});
      for (const value of arc.omnibusIsbns) index.set(arcIsbnKey(value), {arc:arc.id, part:0});
    }
    isbnIndexes.set(reference, index);
  }
  return isbnIndexes.get(reference).get(isbn);
}
function titleMatches(arc, part, title) {
  if (!titleIndexes.has(arc)) titleIndexes.set(arc, new Map());
  const index = titleIndexes.get(arc);
  if (!index.has(part.number)) {
    const titles = [part.title, `${arc.name} ${part.title}`, `${part.title} ${arc.name}`, ...part.aliases];
    for (const number of [String(part.number), words[part.number], roman[part.number]].filter(Boolean)) for (const label of ['', 'book ', 'part '])
      titles.push(`${arc.name} ${label}${number} ${part.title}`, `${arc.name} ${part.title} ${label}${number}`, `${part.title} ${arc.name} ${label}${number}`);
    index.set(part.number, new Set(titles.map(key)));
  }
  return index.get(part.number).has(title);
}
export function arcMatches(reference, arc, part, book) {
  if ((book.kind ?? 0) !== 0) return false;
  if (book.storyArcId) {
    if (book.storyArcId !== arc.id) return false;
    if (book.storyArcPart != null) return book.storyArcPart === 0 || book.storyArcPart === part.number;
  }
  const isbn = arcIsbnKey(book.isbn);
  if (isbn) {
    const known = knownIsbn(reference, isbn);
    if (known) return known.arc === arc.id && (known.part === 0 || known.part === part.number);
  }
  if (omnibusTitleMatches(arc, book)) return true;
  if (!book.storyArcId && !includesSeries(arc, part, mainSeries(book)) && mainSeries(book) !== 7) return false;
  const title = key(book.title);
  return titleMatches(arc, part, title) && (mainSeries(book) !== 7 || reference.flatMap(set => set.parts.filter(p => titleMatches(set, p, title))).length === 1);
}
const arcNames = new WeakMap();
const memberships = new WeakMap();
export function inArc(reference, book, arcId) {
  const signature = JSON.stringify([book.title, book.isbn, book.series, book.kind, book.storyArcId, book.storyArcPart]);
  let cached = memberships.get(book);
  if (!cached || cached.reference !== reference || cached.signature !== signature) {
    let ids = book.storyArcId ? [book.storyArcId] : reference.filter(arc => arc.parts.some(part => arcMatches(reference, arc, part, book))).map(arc => arc.id);
    if (!ids.length && (book.kind ?? 0) === 0) {
      const title = ' ' + key(book.title) + ' ', series = mainSeries(book);
      if (!arcNames.has(reference)) arcNames.set(reference, reference.map(arc => ({arc, name:' ' + key(arc.name) + ' '})));
      const named = arcNames.get(reference).filter(match => title.includes(match.name));
      // A longer arc name identifies the title even when its catalog series is incorrect.
      ids = named.filter(({arc, name}) => arc.series.includes(series) &&
        !named.some(other => other.name !== name && other.name.includes(name))).map(({arc}) => arc.id);
    }
    cached = {reference, signature, ids:new Set(ids)}; memberships.set(book, cached);
  }
  return cached.ids.has(arcId);
}
export function arcLabel(reference, book) {
  return reference.filter(arc => inArc(reference, book, arc.id)).map(arc => {
    if (isArcOmnibus(arc, book, reference)) return arc.name + ' · Omnibus';
    const parts = arc.parts.filter(part => arcMatches(reference, arc, part, book));
    return parts.length === 1 ? arc.name + ' · ' + partLabel(parts[0]) : arc.name;
  }).join(' · ');
}
export function storyArcReport(entries, reference, arc, format, physicalOnly = false, series = null) {
  const inFormat = ({book}) => (format == null || book.format === format) && (!physicalOnly || book.format === 0 || book.format === 1);
  const slots = arc.parts.filter(part => includesSeries(arc, part, series) && (!part.formats || (physicalOnly ? part.formats.some(f => f === 0 || f === 1) : format == null || part.formats.includes(format)))).map(part => {
    const matches = entries.filter(({book}) => arcMatches(reference, arc, part, book));
    const owned = matches.filter(entry => entry.book.ownership === 0 && inFormat(entry));
    const wishlist = matches.filter(entry => entry.book.ownership === 1 && inFormat(entry));
    const otherFormats = matches.filter(entry => entry.book.ownership === 0 && !inFormat(entry));
    return {part, owned, wishlist, otherFormats, missing: !owned.length, status: owned.length ? owned.every(({book}) => isArcOmnibus(arc, book, reference)) ? 'Owned via omnibus' : 'Owned' : wishlist.length ? 'On wishlist' : 'Missing'};
  });
  const unmatched = entries.filter(entry => (entry.book.kind ?? 0) === 0 && entry.book.ownership === 0 && inFormat(entry) && (series == null || mainSeries(entry.book) === series) && inArc(reference, entry.book, arc.id) && !arc.parts.some(part => arcMatches(reference, arc, part, entry.book)));
  return {arc, slots, unmatched, ownedCount: slots.filter(slot => !slot.missing).length};
}
