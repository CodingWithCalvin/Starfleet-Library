import {parseBookNumber, seriesCodes, formats, mainSeries, suggestedNumberEnd} from './catalog.js';
import {arcIsbnKey, arcMatches, isArcOmnibus, storyArcReport, inArc} from './story-arcs.js';
import {titleKey} from './cover-groups.js';
export function parseNumberedReference(tsv) {
  return tsv.trim().split(/\r?\n/).map(line => {
    const [series, number, title, isbn] = line.split('\t');
    if (!title || !arcIsbnKey(isbn) || !parseBookNumber(number) || !/^[0-8]$/.test(series)) throw new Error('Invalid numbered reference');
    return {series:Number(series), number:Number(number), title, isbn:arcIsbnKey(isbn)};
  });
}
export function buyingGuide(entries, novels, arcs, series, format, first, last, physicalOnly = false, startedArcsOnly = true, arcId = '') {
  const books = entries.map(entry => ({...entry.book, series:mainSeries(entry.book)}));
  const inFormat = b => (format == null || b.format === format) && (!physicalOnly || b.format === 0 || b.format === 1);
  const findIsbn = isbn => { const key = arcIsbnKey(isbn); return key ? novels.find(n => n.isbn === key) : undefined; };
  const identifyNumber = book => {
    if ((book.kind ?? 0) !== 0) return null;
    const known = findIsbn(book.isbn); if (known) return known;
    const number = parseBookNumber(book.bookNumber);
    if (number != null) return novels.find(n => n.series === book.series && n.number === number) ?? {series:book.series, number, title:book.title, isbn:arcIsbnKey(book.isbn) ?? ''};
    const exact = novels.filter(n => n.series === book.series && titleKey(n.title) === titleKey(book.title));
    if (exact.length === 1) return exact[0];
    for (const arc of arcs) {
      if (isArcOmnibus(arc, book)) continue;
      for (const part of arc.parts.filter(p => arcMatches(arcs, arc, p, book)))
        for (const isbn of part.isbns) { const match = findIsbn(isbn); if (match) return match; }
    }
    return null;
  };
  const identity = book => {
    const n = identifyNumber(book); if (n) return `number:${n.series}:${n.number}`;
    for (const arc of arcs) {
      if (isArcOmnibus(arc, book)) continue;
      for (const part of arc.parts) if (arcMatches(arcs, arc, part, book)) return `arc:${arc.id}:${part.number}`;
    }
    return `title:${book.kind ?? 0}:${book.series}:${titleKey(book.title)}`;
  };
  const identities = new Map(books.map(b => [b, identity(b)]));
  const keyOf = b => identities.get(b) ?? identity(b);
  const owned = books.filter(b => b.ownership === 0), items = new Map(), warnings = [];
  const covered = new Set(owned.filter(inFormat).map(keyOf));
  for (const arc of arcs) for (const part of arc.parts.filter(p => owned.some(b => inFormat(b) && arcMatches(arcs,arc,p,b))))
    for (const isbn of part.isbns) { const n = findIsbn(isbn); if (n) covered.add(`number:${n.series}:${n.number}`); }
  const selectedFormat = physicalOnly ? 'Print' : formats[format] ?? 'Any format';
  const add = (key, title, isbn, reason, formatLabel, onWishlist = false) => {
    const old = items.get(key);
    if (old) { if (!old.onWishlist) old.title = title; old.reasons = [...new Set([...old.reasons, reason])]; old.formats = [...new Set([...old.formats, formatLabel])]; old.onWishlist ||= onWishlist; old.isbn ||= isbn; }
    else items.set(key, {key, title, isbn, reasons:[reason], formats:[formatLabel], onWishlist});
  };
  for (const book of books.filter(b => (series == null || b.series === series) && (!arcId || inArc(arcs, b, arcId)) && b.ownership === 1 && inFormat(b))) {
    const key = keyOf(book);
    if (owned.some(b => b.format === book.format && keyOf(b) === key)) continue;
    const number = identifyNumber(book);
    add(key, book.title, arcIsbnKey(book.isbn) ?? '', book.kind === 1 ? 'Wishlist · COMIC' : 'Wishlist', formats[book.format], true);
    if (number) add(key, book.title, number.isbn, `${seriesCodes[number.series]} #${number.number}`, formats[book.format]);
  }
  const numberedSeries = series == null ? [...new Set(owned.filter(inFormat).map(identifyNumber).filter(Boolean).map(n => n.series))] : [series];
  for (const selectedSeries of numberedSeries) {
    const start = series == null ? 1 : first, end = series == null ? suggestedNumberEnd(entries, selectedSeries) : last;
    if (!Number.isInteger(start) || !Number.isInteger(end) || start < 1 || end < start || end > 1000) {
      if (!arcId) warnings.push('Numbered gaps omitted: choose a valid first and last number. Some series have no standard numbered run.');
      continue;
    }
    for (let number = start; number <= end; number++) {
      const key = `number:${selectedSeries}:${number}`;
      if (covered.has(key)) continue;
      const novel = novels.find(n => n.series === selectedSeries && n.number === number);
      if (arcId && (!novel || !inArc(arcs, {...novel, kind:0}, arcId))) continue;
      add(key, novel?.title ?? `${seriesCodes[selectedSeries]} #${number} (title unknown)`, novel?.isbn ?? '', `${seriesCodes[selectedSeries]} #${number}`, selectedFormat);
    }
  }
  for (const arc of arcs.filter(a => (series == null || a.series.includes(series)) && (!arcId || a.id === arcId))) {
    const report = storyArcReport(entries, arcs, arc, format, physicalOnly, series);
    if (!arcId && startedArcsOnly && !report.ownedCount && !report.unmatched.length) continue;
    for (const slot of report.slots.filter(s => s.missing)) {
      const isbn = slot.part.isbns.map(arcIsbnKey).find(Boolean) ?? '';
      const candidate = {title:slot.part.title, isbn, series:series ?? (slot.part.series ?? arc.series)[0], storyArcId:arc.id, storyArcPart:slot.part.number};
      const key = identity(candidate);
      if (owned.some(b => inFormat(b) && keyOf(b) === key)) continue;
      add(key, slot.part.title, isbn, slot.part.label ? `${arc.name} · ${slot.part.label}` : `${arc.name} ${slot.part.number}/${arc.parts.length}`, selectedFormat);
      const number = identifyNumber(candidate); if (number) add(key, slot.part.title, isbn, `${seriesCodes[number.series]} #${number.number}`, selectedFormat);
    }
    if (report.unmatched.length) warnings.push(`${arc.name}: review ${report.unmatched.length} unmatched owned titles.`);
  }
  const uncertain = arcId ? 0 : owned.filter(b => (series == null || b.series === series) && (b.kind ?? 0) === 0 && inFormat(b) && !identifyNumber(b)).length;
  if (uncertain) warnings.push(`${uncertain} owned editions have no recognized series number. Review numbering; some may be unnumbered releases.`);
  for (const item of items.values()) if (item.formats.length > 1 && item.onWishlist && ['Print', 'Any format'].includes(selectedFormat)) item.formats = item.formats.filter(f => f !== selectedFormat);
  return {items:[...items.values()].sort((a,b) => Number(b.onWishlist) - Number(a.onWishlist) || a.title.localeCompare(b.title)), warnings};
}
export const shoppingList = report => report.items.map(item => `☐ ${item.title} — ${item.reasons.join(' · ')} · ${item.formats.join(', ')}` + (item.isbn ? ` · ISBN ${item.isbn}` : '')).join('\n');
