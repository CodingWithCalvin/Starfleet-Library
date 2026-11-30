export const seriesNames = ['The Original Series', 'The Next Generation', 'Deep Space Nine', 'Voyager', 'Enterprise', 'Discovery', 'Picard', 'Other / Crossover', 'Strange New Worlds', 'Titan', 'New Frontier', 'Vanguard', 'Seekers', 'Starfleet Corps of Engineers', 'Department of Temporal Investigations', 'Lower Decks', 'Prodigy', 'The Animated Series'];
export const seriesCodes = ['TOS', 'TNG', 'DS9', 'VOY', 'ENT', 'DIS', 'PIC', 'OTHER', 'SNW', 'TITAN', 'NF', 'VAN', 'SEEK', 'SCE', 'DTI', 'LD', 'PRO', 'TAS'];
export function mainSeries(book) {
  if (book.series !== 7) return book.series;
  const title = book.title.toLowerCase().replace(/[^a-z0-9]+/g, ' ').trim();
  for (const [name, series] of [['department of temporal investigations',14], ['starfleet corps of engineers',13], ['corps of engineers',13], ['new frontier',10], ['lower decks',15], ['vanguard',11], ['titan',9], ['seekers',12], ['prodigy',16], ['the animated series',17]])
    if (title === name || title.startsWith(name + ' ') || title === 'star trek ' + name || title.startsWith('star trek ' + name + ' ')) return series;
  return book.series;
}
