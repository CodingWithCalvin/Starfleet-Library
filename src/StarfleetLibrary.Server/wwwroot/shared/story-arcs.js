import {mainSeries} from './series.js';
export function arcIsbnKey(value) {
  let isbn = String(value ?? '').replace(/[\s-]/g, '').toUpperCase();
  if (/^[0-9]{9}[0-9X]$/.test(isbn)) {
    if ([...isbn].reduce((sum, digit, i) => sum + (10 - i) * (digit === 'X' ? 10 : Number(digit)), 0) % 11) return null;
    isbn = '978' + isbn.slice(0, 9);
    isbn += (10 - [...isbn].reduce((sum, digit, i) => sum + Number(digit) * (i % 2 ? 3 : 1), 0) % 10) % 10;
  }
  return /^97[89][0-9]{10}$/.test(isbn) && [...isbn].reduce((sum, digit, i) => sum + Number(digit) * (i % 2 ? 3 : 1), 0) % 10 === 0 ? isbn : null;
}
export const hasStoryArc = id => !!id && id !== 'none' && id !== 'auto';
export const partLabel = part => part.label ?? `Part ${part.number}`;
export const includesSeries = (arc, part, series) => series == null || (part.series ?? arc.series).includes(series);
export function isArcOmnibus(arc, book) {
  return (book.kind ?? 0) === 0 && book.storyArcId === arc.id && book.storyArcPart === 0;
}
export function arcMatches(reference, arc, part, book) {
  return (book.kind ?? 0) === 0 && book.storyArcId === arc.id && (book.storyArcPart === part.number || book.storyArcPart === 0);
}
export function inArc(reference, book, arcId) {
  return book.storyArcId === arcId && reference.some(arc => arc.id === arcId);
}
export function arcLabel(reference, book) {
  const arc = reference.find(arc => arc.id === book.storyArcId);
  if (!arc) return '';
  if (isArcOmnibus(arc, book)) return arc.name + ' · Omnibus';
  const part = arc.parts.find(part => arcMatches(reference, arc, part, book));
  return part ? arc.name + ' · ' + partLabel(part) : arc.name;
}
export function storyArcReport(entries, reference, arc, format, physicalOnly = false, series = null) {
  const inFormat = ({book}) => (format == null || book.format === format) && (!physicalOnly || book.format === 0 || book.format === 1);
  const slots = arc.parts.filter(part => includesSeries(arc, part, series) && (!part.formats || (physicalOnly ? part.formats.some(f => f === 0 || f === 1) : format == null || part.formats.includes(format)))).map(part => {
    const matches = entries.filter(({book}) => arcMatches(reference, arc, part, book));
    const owned = matches.filter(entry => entry.book.ownership === 0 && inFormat(entry));
    const wishlist = matches.filter(entry => entry.book.ownership === 1 && inFormat(entry));
    const otherFormats = matches.filter(entry => entry.book.ownership === 0 && !inFormat(entry));
    return {part, owned, wishlist, otherFormats, missing: !owned.length, status: owned.length ? owned.every(({book}) => isArcOmnibus(arc, book)) ? 'Owned via omnibus' : 'Owned' : wishlist.length ? 'On wishlist' : 'Missing'};
  });
  const unmatched = entries.filter(entry => (entry.book.kind ?? 0) === 0 && entry.book.ownership === 0 && inFormat(entry) && (series == null || mainSeries(entry.book) === series) && inArc(reference, entry.book, arc.id) && !arc.parts.some(part => arcMatches(reference, arc, part, entry.book)));
  return {arc, slots, unmatched, ownedCount: slots.filter(slot => !slot.missing).length};
}
