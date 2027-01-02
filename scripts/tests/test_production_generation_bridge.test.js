"use strict";
const assert=require("node:assert/strict"),fs=require("node:fs"),path=require("node:path"),vm=require("node:vm"),{test}=require("node:test");
const root=process.env.PAS_TEST_ROOT||path.resolve(__dirname,"../.."),source=fs.readFileSync(path.join(root,"src/wwwroot/js/production/generation-bridge.js"),"utf8");
class Node{constructor(tag="div"){Object.assign(this,{tagName:tag,children:[],listeners:{},attributes:{},textContent:"",value:"",href:"",className:"",removed:false,events:[]});}
 append(...n){this.children.push(...n);}prepend(n){this.children.unshift(n);}setAttribute(k,v){this.attributes[k]=v;}addEventListener(k,v){this.listeners[k]=v;}dispatchEvent(e){this.events.push(e.type);}remove(){this.removed=true;}}
function run(context){const nodes={alt_prompt_textbox:new Node("textarea"),alt_negativeprompt_textbox:new Node("textarea"),alt_prompt_region:new Node()};
 const values=new Map();if(context)values.set("pas.production.generation-context",JSON.stringify(context));
 class GenerateHandler{getGenInput(){return{extra_metadata:{existing:"kept"}};}}
 const callbacks=[];vm.runInNewContext(source,{document:{getElementById:id=>nodes[id]||null,createElement:t=>new Node(t)},
 sessionStorage:{getItem:k=>values.get(k)??null,removeItem:k=>values.delete(k)},sessionReadyCallbacks:callbacks,GenerateHandler,
 window:{location:{origin:"https://pas.local"}},URL,Event:class{constructor(type,options){this.type=type;this.bubbles=options?.bubbles??false;}}});
 callbacks.forEach(fn=>fn());return{nodes,values,GenerateHandler};}
test("adds stable production IDs to generator payload and preserves existing metadata",()=>{const r=run({projectId:"p1",sceneId:"s1",shotId:"h1",shotName:"Hero",projectName:"Film",sceneName:"Opening",prompt:"sunrise",negativePrompt:"blur"});
 assert.equal(r.nodes.alt_prompt_textbox.value,"sunrise");const payload=new r.GenerateHandler().getGenInput();assert.equal(payload.extra_metadata.pas_production_project_id,"p1");
 assert.equal(payload.extra_metadata.pas_production_scene_id,"s1");assert.equal(payload.extra_metadata.pas_production_shot_id,"h1");assert.equal(payload.extra_metadata.existing,"kept");
 assert.equal(r.nodes.alt_prompt_region.children[0].children[0].children[1].textContent,"Hero");});
test("clearing the banner also clears production association",()=>{const r=run({projectId:"p",sceneId:"s",shotId:"h",creativeBrief:"brief"});const banner=r.nodes.alt_prompt_region.children[0];
 banner.children[1].children[1].listeners.click();assert.equal(banner.removed,true);assert.equal(new r.GenerateHandler().getGenInput().extra_metadata.pas_production_project_id,undefined);});
test("no context leaves generator payload untouched",()=>{const r=run(null);assert.equal(r.nodes.alt_prompt_region.children.length,0);assert.equal(new r.GenerateHandler().getGenInput().extra_metadata.pas_production_project_id,undefined);});
test("incomplete handoff is ignored",()=>{const r=run({projectId:"p",sceneId:"s",prompt:"not applied"});assert.equal(r.nodes.alt_prompt_textbox.value,"");});
