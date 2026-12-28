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
     if(op==="open")data={downloadRoute:"auto",chinaFirst:true,config:{exists:true,game:true,values:{...preview.values}},engine:true,confirmed:true,
       adapter:{name:"NVIDIA GeForce RTX 3060 Ti",gib:8,nvidia:true,upscaler:"dlss",dlssMultiplier:2},
       components:{bindings:{ready:true},dlss:{ready:true},openNR:{ready:false}}};
     if(op==="state")data=state;
     if(op==="trainerBindings")data=window.mockTrainerBindings||{menu:4,action:3,revision:"v1"};
     if(op==="saveTrainerBindings")data=window.mockTrainerBindings={menu:Number(req.menu),action:Number(req.action),revision:"v2"};
     if(op==="modKeySummaries")data={pocket:{values:["N","Q"]}};
     if(op==="modBindings"&&req.group==="pocket")data=window.mockPocket||{fields:["open","tab_prev"],values:["N","Q"],defaults:["N","Q"],options:["N","Q","F8"],revision:"r1"};
     if(op==="saveModBindings")data=window.mockPocket={fields:["open","tab_prev"],values:[req.changes.open,"Q"],defaults:["N","Q"],options:["N","Q","F8"],revision:"r2"};
     if(op==="mods")data={items:window.localMods||[],off:false,coopFiles:!!window.localMods,vise:window.vise||"off",bundled:!!window.localMods};
     if(op==="switchVise")window.vise=req.enable;
     if(op==="toggleMod"){
      const item=window.localMods.find(m=>m.name===req.name);
      item.name=item.enabled?item.name+".disabled":item.name.replace(/\.disabled$/,"");
      item.enabled=!item.enabled;
     }
     if(op==="advanced")data=adv;
     if(op==="saveAdvanced"){Object.assign(adv.values,req.changes);data=adv;}
     if(op==="nrStatus")data={route:backend,status:backend?(installed?"ready":"missing"):"unsupported"};
     if(op==="prepareAddon"){
      if(["pack","packFile"].includes(provider)){data={pack:true,added:8};}
      else if(["nr","modelFile"].includes(provider)){
       window.installed=true;data={installed:true,route:backend};
      }else if(provider==="pocket"){
       data={id:"bag",bundle:"DeepPockets",plugins:["DeepPockets.asi"]};
      }else if(["housing","creator"].includes(provider)){
       const bundle=provider==="housing"?"ViceLiving":"CharacterCreator";
       data={id:"bundle",bundle,plugins:[bundle+".asi"],settings:[]};
      }else if(provider==="radio")data={cancelled:true};
      else data={id:"a",plugins:["ViceHook.dll","ViceMenu.asi"],settings:["ViceMenu.ini"]};
     }
     if(op==="installMods")data={count:JSON.parse(req.selection).length,enabled:req.mode==="enable"};
     if(op==="updateCheck")data=window.offline?{status:"offline"}:{status:"available",current:"2.3",version:"2.4",size:120000000};
     if(op==="updateRoute")data={downloadRoute:req.route,chinaFirst:req.route!=="github"};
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
  await page.evaluate(()=>setLanguage("zh-CN",false));
  for(const id of ["trainer","housing","creator","vice","radio","life","pocket","coop"])
   assert.match(await page.locator("#"+id+"-title").textContent(),/[一-龥]/);
  assert.equal(await page.locator('[data-page="trainer"]').innerText(),"模组");
  assert.equal(await page.locator("#ultimate-enabled").isChecked(),false);
  await click("ultimate-enabled");
  await page.waitForFunction(()=>requests.some(r=>r.op==="saveLaunch"&&r.ultimate==="on"));
  await click("ultimate-enabled");
  await page.waitForFunction(()=>requests.some(r=>r.op==="saveLaunch"&&r.ultimate==="off"));
  await page.evaluate(async()=>{
   window.localMods=[{name:"DeepPockets.asi.disabled",enabled:false,viaVise:true}];
   await showMods();
  });
  assert.match(await page.locator("#coop-guide").textContent(),/运行库已就位/);
  assert.equal(await page.locator("#vise-page").isHidden(),true);
  assert.equal(await page.locator("#vise-switch").getAttribute("aria-checked"),"false");
  await click("vise-switch");
  await page.waitForFunction(()=>$("vise-switch").getAttribute("aria-checked")==="true");
  await page.evaluate(()=>setLanguage("en",true));
  await page.waitForFunction(()=>$("mod-language-state").textContent.includes("English")&&!$("mod-store").inert);
  assert.match(await page.locator("#vise-guide").textContent(),/Luau/);
  assert.ok(await page.evaluate(()=>requests.some(r=>r.op==="modLocale"&&r.language==="en")));
  await page.evaluate(()=>setLanguage("zh-CN",true));
  await page.waitForFunction(()=>$("mod-language-state").textContent.includes("简体中文")&&!$("mod-store").inert);
  assert.equal(await page.evaluate(()=>$("mod-store").firstElementChild.contains($("mod-import"))),true);
  assert.equal(await page.evaluate(()=>requests.filter(r=>r.op==="modBindings").length),0);
  assert.ok(await page.evaluate(()=>requests.some(r=>r.op==="modKeySummaries"&&r.groups.includes("pocket"))));
  await click("pocket-keys");
  const openKey=page.locator("#modkeys select[name=open]");
  await openKey.selectOption("Q");
  assert.equal(await page.locator("#modkeys-save").isDisabled(),true);
  await openKey.selectOption("F8");
  await click("modkeys-save");
  await page.waitForFunction(()=>!$("modkeys").open);
  assert.deepEqual(await page.evaluate(()=>requests.find(r=>r.op==="saveModBindings").changes),{open:"F8"});
  assert.match(await page.locator("#pocket-guide").textContent(),/F8/);
  await click("pocket-keys");
  assert.equal(await openKey.inputValue(),"F8");
  await click("modkeys-reset");
  assert.equal(await openKey.inputValue(),"N");
  await click("modkeys-cancel");
  assert.match(await page.locator("#pocket-guide").textContent(),/F8/);
  assert.equal(await page.locator("#pocket-install").getAttribute("aria-checked"),"false");
  await click("pocket-install");
  await page.waitForFunction(()=>$("pocket-install").getAttribute("aria-checked")==="true");
  assert.equal(await page.evaluate(()=>requests.find(r=>r.op==="toggleMod").host),"vise");
  assert.equal(await page.evaluate(()=>requests.filter(r=>r.provider==="pocket").length),0);
  await page.evaluate(async()=>{window.localMods=null;await showMods();});
  assert.doesNotMatch(await page.locator("#coop-guide").textContent(),/运行库已就位/);
  await click("pocket-install");
  await page.locator("#addon-files input").waitFor();
  assert.match(await page.locator("#addon-files").textContent(),/随身背包/);
  await click("addon-close");
  await page.evaluate(()=>setLanguage("en",false));
  assert.equal(await page.locator("#ws-menu").inputValue(),"4");
  await page.selectOption("#ws-menu","6");
  await page.waitForFunction(()=>window.mockTrainerBindings?.menu===6&&!$("ws-menu").disabled);
  await click("ws-more");
  assert.equal(await page.locator("#ws-action option[value='6']").evaluate(option=>option.disabled),true);
  await page.selectOption("#ws-action","8");
  await page.waitForFunction(()=>window.mockTrainerBindings?.action===8&&!$("ws-reset").disabled);
  await click("ws-reset");
  await page.waitForFunction(()=>window.mockTrainerBindings?.action===3&&window.mockTrainerBindings.menu===4);
  assert.equal(await page.locator("#catalog-add").count(),0);
  for(const id of ["housing","creator"]){
   await click(id+"-install");
   await page.locator("#addon-files input").waitFor();
   assert.match(await page.locator("#addon-detail").textContent(),/ViceHook/);
   await click("addon-close");
  }
  await click("pack-import");
  await page.waitForFunction(()=>$("mod-result").textContent.includes("8"));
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
  const route=page.locator("#update-route"),routeHint=page.locator("#update-route-hint");
  assert.equal(await route.inputValue(),"auto");
  assert.match(await routeHint.textContent(),/Gitee/);
  for(const choice of ["github","gitee","auto"]){
   await route.selectOption(choice);
   await page.waitForFunction(value=>state.downloadRoute===value,choice);
   assert.match(await routeHint.textContent(),choice==="github"?/GitHub/:/Gitee/);
  }
  for(const lang of ["en","zh-CN"]){
   await page.evaluate(lang=>setLanguage(lang,false),lang);
   assert.match(await routeHint.textContent(),lang==="en"?/automatically/:/自动切换/);
   await capture("updates-"+lang,"update-sheet");
  }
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
