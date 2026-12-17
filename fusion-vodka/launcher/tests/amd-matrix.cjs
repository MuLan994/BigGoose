// Invoked by AmdMatrix.ps1 with production Adapter, Libraries() and
// AutomaticGenerator() results. Only the native message bridge is simulated.
"use strict";
const assert=require("node:assert/strict");
const fs=require("node:fs");
const path=require("node:path");
const {pathToFileURL}=require("node:url");
const {chromium}=require("playwright-core");

async function installBridge(page){
 await page.addInitScript(()=>{
  const listeners=new Set();
  localStorage.setItem(location.pathname+":language","en");
  window.writes=[];
  window.chrome.webview={
   addEventListener(kind,fn){if(kind==="message")listeners.add(fn);},
   postMessage({op,ticket,changes}){
    if(op==="save"){
     window.writes.push(changes);
     Object.assign(state.config.values,changes);
    }
    const initial={config:{exists:true,game:true,values:{...preview.values}},engine:true,
      components:{bindings:{ready:true}},confirmed:true};
    const data=op==="open"?initial:op==="advanced"?null:state;
    queueMicrotask(()=>listeners.forEach(fn=>fn({data:{ok:true,data,ticket}})));
   }
  };
 });
}

async function check(page,fixtures,lang){
 return page.evaluate(async ({lang,f})=>{
  setLanguage(lang,false);
  renderDeviceOptions();
  const verify=(ok,caseName)=>{if(!ok)throw Error(state.adapter?.name+" "+state.adapter?.gib+" GiB / "+lang+" / "+caseName);};
  const option=(id,key)=>Array.from($(id).options).find(o=>o.value===key);
  const values=ids=>ids.map(id=>$(id).value);
  const compare=(actual,expected,label)=>verify(JSON.stringify(actual)===JSON.stringify(expected),
   label+" expected "+JSON.stringify(expected)+" got "+JSON.stringify(actual));
  function select(gpu,extra={},components=f.all,fallback=false){
   state.adapter=gpu;
   state.components=components;
   state.config.gpuFallback=fallback;
   state.config.values={...preview.values,"display.resolution":"2560x1440","display.upscaler":"fsr",
    "display.mode":"quality","frame.generator":"fsr","frame.generation":"2x","frame.base_fps":"60",
    "memory.texture_detail":"full","memory.stream_percent":"50",...extra};
   window.writes=[];
   fillForm();home();
   verify(window.writes.length===0,"view must not auto-save");
  }
  const warnings=[];
  for(const {gpu,projected,auto} of f.cases){
   const limited=gpu.gib<=8,small=gpu.gib<=6;
   select(gpu,projected,f.all,true);
   compare(values(["upscaler","quality","generator","generation"]),["fsr","quality","default","off"],"copied profile");
   verify(Object.keys(changes()).length===0&&window.writes.length===0,"no implicit fallback write");
   select(gpu);
   verify($("vram").textContent.includes(gpu.gib+" GiB"),"reported VRAM");
   verify(option("upscaler","dlss").disabled&&option("generator","dlss").disabled&&
    $("extension-row").hidden&&$("device-dlssPreset").disabled,"no RTX options");
   verify(!$("device-motionGuard").disabled,"Radeon FSR FG motion guard");
   compare(["dlss","fsr","xess","goosefg","mvfg"].map(maxGeneration),[0,2,2,2,6],"FG caps");
   const custom=graphicsFit({...fitInputs(),budget:4});
   verify(custom.budget===400&&custom.risk==="over","DXGI budget");
   verify(automaticGenerator(4)===auto[3],"high multiplier fallback");
   for(const [i,components] of [f.all,f.noFsrFg,f.builtIn].entries()){
    select(gpu,{"frame.generator":"default"},components);
    verify(automaticGenerator(2)===auto[i],"C# and JS automatic FG "+i);
    verify((!$("device-motionGuard").disabled)===(i===0),"guard for active backend");
    verify(!option("upscaler","xess").disabled&&!option("upscaler","fsr").disabled,"SR independent of FG");
   }
   select(gpu,{"frame.generator":"goosefg","frame.generation":"6x"},f.builtIn);
   verify($("generation").value==="2x"&&generationValid()&&$("device-motionGuard").disabled,"built-in GooseFG");
   select(gpu,{"display.upscaler":"xess","frame.generator":"mvfg"},f.noFsr);
   verify(option("upscaler","fsr").disabled&&!option("upscaler","xess").disabled,"missing FSR loader");
   await recommend();
   verify(window.writes.length===0&&$("upscaler").value==="xess","unavailable recommendation is non-destructive");
   for(const size of ["1280x720","2560x1440","3440x1440","3840x2160"]){
    select(gpu,{"display.resolution":size,"display.upscaler":"xess","frame.generator":"mvfg"});
    await recommend();
    const expected=limited&&["2560x1440","3840x2160"].includes(size)?"1920x1080":size;
    compare(values(["resolution","quality","base","upscaler","texture","stream","generator","generation"]),
     [expected,limited?"balanced":"quality","30","fsr",small?"2 levels down":limited?"1 level down":"full",
      small?"35":limited?"40":"50","mvfg","off"],"recommend "+size);
    const fit=graphicsFit(fitInputs());
    if(small)verify(fit.risk==="over"&&$("message").textContent.includes("F9"),"retain low VRAM warning");
    if(fit?.risk==="over")warnings.push({memory:gpu.gib,input:size,output:expected,estimate:fit.estimate,budget:fit.budget});
    verify(window.writes.length===1&&window.writes[0]["frame.generation"]==="off","one atomic save");
    await recommend();
    verify(window.writes.length===1,"repeated recommendation");
   }
   if(limited){
    select(gpu,{"memory.stream_percent":"30","memory.texture_detail":"2 levels down"});
    await recommend();
    compare(values(["texture","stream"]),["2 levels down","30"],"keep lower streaming cap");
   }
  }
  for(const [i,gpu] of f.controls.entries()){
   select(gpu);
   verify(!option("upscaler","dlss").disabled&&$("device-motionGuard").disabled,"NVIDIA control");
   verify(maxGeneration("dlss")===[0,2,6][i],"stock DLSS FG limit");
   await recommend();
   compare(values(["upscaler","generator","generation"]),["dlss",i===0?"fsr":"dlss","2x"],"NVIDIA recommendation");
  }
  return warnings;
 },{lang,f:fixtures});
}

(async()=>{
 const fixtures=JSON.parse(fs.readFileSync(process.argv[2],"utf8"));
 assert.equal(fixtures.cases.length,12);
 assert.equal(fixtures.controls.length,3);
 const browser=await chromium.launch({channel:"msedge",headless:true});
 try{
  const page=await browser.newPage();
  const errors=[];
  page.on("pageerror",err=>errors.push(err.message));
  await installBridge(page);
  await page.goto(pathToFileURL(path.resolve(__dirname,"../ui/index.html")).href);
  await page.waitForFunction(()=>loaded,undefined,{timeout:10000});
  const warnings=new Set();
  for(const lang of ["zh-CN","en"]){
   for(const item of await check(page,fixtures,lang))warnings.add(JSON.stringify(item));
  }
  assert.deepEqual(errors,[]);
  console.log("UI matrix passed. 96 Radeon recommendation cases across two languages plus 6 RTX controls. Simulated inputs only.");
  for(const item of warnings)console.warn("Estimated over budget after recommendation:",item);
 }finally{await browser.close();}
})().catch(err=>{console.error(err);process.exitCode=1;});
