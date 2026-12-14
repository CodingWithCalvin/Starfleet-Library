import {compareLabels, publicationChoices} from './shared/catalog.js';
import {escape} from './shared/html.js';

export function choiceOptions(entries, prompt) {
  const choices = [...entries].sort((a, b) => compareLabels(a[1], b[1]));
  if (prompt !== undefined) choices.unshift(['', prompt]);
  return choices.map(([value, label]) => `<option value="${escape(value)}">${escape(label)}</option>`).join('');
}

export const kindOptions = choiceOptions([[0, 'Books'], [1, 'Comics']], 'All types');
export const classificationOptions = choiceOptions(publicationChoices, 'All classifications');
