(() => {
"use strict";
function applyProductionContext() {
 const key="pas.production.generation-context";let context;
 try{const raw=sessionStorage.getItem(key);if(!raw)return;context=JSON.parse(raw);sessionStorage.removeItem(key);}catch{return;}
 if(!context||!context.projectId||!context.sceneId||!context.shotId)return;
 const prompt=document.getElementById("alt_prompt_textbox"),negative=document.getElementById("alt_negativeprompt_textbox"),region=document.getElementById("alt_prompt_region");
 if(!prompt||!negative||!region)return;
 prompt.value=context.prompt||context.creativeBrief||"";negative.value=context.negativePrompt||"";
 prompt.dispatchEvent(new Event("input",{bubbles:true}));negative.dispatchEvent(new Event("input",{bubbles:true}));
 let activeContext={projectId:String(context.projectId),sceneId:String(context.sceneId),shotId:String(context.shotId)};
 if(typeof GenerateHandler!=="undefined"&&!GenerateHandler.prototype.__pasProductionContextWrapped){
  const original=GenerateHandler.prototype.getGenInput;
  GenerateHandler.prototype.getGenInput=function(...args){
   const input=original.apply(this,args);
   if(activeContext&&input){const metadata=input.extra_metadata&&typeof input.extra_metadata==="object"?{...input.extra_metadata}:{};
    metadata.pas_production_project_id=activeContext.projectId;metadata.pas_production_scene_id=activeContext.sceneId;metadata.pas_production_shot_id=activeContext.shotId;input.extra_metadata=metadata;}
   return input;
  };GenerateHandler.prototype.__pasProductionContextWrapped=true;
 }
 const banner=document.createElement("section");banner.className="production-generation-context";banner.setAttribute("aria-live","polite");
 const copy=document.createElement("div");copy.className="production-generation-context-copy";
 const eyebrow=document.createElement("span");eyebrow.className="production-generation-context-eyebrow";eyebrow.textContent="PRODUCTION SHOT";
 const title=document.createElement("strong");title.textContent=context.shotName||"Selected shot";
 const description=document.createElement("span");description.textContent=[context.projectName,context.sceneName].filter(Boolean).join(" · ");copy.append(eyebrow,title,description);
 const actions=document.createElement("div");actions.className="production-generation-context-actions";
 const back=document.createElement("a");back.className="production-generation-context-back";back.textContent="Back to shot";
 const url=new URL("/Production",window.location.origin);url.searchParams.set("projectId",context.projectId);url.searchParams.set("sceneId",context.sceneId);url.searchParams.set("shotId",context.shotId);back.href=url.pathname+url.search;
 const clear=document.createElement("button");clear.type="button";clear.className="production-generation-context-clear";clear.textContent="Clear shot context";
 clear.addEventListener("click",()=>{activeContext=null;banner.remove();});actions.append(back,clear);banner.append(copy,actions);region.prepend(banner);
}
if(typeof sessionReadyCallbacks!=="undefined"&&Array.isArray(sessionReadyCallbacks))sessionReadyCallbacks.push(applyProductionContext);
else{let attempts=0;const wait=()=>{if(typeof swarmHasLoaded!=="undefined"&&swarmHasLoaded)applyProductionContext();else if(++attempts<600)window.setTimeout(wait,50);};wait();}
})();
