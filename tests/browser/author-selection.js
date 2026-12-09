import {expect} from '@playwright/test';

export async function selectAuthor(dialog, name) {
  const edit = dialog.getByRole('button', {name:'Edit author credits', exact:true});
  if (await edit.isVisible()) await edit.click();
  await dialog.getByLabel('Authors', {exact:true}).fill(name);
  const existing = dialog.getByRole('button', {name:'Select ' + name, exact:true});
  const create = dialog.getByRole('button', {name:'Add new author “' + name + '”', exact:true});
  await existing.or(create).click();
  await expect(dialog.getByRole('list', {name:'Selected authors'})).toContainText(name);
}

export async function mockAuthorChoices(page, names) {
  const authors = names.map((name,i) => ({id:'365b6116-184e-46ef-b92a-' + String(i+1).padStart(12,'0'), name}));
  await page.route('**/api/catalog/authors', route => route.request().method() === 'GET'
    ? route.fulfill({json:{authors}}) : route.fallback());
}
