// Isolated Edge profile with the WebView bridge limited to in-memory settings.
"use strict";
const assert=require("node:assert/strict");
const {pathToFileURL}=require("node:url");
const path=require("node:path");
const {chromium}=require("playwright-core");

async function exercise(page,code){
 const results=await page.evaluate(async lang=>{
  setLanguage(lang,false);
  const amd={amd:true,upscaler:"fsr",dlssUnavailable:true,xessMultiplier:2};
  const arc={upscaler:"fsr",dlssUnavailable:true,xessMultiplier:4};
  const rtx={upscaler:"dlss",nvidia:true,dlssMultiplier:0,int8Compatible:true,mfgCompatible:true};
  const sr=()=>Array.from($("upscaler").options).find(option=>option.value==="dlss");
  const init=(gpu,settings={},fallback=false)=>{
   state.adapter={name:"GPU",gib:8,...gpu};
   state.config.values={...preview.values,"display.upscaler":"fsr",...settings};
   state.config.gpuFallback=fallback;
   window.writes=[];fillForm();home();
  };
  const current=()=>[$("upscaler").value,$("generator").value,$("generation").value,sr().disabled];
  const data={};
  init(amd,{"display.resolution":"2560x1440","display.mode":"quality","frame.generator":"fsr","frame.generation":"2x","memory.texture_detail":"full","memory.stream_percent":"50"});
  data.caution=[graphicsFit(fitInputs()).risk,window.writes.length];
  $("recommend").click();
  if(!$("gpu-preview").open||window.writes.length||!$("gpu-estimate").textContent.includes("GiB"))throw Error("recommend preview");
  $("gpu-cancel").click();
  if($("gpu-preview").open||window.writes.length||$("resolution").value!=="2560x1440")throw Error("cancel recommendation");
  $("recommend").click();
  $("gpu-options").querySelector("input[name=resolution]").click();
  await $("gpu-apply").onclick();
  if($("resolution").value!=="2560x1440"||$("generation").value!=="off"||window.writes.length!==1)throw Error("selective apply");
  init(amd,{"display.resolution":"2560x1440","display.mode":"quality","frame.generator":"fsr","frame.generation":"2x","memory.texture_detail":"full","memory.stream_percent":"50"});
  await recommend();
  data.conservative=["resolution","quality","base","generation","texture","stream"].map(id=>$(id).value);
  for(const [gib,size] of [[8,"1280x720"],[8,"3440x1440"],[12,"2560x1440"]]){
   init({...amd,gib},{"display.resolution":size});
   await recommend();
   if($("resolution").value!==size)throw Error("unexpected resolution change "+size);
  }
  data.low=storageWarning({freeGiB:20,systemFreeGiB:3.5,profileFreeGiB:-1},english());
  data.okSpace=storageWarning({freeGiB:20,profileFreeGiB:null},english());
  init(amd,{"display.upscaler":"xess","frame.generator":"mvfg","frame.generation":"4x"});
  data.manual=current();
  await recommend();
  data.amd=current();
  data.amdLabel=sr().title;
  $("generation").value="4x";await persistGraphics();
  data.optIn=current();
  $("generator").value="goosefg";await $("generator").onchange();
  data.gooseWrite=window.writes.at(-1);
  fillForm();home();
  await Promise.resolve();
  data.goose=current();
  data.gooseUI=[Array.from($("generation").options,o=>o.value),$("generation-range").max,$("ghost-row").hidden,
   $("generator").selectedOptions[0].textContent,$("generator-help").textContent,$("fg-help").textContent,
   generationValid(),$("render-summary").textContent.includes("GooseFG 2×")];
  setLanguage(lang==="en"?"zh-CN":"en",false);await Promise.resolve();
  data.gooseLanguage=[$("generator").selectedOptions[0].textContent,$("generator-help").textContent];
  setLanguage(lang,false);
  for(const key of ["streamline","xess","fg"])state.components[key].ready=false;
  setRates("6x",true);updateActions();
  data.gooseNoLib=[maxGeneration("goosefg"),$("generator").selectedOptions[0].disabled,automaticGenerator(2),$("generation").value];
  for(const key of ["streamline","xess","fg"])state.components[key].ready=true;
  $("generator").value="mvfg";await $("generator").onchange();
  data.gooseLeave=[window.writes.at(-1),$("ghost-row").hidden];
  init(amd,{"frame.generation":"default"});
  $("generator").value="goosefg";await $("generator").onchange();
  data.gooseDefault=current();
  $("generation").value="2x";await persistGraphics();
  $("upscaler").value="off";await persistGraphics();
  data.gooseOff=[...current(),$("generation").disabled,generationValid()];
  init(amd,{},true);
  data.notice=$("setup-fsr").textContent;
  data.noImplicitSave=window.writes.length===0&&!Object.keys(changes()).length;
  $("generation").value="2x";await persistGraphics();
  data.pair=window.writes[0];
  data.auto=automaticGenerator(2);
  init(arc);
  await recommend();
  data.intel=current();data.arcMax=maxGeneration("xess");
  init(rtx);
  await recommend();
  data.ampere=current();
  $("dlss-addon").value="mfg";await recommend();
  data.extension=current();
  init({...rtx,dlssMultiplier:2,int8Compatible:false});
  await recommend();
  data.ada=current();
  init({...rtx,dlssMultiplier:6,mfgCompatible:false,int8Compatible:false});
  data.blackwell=maxGeneration("dlss");
  const base={total:8,budget:0,sr:"dlss",rate:"2x",resolution:"1920x1080",quality:"quality"};
  data.memory=[
   graphicsFit(base),graphicsFit({...base,resolution:"3840x2160",rate:"6x",rr:true}),
   graphicsFit({...base,budget:6.5}),graphicsFit({...base,sr:"off",rate:"6x"}),
   graphicsFit({...base,resolution:"invalid"}),graphicsFit({...base,total:0})
  ];
  init({...rtx,budgetGiB:6.92},{"display.resolution":"3840x2160","display.upscaler":"dlss","display.mode":"quality","frame.generator":"mvfg","frame.generation":"4x"});
  data.fit=[$("memory-fit").dataset.risk,$("fit-apply").hidden,$("fit-title").textContent,window.writes.length];
  await applyMemoryFit();
  data.saved=[window.writes.slice(),$("memory-fit").dataset.risk,$("resolution").value];
  const flexible={...base,budget:7.01,resolution:"3840x2160",rate:"4x"};
  data.reduced=fitChanges(flexible,graphicsFit(flexible));
  data.stable=fitChanges(base,graphicsFit(base));
  init({...amd,budgetGiB:6.9},{"frame.generator":"fsr","frame.generation":"2x"});
  renderDeviceOptions();
  const guard=$("device-motionGuard");
  data.supported=!guard.disabled;
  guard.value="off";guard.onchange();
  data.radeon=readDeviceOptions().motionGuard;
  init(rtx,{"frame.generator":"fsr","frame.generation":"2x"});
  data.nonRadeon=guard.disabled&&!Object.hasOwn(readDeviceOptions(),"motionGuard");
  init(amd,{"frame.generator":"mvfg","frame.generation":"2x"});
  data.otherProvider=guard.disabled&&!Object.hasOwn(readDeviceOptions(),"motionGuard");
  guard.value="";guard.onchange();
  const choose=(name,value)=>{const e=$("device-"+name);e.value=value;e.onchange();};
  const pick=()=>["reflectionFix","shoreFix","shadowSync","urgentReads","vsync"].map(k=>readDeviceOptions()[k]||"");
  choose("reflectionFix","original");choose("shadowSync","full");choose("vsync","on");
  $("apply-lighting-fix").click();
  data.bundle=pick();
  data.backup=JSON.parse(localStorage.getItem(preference("lighting-before-compatibility")));
  choose("urgentReads","on");choose("shoreFix","targeted");
  $("apply-lighting-fix").click();
  $("undo-lighting-fix").click();
  data.undo=pick();
  data.cleared=$("undo-lighting-fix").hidden&&!localStorage.getItem(preference("lighting-before-compatibility"));
  data.search=commandList().some(c=>c.alias.includes("海滩")&&c.alias.includes("Shoreline"));
  $("device-reset").click();
  return data;
 },code);
 assert.match(results.low,code==="en"?/System 3\.5 GiB/:/系统盘 3\.5 GiB/);
 assert.doesNotMatch(results.low,/Cache|缓存盘|User data|用户数据盘/);
 assert.equal(results.okSpace,"");
 assert.deepEqual(results.manual,["xess","mvfg","4x",true]);
 assert.deepEqual(results.amd,["fsr","mvfg","off",true]);
 assert.deepEqual(results.caution,["tight",0]);
 assert.deepEqual(results.conservative,["1920x1080","balanced","30","off","1 level down","40"]);
 assert.deepEqual(results.optIn,["fsr","mvfg","4x",true]);
 assert.deepEqual(results.gooseWrite,{"frame.generator":"goosefg","frame.generation":"2x"});
 assert.deepEqual(results.goose,["fsr","goosefg","2x",true]);
 assert.deepEqual(results.gooseUI,[["off","2x"],"1",true,
  code==="en"?"GooseFG (Preview)":"GooseFG（实验版）",
  code==="en"?"Built in. No extra FG files.":"内置帧生成器，无需额外下载",
  code==="en"?"2× only. Requires upscaling.":"仅支持 2×，需开启超分",true,true]);
 assert.deepEqual(results.gooseNoLib,[2,false,"mvfg","2x"]);
 assert.deepEqual(results.gooseLanguage,code==="en"?["GooseFG（实验版）","内置帧生成器，无需额外下载"]:["GooseFG (Preview)","Built in. No extra FG files."]);
 assert.deepEqual(results.gooseLeave,[{"frame.generator":"mvfg","frame.generation":"2x"},false]);
 assert.deepEqual(results.gooseDefault,["fsr","goosefg","off",true]);
 assert.deepEqual(results.gooseOff,["off","goosefg","off",true,true,true]);
 assert.match(results.amdLabel,code==="en"?/unavailable/:/不支持/);
 assert.match(results.notice,code==="en"?/without overwriting/:/未改写/);
 assert.equal(results.noImplicitSave,true);
 assert.deepEqual(results.pair,{"frame.generator":"default","frame.generation":"2x"});
 assert.equal(results.auto,"fsr");
 assert.deepEqual(results.intel,["fsr","fsr","2x",true]);
 assert.equal(results.arcMax,4);
 assert.deepEqual(results.ampere,["dlss","fsr","2x",false]);
 assert.deepEqual(results.extension,["dlss","dlss","2x",false]);
 assert.deepEqual(results.ada,results.extension);
 assert.equal(results.blackwell,6);
 const [hd,uhd,tight,off,noSize,noCard]=results.memory;
 assert.deepEqual([hd.estimate,hd.budget,hd.risk],[600,704,"fits"]);
 assert.deepEqual([uhd.estimate,uhd.risk],[860,"over"]);
 assert.deepEqual([tight.budget,tight.risk],[650,"tight"]);
 assert.equal(off.estimate,540);
 assert.equal(noSize,null);assert.equal(noCard,null);
 assert.deepEqual(results.fit,["over",false,code==="en"?"VRAM estimate · Over budget":"显存预估 · 超出预算",0]);
 assert.deepEqual(results.saved,[[{"frame.generation":"off"}],"tight","3840x2160"]);
 assert.deepEqual(results.reduced,{generation:"2x",quality:"balanced"});
 assert.deepEqual(results.stable,{});
 assert.equal(results.supported,true);
 assert.equal(results.radeon,"off");
 assert.equal(results.nonRadeon,true);
 assert.equal(results.otherProvider,true);
 assert.deepEqual(results.bundle,["safe","safe","serial","","on"]);
 assert.deepEqual(results.backup,{reflectionFix:"original",shadowSync:"full"});
 assert.deepEqual(results.undo,["original","","full","on","on"]);
 assert.equal(results.cleared,true);
 assert.equal(results.search,true);
 console.log(code,"GPU controls and profile fallback passed");
}

