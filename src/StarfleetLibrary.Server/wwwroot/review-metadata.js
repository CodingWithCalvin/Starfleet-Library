import {formats, seriesNames, publicationTypes} from './shared/catalog.js';
import {escape} from './shared/html.js';
import {hasStoryArc} from './shared/story-arcs.js';

const labels = {
  title:'Title', authors:'Authors', isbn:'ISBN', publisherIdentifier:'Publisher / issue identifier',
  format:'Format', publicationType:'Publication type', isYoungAdult:'Young adult audience', isRelaunch:'Relaunch', series:'Series', bookNumber:'Series number',
  storyArcId:'Story arc', storyArcPart:'Part number', publisher:'Publisher',
  publicationYear:'Publication year', edition:'Edition description', pageCount:'Page count',
  coverAssetId:'Cover artwork', officialSourceUrl:'Publisher or license-holder page', eligibilityNotes:'Source note'
};

function valueFor(key, value, arcs, side) {
  if (key === 'storyArcId' && !hasStoryArc(value)) return 'No story arc';
  if (value == null || value === '' || (key === 'pageCount' && value <= 0)) return 'Not set';
  switch (key) {
    case 'isYoungAdult': return value ? 'Young adult' : 'Unmarked';
    case 'isRelaunch': return value ? 'Relaunch' : 'Unmarked';
    case 'format': return escape(formats[value] || 'Unknown format');
    case 'series': return escape(seriesNames.get(value) || 'Unknown series');
    case 'publicationType': return escape(publicationTypes[value] || 'Unknown publication type');
    case 'publisher': return escape(value === 'DK' ? 'DK (Dorling Kindersley)' : value);
    case 'storyArcId': return escape(arcs.find(a => a.id === value)?.name || 'Unlisted story arc (' + value + ')');
    case 'storyArcPart': return value === 0 ? 'Omnibus' : 'Part ' + escape(value);
    case 'bookNumber': return '#' + escape(String(value).replace(/^#\s*/, ''));
    case 'pageCount': return escape(value) + (value === 1 ? ' page' : ' pages');
    case 'coverAssetId': return `<img class="upload-preview" referrerpolicy="origin" src="/api/covers/${encodeURIComponent(value)}" alt="${side} cover">`;
    case 'officialSourceUrl': {
      if (!URL.canParse(value)) return 'Unavailable link';
      const url = new URL(value);
      if (url.protocol !== 'https:' || url.username || url.password) return 'Unavailable link';
      const address = escape(url.host + url.pathname + url.search + url.hash);
      return `<a href="${escape(url.href)}" aria-label="Publisher or license-holder page at ${address}" target="_blank" rel="noopener noreferrer">${address}</a>`;
    }
    default: return escape(value);
  }
}

export function reviewMetadata(proposal, current, arcs = []) {
  if (proposal.workLink || proposal.workCover) return '';
  const first = proposal.baseVersion === 0;
  const before = proposal.baseMetadata ?? (proposal.current?.version === proposal.baseVersion ? current : null);
  if (!first && !before) return '<p class="muted">The earlier version of this edition is unavailable for comparison.</p>';
  const after = proposal.metadata;
  const rows = [];
  for (const [key,label] of Object.entries(labels)) {
    const flag = key === 'isYoungAdult' || key === 'isRelaunch';
    const oldValue = before?.[key] ?? (flag ? false : ''), newValue = after[key] ?? (flag ? false : '');
    if (first && flag && !newValue) continue;
    const linkedCreditsChanged = !first && key === 'authors' && JSON.stringify(before.authorIds || []) !== JSON.stringify(after.authorIds || []);
    if (linkedCreditsChanged && oldValue === newValue) {
      const credit = (value,ids) => escape(value || 'Not set') + (ids?.length ? ' (linked to the author directory)' : ' (printed credit only)');
      rows.push(`<tr><th scope="row">Authors</th><td>${credit(oldValue,before.authorIds)}</td><td>${credit(newValue,after.authorIds)}</td></tr>`);
      continue;
    }
    if (first ? newValue === '' || (key === 'pageCount' && newValue <= 0) : oldValue === newValue) continue;
    const priorText = valueFor(key, oldValue, arcs, 'Previous');
    const newText = !first && key === 'bookNumber' && newValue === '' ? 'Removed' : valueFor(key, newValue, arcs, 'Submitted');
    if (!first && key !== 'coverAssetId' && priorText === newText) continue;
    rows.push(first ? `<div><dt>${label}</dt><dd>${newText}</dd></div>` :
      `<tr><th scope="row">${label}</th><td>${priorText}</td><td>${newText}</td></tr>`);
  }
  if (first) return `<section><h3>New edition details</h3><dl class="metadata">${rows.join('')}</dl></section>`;
  if (!rows.length) return '<p class="muted">No edition details changed.</p>';
  return `<section><h3>${proposal.state === 1 ? 'Approved changes' : 'Proposed changes'}</h3><div class="table-wrap"><table class="edition-comparison metadata-comparison"><thead><tr>
    <th scope="col">Field</th><th scope="col">Before</th><th scope="col">${proposal.state === 1 ? 'Approved' : 'Proposed'}</th>
    </tr></thead><tbody>${rows.join('')}</tbody></table></div></section>`;
}
