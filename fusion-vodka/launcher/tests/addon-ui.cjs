"use strict";
const assert=require("node:assert/strict");
const path=require("node:path");
const {pathToFileURL}=require("node:url");
const {chromium}=require("playwright-core");
(async()=>{
 const browser=await chromium.launch({channel:"msedge",headless:true});
 try{
  const page=await browser.newPage({viewport:{width:1200,height:800}});
  page.setDefaultTimeout(6000);
  const errors=[];
  page.on("pageerror",err=>errors.push(err.message));
  await page.addInitScript(()=>{
   const listeners=new Set();
   localStorage.setItem(location.pathname+":language","en");
   window.requests=[];window.backend="openNR";window.installed=false;
   const adv={definitions:[{key:"neural_rendering",group:"render",choices:["on","off"],zh:"神经渲染",en:"Neural rendering",hintZh:"",hint:""}],values:{},revision:"1"};
   window.chrome.webview={
    addEventListener(kind,fn){if(kind==="message")listeners.add(fn);},
    postMessage(req){
     const {op,ticket,provider}=req;
     window.requests.push(req);
     let data=null;
     if(op==="open")data={config:{exists:true,game:true,values:{...preview.values}},engine:true,confirmed:true,
       adapter:{name:"NVIDIA GeForce RTX 3060 Ti",gib:8,nvidia:true,upscaler:"dlss",dlssMultiplier:2},
       components:{bindings:{ready:true},dlss:{ready:true},openNR:{ready:false}}};
     if(op==="state")data=state;
     if(op==="mods")data={items:[],off:false};
     if(op==="advanced")data=adv;
     if(op==="saveAdvanced"){Object.assign(adv.values,req.changes);data=adv;}
     if(op==="nrStatus")data={route:backend,status:backend?(installed?"ready":"missing"):"unsupported"};
     if(op==="prepareAddon"){
      if(["nr","modelFile"].includes(provider)){
       window.installed=true;data={installed:true,route:backend};
      }else if(provider==="radio")data={cancelled:true};
      else data={id:"a",plugins:["ViceHook.dll","ViceMenu.asi"],settings:["ViceMenu.ini"]};
     }
     if(op==="installMods")data={count:JSON.parse(req.selection).length,enabled:req.mode==="enable"};
     if(op==="updateCheck")data=window.offline?{status:"offline"}:{status:"available",current:"2.3",version:"2.4",size:120000000};
     if(op==="updateDownload")data=window.offline?{status:"ready",version:"2.4.0.0",size:120000000}:{status:"cancelled"};
     queueMicrotask(()=>listeners.forEach(fn=>fn({data:{ok:true,data,ticket}})));
    }
   };
  });
  await page.goto(pathToFileURL(path.resolve(__dirname,"../ui/index.html")).href);
  await page.waitForFunction(()=>loaded);
  const click=id=>page.locator("#"+id).click();
  const capture=async(name,id)=>{
   if(process.argv[2])await page.locator("#"+id).screenshot({path:path.join(process.argv[2],name+".png")});
  };
  await page.evaluate(()=>{setLanguage("zh-CN",false);show("display");});
  await page.waitForFunction(()=>$("nr-info").textContent.includes("openNR"));
  await capture("model","nr-store");
  await click("nr-install");
  await page.waitForFunction(()=>advancedEditor.setting("neural_rendering")==="on"&&!advancedWritePending());
  await click("nr-toggle");
  assert.equal(await page.evaluate(()=>advancedEditor.setting("neural_rendering")),"off");
  await page.evaluate(()=>{$("upscaler").value="off";window.installed=false;return addons.inspect();});
  await click("nr-import");
  assert.equal(await page.evaluate(()=>advancedEditor.setting("neural_rendering")),"off");
  await page.evaluate(()=>{window.backend="";return addons.inspect();});
  assert.equal(await page.locator("#nr-install").isVisible(),false);
  await page.evaluate(()=>{setLanguage("en",false);show("trainer");});
  await capture("catalog","mod-store");
  await click("mod-import");
  await capture("review","addon-dialog");
  await page.locator("#addon-files input").last().uncheck();
  await click("addon-park");
  const saved=await page.evaluate(()=>requests.find(r=>r.op==="installMods"));
  assert.equal(saved.mode,"park");assert.deepEqual(JSON.parse(saved.selection),["ViceHook.dll"]);
  await click("vice-install");
  await page.keyboard.press("Escape");
  await page.waitForFunction(()=>!$("addon-dialog").open);
  await click("radio-install");
  await page.waitForFunction(()=>!$("addon-dialog").open);
  await click("vice-install");await click("addon-enable");
  assert.equal(await page.evaluate(()=>requests.filter(r=>r.op==="installMods").at(-1).mode),"enable");
  await click("launcher-updates");
  await click("update-import");
  assert.equal(await page.evaluate(()=>requests.find(r=>r.op==="updateDownload").mode),"local");
  await click("update-download");
  assert.equal(await page.evaluate(()=>requests.filter(r=>r.op==="updateDownload").at(-1).mode),"online");
  await page.evaluate(()=>window.offline=true);
  await click("update-check");
  assert.equal(await page.locator("#update-download").isVisible(),false);
  await click("update-import");
  assert.equal(await page.locator("#update-install").isVisible(),true);
  await page.keyboard.press("Escape");
  for(const width of [800,1000,1280]){
   await page.setViewportSize({width,height:700});
   for(const lang of ["zh-CN","en"])for(const key of ["trainer","display"]){
    const overflow=await page.evaluate(async({lang,key})=>{
     setLanguage(lang,false);window.backend="nr";show(key);await addons.inspect();
     const box=$(key==="trainer"?"mod-store":"nr-store");
     return box.scrollWidth-box.clientWidth;
    },{lang,key});
    assert(overflow<=1,lang+" "+width+" "+key+" overflow "+overflow);
   }
  }
  assert.deepEqual(errors,[]);
  console.log("PASS: Edge UI, simulated bridge, NR activation and guards, ZIP selection, cancellation, update import and 12 layouts");
 }finally{await browser.close();}
})().catch(err=>{console.error(err);process.exitCode=1;});