(async()=>{
 const browser=await chromium.launch({channel:"msedge",headless:true});
 try{
  const page=await browser.newPage();
  const errors=[];
  page.on("pageerror",e=>errors.push(e.message));
  await page.addInitScript(()=>{
   localStorage.setItem(location.pathname+":language","en");
   // The settings bridge and updater both subscribe to WebView messages.
   const listeners=new Set();
   window.chrome.webview={
    addEventListener(event,fn){if(event==="message")listeners.add(fn);},
    postMessage({op,ticket,changes}){
     if(op==="save"){
      window.writes.push(changes);
      Object.assign(state.config.values,changes);
     }
     const initial={config:{exists:true,game:true,values:{...preview.values}},engine:true,confirmed:true,
      components:Object.fromEntries(["bindings","dlss","fsr","fg","streamline","xess","xessSR","mfg","int8"].map(k=>[k,{ready:true}]))};
     const data=op==="open"?initial:op==="advanced"?null:op==="backupSaves"?"migration-backups/manual-test":
      op==="listBackups"?[{kind:"save",id:"saved",date:"2026-12-23",path:"migration-backups/manual-test",bytes:4096}]:
      op==="import"?{added:2,backup:"migration-backups/previous"}:state;
     queueMicrotask(()=>listeners.forEach(reply=>reply({data:{ticket,ok:true,data}})));
    }
   };
  });
  await page.goto(pathToFileURL(path.resolve(__dirname,"../ui/index.html")).href);
  await page.waitForFunction(()=>loaded,{},{timeout:5000});
  for(const code of ["zh-CN","en"])await exercise(page,code);
  await page.evaluate(async()=>{
   scanDone=true;show("transfer");
   await $("snapshot-new").onclick();
   if(!$("copy-result").textContent.includes("manual-test"))throw Error("manual backup");
   await $("snapshot-list").onclick();
   $("local-saves-list").querySelector("button").click();
   if(!$("confirm-import").open||copyTarget?.id!=="saved")throw Error("missing confirmation");
   await $("do-copy").onclick();
   if(!$("copy-result").textContent.includes("previous"))throw Error("restore feedback");
   if(/NaN|undefined/.test($("cache-local").textContent))throw Error("invalid cache estimate");
  });
  assert.deepEqual(errors,[]);
 }finally{await browser.close();}
})().catch(error=>{console.error(error);process.exitCode=1;});
