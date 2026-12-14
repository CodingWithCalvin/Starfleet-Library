import {expect, test} from '@playwright/test';
import {readFileSync} from 'node:fs';

const fixture = () => JSON.parse(readFileSync(new URL('../../work/browser-fixture.json', import.meta.url)));
const directoryUrl = '/api/catalog/references';

test('administrators manage shared series, crossover associations and parts that appear in book forms and the buying guide', async ({page,context,baseURL,browserName}) => {
  await context.addCookies([{name:'Starfleet.Session',value:fixture().editionAdminCookie,url:baseURL,httpOnly:true,sameSite:'Lax'}]);
  const seriesName = 'Frontier browser series ' + browserName;
  const arcName = 'Crossing over ' + browserName;
  const firstPart = 'Across the frontier';
  const secondPart = 'Beyond the frontier';
  const code = 'BR-' + browserName.toUpperCase();
  await page.goto('/?view=members');
  const nav = page.getByRole('navigation',{name:'Administration sections'});
  await nav.getByRole('button',{name:'Series & Story Arcs'}).click();
  const dialog = page.getByRole('dialog');
  await page.getByRole('button',{name:'Add series',exact:true}).click();
  await dialog.getByLabel('Series name').fill(seriesName);
  await dialog.getByLabel('Short code').fill(code);
  await dialog.getByRole('button',{name:'Save series',exact:true}).click();
  await expect(page.getByRole('button',{name:'Edit ' + seriesName,exact:true})).toBeVisible();
  await page.getByRole('button',{name:'Add story arc'}).click();
  await dialog.getByLabel('Story arc name').fill(arcName);
  const save = dialog.getByRole('button',{name:'Save story arc'});
  await save.click();
  await expect(dialog.getByRole('alert')).toContainText('Choose at least one series');
  const participating = dialog.getByRole('group',{name:'Participating series',exact:true});
  await participating.getByLabel(seriesName,{exact:true}).check();
  await participating.getByLabel('Deep Space Nine',{exact:true}).check();
  for (const title of [firstPart,secondPart]) {
    await dialog.getByRole('button',{name:'Add part'}).click();
    await dialog.getByLabel('Part title').last().fill(title);
  }
  const part = dialog.getByRole('group',{name:'Arc part',exact:true}).last();
  await part.getByText('Series for this part').click();
  await part.getByLabel(seriesName,{exact:true}).check();
  await save.click();
  await expect(dialog).toBeHidden();
  const row = page.locator('.reference-list li').filter({has:page.getByRole('button',{name:'Edit ' + arcName,exact:true})});
  await expect(row).toContainText('Deep Space Nine');
  await expect(row).toContainText(seriesName);
  await row.getByRole('button').click();
  const replacement = secondPart + ' revised';
  await dialog.getByLabel('Part title').last().fill(replacement);
  await save.click();
  await expect(dialog).toBeHidden();

  const {series,arcs} = await (await page.request.get(directoryUrl)).json();
  const record = series.find(entry => entry.name === seriesName);
  const arc = arcs.find(entry => entry.name === arcName);
  expect(arc.parts.map(part => part.title)).toEqual([firstPart,replacement]);
  expect(arc.parts[1].series).toEqual([record.id]);
  await page.goto('/?view=catalog');
  await page.getByRole('button',{name:'Submit a book',exact:true}).click();
  await dialog.getByRole('combobox',{name:'Series',exact:true}).selectOption({label:seriesName});
  const arcField=dialog.getByLabel('Story / arc collection');
  await arcField.selectOption({label:arcName});
  await expect(arcField).toHaveValue(arc.id);
  const suggestions = dialog.locator('#arc-part-choices option');
  expect(await suggestions.evaluateAll(options => options.map(option => option.label))).toEqual([firstPart,replacement]);
  await dialog.getByRole('combobox',{name:'Series',exact:true}).selectOption({label:'Deep Space Nine'});
  expect(await suggestions.evaluateAll(options => options.map(option => option.label))).toEqual([firstPart]);
  page.once('dialog',confirm => confirm.accept());
  await dialog.getByRole('button',{name:'Close and return to the list'}).click();

  // Keep the shared administrator fixture's own preferences unchanged.
  await page.route('**/api/account/profile', route => route.fulfill({json:{guidePreferences:{
    numbering:'pocket',preferredPublisherOnly:false,completeSeries:[],includeNumberedGaps:false,includeStoryGaps:true
  }}}));
  await page.getByRole('button',{name:'Buying Guide',exact:true}).click();
  const seriesFilter = page.getByRole('combobox',{name:'Series',exact:true});
  const arcFilter = page.getByRole('combobox',{name:'Story / arc collection',exact:true});
  await seriesFilter.selectOption({label:seriesName});
  await arcFilter.selectOption({label:arcName});
  await expect(page.locator('.guide-item h3')).toHaveText([firstPart,replacement]);
  await seriesFilter.selectOption({label:'Deep Space Nine'});
  await expect(arcFilter).toHaveValue(arc.id);
  await expect(page.locator('.guide-item h3')).toHaveText([firstPart]);
  await seriesFilter.selectOption({label:'Voyager'});
  await expect(arcFilter.locator('option').filter({hasText:arcName})).toHaveCount(0);
});

test('public shelves resolve sparse series IDs and pick up directory edits on reload', async ({page}) => {
  const series = {id:7024,name:'New Frontier Line',code:'NFL',version:1};
  const arc = {id:'new-frontier-arc',name:'A New Crossing',series:[series.id],parts:[]};
  await page.route('**/api/catalog/references', route => route.fulfill({json:{series:[series,{id:1,name:'The Next Generation',code:'TNG'}],arcs:[arc]}}));
  await page.route('**/api/public/collections/series-directory',route => route.fulfill({json:{displayName:'Reader',
    editions:[{id:'new-series-book',workId:'work',count:1,metadata:{title:'Outside the grid',series:series.id,format:0,kind:0,storyArcId:arc.id}}]}}));
  await page.goto('/?public=series-directory');
  const select = page.getByRole('combobox',{name:'Series',exact:true});
  await select.selectOption({label:series.name});
  await expect(select).toHaveValue('7024');
  await page.getByRole('combobox',{name:'Story / arc collection',exact:true}).selectOption({label:arc.name});
  await page.getByRole('combobox',{name:'Layout',exact:true}).selectOption('table');
  await expect(page.getByRole('row',{name:/Outside the grid/})).toContainText('NFL');
  series.name = 'Renamed Frontier Line';
  series.code = 'RFL';
  await page.reload();
  await select.selectOption({label:series.name});
  await expect(select).toHaveValue('7024');
  await expect(page.getByRole('row',{name:/Outside the grid/})).toContainText('RFL');
});
