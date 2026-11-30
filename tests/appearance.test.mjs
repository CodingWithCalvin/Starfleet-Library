import test from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import vm from 'node:vm';

const script=readFileSync(new URL('../cloudflare/public/appearance.js',import.meta.url),'utf8');
function browser({saved=null,dark=false,blocked=false}={}) {
  const events={}, mediaEvents={}, domEvents={}, store=new Map([['starfleet-appearance',saved]]);
  const controls=Array.from({length:2},()=>({value:'',addEventListener(name,handler){this[name]=handler;}}));
  const document={documentElement:{dataset:{}},querySelectorAll:()=>controls,addEventListener:(name,handler)=>{domEvents[name]=handler;}};
  const media={matches:dark,addEventListener:(name,handler)=>{mediaEvents[name]=handler;}};
  vm.runInNewContext(script,{document,matchMedia:()=>media,addEventListener:(name,handler)=>{events[name]=handler;},localStorage:{
    getItem:key=>{if(blocked)throw new Error('blocked');return store.get(key);},
    setItem:(key,value)=>{if(blocked)throw new Error('blocked');store.set(key,value);}
  }});
  domEvents.DOMContentLoaded();
  return {controls,store,events,media,theme:()=>document.documentElement.dataset.theme,
    choose(value){controls[0].value=value;controls[0].change();},
    system(value){media.matches=value;mediaEvents.change();}};
}
test('appearance follows system changes until the user chooses an override',()=>{
  const app=browser({dark:true}); assert.equal(app.theme(),'dark');
  app.system(false); assert.equal(app.theme(),'light');
  app.choose('dark'); assert.equal(app.theme(),'dark'); assert.equal(app.store.get('starfleet-appearance'),'dark');
  app.system(false); assert.equal(app.theme(),'dark');
  assert.equal(app.controls[1].value,'dark');
  app.choose('system'); assert.equal(app.theme(),'light');
});
test('appearance survives reload and synchronizes between tabs',()=>{
  const app=browser({saved:'light',dark:true}); assert.equal(app.theme(),'light');
  app.events.storage({key:'starfleet-appearance',newValue:'dark'}); assert.equal(app.theme(),'dark');
  app.events.storage({key:'unrelated',newValue:'light'}); assert.equal(app.theme(),'dark');
  app.events.storage({key:'starfleet-appearance',newValue:null}); assert.equal(app.controls[0].value,'system');
});
test('invalid or unavailable browser storage does not prevent theme selection',()=>{
  const app=browser({saved:'invalid',dark:true,blocked:true}); assert.equal(app.theme(),'dark');
  app.choose('light'); assert.equal(app.theme(),'light');
  app.choose('invalid'); assert.equal(app.theme(),'light');
});
