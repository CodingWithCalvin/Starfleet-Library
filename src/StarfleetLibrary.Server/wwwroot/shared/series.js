export const seriesNames = new Map();
export const seriesCodes = new Map();

const titlePrefixes = [];
const titleWords = value => value.toLowerCase().replace(/[^a-z0-9]+/g, ' ').trim();

export function setSeriesReferences(series) {
  seriesNames.clear();
  seriesCodes.clear();
  titlePrefixes.length = 0;
  for (const {id, name, code, titlePrefixes:prefixes} of series) {
    seriesNames.set(id, name);
    seriesCodes.set(id, code);
    for (const value of prefixes || []) {
      const prefix = titleWords(value);
      if (prefix) titlePrefixes.push({prefix,id});
    }
  }
  titlePrefixes.sort((a,b) => b.prefix.length - a.prefix.length || a.id - b.id);
}

export function mainSeries(book) {
  if (book.series !== 7) return book.series;
  const title = titleWords(book.title).replace(/^star trek /, '');
  return titlePrefixes.find(({prefix}) => title === prefix || title.startsWith(prefix + ' '))?.id ?? book.series;
}
